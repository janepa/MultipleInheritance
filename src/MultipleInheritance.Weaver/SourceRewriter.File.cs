using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.Weaver;

/// <content>Finds what to rewrite in a file.</content>
public static partial class SourceRewriter
{
    private const string InputTypeName = "global::MultipleInheritance.TypeTestInput";

    // Not a cast: '(object)' warns about a null value (CS8600), and '(object?)' where nullable is off (CS8632).
    // In parentheses for $"{boat is AmphibiousCar}", where the ':' of 'global::' would start a format.
    private const string AsObject = "(new " + InputTypeName + "(";
    private const string AsObjectEnd = ").Value)";
    private const string SameObject = "global::MultipleInheritance.InheritanceRuntime.IsSameObject";
    private const string CopyStruct = "(global::MultipleInheritance.InheritanceRuntime.CopyStruct(";
    private const string ExtensionsNamespace = "MultipleInheritance.Rewriting";

    /// <summary>In a property pattern, leads from the member to its inputs (<c>TypeTestInputExtensions</c>).</summary>
    private const string InputsOfMember = "__TypeTests.";

    private sealed partial class FileRewriter(SemanticModel model, Universe universe, CompilationUnitSyntax root, List<TextSpan> errors, CancellationToken ct)
    {
        private readonly SourceEdits _edits = new();

        /// <summary>
        /// Without the compiler extension, the compiler also prunes tests of one member in different arms:
        /// <c>{ Vehicle: Boat { Draft: &gt; 2 } } =&gt; …, { Vehicle: Car } =&gt; …</c>.
        /// </summary>
        private readonly bool _comparesArms = root.SyntaxTree.Options.PreprocessorSymbolNames.Contains(CompilerExtension.CompilerExtension.OptOutSymbol);

        /// <summary>'and' patterns already seen as part of a longer chain.</summary>
        private readonly HashSet<BinaryPatternSyntax> _chains = [];

        /// <summary>Whether a rewritten test needs the using directive for the <c>__TypeTests</c> extension.</summary>
        private bool _usesExtensions;

        public RewrittenDocument? Run()
        {
            foreach (SyntaxNode node in root.DescendantNodes())
            {
                // Code with errors is left as it is, so the build reports exactly what the IDE reports
                // (moving a test onto 'object' would otherwise hide e.g. CS8121 for an impossible test).
                if (!errors.Any(e => node.Span.IntersectsWith(e)))
                {
                    Rewrite(node);
                }
            }

            if (_edits.All.Count == 0)
            {
                return null;
            }

            if (root.DescendantTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.ShebangDirectiveTrivia)) is { RawKind: not 0 } shebang)
            {
                _edits.InsertFirst(shebang.SpanStart, "//"); // '#!' may only be on the first line, now '#line'
            }

            string header = _usesExtensions ? AddUsing() : "";
            KeepLinePositions();
            KeepArgumentTexts();
            KeepColumns(); // last: it looks at the other edits
            return new RewrittenDocument(root.SyntaxTree, header, _edits.Apply(root.SyntaxTree.GetText(ct).ToString()));
        }

        /// <summary>The changes for the node itself. Those in it get their own.</summary>
        private void Rewrite(SyntaxNode node)
        {
            switch (node)
            {
                case IsPatternExpressionSyntax or SwitchExpressionSyntax or SwitchStatementSyntax:
                    ExpressionSyntax governing = Governing(node);
                    if (PatternInput(governing) is { } type && universe.CanCorrelate(type, TestedTypes(Leaves(node))))
                    {
                        RewriteConstruct(node, governing, type);
                    }

                    if (_comparesArms)
                    {
                        _usesExtensions |= RewriteMembers(node);
                    }

                    break;

                case BinaryExpressionSyntax isExpression when isExpression.IsKind(SyntaxKind.IsExpression) && NeedsObject(isExpression):
                    _edits.Wrap(isExpression.Left, AsObject, AsObjectEnd);
                    break;

                case BinaryExpressionSyntax comparison when MayComparePartsOf(comparison) && ComparesPartsOf(comparison, model, universe, ct):
                    bool oneIsNotNull = IsNotNull(comparison.Left) || IsNotNull(comparison.Right);
                    // In parentheses for $"{amphibian == boat}", where the ':' of 'global::' would start a format.
                    _edits.Wrap(comparison, (comparison.IsKind(SyntaxKind.NotEqualsExpression) ? "(!" : "(") + SameObject + (oneIsNotNull ? "NotNull(" : "("), "))");
                    _edits.Replace(comparison.OperatorToken.Span, ",");
                    break;

                case WithExpressionSyntax with when CopiesClassBases(with, model, universe, ct):
                    _edits.Wrap(with.Expression, CopyStruct, "))");
                    break;

                case BinaryPatternSyntax chain when chain.IsKind(SyntaxKind.AndPattern) && _chains.Add(chain):
                    _usesExtensions |= RewriteAndChain(chain);
                    break;

                case SubpatternSyntax subpattern when !_comparesArms:
                    _usesExtensions |= RewriteMember([subpattern.Pattern]);
                    break;
            }
        }

        /// <summary>Whether the compiler would answer <c>x is T</c> wrongly from the type of <c>x</c>.</summary>
        private bool NeedsObject(BinaryExpressionSyntax isExpression)
        {
            if (model.GetTypeInfo(isExpression.Left, ct).Type is not { } source || TypeOf(isExpression.Right) is not { } tested)
            {
                return false;
            }

            if (source.IsValueType)
            {
                return universe.IsHiddenByCopy(source, tested);
            }

            // car is AmphibiousCar: always false for the compiler (CS0184, suppressed in the IDE),
            // but the car may be embedded in an AmphibiousCar. Through object the woven type
            // check finds the object that embeds it.
            return source.TypeKind == TypeKind.Class
                && tested.TypeKind == TypeKind.Class
                && universe.IsMultipleInheritance(tested)
                && !source.WithoutNullable.IsSameAs(tested.WithoutNullable)
                && !DerivesFrom(tested, source)
                && universe.Reach(tested).Contains(source.WithoutNullable);
        }

        /// <summary>
        /// A using directive brings the <c>__TypeTests</c> extension into scope: on its own line before the <c>#line</c> line.
        /// It cannot precede extern aliases, global usings or <c>#define</c>, so in such a file it goes after them, on the
        /// line of the first thing that follows.
        /// </summary>
        /// <returns>The header of the document, or empty.</returns>
        private string AddUsing()
        {
            const string Using = "using global::" + ExtensionsNamespace + ";";
            bool goesInside = root.Externs.Count > 0
                || root.Usings.Any(u => u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                || root.DescendantTrivia().Any(t => t.IsKind(SyntaxKind.DefineDirectiveTrivia) || t.IsKind(SyntaxKind.UndefDirectiveTrivia)
                    || t.IsKind(SyntaxKind.IgnoredDirectiveTrivia) || t.IsKind(SyntaxKind.ShebangDirectiveTrivia));
            if (goesInside)
            {
                SyntaxNode following = root.ChildNodes().First(n => n is not (ExternAliasDirectiveSyntax or UsingDirectiveSyntax { GlobalKeyword.RawKind: not 0 }));
                _edits.InsertFirst(following.SpanStart, Using + " ");
                return "";
            }

            // The comment that marks generated code only counts at the top.
            bool isGenerated = root.GetLeadingTrivia().Any(t => t.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia
                && (t.ToString().Contains("<auto-generated") || t.ToString().Contains("<autogenerated")));
            return (isGenerated ? "// <auto-generated/>\n" : "") + Using + "\n";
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
    }
}
