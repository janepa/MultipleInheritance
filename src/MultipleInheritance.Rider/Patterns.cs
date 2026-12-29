using System.Collections.Generic;
using System.Linq;
using JetBrains.Metadata.Reader.API;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.CSharp;
using JetBrains.ReSharper.Psi.CSharp.Tree;
using JetBrains.ReSharper.Psi.Modules;
using JetBrains.ReSharper.Psi.Tree;

namespace MultipleInheritance.Rider;

/// <summary>Type tests in patterns.</summary>
internal static class Patterns
{
    /// <summary>The type a pattern tests for: <c>Boat</c>, <c>Boat b</c> or <c>Boat { … }</c>.</summary>
    public static IType? TestedType(IPattern? pattern) => pattern switch
    {
        IPatternWithTypeUsage { TypeUsage: { } usage } => CSharpTypeFactory.CreateType(usage),
        IConstantOrTypePattern { Expression: IReferenceExpression name } when name.Reference.Resolve().DeclaredElement is ITypeElement =>
            CSharpTypeFactory.CreateType(name, NullableAnnotation.Unknown),
        _ => null,
    };

    /// <summary><c>x is P</c>, which Rider says is always false: whether multiple inheritance is what makes it possible.</summary>
    public static bool CanMatch(IIsExpression expression)
    {
        IType? operand = expression.Operand?.Type();
        IPsiModule module = expression.GetPsiModule();
        return expression.Pattern is { } pattern
            ? NeedsMultipleInheritance(pattern, operand is null ? [] : [operand], module, sameObject: false)
            : TypeRelations.OnlyRelatedByMultipleInheritance(operand, expression.IsType, module, sameObject: false);
    }

    /// <summary>
    /// An arm that Rider says can't be reached. It can when the value may be this type besides the types tested before,
    /// unless an earlier arm takes every value of this type.
    /// </summary>
    public static bool CanBeReached(IPattern pattern)
    {
        IPsiModule module = pattern.GetPsiModule();
        List<IType> tested = TestedTypes(pattern).ToList();
        (IType? governing, List<(IPattern Pattern, bool HasGuard)> earlier) = EarlierArms(pattern);
        List<IPattern> taking = earlier.Where(a => !a.HasGuard).SelectMany(a => Alternatives(a.Pattern)).ToList();
        if (taking.Any(TakesEveryValue))
        {
            return false;
        }

        // 'not (Boat and Engine) => …' doesn't take every value: some are both.
        if (taking.Any(a => ContainsNegation(a) && NeedsMultipleInheritance(a, governing is null ? [] : [governing], module, sameObject: false)))
        {
            return true;
        }

        if (tested.Count == 0)
        {
            return false;
        }

        return NeedsMultipleInheritance(pattern, governing is null ? [] : [governing], module, sameObject: false)
            || earlier.SelectMany(a => TestedTypes(a.Pattern)).Any(e =>
                tested.Any(t => TypeRelations.OnlyRelatedByMultipleInheritance(e, t, module, sameObject: true)));

        // Whether nothing is left for the arm: this pattern before it takes every value of the types that the arm tests for, or, if
        // it tests for none, every value there is.
        bool TakesEveryValue(IPattern alternative) =>
            alternative is IDiscardPattern or IVarPattern
            || TypeOnly(alternative) is { } taken
                && (tested.Count == 0 ? TypeRelations.IsSameOrAncestor(taken, governing) : tested.All(t => TypeRelations.IsSameOrAncestor(taken, t)));
    }

    /// <summary>CS8509, as MIS0001 decides it: an arm without a condition tests for a type that the value always is.</summary>
    public static bool IsExhaustive(ISwitchExpression expression) =>
        Package.IsUsedBy(expression.GetPsiModule())
        && expression.Arms.Where(a => a.Guard is null).SelectMany(a => Alternatives(a.Pattern))
            .Any(p => TypeOnly(p) is { } type && TypeRelations.Always(expression.GoverningExpression?.Type(), type));

    /// <summary>
    /// Whether the value tested is the object the whole pattern started from, only narrowed: the right side of <c>and</c>.
    /// See <c>TestsTheSameObject</c> in MultipleInheritance.CompilerExtension.
    /// </summary>
    public static bool TestsTheSameObject(IPattern pattern)
    {
        for (ITreeNode node = pattern; node.Parent is IBinaryPattern or INegatedPattern or IParenthesizedPattern; node = node.Parent)
        {
            if (node.Parent is IAndPattern and && and.RightPattern == node)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a type test in the pattern can only succeed through multiple inheritance. <paramref name="known"/>: what the
    /// value is known to be at that point.
    /// </summary>
    private static bool NeedsMultipleInheritance(IPattern? pattern, IReadOnlyList<IType> known, IPsiModule module, bool sameObject)
    {
        switch (pattern)
        {
            case IParenthesizedPattern p:
                return NeedsMultipleInheritance(p.Pattern, known, module, sameObject);
            case INegatedPattern p:
                return NeedsMultipleInheritance(p.Pattern, known, module, sameObject);
            case IBinaryPattern p:
                // The right side of 'or' is tested when the left side didn't match: 'not Car or Boat' tests a Car for Boat.
                List<IType> left = TypesOfMatch(p.LeftPattern, negated: p is IOrPattern).ToList();
                return NeedsMultipleInheritance(p.LeftPattern, known, module, sameObject)
                    || NeedsMultipleInheritance(p.RightPattern, [.. known, .. left], module, sameObject || p is IAndPattern || left.Count > 0);
            case IListPattern p:
                return p.Patterns.Any(e => NeedsMultipleInheritance(e, [], module, sameObject: false));
            case ISlicePattern p:
                return NeedsMultipleInheritance(p.Pattern, [], module, sameObject: false);
            default:
                return TestedType(pattern) is { } type && known.Any(k => TypeRelations.OnlyRelatedByMultipleInheritance(k, type, module, sameObject))
                    || pattern is IRecursivePattern recursive
                        && recursive.PropertyPatterns.Concat(recursive.DeconstructionPatterns).Any(s => NeedsMultipleInheritance(s.Pattern, [], module, sameObject: false));
        }
    }

    /// <summary>The types a value has, or one of which it has (<c>or</c>), once it matched the pattern. <paramref name="negated"/>: once it didn't.</summary>
    private static IEnumerable<IType> TypesOfMatch(IPattern? pattern, bool negated = false) => pattern switch
    {
        IParenthesizedPattern p => TypesOfMatch(p.Pattern, negated),
        INegatedPattern p => TypesOfMatch(p.Pattern, !negated),
        IBinaryPattern p => TypesOfMatch(p.LeftPattern, negated).Concat(TypesOfMatch(p.RightPattern, negated)),
        _ => !negated && TestedType(pattern) is { } type ? [type] : [],
    };

    private static bool ContainsNegation(IPattern? pattern) => pattern switch
    {
        INegatedPattern => true,
        IParenthesizedPattern p => ContainsNegation(p.Pattern),
        IBinaryPattern p => ContainsNegation(p.LeftPattern) || ContainsNegation(p.RightPattern),
        _ => false,
    };

    /// <summary>Every type tested in the pattern, of the value itself (not of its properties).</summary>
    private static IEnumerable<IType> TestedTypes(IPattern? pattern) => pattern switch
    {
        IParenthesizedPattern p => TestedTypes(p.Pattern),
        INegatedPattern p => TestedTypes(p.Pattern),
        IBinaryPattern p => TestedTypes(p.LeftPattern).Concat(TestedTypes(p.RightPattern)),
        _ => TestedType(pattern) is { } type ? [type] : [],
    };

    private static IEnumerable<IPattern> Alternatives(IPattern? pattern) => pattern switch
    {
        null => [],
        IParenthesizedPattern p => Alternatives(p.Pattern),
        IOrPattern p => Alternatives(p.LeftPattern).Concat(Alternatives(p.RightPattern)),
        _ => [pattern],
    };

    /// <summary>The type, when the pattern tests for nothing else.</summary>
    private static IType? TypeOnly(IPattern pattern) =>
        pattern is IRecursivePattern recursive && (recursive.DeconstructionPatternClause is not null || recursive.PropertyPatterns.Count > 0) ? null : TestedType(pattern);

    /// <summary>What the switch around an arm's pattern tests, and the arms before that one.</summary>
    private static (IType? Governing, List<(IPattern Pattern, bool HasGuard)> Arms) EarlierArms(IPattern pattern)
    {
        if (pattern.GetContainingNode<ISwitchExpressionArm>() is { } arm && arm.GetContainingNode<ISwitchExpression>() is { } expression)
        {
            return (expression.GoverningExpression?.Type(), expression.Arms.TakeWhile(a => a != arm).Where(a => a.Pattern is not null)
                .Select(a => (a.Pattern!, a.Guard is not null)).ToList());
        }

        if (pattern.GetContainingNode<ISwitchCaseLabel>() is { } label && label.GetContainingNode<ISwitchStatement>() is { } statement)
        {
            return (statement.GoverningExpression?.Type(), statement.Sections.SelectMany(s => s.CaseLabels)
                .Where(l => l.Pattern is not null && l.GetTreeStartOffset().Offset < label.GetTreeStartOffset().Offset)
                .Select(l => (l.Pattern!, l.Guard is not null)).ToList());
        }

        return (null, []);
    }
}
