using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Options;
using Microsoft.CodeAnalysis.Tags;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.CodeFixes;

/// <summary>
/// After <c>base.</c>, lists the members of embedded bases that the type overrides, next to the IDE's own list for the
/// real base class: in <c>class AuditedList : ObservableCollection&lt;string&gt;, StringWriter</c> that overrides
/// <c>WriteLine</c>, <c>base.WriteLine</c> calls StringWriter's own. Other members of embedded bases are called
/// without <c>base.</c>, so they aren't listed.
/// </summary>
[ExportCompletionProvider(nameof(EmbeddedBaseCompletionProvider), LanguageNames.CSharp), Shared]
public sealed class EmbeddedBaseCompletionProvider : CompletionProvider
{
    private const string NameKey = "MultipleInheritance.BaseMember";

    private static readonly SymbolDisplayFormat DescriptionFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeContainingType
            | SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeRef,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName
            | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public EmbeddedBaseCompletionProvider() => IdeCompilerExtension.Apply();

    public override bool ShouldTriggerCompletion(SourceText text, int caretPosition, CompletionTrigger trigger, OptionSet options)
    {
        if (trigger.Kind != CompletionTriggerKind.Insertion || !(trigger.Character == '.' || char.IsLetter(trigger.Character) || trigger.Character == '_'))
        {
            return false;
        }

        // 'base.|' or 'base.Wr|'
        int i = caretPosition;
        while (i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_'))
        {
            i--;
        }

        while (i > 0 && char.IsWhiteSpace(text[i - 1]))
        {
            i--;
        }

        if (i == 0 || text[i - 1] != '.')
        {
            return false;
        }

        i--;
        while (i > 0 && char.IsWhiteSpace(text[i - 1]))
        {
            i--;
        }

        return i >= 4 && text.ToString(TextSpan.FromBounds(i - 4, i)) == "base"
            && (i == 4 || !(char.IsLetterOrDigit(text[i - 5]) || text[i - 5] is '_' or '@' or '.'));
    }

    public override async Task ProvideCompletionsAsync(CompletionContext context)
    {
        var found = await FindTypeAsync(context.Document, context.Position, context.CancellationToken).ConfigureAwait(false);
        if (found is not var (type, compilation))
        {
            return;
        }

        foreach (IGrouping<string, Callable> group in CallableMembers(type, compilation, context.CancellationToken).GroupBy(c => c.Member.Name))
        {
            Callable first = group.First();
            context.AddItem(CompletionItem.Create(
                displayText: group.Key,
                filterText: group.Key,
                sortText: group.Key,
                properties: ImmutableDictionary<string, string>.Empty.Add(NameKey, group.Key),
                tags: [KindTag(first.Member), AccessTag(first.Member.DeclaredAccessibility)],
                inlineDescription: string.Join(", ", group.Select(c => c.Base.Name).Distinct())));
        }
    }

    public override async Task<CompletionDescription?> GetDescriptionAsync(Document document, CompletionItem item, CancellationToken cancellationToken)
    {
        var found = await FindTypeAsync(document, item.Span.Start, cancellationToken).ConfigureAwait(false);
        if (found is not var (type, compilation) || !item.Properties.TryGetValue(NameKey, out string? name))
        {
            return null;
        }

        List<Callable> members = CallableMembers(type, compilation, cancellationToken).Where(c => c.Member.Name == name).ToList();
        if (members.Count == 0)
        {
            return null;
        }

        ISymbol member = members[0].Member;
        var parts = new List<TaggedText>(member.ToDisplayParts(DescriptionFormat).Select(Tagged));
        if (members.Count > 1)
        {
            parts.Add(new TaggedText(TextTags.Space, " "));
            parts.Add(new TaggedText(TextTags.Text, $"(+ {members.Count - 1} overload{(members.Count == 2 ? "" : "s")})"));
        }

        if (Summary(member, cancellationToken) is { Length: > 0 } summary)
        {
            parts.Add(new TaggedText(TextTags.LineBreak, "\n"));
            parts.Add(new TaggedText(TextTags.Text, summary));
        }

        return CompletionDescription.Create(parts.ToImmutableArray());
    }

    /// <summary>The type whose code is edited, when the caret follows <c>base.</c>.</summary>
    private static async Task<(INamedTypeSymbol Type, Compilation Compilation)?> FindTypeAsync(Document document, int position, CancellationToken ct)
    {
        SyntaxNode? root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        if (root is null || position <= 0)
        {
            return null;
        }

        SyntaxToken token = root.FindToken(position - 1);
        if (token.IsKind(SyntaxKind.IdentifierToken) && token.SpanStart < position)
        {
            token = token.GetPreviousToken(); // 'base.Wr|'
        }

        if (!token.IsKind(SyntaxKind.DotToken) || token.Parent is not MemberAccessExpressionSyntax { Expression: BaseExpressionSyntax }
            || await document.GetSemanticModelAsync(ct).ConfigureAwait(false) is not { } model)
        {
            return null;
        }

        ISymbol? enclosing = model.GetEnclosingSymbol(position, ct);
        return (enclosing as INamedTypeSymbol ?? enclosing?.ContainingType) is { } type ? (type, model.Compilation) : null;
    }

    private sealed class Callable(ISymbol member, INamedTypeSymbol baseType)
    {
        /// <summary>The embedded base's member that <c>base.</c> calls.</summary>
        public ISymbol Member { get; } = member;

        /// <summary>The embedded base.</summary>
        public INamedTypeSymbol Base { get; } = baseType;
    }

    /// <summary>
    /// What <c>base.</c> reaches in embedded bases: the members that <paramref name="type"/> overrides, unless a real base
    /// class has a member of that name (it wins). Nothing when the compiler extension, which compiles these calls, is off.
    /// </summary>
    private static IEnumerable<Callable> CallableMembers(INamedTypeSymbol type, Compilation compilation, CancellationToken ct)
    {
        if (!IdeCompilerExtension.IsActive(compilation))
        {
            return [];
        }

        var real = new HashSet<string>(StringComparer.Ordinal);
        foreach (INamedTypeSymbol ancestor in type.BaseTypes)
        {
            real.UnionWith(ancestor.MemberNames);
        }

        HashSet<string> overridden = EmbeddedBases.Overridden(type);
        return EmbeddedBases.Overridables(type, compilation, ct)
            .Where(o => overridden.Contains(o.Key) && !real.Contains(o.Member.Name) && o.Member is not IPropertySymbol { IsIndexer: true })
            .Select(o => new Callable(o.Member, o.Base));
    }

    private static string KindTag(ISymbol member) => member switch
    {
        IPropertySymbol => WellKnownTags.Property,
        IEventSymbol => WellKnownTags.Event,
        _ => WellKnownTags.Method,
    };

    private static string AccessTag(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => WellKnownTags.Public,
        Accessibility.Internal => WellKnownTags.Internal,
        Accessibility.Private => WellKnownTags.Private,
        _ => WellKnownTags.Protected,
    };

    private static TaggedText Tagged(SymbolDisplayPart part) => new(part.Kind switch
    {
        SymbolDisplayPartKind.ClassName or SymbolDisplayPartKind.RecordClassName => TextTags.Class,
        SymbolDisplayPartKind.StructName or SymbolDisplayPartKind.RecordStructName => TextTags.Struct,
        SymbolDisplayPartKind.InterfaceName => TextTags.Interface,
        SymbolDisplayPartKind.EnumName => TextTags.Enum,
        SymbolDisplayPartKind.DelegateName => TextTags.Delegate,
        SymbolDisplayPartKind.TypeParameterName => TextTags.TypeParameter,
        SymbolDisplayPartKind.MethodName => TextTags.Method,
        SymbolDisplayPartKind.PropertyName => TextTags.Property,
        SymbolDisplayPartKind.EventName => TextTags.Event,
        SymbolDisplayPartKind.FieldName => TextTags.Field,
        SymbolDisplayPartKind.ParameterName => TextTags.Parameter,
        SymbolDisplayPartKind.NamespaceName => TextTags.Namespace,
        SymbolDisplayPartKind.Keyword => TextTags.Keyword,
        SymbolDisplayPartKind.Punctuation => TextTags.Punctuation,
        SymbolDisplayPartKind.Operator => TextTags.Operator,
        SymbolDisplayPartKind.Space => TextTags.Space,
        SymbolDisplayPartKind.StringLiteral => TextTags.StringLiteral,
        SymbolDisplayPartKind.NumericLiteral => TextTags.NumericLiteral,
        _ => TextTags.Text,
    }, part.ToString());

    /// <summary>The documentation's summary, as plain text.</summary>
    private static string? Summary(ISymbol member, CancellationToken ct)
    {
        try
        {
            string? xml = member.GetDocumentationCommentXml(expandIncludes: true, cancellationToken: ct);
            if (string.IsNullOrWhiteSpace(xml))
            {
                return null;
            }

            XElement? summary = XElement.Parse($"<root>{xml}</root>").Descendants("summary").FirstOrDefault();
            if (summary is null)
            {
                return null;
            }

            string text = string.Concat(summary.DescendantNodes().Select(node => node switch
            {
                XText t => t.Value,
                XElement { Name.LocalName: "see" or "seealso" or "paramref" or "typeparamref" } e when !e.Nodes().Any() =>
                    ShortName((string?)e.Attribute("cref") ?? (string?)e.Attribute("name") ?? (string?)e.Attribute("langword") ?? ""),
                _ => "",
            }));
            return string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
        catch (Exception)
        {
            return null; // not well-formed: no summary
        }
    }

    /// <summary><c>M:System.IO.TextWriter.WriteLine(System.String)</c> → <c>WriteLine</c>.</summary>
    private static string ShortName(string reference)
    {
        int parameters = reference.IndexOf('(');
        string name = parameters < 0 ? reference : reference.Substring(0, parameters);
        return name.Substring(Math.Max(name.LastIndexOf('.'), name.LastIndexOf(':')) + 1);
    }
}
