using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Options;
using Microsoft.CodeAnalysis.Tags;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.CodeFixes;

/// <summary>
/// After <c>override</c>, lists the members of the type's embedded class bases that it can override, next to the
/// IDE's own list for the real base class: in <c>class AuditedList : ObservableCollection&lt;string&gt;, StringWriter</c>,
/// <c>Write(char value)</c> of StringWriter. Committing one inserts it with a call to the base implementation, like
/// the IDE does for real base classes. The IDE loads it from the package's analyzer assemblies.
/// </summary>
[ExportCompletionProvider(nameof(EmbeddedOverrideCompletionProvider), LanguageNames.CSharp), Shared]
public sealed class EmbeddedOverrideCompletionProvider : CompletionProvider
{
    private const string MemberKey = "MultipleInheritance.Member";

    private static readonly SymbolDisplayFormat ListFormat = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeParamsRefOut,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.MinimallyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly SymbolDisplayFormat ParameterFormat = TypeFormat
        .WithParameterOptions(SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName
            | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue);

    private static readonly SymbolDisplayFormat KeyFormat = SymbolDisplayFormat.CSharpErrorMessageFormat;

    public EmbeddedOverrideCompletionProvider() => IdeCompilerExtension.Apply();

    public override bool ShouldTriggerCompletion(SourceText text, int caretPosition, CompletionTrigger trigger, OptionSet options)
    {
        if (trigger.Kind != CompletionTriggerKind.Insertion || !(trigger.Character == ' ' || char.IsLetter(trigger.Character)))
        {
            return false;
        }

        // 'public override |', 'override async |' or 'override Wr|' on the current line: the modifiers before the caret, and
        // the name being typed, if any, include 'override'.
        TextLine line = text.Lines.GetLineFromPosition(caretPosition);
        string before = text.ToString(TextSpan.FromBounds(line.Start, caretPosition));
        var words = new List<string>(before.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (words.Count > 0 && !char.IsWhiteSpace(before[before.Length - 1]))
        {
            words.RemoveAt(words.Count - 1); // the word being typed: the name, or 'override' itself
        }

        for (int i = words.Count - 1; i >= 0 && Modifiers.Contains(words[i]); i--)
        {
            if (words[i] == "override")
            {
                return true;
            }
        }

        return false;
    }

    private static readonly HashSet<string> Modifiers =
    [
        with(StringComparer.Ordinal), "public", "protected", "internal", "private", "override", "sealed", "unsafe", "async", "extern",
    ];

    public override async Task ProvideCompletionsAsync(CompletionContext context)
    {
        Target? target = await FindTargetAsync(context.Document, context.Position, context.CancellationToken).ConfigureAwait(false);
        if (target is null)
        {
            return;
        }

        // The IDE's own list after 'override' is exclusive: it hides the items of providers that aren't. Like that list,
        // this one only has the members with the accessibility typed, if any ('public override').
        context.IsExclusive = true;
        foreach (IGrouping<string, Overridable> group in OverridableMembers(target.Type, target.Model.Compilation, context.CancellationToken)
            .Where(o => target.Typed == Accessibility.NotApplicable || o.Access == target.Typed).GroupBy(o => o.Key))
        {
            Overridable first = group.First();
            ISymbol member = first.Member;
            context.AddItem(CompletionItem.Create(
                displayText: member.ToDisplayString(ListFormat),
                filterText: member is IPropertySymbol { IsIndexer: true } ? "this" : member.Name,
                sortText: member is IPropertySymbol { IsIndexer: true } ? "this" : member.Name,
                properties: ImmutableDictionary<string, string>.Empty.Add(MemberKey, first.Key),
                tags:
                [
                    member switch { IMethodSymbol => WellKnownTags.Method, IEventSymbol => WellKnownTags.Event, _ => WellKnownTags.Property },
                    AccessTag(first.Access),
                ],
                inlineDescription: string.Join(", ", group.Select(o => o.Base.Name)),
                isComplexTextEdit: true));
        }
    }

    public override async Task<CompletionDescription?> GetDescriptionAsync(Document document, CompletionItem item, CancellationToken cancellationToken)
    {
        Overridable? chosen = await FindChosenAsync(document, item, cancellationToken).ConfigureAwait(false);
        return chosen is null
            ? null
            : CompletionDescription.FromText(chosen.Member.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)
                + "\nOverrides it in the embedded base " + chosen.Base.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat) + ".");
    }

    public override async Task<CompletionChange> GetChangeAsync(Document document, CompletionItem item, char? commitKey, CancellationToken cancellationToken)
    {
        Target? target = await FindTargetAsync(document, item.Span.End, cancellationToken).ConfigureAwait(false);
        Overridable? chosen = target is null ? null : FindChosen(target, item, cancellationToken);
        if (target is null || chosen is null)
        {
            return CompletionChange.Create(new TextChange(item.Span, item.DisplayText));
        }

        SourceText text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        string newLine = text.ToString().Contains("\r\n") ? "\r\n" : "\n";
        TextLine line = text.Lines.GetLineFromPosition(target.ReplaceStart);
        string indent = new(text.ToString(TextSpan.FromBounds(line.Start, target.ReplaceStart)).TakeWhile(char.IsWhiteSpace).ToArray());

        string declaration = Declaration(chosen, target, indent, newLine);
        var span = TextSpan.FromBounds(target.ReplaceStart, Math.Max(item.Span.End, target.ReplaceEnd));

        // The generated code must override it too: without this, the IDE may wait for a save (CS0115 until then). The
        // IDE handles requests after a short delay, so the inserted text is in the solution by then.
        GeneratorRefresh.Request(document.Project);
        return CompletionChange.Create(new TextChange(span, declaration), span.Start + declaration.Length);
    }

    // ------------------------------------------------------------------ where completion is

    /// <summary>The class being edited, and the span that the member's modifiers and name take.</summary>
    private sealed class Target(INamedTypeSymbol type, SemanticModel model, int replaceStart, int replaceEnd, Accessibility typed, bool isSealed)
    {
        /// <summary>The accessibility the modifiers already typed give, or NotApplicable.</summary>
        public Accessibility Typed { get; } = typed;

        /// <summary>Whether <c>sealed</c> is typed already.</summary>
        public bool IsSealed { get; } = isSealed;

        public INamedTypeSymbol Type { get; } = type;

        public SemanticModel Model { get; } = model;

        public int ReplaceStart { get; } = replaceStart;

        public int ReplaceEnd { get; } = replaceEnd;
    }

    private static async Task<Target?> FindTargetAsync(Document document, int position, CancellationToken ct)
    {
        SyntaxNode? root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        if (root is null || position <= 0)
        {
            return null;
        }

        // Skip the name being typed ('override Wr|'), then look for 'override' among the modifiers before it.
        SyntaxToken token = root.FindToken(position - 1);
        int replaceEnd = position;
        if (token.IsKind(SyntaxKind.IdentifierToken) && token.Span.Contains(position - 1))
        {
            replaceEnd = token.Span.End;
            token = token.GetPreviousToken();
        }

        SyntaxToken first = default;
        bool hasOverride = false;
        var access = new HashSet<SyntaxKind>();
        for (; IsModifier(token); token = token.GetPreviousToken())
        {
            hasOverride |= token.IsKind(SyntaxKind.OverrideKeyword);
            access.Add(token.Kind());
            first = token;
        }

        if (!hasOverride
            || first.Parent?.FirstAncestorOrSelf<TypeDeclarationSyntax>() is not { RawKind: (int)SyntaxKind.ClassDeclaration or (int)SyntaxKind.RecordDeclaration } declaration
            || await document.GetSemanticModelAsync(ct).ConfigureAwait(false) is not { } model
            || model.GetDeclaredSymbol(declaration, ct) is not { } type)
        {
            return null;
        }

        Accessibility typed = access.Contains(SyntaxKind.PublicKeyword) ? Accessibility.Public
            : access.Contains(SyntaxKind.ProtectedKeyword) && access.Contains(SyntaxKind.InternalKeyword) ? Accessibility.ProtectedOrInternal
            : access.Contains(SyntaxKind.PrivateKeyword) && access.Contains(SyntaxKind.ProtectedKeyword) ? Accessibility.ProtectedAndInternal
            : access.Contains(SyntaxKind.ProtectedKeyword) ? Accessibility.Protected
            : access.Contains(SyntaxKind.InternalKeyword) ? Accessibility.Internal
            : Accessibility.NotApplicable;
        return new Target(type, model, first.SpanStart, replaceEnd, typed, access.Contains(SyntaxKind.SealedKeyword));
    }

    private static bool IsModifier(SyntaxToken token) => token.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.ProtectedKeyword
        or SyntaxKind.InternalKeyword or SyntaxKind.PrivateKeyword or SyntaxKind.OverrideKeyword or SyntaxKind.SealedKeyword
        or SyntaxKind.UnsafeKeyword or SyntaxKind.AsyncKeyword or SyntaxKind.ExternKeyword;

    private static async Task<Overridable?> FindChosenAsync(Document document, CompletionItem item, CancellationToken ct)
    {
        Target? target = await FindTargetAsync(document, item.Span.End, ct).ConfigureAwait(false);
        return target is null ? null : FindChosen(target, item, ct);
    }

    private static Overridable? FindChosen(Target target, CompletionItem item, CancellationToken ct) =>
        item.Properties.TryGetValue(MemberKey, out string? key)
            ? OverridableMembers(target.Type, target.Model.Compilation, ct).FirstOrDefault(o => o.Key == key)
            : null;

    // ------------------------------------------------------------------ what can be overridden

    /// <summary>
    /// The members of the embedded class bases that an override in <paramref name="type"/> would override (see
    /// <see cref="EmbeddedBases.Overridables"/>), and that it doesn't override yet.
    /// </summary>
    private static IEnumerable<Overridable> OverridableMembers(INamedTypeSymbol type, Compilation compilation, CancellationToken ct)
    {
        HashSet<string> overridden = EmbeddedBases.Overridden(type);
        return EmbeddedBases.Overridables(type, compilation, ct).Where(o => !overridden.Contains(o.Key));
    }

    private static string AccessText(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => "public",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.Internal => "internal",
        _ => "private protected",
    };

    private static string AccessTag(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => WellKnownTags.Public,
        Accessibility.Internal => WellKnownTags.Internal,
        _ => WellKnownTags.Protected,
    };

    // ------------------------------------------------------------------ the inserted member

    private static string RefModifier(RefKind kind) => kind == RefKind.Ref ? "ref " : kind == RefKind.RefReadOnly ? "ref readonly " : "";

    private static string Declaration(Overridable chosen, Target target, string indent, string newLine)
    {
        SemanticModel model = target.Model;
        int position = target.ReplaceStart;
        string access = AccessText(chosen.Access) + (target.IsSealed ? " sealed" : "") + (HasPointers(chosen.Member) ? " unsafe" : "");
        string inner = $"{indent}    ";
        const string NotImplemented = "throw new System.NotImplementedException();";
        switch (chosen.Member)
        {
            case IMethodSymbol method:
            {
                string typeParameters = method.TypeParameters.Length == 0 ? "" : $"<{string.Join(", ", method.TypeParameters.Select(t => t.Name))}>";
                string returns = method.ReturnsVoid
                    ? "void"
                    : RefModifier(method.RefKind) + method.ReturnType.ToMinimalDisplayString(model, position, TypeFormat);
                string parameters = string.Join(", ", method.Parameters.Select(p => p.ToMinimalDisplayString(model, position, ParameterFormat)));
                string arguments = string.Join(", ", method.Parameters.Select(p => p.RefKind switch
                {
                    RefKind.Ref => "ref ",
                    RefKind.Out => "out ",
                    RefKind.In or RefKind.RefReadOnlyParameter => "in ",
                    _ => ObjectCast(p), // C# can't choose what 'base' calls when it runs
                } + Escape(p.Name)));
                string body = method.IsAbstract
                    ? NotImplemented
                    : (method.ReturnsVoid ? "" : "return " + (method.RefKind == RefKind.None ? "" : "ref ")) + "base." + Escape(method.Name) + typeParameters + "(" + arguments + ");";
                return $"{access} override {returns} {Escape(method.Name)}{typeParameters}({parameters}){Constraints(method)}{newLine}"
                    + indent + "{" + newLine
                    + inner + body + newLine
                    + indent + "}";
            }

            case IPropertySymbol property:
            {
                string name = property.IsIndexer
                    ? "this[" + string.Join(", ", property.Parameters.Select(p => p.ToMinimalDisplayString(model, position, ParameterFormat))) + "]"
                    : Escape(property.Name);
                string reached = property.IsIndexer
                    ? $"base[{string.Join(", ", property.Parameters.Select(p => ObjectCast(p) + Escape(p.Name)))}]"
                    : "base." + Escape(property.Name);
                string @ref = property.RefKind == RefKind.None ? "" : "ref ";
                string head = $"{access} override {RefModifier(property.RefKind)}{property.Type.ToMinimalDisplayString(model, position, TypeFormat)} {name}";
                string read = property.IsAbstract || property.GetMethod?.IsAbstract == true ? NotImplemented : $"{@ref}{reached};";
                bool canSet = property.SetMethod is { } setter && !(setter.IsInitOnly && property.IsIndexer) && setter.OverrideAccessibility(model.Compilation) is not null;
                if (property.GetMethod is not null && !canSet)
                {
                    return $"{head} => {read}";
                }

                var accessors = new List<string>();
                if (property.GetMethod is not null && property.GetMethod.OverrideAccessibility(model.Compilation) is { } getAccess)
                {
                    accessors.Add($"{AccessorModifier(getAccess, chosen.Access)}get => {read}");
                }

                if (canSet)
                {
                    string write = property.SetMethod!.IsAbstract ? NotImplemented : $"{reached} = value;";
                    accessors.Add(AccessorModifier(property.SetMethod.OverrideAccessibility(model.Compilation)!.Value, chosen.Access) + (property.SetMethod.IsInitOnly ? "init => " : "set => ") + write);
                }

                return head + newLine
                    + indent + "{" + newLine
                    + string.Concat(accessors.Select(a => inner + a + newLine))
                    + indent + "}";
            }

            case IEventSymbol @event:
            {
                string name = Escape(@event.Name);
                string add = @event.IsAbstract ? NotImplemented : $"base.{name} += value;";
                string remove = @event.IsAbstract ? NotImplemented : $"base.{name} -= value;";
                return $"{access} override event {@event.Type.ToMinimalDisplayString(model, position, TypeFormat)} {name}{newLine}"
                    + indent + "{" + newLine
                    + inner + "add => " + add + newLine
                    + inner + "remove => " + remove + newLine
                    + indent + "}";
            }

            default:
                return chosen.Member.Name;
        }
    }

    /// <summary>Without them, C# reads <c>T?</c> as <c>Nullable&lt;T&gt;</c>: an override only inherits what the constraints allow, not what they mean.</summary>
    private static string Constraints(IMethodSymbol method) => string.Concat(method.TypeParameters
        .Where(t => !t.IsValueType && method.Parameters.Select(p => p.Type).Append(method.ReturnType).Any(type => type.MentionsNullable(t)))
        .Select(t => $" where {t.Name} : {(t.IsReferenceType ? "class" : "default")}"));

    private static string ObjectCast(IParameterSymbol parameter) => parameter.Type.TypeKind == TypeKind.Dynamic ? "(object)" : "";

    private static bool HasPointers(ISymbol member) => member switch
    {
        IMethodSymbol method => method.Parameters.Select(p => p.Type).Append(method.ReturnType),
        IPropertySymbol property => property.Parameters.Select(p => p.Type).Append(property.Type),
        _ => [],
    } is var types && types.Any(IsPointer);

    private static bool IsPointer(ITypeSymbol type) =>
        type is IPointerTypeSymbol or IFunctionPointerTypeSymbol || type is IArrayTypeSymbol array && IsPointer(array.ElementType);

    private static string AccessorModifier(Accessibility accessor, Accessibility property) =>
        accessor == property ? "" : AccessText(accessor) + " ";

    private static string Escape(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? $"@{name}" : name;
}
