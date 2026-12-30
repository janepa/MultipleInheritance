using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MultipleInheritance.SourceGenerator;

namespace MultipleInheritance.Weaver;

/// <summary>A source file whose type tests were rewritten.</summary>
/// <param name="Original">The original syntax tree.</param>
/// <param name="Header">Lines to put before the <c>#line</c> directive (a using directive), or empty.</param>
/// <param name="Text">
/// The rewritten source. Edits only add a line break together with a <c>#line</c> directive that leads back to the same place.
/// </param>
public sealed record RewrittenDocument(SyntaxTree Original, string Header, string Text)
{
    /// <summary>The whole copy. <c>#line</c> maps every diagnostic, breakpoint and caller-info value back to the original file.</summary>
    public string ToSource() => Header + $"#line 1 \"{Original.FilePath}\"\n" + Text;
}

/// <summary>
/// Source pass that runs before the compiler so that no type test is pruned.
/// </summary>
/// <remarks>
/// The compiler builds one decision tree per <c>switch</c> / <c>is</c> pattern and assumes a value
/// that passed a test for one class cannot pass a test for an unrelated class (or, for a union, for
/// another case type). So in <c>x switch { Boat { Draft: &gt; 2 } =&gt; …, Car =&gt; … }</c> the
/// <c>Car</c> test is dropped once <c>Boat</c> matched. That is wrong with multiple inheritance. When
/// two tested types can both be satisfied by one multiple-inheritance type, every type test gets its
/// own input, which the compiler cannot correlate:
/// <list type="bullet">
/// <item>top level: <c>new TypeTestInput(x) switch { { Value: Boat … } =&gt; …, { Next.Value: Car } =&gt; … }</c></item>
/// <item>sub-patterns: <c>{ Vehicle: { __TypeTests.Value: Boat … } or { __TypeTests.Next.Value: Car } }</c></item>
/// </list>
/// The source is valid C# before and after (the IDE sees the original); only the decision tree
/// changes. Diagnostics and breakpoints lead back to the lines of the original.
/// </remarks>
public static partial class SourceRewriter
{
    public static IReadOnlyList<RewrittenDocument> Rewrite(CSharpCompilation compilation, CancellationToken ct = default) => Rewrite(compilation, null, ct);

    /// <param name="others">The project's other source generators, which only run when the code needs them.</param>
    internal static IReadOnlyList<RewrittenDocument> Rewrite(CSharpCompilation compilation, ProjectGenerators? others, CancellationToken ct = default)
    {
        if (compilation.GetTypeByMetadataName(SharedNames.InheritsAttribute) is null || compilation.GetTypeByMetadataName("MultipleInheritance.TypeTestInput") is null)
        {
            return [];
        }

        // Run the generator so generated members (unions, conversions) bind like in the real build.
        var options = (CSharpParseOptions?)compilation.SyntaxTrees.FirstOrDefault()?.Options ?? CSharpParseOptions.Default;
        ISourceGenerator own = new InheritsGenerator().AsSourceGenerator();
        CSharpGeneratorDriver.Create([own], parseOptions: options).RunGeneratorsAndUpdateCompilation(compilation, out Compilation generated, out _, ct);

        var universe = new Universe(generated);
        if (universe.Types.Count == 0)
        {
            return [];
        }

        SyntaxTree[] trees = compilation.SyntaxTrees.AsParallel().AsOrdered().WithCancellation(ct)
            .Where(tree => HasTypeTests(tree.GetRoot(ct)) || ComparesPartsOrCopies(tree))
            .ToArray();
        List<(SemanticModel Model, List<TextSpan> Errors)> files = Bind(generated);

        // Errors where types are tested: maybe a member that another generator writes.
        if (others is not null && files.Any(f => f.Errors.Count > 0) && others.Load() is { IsEmpty: false } loaded)
        {
            CSharpGeneratorDriver.Create(loaded.Insert(0, own), others.AdditionalTexts(), options, others.ConfigOptions())
                .RunGeneratorsAndUpdateCompilation(compilation, out generated, out _, ct);
            universe = new Universe(generated);
            files = Bind(generated);
        }

        return files.AsParallel().AsOrdered().WithCancellation(ct)
            .Select(f => new FileRewriter(f.Model, universe, f.Model.SyntaxTree.GetCompilationUnitRoot(ct), f.Errors, ct).Run())
            .OfType<RewrittenDocument>()
            .ToList();

        bool ComparesPartsOrCopies(SyntaxTree tree)
        {
            SemanticModel? model = null;
            return tree.GetRoot(ct).DescendantNodes().Any(n => n switch
            {
                BinaryExpressionSyntax b => MayComparePartsOf(b) && (ComparesPartsOf(b, Model(), universe, ct) || IsUnknown(b.Left) || IsUnknown(b.Right)),
                WithExpressionSyntax w => CopiesClassBases(w, Model(), universe, ct) || IsUnknown(w.Expression),
                _ => false,
            });

            SemanticModel Model() => model ??= generated.GetSemanticModel(tree);

            // Maybe a member that another generator writes. Those only run for a file with errors that is in the list.
            bool IsUnknown(ExpressionSyntax expression) => others is not null && Model().GetTypeInfo(expression, ct).Type is IErrorTypeSymbol;
        }

        List<(SemanticModel, List<TextSpan>)> Bind(Compilation bound) => trees.AsParallel().AsOrdered().WithCancellation(ct)
            .Select(tree =>
            {
                SemanticModel model = bound.GetSemanticModel(tree);
                List<TextSpan> errors = model.GetDiagnostics(cancellationToken: ct)
                    .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == tree)
                    .Select(d => d.Location.SourceSpan)
                    .ToList();
                return (model, errors);
            })
            .ToList();
    }

    private static bool HasTypeTests(SyntaxNode root) =>
        root.DescendantNodes().Any(n => n is IsPatternExpressionSyntax or SwitchExpressionSyntax or SwitchStatementSyntax || n.IsKind(SyntaxKind.IsExpression));

    private static bool MayComparePartsOf(BinaryExpressionSyntax comparison)
    {
        return comparison.Kind() is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression && IsObject(comparison.Left) && IsObject(comparison.Right);

        static bool IsObject(ExpressionSyntax operand) =>
            operand is not (LiteralExpressionSyntax or PrefixUnaryExpressionSyntax or BinaryExpressionSyntax or TypeOfExpressionSyntax or InterpolatedStringExpressionSyntax);
    }

    /// <summary>
    /// <c>amphibian == boat</c>, of two types that only multiple inheritance relates: the boat may be the one in the
    /// amphibian. Two values of the same type, or of <c>object</c>, are compared as they are.
    /// </summary>
    private static bool ComparesPartsOf(BinaryExpressionSyntax comparison, SemanticModel model, Universe universe, CancellationToken ct) =>
        model.GetTypeInfo(comparison.Left, ct).Type is { } left
        && model.GetTypeInfo(comparison.Right, ct).Type is { } right
        && universe.MayBePartsOfOneObject(left, right)
        && model.GetSymbolInfo(comparison, ct).Symbol is IMethodSymbol { MethodKind: MethodKind.BuiltinOperator, Parameters: [{ Type.SpecialType: SpecialType.System_Object }, _] };

    /// <summary>
    /// <c>raft with { Draft = 5 }</c> on a struct that inherits from a class: C# copies the struct field by field, so the
    /// copy would have the same Boat.
    /// </summary>
    private static bool CopiesClassBases(WithExpressionSyntax with, SemanticModel model, Universe universe, CancellationToken ct) =>
        model.GetTypeInfo(with.Expression, ct).Type is { IsRefLikeType: false } type
        && (type is ITypeParameterSymbol { HasValueTypeConstraint: true } || (type.IsValueType && universe.IsMultipleInheritance(type)
            && universe.ReachedClasses(type).Any()));

    private static bool DerivesFrom(ITypeSymbol type, ITypeSymbol ancestor) =>
        type.BaseTypes.Any(t => t.OriginalDefinition.IsSameAs(ancestor.WithoutNullable.OriginalDefinition));
}
