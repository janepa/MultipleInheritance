using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace MultipleInheritance.SourceGenerator;

/// <summary>
/// Suppresses compiler warnings that are wrong for multiple-inheritance types:
/// <list type="bullet">
/// <item>MIS0001, CS8509 ("the switch expression is not exhaustive") when an arm tests for a type
/// the value always is, e.g. <c>amphibian switch { Car c =&gt; … }</c>.</item>
/// <item>MIS0002, CS0184 ("the expression is never of the provided type") for
/// <c>car is AmphibiousCar</c>: the car may be embedded in an <c>AmphibiousCar</c>.</item>
/// <item>MIS0003, CA1852 ("type can be sealed because it has no subtypes") for a class that a type embeds: sealed
/// classes can't be inherited.</item>
/// <item>MIS0004, CS0282 ("no defined ordering between fields in multiple declarations of partial struct") for a struct
/// whose only other fields are the generated ones that hold its bases.</item>
/// <item>MIS0005, IDE0004 ("cast is redundant") for <c>(AmphibiousCar)car</c>: without the cast, MI0008 asks for it.</item>
/// <item>MIS0006 and MIS0007, IDE0072 and IDE0010 ("populate switch"), in the same case as MIS0001.</item>
/// <item>MIS0008, CA2021 ("Cast or OfType with incompatible types") for <c>cars.OfType&lt;Boat&gt;()</c>, when a type has both bases.</item>
/// </list>
/// </summary>
/// <remarks>
/// The compiler treats a multiple-inheritance value as a union of its bases and assumes it is exactly
/// one of them, so it reports the other bases as not covered. With inheritance the value is all of them
/// at once, so an arm for any of its bases, their ancestors or the type itself matches every non-null
/// value. Also recognizes the form produced by the build-time source rewriter
/// (<c>new TypeTestInput(x) switch { { Value: Car } =&gt; … }</c>).
/// For CS0184 the build-time rewriter turns the test into <c>((object)car) is AmphibiousCar</c>,
/// which the woven type check answers by looking up the object that embeds the car.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TypeTestSuppressor : DiagnosticSuppressor
{
    private static readonly SuppressionDescriptor Exhaustive = new(
        "MIS0001",
        "CS8509",
        "An arm tests for a type that every instance of this multiple-inheritance type is, so the switch is exhaustive.");

    private static readonly SuppressionDescriptor Downcast = new(
        "MIS0002",
        "CS0184",
        "The value may be a base embedded in an instance of this multiple-inheritance type.");

    private static readonly SuppressionDescriptor Inherited = new(
        "MIS0003",
        "CA1852",
        "The class is a base of a multiple-inheritance type, which a sealed class cannot be.");

    private static readonly SuppressionDescriptor FieldOrder = new(
        "MIS0004",
        "CS0282",
        "The fields in the other declaration are generated, and hold the bases of this multiple-inheritance type.");

    private static readonly SuppressionDescriptor ExplicitDowncast = new(
        "MIS0005",
        "IDE0004",
        "The cast shows that the conversion to this multiple-inheritance type can fail (MI0008).");

    private static readonly SuppressionDescriptor PopulatedExpression = new("MIS0006", "IDE0072", Exhaustive.Justification);

    private static readonly SuppressionDescriptor PopulatedStatement = new("MIS0007", "IDE0010", Exhaustive.Justification);

    private static readonly SuppressionDescriptor Sequence = new(
        "MIS0008",
        "CA2021",
        "An object can be both, because of multiple inheritance.");

    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions => ImmutableArray.Create(
        Exhaustive, Downcast, Inherited, FieldOrder, ExplicitDowncast, PopulatedExpression, PopulatedStatement, Sequence);

    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        if (context.Compilation.GetTypeByMetadataName(InheritsGenerator.InheritsAttributeMetadataName) is null)
        {
            return;
        }

        HashSet<ITypeSymbol>? embedded = null;
        List<HashSet<ITypeSymbol>>? together = null;
        foreach (Diagnostic diagnostic in context.ReportedDiagnostics)
        {
            SyntaxTree? tree = diagnostic.Location.SourceTree;
            if (tree is null)
            {
                continue;
            }

            SyntaxNode node = tree.GetRoot(context.CancellationToken).FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            SemanticModel model = context.GetSemanticModel(tree);
            if (diagnostic.Id == "CS0184")
            {
                if (node.FirstAncestorOrSelf<BinaryExpressionSyntax>(b => b.IsKind(SyntaxKind.IsExpression)) is { } isExpression
                    && IsPossibleDowncast(isExpression, model, context))
                {
                    context.ReportSuppression(Suppression.Create(Downcast, diagnostic));
                }

                continue;
            }

            if (diagnostic.Id == "IDE0004")
            {
                if (node.FirstAncestorOrSelf<CastExpressionSyntax>() is { } cast
                    && IsPossibleDowncast(
                        model.GetTypeInfo(cast.Expression, context.CancellationToken).Type,
                        model.GetTypeInfo(cast.Type, context.CancellationToken).Type))
                {
                    context.ReportSuppression(Suppression.Create(ExplicitDowncast, diagnostic));
                }

                continue;
            }

            if (diagnostic.Id == "IDE0010")
            {
                if (node.FirstAncestorOrSelf<SwitchStatementSyntax>() is { } statement
                    && IsExhaustive(
                        statement.Expression,
                        statement.Sections.SelectMany(s => s.Labels).Select(l => l switch
                        {
                            CasePatternSwitchLabelSyntax { WhenClause: null } p => p.Pattern,
                            // 'case Car:' is parsed as a constant.
                            CaseSwitchLabelSyntax c => (SyntaxNode)c.Value,
                            _ => null,
                        }),
                        model,
                        context))
                {
                    context.ReportSuppression(Suppression.Create(PopulatedStatement, diagnostic));
                }

                continue;
            }

            if (diagnostic.Id == "CS0282")
            {
                if (node.FirstAncestorOrSelf<TypeDeclarationSyntax>() is { } partial
                    && model.GetDeclaredSymbol(partial, context.CancellationToken) is { } target
                    && DeclaredBases.Of(target).Any()
                    && !HasFieldsInSeveralDeclarations(target))
                {
                    context.ReportSuppression(Suppression.Create(FieldOrder, diagnostic));
                }

                continue;
            }

            if (diagnostic.Id == "CA1852")
            {
                if (node.FirstAncestorOrSelf<TypeDeclarationSyntax>() is { } declaration
                    && model.GetDeclaredSymbol(declaration, context.CancellationToken) is { } type
                    && (embedded ??= EmbeddedTypes(context.Compilation)).Contains(type))
                {
                    context.ReportSuppression(Suppression.Create(Inherited, diagnostic));
                }

                continue;
            }

            if (diagnostic.Id == "CA2021")
            {
                if (node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is { } call
                    && model.GetSymbolInfo(call, context.CancellationToken).Symbol is IMethodSymbol { TypeArguments: { Length: 1 } arguments }
                    && ElementType(call, model, context) is { } element
                    && new[] { arguments[0], element }.OfType<INamedTypeSymbol>().Select(AlwaysTypes)
                        .Concat(together ??= [.. TypesOf(context.Compilation).Select(AlwaysTypes).Where(t => t.Count > 0)])
                        .Any(t => t.Contains(arguments[0]) && t.Contains(element)))
                {
                    context.ReportSuppression(Suppression.Create(Sequence, diagnostic));
                }

                continue;
            }

            if (node.FirstAncestorOrSelf<SwitchExpressionSyntax>() is { } switchExpression
                && IsExhaustive(switchExpression.GoverningExpression, switchExpression.Arms.Select(a => a.WhenClause is null ? a.Pattern : null), model, context))
            {
                context.ReportSuppression(Suppression.Create(diagnostic.Id == "IDE0072" ? PopulatedExpression : Exhaustive, diagnostic));
            }
        }
    }

    /// <summary>Whether the user's own declarations of the struct have this problem too.</summary>
    private static bool HasFieldsInSeveralDeclarations(INamedTypeSymbol type) =>
        type.GetMembers().OfType<IFieldSymbol>()
            .Where(f => !f.IsStatic && !f.IsConst)
            .Select(f => (f.AssociatedSymbol ?? f).DeclaringSyntaxReferences.FirstOrDefault())
            .Where(r => r is not null && !r.SyntaxTree.FilePath.EndsWith(".Inherits.g.cs", System.StringComparison.Ordinal))
            .Select(r => r!.GetSyntax().FirstAncestorOrSelf<TypeDeclarationSyntax>())
            .Distinct()
            .Skip(1)
            .Any();

    /// <summary>The definitions of all types that a type of the compilation embeds.</summary>
    private static HashSet<ITypeSymbol> EmbeddedTypes(Compilation compilation) =>
        new(TypesOf(compilation).SelectMany(DeclaredBases.Of).Select(b => b.OriginalDefinition), SymbolEqualityComparer.Default);

    /// <summary>All types of the compilation itself.</summary>
    private static IEnumerable<INamedTypeSymbol> TypesOf(Compilation compilation)
    {
        var pending = new Stack<INamespaceOrTypeSymbol>([compilation.Assembly.GlobalNamespace]);
        while (pending.Count > 0)
        {
            INamespaceOrTypeSymbol current = pending.Pop();
            if (current is INamedTypeSymbol type)
            {
                yield return type;
            }

            foreach (INamespaceOrTypeSymbol member in current.GetMembers().OfType<INamespaceOrTypeSymbol>())
            {
                pending.Push(member);
            }
        }
    }

    /// <summary>The <c>T</c> of the <c>IEnumerable&lt;T&gt;</c> that <c>all.OfType&lt;Boat&gt;()</c> or <c>Enumerable.OfType&lt;Boat&gt;(all)</c> gets.</summary>
    private static ITypeSymbol? ElementType(InvocationExpressionSyntax call, SemanticModel model, SuppressionAnalysisContext context)
    {
        ExpressionSyntax? source = call.ArgumentList.Arguments.FirstOrDefault()?.Expression ?? (call.Expression as MemberAccessExpressionSyntax)?.Expression;
        ITypeSymbol? type = source is null ? null : model.GetTypeInfo(source, context.CancellationToken).Type;
        return type is IArrayTypeSymbol array ? array.ElementType
            : type?.AllInterfaces.Concat(type is INamedTypeSymbol { TypeKind: TypeKind.Interface } itself ? [itself] : [])
                .FirstOrDefault(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)?.TypeArguments[0];
    }

    /// <summary><c>x is Derived</c> where x's static type is a class that Derived inherits through its bases.</summary>
    internal static bool IsPossibleDowncast(BinaryExpressionSyntax isExpression, SemanticModel model, SuppressionAnalysisContext context) =>
        IsPossibleDowncast(
            model.GetTypeInfo(isExpression.Left, context.CancellationToken).Type,
            model.GetTypeInfo(isExpression.Right, context.CancellationToken).Type);

    internal static bool IsPossibleDowncast(ITypeSymbol? source, ITypeSymbol? target) =>
        source is { TypeKind: TypeKind.Class }
            && target is INamedTypeSymbol { TypeKind: TypeKind.Class } derived
            && AlwaysTypes(derived).Contains(source.WithNullableAnnotation(NullableAnnotation.NotAnnotated));

    /// <param name="tests">The patterns of the arms without a condition, or type names; null is skipped.</param>
    private static bool IsExhaustive(ExpressionSyntax switched, IEnumerable<SyntaxNode?> tests, SemanticModel model, SuppressionAnalysisContext context)
    {
        ExpressionSyntax governing = Unparenthesize(switched);
        bool rewritten = false;
        if (governing is BaseObjectCreationExpressionSyntax { ArgumentList.Arguments.Count: 1 } creation
            && model.GetTypeInfo(creation, context.CancellationToken).Type?.ToDisplayString() == "MultipleInheritance.TypeTestInput")
        {
            governing = creation.ArgumentList!.Arguments[0].Expression;
            rewritten = true;
        }

        if (model.GetTypeInfo(governing, context.CancellationToken).Type is not INamedTypeSymbol type)
        {
            return false;
        }

        if (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            type = (INamedTypeSymbol)type.TypeArguments[0];
        }

        HashSet<ITypeSymbol> always = AlwaysTypes(type);
        if (always.Count == 0)
        {
            return false;
        }

        foreach (SyntaxNode arm in tests.OfType<SyntaxNode>())
        {
            foreach (SyntaxNode leaf in arm is PatternSyntax pattern ? (IEnumerable<SyntaxNode>)Alternatives(pattern) : [arm])
            {
                SyntaxNode test = rewritten && leaf is PatternSyntax p1 ? UnwrapRewritten(p1) ?? leaf : leaf;
                ITypeSymbol? testedType = test switch
                {
                    TypePatternSyntax p => model.GetTypeInfo(p.Type, context.CancellationToken).Type,
                    DeclarationPatternSyntax p => model.GetTypeInfo(p.Type, context.CancellationToken).Type,
                    RecursivePatternSyntax { Type: { } t, PositionalPatternClause: null, PropertyPatternClause: null or { Subpatterns.Count: 0 } } =>
                        model.GetTypeInfo(t, context.CancellationToken).Type,
                    // A bare type name ('Car => …', '{ Value: Car }') is parsed as a constant pattern and bound as a type.
                    ConstantPatternSyntax p => model.GetSymbolInfo(p.Expression, context.CancellationToken).Symbol as ITypeSymbol,
                    ExpressionSyntax e => model.GetSymbolInfo(e, context.CancellationToken).Symbol as ITypeSymbol,
                    _ => null,
                };

                if (testedType is not null
                    && always.Contains(testedType.WithNullableAnnotation(NullableAnnotation.NotAnnotated)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Every type a non-null instance of a multiple-inheritance type passes a type test for.</summary>
    private static HashSet<ITypeSymbol> AlwaysTypes(INamedTypeSymbol type)
    {
        var result = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        if (!DeclaredBases.OfHierarchy(type).Any())
        {
            return result;
        }

        var pending = new Queue<ITypeSymbol>([type]);
        while (pending.Count > 0)
        {
            ITypeSymbol current = pending.Dequeue();
            if (!result.Add(current))
            {
                continue;
            }

            result.UnionWith(current.BaseTypes);

            result.UnionWith(current.AllInterfaces);
            foreach (INamedTypeSymbol baseType in DeclaredBases.OfHierarchy(current))
            {
                pending.Enqueue(baseType);
            }
        }

        return result;
    }

    private static IEnumerable<PatternSyntax> Alternatives(PatternSyntax pattern) => pattern switch
    {
        ParenthesizedPatternSyntax p => Alternatives(p.Pattern),
        BinaryPatternSyntax b when b.IsKind(SyntaxKind.OrPattern) => Alternatives(b.Left).Concat(Alternatives(b.Right)),
        _ => [pattern],
    };

    /// <summary><c>{ Next.Next.Value: P }</c> → <c>P</c>.</summary>
    private static PatternSyntax? UnwrapRewritten(PatternSyntax pattern) =>
        pattern is RecursivePatternSyntax { Type: null, PositionalPatternClause: null, PropertyPatternClause.Subpatterns.Count: 1 } recursive
            && recursive.PropertyPatternClause!.Subpatterns[0] is var subpattern
            && subpattern.ExpressionColon?.Expression is { } path
            && path.ToString().Replace(" ", "").EndsWith("Value", System.StringComparison.Ordinal)
            ? subpattern.Pattern
            : null;

    private static ExpressionSyntax Unparenthesize(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }
}
