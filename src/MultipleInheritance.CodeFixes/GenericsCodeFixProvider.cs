using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.CodeFixes;

/// <summary>
/// Quick fixes where generic code can't take a type for a base that it embeds:
/// <list type="bullet">
/// <item><c>Launch(both)</c> (CS0411), of a type that embeds a <c>Crate&lt;int&gt;</c> and a <c>Crate&lt;string&gt;</c>, becomes <c>Launch&lt;int&gt;(both)</c>.</item>
/// <item><c>Boat[] boats = fleet;</c> (CS0029, CS0266, CS1503), where <c>fleet</c> has amphibious cars, becomes <c>Boat[] boats = [.. fleet];</c>.</item>
/// <item><c>Assert.Throws&lt;OrderError&gt;(…)</c> (CS0311), where <c>class OrderError : Order, Exception</c>, becomes possible with <c>class OrderError : Exception, Order</c>.</item>
/// <item><c>fleet.ForEach(Start)</c> (CS0123, CS1503), where <c>void Start(Engine engine)</c> takes a struct, becomes <c>fleet.ForEach(obj =&gt; Start(obj))</c>. So does one for a class in a project without the weaver.</item>
/// </list>
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(GenericsCodeFixProvider)), Shared]
public sealed class GenericsCodeFixProvider : CodeFixProvider
{
    private const string InheritsAttributeMetadataName = "MultipleInheritance.InheritsAttribute`1";

    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["CS0029", "CS0123", "CS0266", "CS0311", "CS0411", "CS1503"];

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        CancellationToken ct = context.CancellationToken;
        SyntaxNode? root = await context.Document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        SemanticModel? model = await context.Document.GetSemanticModelAsync(ct).ConfigureAwait(false);
        if (root is null || model?.Compilation.GetTypeByMetadataName(InheritsAttributeMetadataName) is null)
        {
            return;
        }

        foreach (Diagnostic diagnostic in context.Diagnostics)
        {
            SyntaxNode node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            IEnumerable<CodeAction> actions = diagnostic.Id switch
            {
                "CS0411" => NameTypeArguments(context.Document, model, node, ct),
                "CS0311" => MoveBaseFirst(context.Document.Project.Solution, model, node, ct),
                "CS0123" => UseLambda(context.Document, model, node, ct),
                _ => Copy(context.Document, model, node, ct).Concat(UseLambda(context.Document, model, node, ct)),
            };
            foreach (CodeAction action in actions)
            {
                context.RegisterCodeFix(action, diagnostic);
            }
        }
    }

    // ------------------------------------------------------------------ CS0411: which base?

    private static IEnumerable<CodeAction> NameTypeArguments(Document document, SemanticModel model, SyntaxNode node, CancellationToken ct)
    {
        if (node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is not { } call
            || NameOf(call.Expression) is not IdentifierNameSyntax name)
        {
            yield break;
        }

        var values = call.ArgumentList.Arguments.Select(a => a.Expression).ToList();
        List<IMethodSymbol> candidates = model.GetSymbolInfo(call, ct).CandidateSymbols.OfType<IMethodSymbol>().ToList();
        if (candidates.Count == 0 && Receiver(call) is { } receiver)
        {
            // 'both.Launch()' passes the object before the dot. C# doesn't say which methods it could have meant.
            values.Insert(0, receiver);
            candidates = model.LookupNamespacesAndTypes(call.SpanStart).OfType<INamedTypeSymbol>().Where(t => t.MightContainExtensionMethods)
                .SelectMany(t => t.GetMembers(name.Identifier.ValueText)).OfType<IMethodSymbol>()
                .Where(m => m.IsExtensionMethod && model.IsAccessible(call.SpanStart, m)).ToList();
        }

        var offered = new HashSet<string>();
        foreach (IMethodSymbol candidate in candidates)
        {
            foreach (ITypeSymbol?[] arguments in TypeArguments(model, values, candidate.ConstructedFrom, ct))
            {
                if (arguments.Any(a => a is null))
                {
                    continue;
                }

                string typeArguments = $"<{string.Join(", ", arguments.Select(a => a!.ToMinimalDisplayString(model, call.SpanStart)))}>";
                if (offered.Add(typeArguments))
                {
                    yield return Edit(document, $"Use '{name.Identifier.Text}{typeArguments}'", "MultipleInheritance.TypeArguments" + typeArguments,
                        new TextChange(new TextSpan(name.Span.End, 0), typeArguments));
                }
            }
        }
    }

    /// <summary>One set of type arguments for each embedded base that fits a parameter; those that it doesn't tell are null.</summary>
    private static IEnumerable<ITypeSymbol?[]> TypeArguments(SemanticModel model, List<ExpressionSyntax> values, IMethodSymbol method, CancellationToken ct)
    {
        for (int i = 0; i < values.Count && i < method.Parameters.Length; i++)
        {
            if (method.Parameters[i].Type is not INamedTypeSymbol { IsGenericType: true, TypeKind: TypeKind.Class or TypeKind.Struct } parameter
                || model.GetTypeInfo(values[i], ct).Type is not { } type)
            {
                continue;
            }

            foreach (INamedTypeSymbol found in DeclaredBases.OfHierarchy(type).OfType<INamedTypeSymbol>().SelectMany(b => b.SelfAndBaseTypes)
                .Where(b => SymbolEqualityComparer.Default.Equals(b.OriginalDefinition, parameter.OriginalDefinition)))
            {
                yield return method.TypeParameters
                    .Select(p => parameter.TypeArguments.Zip(found.TypeArguments, (wanted, actual) => (wanted, actual))
                        .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.wanted, p)).actual)
                    .ToArray();
            }
        }
    }

    private static ExpressionSyntax? Receiver(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Expression,
        MemberBindingExpressionSyntax => call.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
        _ => null,
    };

    private static SimpleNameSyntax? NameOf(ExpressionSyntax called) => called switch
    {
        SimpleNameSyntax name => name,
        MemberAccessExpressionSyntax access => access.Name,
        MemberBindingExpressionSyntax access => access.Name,
        _ => null,
    };

    // ------------------------------------------------------------------ CS0029, CS0266, CS1503: a collection of another type

    private static IEnumerable<CodeAction> Copy(Document document, SemanticModel model, SyntaxNode node, CancellationToken ct)
    {
        if (((node as ArgumentSyntax)?.Expression ?? node) is ExpressionSyntax expression
            && ItemOf(model.GetTypeInfo(expression, ct).Type) is { } item
            && TargetType(model, expression, ct) is { } target && ItemOfCopy(target) is { } targetItem
            && DeclaredBases.OfHierarchy(item).OfType<INamedTypeSymbol>().SelectMany(b => b.SelfAndBaseTypes).Any(b => SymbolEqualityComparer.Default.Equals(b, targetItem)))
        {
            yield return Edit(document, $"Copy with '[.. {Shorten(expression.ToString())}]'", "MultipleInheritance.Copy",
                new TextChange(new TextSpan(expression.SpanStart, 0), "[.. "), new TextChange(new TextSpan(expression.Span.End, 0), "]"));
        }
    }

    private static string Shorten(string code) => code.Length > 30 || code.Contains('\n') ? "…" : code;

    /// <summary>What a <c>foreach</c> over it gives.</summary>
    private static ITypeSymbol? ItemOf(ITypeSymbol? type) => type switch
    {
        null => null,
        IArrayTypeSymbol array => array.Rank == 1 ? array.ElementType : null,
        _ => type.AllInterfaces.Concat(type is INamedTypeSymbol named ? [named] : [])
            .FirstOrDefault(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)?.TypeArguments[0],
    };

    /// <summary>The same for a type that <c>[.. ]</c> can create.</summary>
    private static ITypeSymbol? ItemOfCopy(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol { Rank: 1 } array => array.ElementType,
        INamedTypeSymbol { TypeArguments: { Length: 1 } arguments, Name: "List" or "HashSet" or "IList" or "ICollection" or "IEnumerable" or "IReadOnlyList" or "IReadOnlyCollection" } named
            when named.ContainingNamespace.ToDisplayString() == "System.Collections.Generic" => arguments[0],
        _ => null,
    };

    private static ITypeSymbol? TargetType(SemanticModel model, ExpressionSyntax expression, CancellationToken ct)
    {
        if (expression.Parent is not ArgumentSyntax { Parent: BaseArgumentListSyntax { Parent: { } call } list } argument)
        {
            return model.GetTypeInfo(expression, ct).ConvertedType;
        }

        SymbolInfo info = model.GetSymbolInfo(call, ct);
        ISymbol? called = info.Symbol ?? (info.CandidateSymbols.Length == 1 ? info.CandidateSymbols[0] : null);
        ImmutableArray<IParameterSymbol> parameters = (called as IMethodSymbol)?.Parameters ?? (called as IPropertySymbol)?.Parameters ?? [];
        int index = list.Arguments.IndexOf(argument);
        return argument.NameColon is { Name.Identifier.ValueText: var name }
            ? parameters.FirstOrDefault(p => p.Name == name)?.Type
            : index < parameters.Length ? parameters[index].Type : null;
    }

    // ------------------------------------------------------------------ CS0123, CS1503: a method as a delegate

    /// <summary>The delegate would hand its object to the method as it is. A lambda converts it first.</summary>
    private static IEnumerable<CodeAction> UseLambda(Document document, SemanticModel model, SyntaxNode node, CancellationToken ct)
    {
        ExpressionSyntax? expression = (node as ArgumentSyntax)?.Expression ?? node as ExpressionSyntax;
        while (expression?.Parent is MemberAccessExpressionSyntax access && access.Name == expression)
        {
            expression = access;
        }

        if (expression is null || model.GetMemberGroup(expression, ct).OfType<IMethodSymbol>().ToList() is not { Count: > 0 } methods
            || (TargetType(model, expression, ct) ?? AssignedType(model, expression, ct)) is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke }
            || invoke.Parameters.Any(p => p.RefKind != RefKind.None)
            || !methods.Any(m => m.Parameters.Length == invoke.Parameters.Length
                && m.Parameters.Zip(invoke.Parameters, (to, from) => model.Compilation.ClassifyConversion(from.Type, to.Type)).All(c => c.IsImplicit)))
        {
            yield break;
        }

        string parameters = string.Join(", ", invoke.Parameters.Select(p => p.Name));
        string lambda = $"{(invoke.Parameters.Length == 1 ? parameters : $"({parameters})")} => {expression}({parameters})";
        yield return Edit(document, $"Use '{lambda}'", "MultipleInheritance.Lambda", new TextChange(expression.Span, lambda));
    }

    /// <summary><c>car.Moored += Moor</c>.</summary>
    private static ITypeSymbol? AssignedType(SemanticModel model, ExpressionSyntax expression, CancellationToken ct) =>
        expression.Parent is AssignmentExpressionSyntax assignment && assignment.Right == expression ? model.GetTypeInfo(assignment.Left, ct).Type : null;

    // ------------------------------------------------------------------ CS0311: a library's constraint

    private static IEnumerable<CodeAction> MoveBaseFirst(Solution solution, SemanticModel model, SyntaxNode node, CancellationToken ct)
    {
        SymbolInfo info = model.GetSymbolInfo(node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is { } call && NameOf(call.Expression)?.Span.Contains(node.Span) == true ? call : node, ct);
        ISymbol? used = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        (ImmutableArray<ITypeParameterSymbol> parameters, ImmutableArray<ITypeSymbol> arguments) = used switch
        {
            IMethodSymbol method => (method.TypeParameters, method.TypeArguments),
            INamedTypeSymbol type => (type.TypeParameters, type.TypeArguments),
            _ => ([], []),
        };

        for (int i = 0; i < parameters.Length; i++)
        {
            foreach (INamedTypeSymbol required in parameters[i].ConstraintTypes.OfType<INamedTypeSymbol>().Where(c => c.TypeKind == TypeKind.Class))
            {
                if (arguments[i] is INamedTypeSymbol type && !type.SelfAndBaseTypes.Contains(required, SymbolEqualityComparer.Default)
                    && FindInBaseList(solution, type, required, ct) is { } found)
                {
                    string name = required.ToMinimalDisplayString(model, node.SpanStart);
                    yield return CodeAction.Create(
                        $"Move '{found.Base.Type}' first in 'class {type.Name}', to make it the real base class",
                        token => Task.FromResult(MoveFirst(solution, found.Document, found.Base)),
                        "MultipleInheritance.MoveBaseFirst" + name);
                    yield break;
                }
            }
        }
    }

    private static (Document Document, BaseTypeSyntax Base)? FindInBaseList(Solution solution, INamedTypeSymbol type, INamedTypeSymbol required, CancellationToken ct)
    {
        foreach (SyntaxReference reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(ct) is not TypeDeclarationSyntax { BaseList: { } bases } || solution.GetDocument(reference.SyntaxTree) is not { } document)
            {
                continue;
            }

            // By name, as the compiler extension takes the other bases out of the list: only the first one binds as a base class.
            BaseTypeSyntax? found = bases.Types.Skip(1).FirstOrDefault(b => DeclaredBases.OfHierarchy(type).OfType<INamedTypeSymbol>()
                .Any(e => e.Name == LastName(b.Type) && e.SelfAndBaseTypes.Contains(required, SymbolEqualityComparer.Default)));
            if (found is not null)
            {
                return (document, found);
            }
        }

        return null;
    }

    private static string? LastName(TypeSyntax type) => type switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        QualifiedNameSyntax name => name.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax name => name.Name.Identifier.ValueText,
        _ => null,
    };

    /// <summary>Changes places with the first one, so that every comment and line break stays where it is.</summary>
    private static Solution MoveFirst(Solution solution, Document document, BaseTypeSyntax moved)
    {
        BaseTypeSyntax first = ((BaseListSyntax)moved.Parent!).Types[0];
        SourceText text = moved.SyntaxTree.GetText();
        return solution.WithDocumentText(document.Id, text.WithChanges(
            new TextChange(first.Span, moved.ToString()),
            new TextChange(moved.Span, first.ToString())));
    }

    private static CodeAction Edit(Document document, string title, string key, params TextChange[] changes) => CodeAction.Create(
        title,
        async ct => document.WithText((await document.GetTextAsync(ct).ConfigureAwait(false)).WithChanges(changes)),
        key);
}
