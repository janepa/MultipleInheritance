using System;
using JetBrains.ReSharper.Daemon.CSharp.Errors;
using JetBrains.ReSharper.Daemon.UsageChecking;
using JetBrains.ReSharper.Feature.Services.Daemon;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.CSharp.Conversions;
using JetBrains.ReSharper.Psi.CSharp.Tree;
using JetBrains.ReSharper.Psi.Tree;

namespace MultipleInheritance.Rider;

/// <summary>
/// Rider's errors and warnings that are wrong with multiple inheritance: the ones that the compiler extension and the
/// suppressor (MIS0001, MIS0002, MIS0005) remove from the compiler. Everything else stays.
/// </summary>
internal static class FalseErrors
{
    public static bool Contains(IHighlighting highlighting) => highlighting switch
    {
        // class AmphibiousCar : Car, Boat, Engine
        InterfaceInExtendsListExpectedError e => BaseList.IsAccepted(e.TypeUsage),
        CannotInheritFromSealedTypeError { TypeElement: IStruct } e => BaseList.IsAccepted(e.TypeUsage),

        // public override void WriteLine(string? value)
        NoSuitableMemberForOverrideError e => e.Member is IOverridableMember member && EmbeddedOverrides.Contains(member),

        // override int Number { init => base.Number = value; }
        InitOnlyAssignmentError e => EmbeddedOverrides.CanInitialize(e.Reference.GetTreeNode()),

        // public new string Name, which hides one of an embedded base
        RedundantNewModifierWarning e => EmbeddedOverrides.HidesEmbeddedMember(e.Declaration),

        // boat as AmphibiousCar
        InvalidAsCastError e => Related(e.ExpressionType.ToIType(), e.CastType, e.Node) || MayBeView(e.ExpressionType.ToIType(), e.CastType, e.Node),
        // (IAmphibious)boat, (List<AmphibiousCar>)boats
        SuspiciousCastWarning e => MayBeBoth(e.ExpressionType.ToIType(), e.CastType, e.Expression)
            || e.ExpressionType.ToIType().IsObject() && Package.IsUsedBy(e.Expression.GetPsiModule()), // (object)boat as AmphibiousCar

        // (AmphibiousCar)boat: without the cast, MI0008 asks for it
        RedundantCastWarning { Node: { } cast } => TypeRelations.CastCanFail(cast.Op?.Type(), cast.Type(), cast.GetPsiModule()),

        // amphibian.Rev(), of 'static int Rev(this in Engine engine)'
        IncorrectExtensionMethodArgumentTypeError e => !TakesReference(e.Expression)
            && TypeRelations.HasBase(e.ArgumentType.ToIType(), e.ParameterType, e.Expression.GetPsiModule()),

        // protected override void Dispose(bool disposing): the interface is generated, for 'base.Dispose'
        MemberHidesInterfaceMemberWithDefaultImplementationWarning e => IsOfGeneratedInterface(e.MemberWithDefaultImplementation),

        // override T? Create<T>() where T : default, of 'virtual T? Create<T>() where T : new()'
        ImplicitImplementedMethodTypeParameterConstraintMismatchError e => IsOfGeneratedInterface(e.InterfaceMethod.Member),
        NullabilityMismatchInConstraintsOnImplicitImplementationWarning e => IsOfGeneratedInterface(e.InterfaceMethod),

        // car is Boat
        IsExpressionAlwaysFalseCompilerWarning e => Patterns.CanMatch(e.IsExpression),
        IsPatternImpossibleError e => Patterns.CanMatch(e.IsExpression),
        IsExpressionAlwaysTrueCompilerWarning e => Patterns.CanMatch(e.IsExpression),
        IsExpressionPatternAlwaysCompilerWarning e => Patterns.CanMatch(e.IsExpression),

        // boat is IAmphibious: "there is no type in the solution that is inherited from both"
        SuspiciousTypeCheckWarning e => MayBeBoth(e.ExpressionType.ToIType(), e.CheckType, e.TypeCheckNode),
        SuspiciousComparisonWarning e => MayBeBoth(e.Type1.ToIType(), e.Type2.ToIType(), e.Expression),

        // amphibian is Car and Boat
        InvalidTypeCheckPatternTypeError e => Related(e.DispatchType, e.Pattern),
        InvalidTypeCheckUnionPatternTypeError e => Related(e.DispatchType, e.Pattern),

        // amphibian switch { Boat { Draft: > 2 } => …, Car => … }
        PatternAlreadyHandledByPreviousArmError e => Patterns.CanBeReached(e.Pattern),
        SwitchCaseAlreadyCoveredByPreviousCaseError { Label.Pattern: { } pattern } => Patterns.CanBeReached(pattern),
        SwitchExpressionNotExhaustiveWarning e => Patterns.IsExhaustive(e.SwitchExpression),
        _ => false,
    };

    private static bool IsOfGeneratedInterface(ITypeMember member) =>
        member.ContainingType is IInterface { ShortName: var name } && name.StartsWith(SharedNames.BaseCallsTypePrefix, StringComparison.Ordinal);

    /// <summary>Whether the extension method takes <c>this ref</c>, which needs a variable of exactly that type.</summary>
    private static bool TakesReference(ICSharpExpression receiver) =>
        (receiver.Parent as IReferenceExpression)?.Reference.Resolve().DeclaredElement is IParametersOwner { Parameters: [{ Kind: ParameterKind.REFERENCE }, ..] };

    /// <summary>Whether an object can be of both types, for the warnings that Rider gives when it knows no type that is both.</summary>
    private static bool MayBeBoth(IType? source, IType? target, ITreeNode node) =>
        Related(source, target, node) || TypeRelations.AnyTypeHasBoth(source, target, node.GetPsiModule()) || MayBeView(source, target, node);

    /// <summary>Whether an <c>IEnumerable&lt;Boat&gt;</c> may be a view of a <c>List&lt;AmphibiousCar&gt;</c>, in either direction.</summary>
    private static bool MayBeView(IType? source, IType? target, ITreeNode node) =>
        Package.HasGenerics(node.GetPsiModule()) && node.GetTypeConversionRule() is var rule
        && (TypeRelations.HasView(source, target, rule) || TypeRelations.HasView(target, source, rule));

    private static bool Related(IType? source, IType? target, ITreeNode node) =>
        TypeRelations.OnlyRelatedByMultipleInheritance(source, target, node.GetPsiModule(), sameObject: false);

    private static bool Related(IType source, IPattern pattern) => TypeRelations.OnlyRelatedByMultipleInheritance(
        source, Patterns.TestedType(pattern), pattern.GetPsiModule(), Patterns.TestsTheSameObject(pattern));
}
