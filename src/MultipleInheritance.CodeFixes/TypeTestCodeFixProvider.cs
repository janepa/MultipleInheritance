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
/// Quick fixes for the type tests and conversions that C# only allows between types related by real
/// inheritance, so no generator or analyzer can make them compile for an <c>[Inherits&lt;T&gt;]</c> base:
/// <list type="bullet">
/// <item><c>car is AmphibiousCar a</c>, <c>case AmphibiousCar a:</c> (CS8121) become <c>car is object and AmphibiousCar a</c>.</item>
/// <item><c>amphibian is Car and Boat</c> (CS8121) becomes <c>amphibian is Car &amp;&amp; amphibian is Boat</c>.</item>
/// <item><c>car as AmphibiousCar</c> (CS0039) becomes <c>(object)car as AmphibiousCar</c>.</item>
/// <item><c>amphibian as Boat</c> (CS0039) becomes <c>(Boat)amphibian</c>.</item>
/// <item><c>AmphibiousCar a = car;</c> (MI0008) becomes <c>AmphibiousCar a = (AmphibiousCar)car;</c>.</item>
/// </list>
/// Fixes are only offered when a multiple-inheritance type is involved.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(TypeTestCodeFixProvider)), Shared]
public sealed class TypeTestCodeFixProvider : CodeFixProvider
{
    private const string InheritsAttributeMetadataName = "MultipleInheritance.InheritsAttribute`1";

    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["CS0039", "CS8121", "MI0008"];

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

        var analysis = new Analysis(model, ct);
        foreach (Diagnostic diagnostic in context.Diagnostics)
        {
            SyntaxNode node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            Fix? fix = diagnostic.Id switch
            {
                "CS0039" => analysis.FixAs(node),
                "CS8121" => analysis.FixPattern(node),
                "MI0008" => analysis.FixImplicitDowncast(node),
                _ => null,
            };

            if (fix is not null)
            {
                Document document = context.Document;
                context.RegisterCodeFix(
                    CodeAction.Create(fix.Title, token => ApplyAsync(document, fix.Changes, token), fix.EquivalenceKey),
                    diagnostic);
            }
        }
    }

    private static async Task<Document> ApplyAsync(Document document, ImmutableArray<TextChange> changes, CancellationToken ct)
    {
        SourceText text = await document.GetTextAsync(ct).ConfigureAwait(false);
        return document.WithText(text.WithChanges(changes));
    }

    private sealed class Fix(string title, string equivalenceKey, params TextChange[] changes)
    {
        public string Title { get; } = title;

        public string EquivalenceKey { get; } = equivalenceKey;

        public ImmutableArray<TextChange> Changes { get; } = [.. changes];
    }

    private sealed class Analysis(SemanticModel model, CancellationToken ct)
    {
        // ------------------------------------------------------------------ CS0039: 'x as T'

        public Fix? FixAs(SyntaxNode node)
        {
            BinaryExpressionSyntax? asExpression = node.AncestorsAndSelf()
                .OfType<BinaryExpressionSyntax>()
                .FirstOrDefault(b => b.IsKind(SyntaxKind.AsExpression));
            if (asExpression?.Right is not TypeSyntax typeSyntax
                || model.GetTypeInfo(asExpression.Left, ct).Type is not { } source
                || model.GetTypeInfo(typeSyntax, ct).Type is not { } target)
            {
                return null;
            }

            // Base to derived: through object, where the woven type test finds the containing object.
            if (UsesMultipleInheritance(target) && source.IsReferenceType)
            {
                return new Fix(
                    $"Convert through 'object' to find the '{Display(target, asExpression)}' that contains it",
                    "MultipleInheritance.AsThroughObject",
                    new TextChange(asExpression.Left.Span, "(object)" + Operand(asExpression.Left)));
            }

            // Derived to base: the generated conversion ('as' ignores user-defined conversions).
            if (UsesMultipleInheritance(source)
                && model.ClassifyConversion(asExpression.Left, target, isExplicitInSource: true) is { Exists: true, IsUserDefined: true })
            {
                return new Fix(
                    $"Use the conversion to '{Display(target, asExpression)}'",
                    "MultipleInheritance.AsToCast",
                    new TextChange(asExpression.Span, $"({typeSyntax}){Operand(asExpression.Left)}"));
            }

            return null;
        }

        // ------------------------------------------------------------------ CS8121: patterns

        public Fix? FixPattern(SyntaxNode node)
        {
            // 'case AmphibiousCar:' in a switch statement is a case label, not a pattern.
            if (node.FirstAncestorOrSelf<CaseSwitchLabelSyntax>() is { } label
                && label.Value.Span.Contains(node.Span)
                && model.GetSymbolInfo(label.Value, ct).Symbol is ITypeSymbol labelType
                && UsesMultipleInheritance(labelType))
            {
                return ObjectAnd(label.Value, labelType, wrap: false);
            }

            PatternSyntax? pattern = node.AncestorsAndSelf().OfType<PatternSyntax>().FirstOrDefault();
            if (pattern is null || PatternType(pattern) is not { } patternType)
            {
                return null;
            }

            // 'x is Car and Boat': after 'Car' the value is only known to be a Car. Test each base on x.
            if (SplitAnd(pattern) is { } split)
            {
                return split;
            }

            // Base to derived ('car is AmphibiousCar a'): test the value as object, where the woven type
            // test finds the object that contains it.
            if (UsesMultipleInheritance(patternType)
                && model.GetTypeInfo(pattern, ct).Type is { IsReferenceType: true })
            {
                return ObjectAnd(pattern, patternType, wrap: pattern.Parent is UnaryPatternSyntax);
            }

            return null;
        }

        private Fix ObjectAnd(SyntaxNode pattern, ITypeSymbol patternType, bool wrap)
        {
            string title = $"Test through 'object' for the '{Display(patternType, pattern)}' that contains it";
            const string key = "MultipleInheritance.ObjectAnd";
            return wrap
                ? new Fix(title, key, new TextChange(new TextSpan(pattern.SpanStart, 0), "(object and "), new TextChange(new TextSpan(pattern.Span.End, 0), ")"))
                : new Fix(title, key, new TextChange(new TextSpan(pattern.SpanStart, 0), "object and "));
        }

        private Fix? SplitAnd(PatternSyntax failing)
        {
            // The failing operand ('Boat', 'not Boat', '(Boat)'), then only 'and' and parentheses up to
            // the top of 'x is …'.
            SyntaxNode? current = failing.Parent;
            while (current is UnaryPatternSyntax or ParenthesizedPatternSyntax)
            {
                current = current.Parent;
            }

            while (current is BinaryPatternSyntax { RawKind: (int)SyntaxKind.AndPattern } or ParenthesizedPatternSyntax)
            {
                current = current.Parent;
            }

            if (current is not IsPatternExpressionSyntax isPattern
                || !failing.Ancestors().Any(a => a.IsKind(SyntaxKind.AndPattern))
                || !IsRepeatable(isPattern.Expression)
                || model.GetTypeInfo(isPattern.Expression, ct).Type is not { } inputType
                || !(UsesMultipleInheritance(inputType) || inputType.SpecialType == SpecialType.System_Object))
            {
                return null;
            }

            var operands = new List<PatternSyntax>();
            Flatten(isPattern.Pattern, operands);
            string input = isPattern.Expression.ToString();
            string tests = string.Join(" && ", operands.Select(p => $"{input} is {p}"));
            if (!NeedsNoParentheses(isPattern))
            {
                tests = $"({tests})";
            }

            return new Fix(
                $"Test each base of '{input}' separately ('&&')",
                "MultipleInheritance.SplitAnd",
                new TextChange(isPattern.Span, tests));
        }

        private static void Flatten(PatternSyntax pattern, List<PatternSyntax> operands)
        {
            switch (pattern)
            {
                case BinaryPatternSyntax binary when binary.IsKind(SyntaxKind.AndPattern):
                    Flatten(binary.Left, operands);
                    Flatten(binary.Right, operands);
                    break;
                case ParenthesizedPatternSyntax { Pattern: BinaryPatternSyntax inner } when inner.IsKind(SyntaxKind.AndPattern):
                    Flatten(inner, operands);
                    break;
                default:
                    operands.Add(pattern);
                    break;
            }
        }

        private ITypeSymbol? PatternType(PatternSyntax pattern)
        {
            TypeSyntax? type = pattern switch
            {
                DeclarationPatternSyntax declaration => declaration.Type,
                RecursivePatternSyntax recursive => recursive.Type,
                TypePatternSyntax typePattern => typePattern.Type,
                _ => null,
            };

            if (type is not null)
            {
                return model.GetTypeInfo(type, ct).Type;
            }

            return pattern is ConstantPatternSyntax constant
                ? model.GetSymbolInfo(constant.Expression, ct).Symbol as ITypeSymbol
                : null;
        }

        // ------------------------------------------------------------------ MI0008: implicit downcast

        public Fix? FixImplicitDowncast(SyntaxNode node)
        {
            if (node is not ExpressionSyntax expression
                || model.GetTypeInfo(expression, ct).ConvertedType is not { } target)
            {
                return null;
            }

            string type = Display(target, expression);
            return new Fix(
                $"Add explicit cast to '{type}'",
                "MultipleInheritance.AddCast",
                new TextChange(expression.Span, $"({type}){Operand(expression)}"));
        }

        // ------------------------------------------------------------------ helpers

        private static bool UsesMultipleInheritance(ITypeSymbol type) => DeclaredBases.OfHierarchy(type.WithoutNullable).Any();

        private string Display(ITypeSymbol type, SyntaxNode at) => type.ToMinimalDisplayString(model, at.SpanStart);

        /// <summary>The expression as the operand of a cast, parenthesized unless it is a primary expression.</summary>
        private static string Operand(ExpressionSyntax expression) => expression switch
        {
            IdentifierNameSyntax or GenericNameSyntax or ThisExpressionSyntax or BaseExpressionSyntax
                or ParenthesizedExpressionSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax
                or LiteralExpressionSyntax or ObjectCreationExpressionSyntax
                or MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } => expression.ToString(),
            _ => $"({expression})",
        };

        /// <summary>Names, 'this' and property chains: evaluating them once per test changes nothing.</summary>
        private static bool IsRepeatable(ExpressionSyntax expression) => expression switch
        {
            IdentifierNameSyntax or ThisExpressionSyntax => true,
            ParenthesizedExpressionSyntax parenthesized => IsRepeatable(parenthesized.Expression),
            MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression, Name: IdentifierNameSyntax } member
                => IsRepeatable(member.Expression),
            _ => false,
        };

        /// <summary>Contexts where '&amp;&amp;' binds as the whole expression without parentheses.</summary>
        private static bool NeedsNoParentheses(ExpressionSyntax expression) => expression.Parent switch
        {
            IfStatementSyntax or WhileStatementSyntax or DoStatementSyntax or ReturnStatementSyntax
                or ArrowExpressionClauseSyntax or EqualsValueClauseSyntax or ArgumentSyntax
                or ParenthesizedExpressionSyntax or ExpressionStatementSyntax or InterpolationSyntax => true,
            BinaryExpressionSyntax binary => binary.IsKind(SyntaxKind.LogicalAndExpression) || binary.IsKind(SyntaxKind.LogicalOrExpression),
            AssignmentExpressionSyntax assignment => assignment.Right == expression,
            ConditionalExpressionSyntax conditional => conditional.Condition == expression,
            WhenClauseSyntax => true,
            _ => false,
        };
    }
}
