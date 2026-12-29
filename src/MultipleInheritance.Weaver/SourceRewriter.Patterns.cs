using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.Weaver;

/// <content>Gives the type tests of patterns inputs of their own.</content>
public static partial class SourceRewriter
{
    private sealed partial class FileRewriter
    {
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
                _edits.Wrap(construct, "(", ")");
            }

            _edits.Wrap(governing, "new " + InputTypeName + "(", ")");
            if (construct is SwitchStatementSyntax switchStatement)
            {
                RewriteGotoCases(switchStatement);
            }

            for (int i = 0; i < leaves.Count; i++)
            {
                (string open, string close) = OwnInput("", i, DependsOnInputType(leaves[i]) ? narrowType : null);
                _edits.Wrap(leaves[i], open, close);
            }
        }

        /// <summary>
        /// What goes around a type test to give it an input of its own: <c>Boat b</c> → <c>{ Next.Value: Boat b }</c>. The input
        /// is an <c>object</c>, so a test that needs its type gets that first: <c>{ Value: Car and ({ Seats: 4 }) }</c>.
        /// </summary>
        /// <param name="inputs">What leads to the first input, or empty.</param>
        /// <param name="index">The number of the input. The compiler can't relate tests with different numbers.</param>
        /// <param name="narrowType">The type that the test needs, or null.</param>
        private static (string Open, string Close) OwnInput(string inputs, int index, string? narrowType)
        {
            string open = "{ " + inputs + string.Concat(Enumerable.Repeat("Next.", index)) + "Value: ";
            return narrowType is null ? (open, " }") : (open + narrowType + " and (", ") }");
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
                    _edits.InsertFirst(section.Statements[0].SpanStart, $"{name}: ");
                }

                // From 'case' to the end of the value; a value on several lines keeps its line breaks.
                var replaced = TextSpan.FromBounds(jump.CaseOrDefaultKeyword.SpanStart, jump.Expression!.Span.End);
                string lineBreaks = string.Concat(jump.SyntaxTree.GetText(ct).ToString(replaced).Where(c => c is '\r' or '\n'));
                _edits.Replace(replaced, name + lineBreaks);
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

                    int index = types.FindIndex(t => t.IsSameAs(type));
                    (string open, string close) = OwnInput(InputsOfMember, index, DependsOnInputType(leaf) ? narrowType : null);
                    _edits.Wrap(leaf, open, close);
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
            bool matchesNull = operands.All(MatchesNull);
            if (matchesNull && chain.DescendantNodes().OfType<SingleVariableDesignationSyntax>().Any())
            {
                return false; // no variables beside 'or'
            }

            // '(A and B) and { }' means the same without them, and the test for B gets the '{ }'.
            foreach (SyntaxToken parenthesis in parentheses)
            {
                _edits.Replace(parenthesis.Span, " ");
            }

            string? narrowType = NarrowType(input);
            for (int i = 0; i < groups.Count; i++)
            {
                List<PatternSyntax> group = groups[i];
                bool narrow = !IsTypeTest(group[0]) && DependsOnInputType(group[0]);
                (string open, string close) = OwnInput(InputsOfMember, i, narrow ? narrowType : null);
                if (matchesNull)
                {
                    (open, close) = ("(null or " + open, close + ")");
                }

                _edits.Wrap(TextSpan.FromBounds(group[0].SpanStart, group[^1].Span.End), open, close);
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
    }
}
