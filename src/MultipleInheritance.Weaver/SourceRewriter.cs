using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using MultipleInheritance.SourceGenerator;

namespace MultipleInheritance.Weaver;

/// <summary>A source file whose type tests were rewritten.</summary>
/// <param name="Original">The original syntax tree.</param>
/// <param name="Header">Lines to put before the <c>#line</c> directive (a using directive), or empty.</param>
/// <param name="Text">
/// The rewritten source. Edits only add a line break together with a <c>#line</c> directive that leads back to the same place.
/// </param>
public sealed record RewrittenDocument(SyntaxTree Original, string Header, string Text);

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
/// changes. Edits only insert text within existing lines, so line numbers are unchanged.
/// </remarks>
public static class SourceRewriter
{
    private const string InputTypeName = "global::MultipleInheritance.TypeTestInput";

    // Not a cast: '(object)' warns about a null value (CS8600), and '(object?)' where nullable is off (CS8632).
    // In parentheses for $"{boat is AmphibiousCar}", where the ':' of 'global::' would start a format.
    private const string AsObject = "(new " + InputTypeName + "(";
    private const string AsObjectEnd = ").Value)";
    private const string SameObject = "global::MultipleInheritance.InheritanceRuntime.IsSameObject";
    private const string CopyStruct = "(global::MultipleInheritance.InheritanceRuntime.CopyStruct(";
    private const string ExtensionsNamespace = "MultipleInheritance.Rewriting";

    public static IReadOnlyList<RewrittenDocument> Rewrite(CSharpCompilation compilation, CancellationToken ct = default) => Rewrite(compilation, null, ct);

    /// <param name="others">The project's other source generators, which only run when the code needs them.</param>
    internal static IReadOnlyList<RewrittenDocument> Rewrite(CSharpCompilation compilation, ProjectGenerators? others, CancellationToken ct = default)
    {
        if (compilation.GetTypeByMetadataName("MultipleInheritance.InheritsAttribute`1") is null || compilation.GetTypeByMetadataName("MultipleInheritance.TypeTestInput") is null)
        {
            return [];
        }

        bool hasExtensions = compilation.GetTypeByMetadataName(ExtensionsNamespace + ".TypeTestInputExtensions") is not null;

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
            .Select(f => new FileRewriter(f.Model, universe, f.Model.SyntaxTree.GetRoot(ct), f.Errors, hasExtensions, ct).Run())
            .OfType<RewrittenDocument>()
            .ToList();

        bool ComparesPartsOrCopies(SyntaxTree tree)
        {
            SemanticModel? model = null;
            return tree.GetRoot(ct).DescendantNodes().Any(n => n switch
            {
                BinaryExpressionSyntax b => MayComparePartsOf(b) && ComparesPartsOf(b, model ??= generated.GetSemanticModel(tree), universe, ct),
                WithExpressionSyntax w => CopiesClassBases(w, model ??= generated.GetSemanticModel(tree), universe, ct),
                _ => false,
            });
        }

        List<(SemanticModel, List<TextSpan>)> Bind(Compilation compilation) => trees.AsParallel().AsOrdered().WithCancellation(ct)
            .Select(tree =>
            {
                SemanticModel model = compilation.GetSemanticModel(tree);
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
            && universe.Reach(type).Any(r => r is { TypeKind: TypeKind.Class, SpecialType: SpecialType.None })));

    /// <summary>All multiple-inheritance types visible to the compilation and what they can be tested as.</summary>
    private sealed class Universe
    {
        private readonly ConcurrentDictionary<ITypeSymbol, HashSet<ITypeSymbol>> _reach = new(SymbolEqualityComparer.Default);

        /// <summary>The types that pass a test for a type, by its definition. The type arguments can still differ.</summary>
        private readonly Dictionary<ITypeSymbol, List<INamedTypeSymbol>> _reachedBy = [with(SymbolEqualityComparer.Default)];

        public Universe(Compilation compilation)
        {
            var assemblies = new List<IAssemblySymbol> { compilation.Assembly };
            assemblies.AddRange(compilation.References
                .Select(compilation.GetAssemblyOrModuleSymbol)
                .OfType<IAssemblySymbol>()
                .Where(a => a.Modules.Any(m => m.ReferencedAssemblies.Any(r => r.Name == "MultipleInheritance"))));

            foreach (IAssemblySymbol assembly in assemblies)
            {
                foreach (INamedTypeSymbol type in AllTypes(assembly.GlobalNamespace))
                {
                    if (DeclaredBases.OfHierarchy(type).Any())
                    {
                        Types.Add(type);
                        foreach (ITypeSymbol reached in Reach(type).Select(r => r.OriginalDefinition).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default))
                        {
                            if (!_reachedBy.TryGetValue(reached, out List<INamedTypeSymbol>? types))
                            {
                                _reachedBy.Add(reached, types = []);
                            }

                            types.Add(type);
                        }
                    }
                }
            }
        }

        public List<INamedTypeSymbol> Types { get; } = [];

        /// <summary>Whether an object of some multiple-inheritance type leads to a value of the class.</summary>
        public bool MayHold(ITypeSymbol type) =>
            ReachedBy(type).Any(t => DerivesFrom(t, type) || (t.TypeKind == TypeKind.Class && CanBe(t, type)));

        /// <summary>Whether values of the types, which C# itself doesn't relate, can be the same object or parts of the same one.</summary>
        public bool MayBePartsOfOneObject(ITypeSymbol a, ITypeSymbol b)
        {
            if (!IsClassOrInterface(a) || !IsClassOrInterface(b) || a.IsSameAs(b) || DerivesFrom(a, b) || DerivesFrom(b, a))
            {
                return false;
            }

            return WithSubclasses(a).Any(t => t.TypeKind == TypeKind.Class && (CanBe(t, b) || Reach(t).Any(r => r.TypeKind == TypeKind.Class && r.SpecialType == SpecialType.None && DerivesFrom(b, r))));

            static bool IsClassOrInterface(ITypeSymbol type) =>
                type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Interface, SpecialType: not (SpecialType.System_Object or SpecialType.System_String) };

            // A Vehicle that is a Car may be the one in an AmphibiousCar, and so may a PoliceCar.
            IEnumerable<INamedTypeSymbol> WithSubclasses(ITypeSymbol type)
            {
                for (ITypeSymbol? t = type; t is { SpecialType: not SpecialType.System_Object }; t = t.BaseType)
                {
                    foreach (INamedTypeSymbol inheritor in ReachedBy(t))
                    {
                        yield return inheritor;
                    }
                }
            }
        }

        private List<INamedTypeSymbol> ReachedBy(ITypeSymbol type) =>
            _reachedBy.TryGetValue(type.WithoutNullable.OriginalDefinition, out List<INamedTypeSymbol>? types) ? types : [];

        public bool IsMultipleInheritance(ITypeSymbol type) => DeclaredBases.OfHierarchy(type.WithoutNullable).Any();

        /// <summary>Every type an instance of <paramref name="type"/> passes a type test for.</summary>
        public HashSet<ITypeSymbol> Reach(ITypeSymbol type)
        {
            type = type.WithoutNullable;
            if (_reach.TryGetValue(type, out HashSet<ITypeSymbol>? reach))
            {
                return reach;
            }

            reach = [with(SymbolEqualityComparer.Default)];
            var visited = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
            var pending = new Queue<ITypeSymbol>([type]);
            while (pending.Count > 0)
            {
                ITypeSymbol current = pending.Dequeue();
                if (!visited.Add(current))
                {
                    continue;
                }

                reach.Add(current);
                reach.UnionWith(current.BaseTypes);

                reach.UnionWith(current.AllInterfaces);
                foreach (ITypeSymbol baseType in DeclaredBases.OfHierarchy(current))
                {
                    pending.Enqueue(baseType);
                }
            }

            _reach[type] = reach;
            return reach;
        }

        public bool CanBe(ITypeSymbol source, ITypeSymbol tested)
        {
            if (CanBeAnything(tested))
            {
                return true;
            }

            tested = tested.WithoutNullable;
            HashSet<ITypeSymbol> reach = Reach(source);

            // A generic type is found as its definition ('Labeled<T> : List<T>, Label'), whose ICollection<T> may be
            // the ICollection<int> tested for.
            return reach.Contains(tested)
                || (tested is INamedTypeSymbol { IsGenericType: true } generic
                    && reach.Any(r => r is INamedTypeSymbol { IsGenericType: true } open
                        && open.OriginalDefinition.IsSameAs(generic.OriginalDefinition)
                        && open.MentionsTypeParameter));
        }

        private static bool CanBeAnything(ITypeSymbol tested) => tested is ITypeParameterSymbol || tested.TypeKind == TypeKind.Error;

        /// <summary>
        /// Whether the compiler would look for the tested type in a base that is only a copy. It tests a union for a
        /// type through the case type nearest to it: <c>PoliceCar</c> through <c>Car</c>. The Car of a class leads back
        /// to the object, which finds the other base that is a PoliceCar; the Car of a struct leads nowhere.
        /// </summary>
        public bool IsHiddenByCopy(ITypeSymbol input, ITypeSymbol tested) =>
            input.WithoutNullable.IsValueType
            && tested.TypeKind == TypeKind.Class
            && IsMultipleInheritance(input)
            && CanBe(input, tested)
            && Reach(input).Any(r => r.TypeKind == TypeKind.Class && r.SpecialType == SpecialType.None && DerivesFrom(tested, r));

        /// <summary>True when one multiple-inheritance type that the input can hold passes at least two of the tests.</summary>
        public bool CanCorrelate(ITypeSymbol input, IReadOnlyCollection<ITypeSymbol> tested)
        {
            if (tested.Any(t => IsHiddenByCopy(input, t)))
            {
                return true;
            }

            if (tested.Count < 2)
            {
                return false;
            }

            // Only the types that one of the tests finds.
            List<ITypeSymbol> known = tested.Where(t => !CanBeAnything(t)).ToList();
            IEnumerable<INamedTypeSymbol> types = tested.Count - known.Count >= 2 ? Types : known.SelectMany(ReachedBy);
            return IsMultipleInheritance(input)
                // The type itself, one derived from it, or one that embeds it (its value leads there).
                ? types.Any(type => (type.IsSameAs(input.WithoutNullable) || (type.TypeKind == TypeKind.Class && CanBe(type, input))) && tested.Count(t => CanBe(type, t)) >= 2)
                : types.Any(type => tested.Count(t => CanBe(type, t)) >= 2);
        }

        private static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns)
        {
            foreach (INamespaceOrTypeSymbol member in ns.GetMembers())
            {
                IEnumerable<INamedTypeSymbol> types = member switch
                {
                    INamespaceSymbol child => AllTypes(child),
                    INamedTypeSymbol type => Nested(type),
                    _ => [],
                };

                foreach (INamedTypeSymbol type in types)
                {
                    yield return type;
                }
            }

            static IEnumerable<INamedTypeSymbol> Nested(INamedTypeSymbol type) =>
                new[] { type }.Concat(type.GetTypeMembers().SelectMany(Nested));
        }
    }

    private static bool DerivesFrom(ITypeSymbol type, ITypeSymbol ancestor) =>
        type.BaseTypes.Any(t => t.OriginalDefinition.IsSameAs(ancestor.WithoutNullable.OriginalDefinition));

    private sealed class FileRewriter(SemanticModel model, Universe universe, SyntaxNode root, List<TextSpan> errors, bool hasExtensions, CancellationToken ct)
    {
        private readonly List<Edit> _edits = [];

        /// <summary>
        /// Without the compiler extension, the compiler also prunes tests of one member in different arms:
        /// <c>{ Vehicle: Boat { Draft: &gt; 2 } } =&gt; …, { Vehicle: Car } =&gt; …</c>.
        /// </summary>
        private readonly bool _comparesArms = root.SyntaxTree.Options.PreprocessorSymbolNames.Contains(CompilerExtension.CompilerExtension.OptOutSymbol);

        /// <summary>'and' patterns already seen as part of a longer chain.</summary>
        private readonly HashSet<BinaryPatternSyntax> _chains = [];

        public RewrittenDocument? Run()
        {
            // A using directive brings the __TypeTests extension into scope: on its own line before the '#line' line.
            // It cannot precede extern aliases, global usings or #define, so in such a file it goes after them, on the
            // line of the first thing that follows.
            bool canUseExtensions = hasExtensions && root is CompilationUnitSyntax;
            CompilationUnitSyntax? unit = root as CompilationUnitSyntax;
            bool usingInside = unit is not null
                && (unit.Externs.Count > 0
                    || unit.Usings.Any(u => u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                    || root.DescendantTrivia().Any(t => t.IsKind(SyntaxKind.DefineDirectiveTrivia) || t.IsKind(SyntaxKind.UndefDirectiveTrivia)
                        || t.IsKind(SyntaxKind.IgnoredDirectiveTrivia) || t.IsKind(SyntaxKind.ShebangDirectiveTrivia)));
            bool usesExtensions = false;

            foreach (SyntaxNode node in root.DescendantNodes())
            {
                // Code with errors is left as it is, so the build reports exactly what the IDE reports
                // (moving a test onto 'object' would otherwise hide e.g. CS8121 for an impossible test).
                if (node is IsPatternExpressionSyntax or SwitchExpressionSyntax or SwitchStatementSyntax or SubpatternSyntax or BinaryExpressionSyntax or BinaryPatternSyntax or WithExpressionSyntax
                    && errors.Any(e => node.Span.IntersectsWith(e)))
                {
                    continue;
                }

                switch (node)
                {
                    case IsPatternExpressionSyntax or SwitchExpressionSyntax or SwitchStatementSyntax:
                        ExpressionSyntax governing = Governing(node);
                        if (PatternInput(governing) is { } type && universe.CanCorrelate(type, TestedTypes(Leaves(node))))
                        {
                            RewriteConstruct(node, governing, type);
                        }

                        if (canUseExtensions && _comparesArms)
                        {
                            usesExtensions |= RewriteMembers(node);
                        }

                        break;

                    case BinaryExpressionSyntax isExpression when isExpression.IsKind(SyntaxKind.IsExpression)
                        && model.GetTypeInfo(isExpression.Left, ct).Type is { IsValueType: true } copied
                        && TypeOf(isExpression.Right) is { } hidden
                        && universe.IsHiddenByCopy(copied, hidden):
                        Wrap(isExpression.Left, AsObject, AsObjectEnd);
                        break;

                    // car is AmphibiousCar: always false for the compiler (CS0184, suppressed in the IDE),
                    // but the car may be embedded in an AmphibiousCar. Through object the woven type
                    // check finds the object that embeds it.
                    case BinaryExpressionSyntax isExpression when isExpression.IsKind(SyntaxKind.IsExpression)
                        && model.GetTypeInfo(isExpression.Left, ct).Type is { TypeKind: TypeKind.Class } source
                        && TypeOf(isExpression.Right) is { TypeKind: TypeKind.Class } derived
                        && universe.IsMultipleInheritance(derived)
                        && !source.WithoutNullable.IsSameAs(derived.WithoutNullable)
                        && !DerivesFrom(derived, source)
                        && universe.Reach(derived).Contains(source.WithoutNullable):
                        Wrap(isExpression.Left, AsObject, AsObjectEnd);
                        break;

                    case BinaryExpressionSyntax comparison when MayComparePartsOf(comparison) && ComparesPartsOf(comparison, model, universe, ct):
                        bool oneIsNotNull = IsNotNull(comparison.Left) || IsNotNull(comparison.Right);
                        // In parentheses for $"{amphibian == boat}", where the ':' of 'global::' would start a format.
                        Wrap(comparison, (comparison.IsKind(SyntaxKind.NotEqualsExpression) ? "(!" : "(") + SameObject + (oneIsNotNull ? "NotNull(" : "("), "))");
                        _edits.Add(new Edit(comparison.OperatorToken.SpanStart, ",", IsOpen: true, 0, comparison.OperatorToken.Span.Length));
                        break;

                    case WithExpressionSyntax with when CopiesClassBases(with, model, universe, ct):
                        Wrap(with.Expression, CopyStruct, "))");
                        break;

                    case BinaryPatternSyntax chain when canUseExtensions && chain.IsKind(SyntaxKind.AndPattern) && _chains.Add(chain):
                        if (RewriteAndChain(chain))
                        {
                            usesExtensions = true;
                        }

                        break;

                    case SubpatternSyntax subpattern when canUseExtensions && !_comparesArms:
                        usesExtensions |= RewriteMember([subpattern.Pattern]);

                        break;
                }
            }

            if (_edits.Count == 0)
            {
                return null;
            }

            string header = "";
            if (root.DescendantTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.ShebangDirectiveTrivia)) is { RawKind: not 0 } shebang)
            {
                _edits.Add(new Edit(shebang.SpanStart, "//", IsOpen: true, int.MaxValue)); // '#!' may only be on the first line, now '#line'
            }

            if (usesExtensions)
            {
                const string Using = "using global::" + ExtensionsNamespace + ";";
                if (usingInside)
                {
                    SyntaxNode following = unit!.ChildNodes().First(n => n is not (ExternAliasDirectiveSyntax or UsingDirectiveSyntax { GlobalKeyword.RawKind: not 0 }));
                    _edits.Add(new Edit(following.SpanStart, Using + " ", IsOpen: true, int.MaxValue));
                }
                else
                {
                    // The comment that marks generated code only counts at the top.
                    bool isGenerated = root.GetLeadingTrivia().Any(t => t.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia
                        && (t.ToString().Contains("<auto-generated") || t.ToString().Contains("<autogenerated")));
                    header = (isGenerated ? "// <auto-generated/>\n" : "") + Using + "\n";
                }
            }

            KeepLinePositions();
            KeepArgumentTexts();
            KeepColumns();
            return new RewrittenDocument(root.SyntaxTree, header, Apply(root.SyntaxTree.GetText(ct).ToString()));
        }

        /// <summary>
        /// The copy is in another folder: a relative path has to become an absolute one, and <c>#line default</c>, which would
        /// lead to the copy, the position in the original.
        /// </summary>
        private void KeepLinePositions()
        {
            if (root.SyntaxTree.FilePath is not { Length: > 0 } path)
            {
                return;
            }

            foreach (SyntaxTrivia trivia in root.DescendantTrivia().Where(t => t.IsDirective))
            {
                SyntaxToken? file = null;
                switch (trivia.GetStructure())
                {
                    case LineDirectiveTriviaSyntax { IsActive: true } line when line.Line.IsKind(SyntaxKind.DefaultKeyword):
                        int next = line.GetLocation().GetLineSpan().StartLinePosition.Line + 2;
                        _edits.Add(new Edit(line.Line.SpanStart, $"{next} \"{path}\"", IsOpen: true, 0, line.Line.Span.Length));
                        break;
                    case LineOrSpanDirectiveTriviaSyntax { IsActive: true } line:
                        file = line.File;
                        break;
                    case PragmaChecksumDirectiveTriviaSyntax { IsActive: true } checksum:
                        file = checksum.File;
                        break;
                }

                if (file is { ValueText: { Length: > 0 } relative } token && !Path.IsPathRooted(relative))
                {
                    _edits.Add(new Edit(token.SpanStart, $"\"{Path.GetFullPath(relative, Path.GetDirectoryName(Path.GetFullPath(path))!)}\"", IsOpen: true, 0, token.Span.Length));
                }
            }
        }

        /// <summary>
        /// <c>Debug.Assert(o is Car or Boat)</c> → <c>Debug.Assert(new TypeTestInput(o) is …, message: "o is Car or Boat")</c>. The compiler
        /// would pass the rewritten code to a parameter with <c>[CallerArgumentExpression]</c>, and an assertion would show it.
        /// </summary>
        private void KeepArgumentTexts()
        {
            int[] positions = [.. _edits.Select(e => e.Position).Distinct().Order()];
            IEnumerable<SyntaxNode> calls = positions
                .SelectMany(p => root.FindToken(p).Parent?.AncestorsAndSelf() ?? [])
                .Where(n => ArgumentsOf(n) is not null)
                .Distinct();
            foreach (SyntaxNode call in calls.ToList())
            {
                BaseArgumentListSyntax list = ArgumentsOf(call)!;
                (IMethodSymbol? method, ImmutableArray<IArgumentOperation> arguments) = model.GetOperation(call, ct) switch
                {
                    IInvocationOperation invocation => (invocation.TargetMethod, invocation.Arguments),
                    IObjectCreationOperation creation => (creation.Constructor, creation.Arguments),
                    IPropertyReferenceOperation indexer => (indexer.Property.GetMethod ?? indexer.Property.SetMethod, indexer.Arguments),
                    _ => (null, []),
                };

                List<ArgumentSyntax> texts = arguments
                    .Where(a => a is { ArgumentKind: ArgumentKind.DefaultValue, Value.ConstantValue: { HasValue: true, Value: string } } && IsRewritten(DescribedBy(a.Parameter!, arguments)))
                    .Select(a => SyntaxFactory.ParseArgumentList($"({EscapedName(a.Parameter!)}: {SymbolDisplay.FormatLiteral((string)a.Value.ConstantValue.Value!, quote: true)})").Arguments[0])
                    .ToList();
                if (texts.Count > 0 && CallsTheSame(call, list, list.WithArguments(list.Arguments.AddRange(texts)), method!))
                {
                    string added = (list.Arguments.Count > 0 ? ", " : "") + string.Join(", ", texts);
                    _edits.Add(new Edit(list.GetLastToken().SpanStart, added, IsOpen: true, 0));
                }
            }

            static BaseArgumentListSyntax? ArgumentsOf(SyntaxNode node) => node switch
            {
                InvocationExpressionSyntax invocation => invocation.ArgumentList,
                BaseObjectCreationExpressionSyntax creation => creation.ArgumentList,
                ElementAccessExpressionSyntax access => access.ArgumentList,
                ElementBindingExpressionSyntax binding => binding.ArgumentList,
                ConstructorInitializerSyntax initializer => initializer.ArgumentList,
                PrimaryConstructorBaseTypeSyntax baseType => baseType.ArgumentList,
                _ => null,
            };

            // The argument whose text the parameter gets.
            static SyntaxNode? DescribedBy(IParameterSymbol parameter, ImmutableArray<IArgumentOperation> arguments)
            {
                string? name = parameter.GetAttributes()
                    .FirstOrDefault(a => a.AttributeClass is { Name: "CallerArgumentExpressionAttribute" })?.ConstructorArguments.FirstOrDefault().Value as string;
                return arguments.FirstOrDefault(a => a.Parameter?.Name == name)?.Syntax;
            }

            bool IsRewritten(SyntaxNode? argument)
            {
                if (argument is null)
                {
                    return false;
                }

                int next = Array.BinarySearch(positions, argument.SpanStart);
                next = next < 0 ? ~next : next;
                return next < positions.Length && positions[next] < argument.Span.End;
            }

            static string EscapedName(IParameterSymbol parameter) =>
                SyntaxFacts.GetKeywordKind(parameter.Name) == SyntaxKind.None ? parameter.Name : "@" + parameter.Name;
        }

        /// <summary>Whether another overload doesn't become the better one with the longer argument list. If that can't be told, false.</summary>
        private bool CallsTheSame(SyntaxNode call, BaseArgumentListSyntax list, BaseArgumentListSyntax longer, IMethodSymbol method)
        {
            int overloads = call switch
            {
                InvocationExpressionSyntax invocation => model.GetMemberGroup(invocation.Expression, ct).Length,
                BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax => method.ContainingType.InstanceConstructors.Length,
                _ => method.ContainingType.SelfAndBaseTypes.Sum(t => t.GetMembers().Count(m => m is IPropertySymbol { IsIndexer: true })),
            };
            if (overloads == 1)
            {
                return true;
            }

            SyntaxNode? changed = AloneInItsStatement(call.ReplaceNode(list, longer));
            ISymbol? found = changed switch
            {
                ExpressionSyntax expression => model.GetSpeculativeSymbolInfo(call.SpanStart, expression, SpeculativeBindingOption.BindAsExpression).Symbol,
                ConstructorInitializerSyntax initializer => model.GetSpeculativeSymbolInfo(call.SpanStart, initializer).Symbol,
                PrimaryConstructorBaseTypeSyntax baseType => model.GetSpeculativeSymbolInfo(call.SpanStart, baseType).Symbol,
                _ => null,
            };
            return SymbolEqualityComparer.Default.Equals((found as IPropertySymbol)?.GetMethod ?? (found as IPropertySymbol)?.SetMethod ?? found, method);

            // The compiler can't bind 'new(ok)' on its own, nor '.Check(ok)' of 'rules?.Check(ok)':
            // 'new Rule(ok)' and 'default(Rules)!.Check(ok)' have the same overloads.
            SyntaxNode? AloneInItsStatement(SyntaxNode node)
            {
                if (node is ImplicitObjectCreationExpressionSyntax { ArgumentList: var arguments })
                {
                    return SyntaxFactory.ObjectCreationExpression(SyntaxFactory.ParseTypeName(NameOf(method.ContainingType)), arguments, null).NormalizeWhitespace();
                }

                if (Binding(node) is not { } binding)
                {
                    return node;
                }

                ExpressionSyntax before = call.Ancestors().OfType<ConditionalAccessExpressionSyntax>().First(a => a.WhenNotNull.Span.Contains(call.Span)).Expression;
                if (model.GetTypeInfo(before, ct).Type is not { } type)
                {
                    return null;
                }

                ExpressionSyntax receiver = SyntaxFactory.ParseExpression($"default({NameOf(type.WithoutNullable)})!");
                return node.ReplaceNode(binding, binding is MemberBindingExpressionSyntax member
                    ? SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, receiver, member.Name)
                    : SyntaxFactory.ElementAccessExpression(receiver, ((ElementBindingExpressionSyntax)binding).ArgumentList));
            }

            static string NameOf(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            static ExpressionSyntax? Binding(SyntaxNode node) => node.DescendantNodesAndSelf().OfType<ExpressionSyntax>()
                .FirstOrDefault(n => n is MemberBindingExpressionSyntax or ElementBindingExpressionSyntax && n.SpanStart == node.SpanStart);
        }

        /// <summary>
        /// Edits move the rest of their line to the right. The next statement or member on that line gets a line of its own,
        /// and a directive that says where it was. Not what is inside an expression: a statement that begins before such a
        /// directive and ends after it would get a breakpoint of several lines. A file with directives of its own is left alone.
        /// </summary>
        private void KeepColumns()
        {
            const int MaxColumn = 65536; // of the directive
            if (root.SyntaxTree.FilePath is not { Length: > 0 } path
                || ((CSharpParseOptions)root.SyntaxTree.Options).LanguageVersion < LanguageVersion.CSharp10
                || root.DescendantTrivia().Any(t => t.GetStructure() is LineOrSpanDirectiveTriviaSyntax))
            {
                return;
            }

            // Where the first edit of each line ends. One for the whole line, such as a label, goes before what is at the same position.
            SourceText text = root.SyntaxTree.GetText(ct);
            Dictionary<int, int> edited = _edits
                .GroupBy(e => text.Lines.GetLineFromPosition(e.Position).LineNumber)
                .ToDictionary(g => g.Key, g => g.Min(e => e.SpanLength == int.MaxValue ? e.Position : e.Position + 1));

            var starts = new HashSet<int>();
            foreach (SyntaxNode node in root.DescendantNodes(n => n is not ExpressionSyntax))
            {
                TextLine line = text.Lines.GetLineFromPosition(node.SpanStart);
                if (node is StatementSyntax or MemberDeclarationSyntax or UsingDirectiveSyntax
                    && line.Span.Length < MaxColumn
                    && edited.TryGetValue(line.LineNumber, out int from) && node.SpanStart >= from && starts.Add(node.SpanStart))
                {
                    int number = line.LineNumber + 1;
                    int column = node.SpanStart - line.Start + 1;
                    string directive = $"\n#line ({number}, {column}) - ({number}, {line.Span.Length + 1}) \"{path}\"\n";
                    _edits.Add(new Edit(node.SpanStart, directive, IsOpen: true, int.MaxValue - 1));
                }
            }
        }

        private bool IsNotNull(ExpressionSyntax operand) => model.GetTypeInfo(operand, ct).Nullability.FlowState == NullableFlowState.NotNull;

        /// <summary>The static type of a governing expression or of a pattern's input, when it could hold a multiple-inheritance object.</summary>
        private ITypeSymbol? PatternInput(SyntaxNode node)
        {
            ITypeSymbol? type = model.GetTypeInfo(node, ct).Type;
            if (type is null || type.IsRefLikeType)
            {
                return null;
            }

            bool couldHold = type.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType
                || type.TypeKind is TypeKind.Interface or TypeKind.TypeParameter
                || universe.IsMultipleInheritance(type)
                // A class that some type inherits from, really or embedded: the value leads to the whole object.
                || (type.TypeKind == TypeKind.Class && universe.MayHold(type));
            return couldHold ? type : null;
        }

        private List<ITypeSymbol> TestedTypes(IEnumerable<SyntaxNode> leaves) =>
            leaves.Select(LeafType).OfType<ITypeSymbol>().Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).ToList();

        // ------------------------------------------------------------ pattern structure

        private static ExpressionSyntax Governing(SyntaxNode construct) => construct switch
        {
            IsPatternExpressionSyntax isPattern => isPattern.Expression,
            SwitchExpressionSyntax switchExpression => switchExpression.GoverningExpression,
            SwitchStatementSyntax switchStatement => switchStatement.Expression,
            _ => throw new ArgumentException("Not a pattern construct.", nameof(construct)),
        };

        /// <summary>
        /// The top-level tests of every pattern of a construct, split at 'or', 'not' and parentheses.
        /// An 'and' stays whole: its right side is narrowed by its left side (<c>int n and &gt; 5</c>).
        /// </summary>
        private static IEnumerable<SyntaxNode> Leaves(SyntaxNode construct) => construct switch
        {
            IsPatternExpressionSyntax isPattern => Flatten(isPattern.Pattern),
            SwitchExpressionSyntax switchExpression => switchExpression.Arms.SelectMany(a => Flatten(a.Pattern)),
            SwitchStatementSyntax switchStatement => switchStatement.Sections.SelectMany(s => s.Labels).SelectMany(label => label switch
            {
                CasePatternSwitchLabelSyntax p => Flatten(p.Pattern),
                CaseSwitchLabelSyntax c => [c.Value],
                _ => [],
            }),
            _ => [],
        };

        private static IEnumerable<SyntaxNode> Flatten(PatternSyntax pattern) => pattern switch
        {
            ParenthesizedPatternSyntax p => Flatten(p.Pattern),
            BinaryPatternSyntax b when b.IsKind(SyntaxKind.OrPattern) => Flatten(b.Left).Concat(Flatten(b.Right)),
            UnaryPatternSyntax u => Flatten(u.Pattern),
            _ => [pattern],
        };

        /// <summary>The type a leaf tests for, or null when it is not a type test.</summary>
        private ITypeSymbol? LeafType(SyntaxNode leaf) => leaf switch
        {
            BinaryPatternSyntax b when b.IsKind(SyntaxKind.AndPattern) => LeafType(b.Left),
            ParenthesizedPatternSyntax p => LeafType(p.Pattern),
            TypePatternSyntax p => TypeOf(p.Type),
            DeclarationPatternSyntax p => TypeOf(p.Type),
            RecursivePatternSyntax { Type: { } type } => TypeOf(type),
            ConstantPatternSyntax p => model.GetSymbolInfo(p.Expression, ct).Symbol as ITypeSymbol,
            ExpressionSyntax e => model.GetSymbolInfo(e, ct).Symbol as ITypeSymbol,
            _ => null,
        };

        /// <summary>Leaves that only make sense for the operand's static type (property, list, var, relational…).</summary>
        private bool DependsOnInputType(SyntaxNode leaf) => leaf switch
        {
            DiscardPatternSyntax => false,
            ParenthesizedPatternSyntax p => DependsOnInputType(p.Pattern),
            UnaryPatternSyntax u => DependsOnInputType(u.Pattern),
            BinaryPatternSyntax b when b.IsKind(SyntaxKind.OrPattern) => DependsOnInputType(b.Left) || DependsOnInputType(b.Right),
            // After 'Car and …' the rest applies to the Car; after 'not Car and …' still to the input.
            BinaryPatternSyntax b => DependsOnInputType(b.Left) || (LeafType(b.Left) is null && DependsOnInputType(b.Right)),
            ConstantPatternSyntax { Expression: var e } => !e.IsKind(SyntaxKind.NullLiteralExpression) && LeafType(leaf) is null,
            ExpressionSyntax e => !e.IsKind(SyntaxKind.NullLiteralExpression) && LeafType(leaf) is null,
            _ => LeafType(leaf) is null,
        };

        private ITypeSymbol? TypeOf(SyntaxNode typeSyntax) =>
            model.GetSymbolInfo(typeSyntax, ct).Symbol as ITypeSymbol ?? model.GetTypeInfo(typeSyntax, ct).Type;

        private static string? NarrowType(ITypeSymbol input)
        {
            ITypeSymbol unwrapped = input.WithoutNullable.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
            return unwrapped.SpecialType == SpecialType.System_Object
                ? null
                : unwrapped.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        }

        // ------------------------------------------------------------ edits

        /// <summary><c>x switch { A =&gt; …, B =&gt; … }</c> → <c>new TypeTestInput(x) switch { { Value: A } =&gt; …, { Next.Value: B } =&gt; … }</c>.</summary>
        private void RewriteConstruct(SyntaxNode construct, ExpressionSyntax governing, ITypeSymbol input)
        {
            List<SyntaxNode> leaves = Leaves(construct).Where(l => l is not DiscardPatternSyntax).ToList();
            string? narrowType = NarrowType(input);

            // The whole construct is parenthesized because ':' inside an interpolation hole starts a format.
            if (construct is ExpressionSyntax)
            {
                Wrap(construct, "(", ")");
            }

            Wrap(governing, "new " + InputTypeName + "(", ")");
            if (construct is SwitchStatementSyntax switchStatement)
            {
                RewriteGotoCases(switchStatement);
            }

            for (int i = 0; i < leaves.Count; i++)
            {
                bool narrow = narrowType is not null && DependsOnInputType(leaves[i]);
                string path = string.Concat(Enumerable.Repeat("Next.", i)) + "Value: ";
                Wrap(leaves[i], "{ " + path + (narrow ? narrowType + " and (" : ""), narrow ? ") }" : " }");
            }
        }

        /// <summary>
        /// <c>goto case 1;</c> → <c>goto __case_120;</c>, with that label at the start of the section: the labels of the
        /// rewritten switch are patterns, which <c>goto case</c> cannot name.
        /// </summary>
        private void RewriteGotoCases(SwitchStatementSyntax construct)
        {
            var labeled = new HashSet<SwitchSectionSyntax>();
            IEnumerable<GotoStatementSyntax> jumps = construct.Sections
                .SelectMany(s => s.Statements)
                .SelectMany(s => s.DescendantNodesAndSelf(n => n is not SwitchStatementSyntax)) // an inner switch has its own cases
                .OfType<GotoStatementSyntax>()
                .Where(g => g.IsKind(SyntaxKind.GotoCaseStatement));
            foreach (GotoStatementSyntax jump in jumps)
            {
                Optional<object?> value = model.GetConstantValue(jump.Expression!, ct);
                SwitchSectionSyntax? section = construct.Sections.FirstOrDefault(s => s.Labels.OfType<CaseSwitchLabelSyntax>().Any(l =>
                    model.GetConstantValue(l.Value, ct) is { HasValue: true } label && value.HasValue && Equals(label.Value, value.Value)));
                if (section is null)
                {
                    continue;
                }

                string name = "__case_" + section.SpanStart.ToString(CultureInfo.InvariantCulture);
                if (labeled.Add(section))
                {
                    _edits.Add(new Edit(section.Statements[0].SpanStart, $"{name}: ", IsOpen: true, int.MaxValue));
                }

                // From 'case' to the end of the value; a value on several lines keeps its line breaks.
                int start = jump.CaseOrDefaultKeyword.SpanStart;
                string replaced = jump.SyntaxTree.GetText(ct).ToString(TextSpan.FromBounds(start, jump.Expression!.Span.End));
                _edits.Add(new Edit(start, name + string.Concat(replaced.Where(c => c is '\r' or '\n')), IsOpen: true, replaced.Length, replaced.Length));
            }
        }

        /// <summary>
        /// Every member, tuple element and list element that the patterns of a construct test, across all its arms. An element
        /// of a list counts as any other one of it: its index may be from the start or from the end.
        /// </summary>
        private bool RewriteMembers(SyntaxNode construct)
        {
            var members = new Dictionary<string, List<PatternSyntax>>(StringComparer.Ordinal);
            foreach (PatternSyntax pattern in Leaves(construct).OfType<PatternSyntax>())
            {
                Collect(pattern, "");
            }

            bool rewritten = false;
            foreach (List<PatternSyntax> patterns in members.Values)
            {
                rewritten |= RewriteMember(patterns);
            }

            return rewritten;

            void Collect(PatternSyntax pattern, string path)
            {
                switch (pattern)
                {
                    case ParenthesizedPatternSyntax p:
                        Collect(p.Pattern, path);
                        break;
                    case UnaryPatternSyntax u:
                        Collect(u.Pattern, path);
                        break;
                    case BinaryPatternSyntax b:
                        Collect(b.Left, path);
                        Collect(b.Right, path);
                        break;
                    case RecursivePatternSyntax r:
                        SeparatedSyntaxList<SubpatternSyntax> elements = r.PositionalPatternClause?.Subpatterns ?? default;
                        for (int i = 0; i < elements.Count; i++)
                        {
                            Add(elements[i].Pattern, $"{path}.({i})");
                        }

                        // '{ Owner.Vehicle: Car }' is '{ Owner: { Vehicle: Car } }'.
                        foreach (SubpatternSyntax member in r.PropertyPatternClause?.Subpatterns ?? default)
                        {
                            Add(member.Pattern, path + "." + string.Concat(member.ExpressionColon?.Expression.DescendantTokens().Select(t => t.ValueText) ?? []));
                        }

                        break;
                    case ListPatternSyntax list:
                        foreach (PatternSyntax element in list.Patterns)
                        {
                            Add(element, path + ".[]");
                        }

                        break;
                    case SlicePatternSyntax { Pattern: { } slice }:
                        Collect(slice, path + "[..]");
                        break;
                }
            }

            void Add(PatternSyntax pattern, string path)
            {
                if (!members.TryGetValue(path, out List<PatternSyntax>? patterns))
                {
                    members.Add(path, patterns = []);
                }

                patterns.Add(pattern);
                Collect(pattern, path);
            }
        }

        /// <summary>
        /// <c>{ Vehicle: A or B }</c> → <c>{ Vehicle: { __TypeTests.Value: A } or { __TypeTests.Next.Value: B } }</c>.
        /// Only type tests are moved; other tests (null, constants, relational) stay on the member. Tests for the same type
        /// share an input, so that the compiler still knows when they cover everything.
        /// </summary>
        /// <param name="patterns">Every pattern for the member.</param>
        private bool RewriteMember(List<PatternSyntax> patterns)
        {
            List<(PatternSyntax Pattern, ITypeSymbol Input)> tested = patterns
                .Select(p => (Pattern: p, Input: PatternInput(p)!))
                .Where(p => p.Input is not null)
                .ToList();
            List<ITypeSymbol> types = TestedTypes(tested.SelectMany(p => Flatten(p.Pattern)));
            if (!tested.Select(p => p.Input).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).Any(input => universe.CanCorrelate(input, types)))
            {
                return false;
            }

            foreach ((PatternSyntax pattern, ITypeSymbol input) in tested)
            {
                string? narrowType = NarrowType(input);
                foreach (SyntaxNode leaf in Flatten(pattern))
                {
                    if (LeafType(leaf) is not { } type)
                    {
                        continue;
                    }

                    bool narrow = narrowType is not null && DependsOnInputType(leaf);
                    int index = types.FindIndex(t => t.IsSameAs(type));
                    string path = $"__TypeTests.{string.Concat(Enumerable.Repeat("Next.", index))}Value: ";
                    Wrap(leaf, "{ " + path + (narrow ? narrowType + " and (" : ""), narrow ? ") }" : " }");
                }
            }

            return true;
        }

        /// <summary>
        /// <c>x is Point p and Horse h</c> → <c>x is { __TypeTests.Value: Point p } and { __TypeTests.Next.Value: Horse h }</c>.
        /// Each operand of <c>and</c> tests the value its left side narrowed to, and that value may not lead back to
        /// the object: a struct base is a copy, an interface may be found on a struct base, and the bases of a struct
        /// target, a shared base instance or one passed to another object too have no way back. So every type test of
        /// the chain gets the original object. Operands that are not type tests stay with the type test before them
        /// (<c>string and { Length: 4 }</c>).
        /// </summary>
        private bool RewriteAndChain(BinaryPatternSyntax chain)
        {
            var operands = new List<PatternSyntax>();
            var parentheses = new List<SyntaxToken>();
            Collect(chain);

            var groups = new List<List<PatternSyntax>>();
            foreach (PatternSyntax operand in operands)
            {
                if (groups.Count == 0 || IsTypeTest(operand))
                {
                    groups.Add([]);
                }

                groups[^1].Add(operand);
            }

            if (groups.Count(g => IsTypeTest(g[0])) < 2
                || PatternInput(Outermost(chain)) is not { } input
                || !universe.CanCorrelate(input, TestedTypes(operands.SelectMany(Flatten))))
            {
                return false;
            }

            // '{ __TypeTests… }' never matches null, but 'not Car and not Boat' does.
            string nullOr = "";
            if (operands.All(MatchesNull))
            {
                if (chain.DescendantNodes().OfType<SingleVariableDesignationSyntax>().Any())
                {
                    return false; // no variables beside 'or'
                }

                nullOr = "null or ";
            }

            // '(A and B) and { }' means the same without them, and the test for B gets the '{ }'.
            _edits.AddRange(parentheses.Select(p => new Edit(p.SpanStart, " ", IsOpen: true, 0, p.Span.Length)));
            string? narrowType = NarrowType(input);
            for (int i = 0; i < groups.Count; i++)
            {
                List<PatternSyntax> group = groups[i];
                bool narrow = narrowType is not null && !IsTypeTest(group[0]) && DependsOnInputType(group[0]);
                string path = $"__TypeTests.{string.Concat(Enumerable.Repeat("Next.", i))}Value: ";
                int start = group[0].SpanStart;
                int end = group[^1].Span.End;
                _edits.Add(new Edit(start, (nullOr.Length > 0 ? "(" + nullOr : "") + "{ " + path + (narrow ? narrowType + " and (" : ""), IsOpen: true, end - start));
                _edits.Add(new Edit(end, (narrow ? ") }" : " }") + (nullOr.Length > 0 ? ")" : ""), IsOpen: false, end - start));
            }

            return true;

            // In 'Engine and not (Boat and Car)' the inner chain gets the original object too, because the outer one is
            // split: not the Engine that the compiler has narrowed it to.
            static PatternSyntax Outermost(PatternSyntax pattern)
            {
                while (pattern.Parent is BinaryPatternSyntax or UnaryPatternSyntax or ParenthesizedPatternSyntax)
                {
                    pattern = (PatternSyntax)pattern.Parent;
                }

                return pattern;
            }

            // 'A and B and C', also through parentheses: '(A and B) and C'.
            void Collect(PatternSyntax pattern)
            {
                switch (pattern)
                {
                    case BinaryPatternSyntax binary when binary.IsKind(SyntaxKind.AndPattern):
                        _chains.Add(binary);
                        Collect(binary.Left);
                        Collect(binary.Right);
                        break;
                    case ParenthesizedPatternSyntax { Pattern: BinaryPatternSyntax inner } p when inner.IsKind(SyntaxKind.AndPattern):
                        parentheses.Add(p.OpenParenToken);
                        parentheses.Add(p.CloseParenToken);
                        Collect(inner);
                        break;
                    default:
                        operands.Add(pattern);
                        break;
                }
            }

            bool IsTypeTest(PatternSyntax operand) => Flatten(operand).Any(leaf => LeafType(leaf) is not null);

            static bool MatchesNull(PatternSyntax pattern) => pattern switch
            {
                ParenthesizedPatternSyntax p => MatchesNull(p.Pattern),
                UnaryPatternSyntax u => !MatchesNull(u.Pattern),
                BinaryPatternSyntax b => b.IsKind(SyntaxKind.OrPattern) ? MatchesNull(b.Left) || MatchesNull(b.Right) : MatchesNull(b.Left) && MatchesNull(b.Right),
                ConstantPatternSyntax c => c.Expression.IsKind(SyntaxKind.NullLiteralExpression),
                DiscardPatternSyntax or VarPatternSyntax => true,
                _ => false,
            };
        }

        private void Wrap(SyntaxNode node, string open, string close)
        {
            int length = node.Span.Length;
            _edits.Add(new Edit(node.SpanStart, open, IsOpen: true, length));
            _edits.Add(new Edit(node.Span.End, close, IsOpen: false, length));
        }

        private string Apply(string text)
        {
            // Same position: closers before openers; outer openers before inner ones, inner closers first.
            IEnumerable<Edit> ordered = _edits
                .OrderBy(e => e.Position)
                .ThenBy(e => e.IsOpen ? 1 : 0)
                .ThenBy(e => e.IsOpen ? -e.SpanLength : e.SpanLength);

            var builder = new StringBuilder(text.Length + (_edits.Count * 24));
            int last = 0;
            foreach (Edit edit in ordered)
            {
                builder.Append(text, last, edit.Position - last).Append(edit.Text);
                last = edit.Position + edit.Removed;
            }

            return builder.Append(text, last, text.Length - last).ToString();
        }

        /// <param name="Removed">How many characters after the position the text replaces. They contain no line break and no other edit.</param>
        private readonly record struct Edit(int Position, string Text, bool IsOpen, int SpanLength, int Removed = 0);
    }
}
