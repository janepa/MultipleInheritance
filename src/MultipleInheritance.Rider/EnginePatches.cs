using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using JetBrains.ReSharper.Feature.Services.Daemon;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.CSharp.Conversions;
using JetBrains.ReSharper.Psi.CSharp.Tree;
using JetBrains.ReSharper.Psi.ExtensionsAPI.Caches2;
using JetBrains.ReSharper.Psi.ExtensionsAPI.Resolve;
using JetBrains.ReSharper.Psi.Modules;
using JetBrains.ReSharper.Psi.Resolve;
using JetBrains.ReSharper.Psi.Resolve.Managed;
using JetBrains.ReSharper.Psi.Tree;
using JetBrains.ReSharper.Psi.Util;
using JetBrains.Threading;
using JetBrains.Util;

namespace MultipleInheritance.Rider;

/// <summary>
/// The methods of Rider's C# engine that the plugin patches. The engine has no extension point for any of this:
/// <list type="bullet">
/// <item>the base types of a class or struct (<see cref="SuperTypesPostfix"/>, <see cref="BaseClassPostfix"/>);</item>
/// <item>which conversions and casts there are, and which extension methods an object has (<see cref="UnionConversionPostfix"/>, <see cref="CastPostfix"/>, <see cref="ReceiverPostfix"/>, <see cref="ReceiverTypesPostfix"/>);</item>
/// <item>generic code: finding type arguments, constraints, and lists, delegates and method names (<see cref="InferencePostfix"/>, <see cref="ConstraintPostfix"/>, <see cref="ViewPostfix"/>, <see cref="MethodNameParametersPostfix"/>, <see cref="MethodNameReturnPostfix"/>);</item>
/// <item>which objects <c>==</c> compares (<see cref="ReferenceEqualityPostfix"/>);</item>
/// <item>what <c>base</c> means in <c>base.Member</c> and <c>base[index]</c> (<see cref="QualifierPostfix"/>, <see cref="IndexerQualifierPostfix"/>), and what is listed after <c>base.</c> (<see cref="CompletionPostfix"/>);</item>
/// <item>the constraints that an overriding generic method inherits (<see cref="InheritedTypeParameterPostfix"/>);</item>
/// <item>the errors and warnings it shows (<see cref="ConsumePrefix"/>).</item>
/// </list>
/// All or nothing, like the compiler extension: if one of them is missing, nothing is patched.
/// <para>
/// None of them may be in a generic class: .NET compiles a method again once it has been called often, and Harmony then
/// loses the patch of a method whose code several generic types share.
/// </para>
/// </summary>
internal static class EnginePatches
{
    private const string HarmonyId = "MultipleInheritance.Rider";
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static readonly ILogger Logger = JetBrains.Util.Logging.Logger.GetLogger(typeof(EnginePatches));
    private static readonly Lock Lock = new();
    private static bool _attempted;

    public static bool IsApplied { get; private set; }

    public static void Apply()
    {
        lock (Lock)
        {
            if (_attempted)
            {
                return;
            }

            _attempted = true;
            var harmony = new Harmony(HarmonyId);
            try
            {
                string? missing = ApplyAll(harmony);
                IsApplied = missing is null;
                if (missing is not null)
                {
                    Logger.Error("MultipleInheritance is not active: this version of Rider has no " + missing);
                }
            }
            catch (Exception e)
            {
                Logger.Error(e, "MultipleInheritance is not active: Rider's C# engine could not be patched");
                harmony.UnpatchAll(HarmonyId);
            }
        }
    }

    /// <summary>Returns the name of a method that wasn't found, in which case nothing is patched.</summary>
    private static string? ApplyAll(Harmony harmony)
    {
        Assembly csharp = typeof(IClassDeclaration).Assembly;

        // CSharpClassLikeTypePart<TDeclaration>.GetSuperTypes, which types get their base types from, only calls this.
        MethodInfo? superTypes = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.Tree.ClassLikeDeclarationBase")
            ?.GetMethod("get_SuperTypes", Declared, Type.EmptyTypes);
        MethodInfo? classBase = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.Cache2.ClassPart")?.GetMethod("GetBaseClassType", Declared, Type.EmptyTypes);
        MethodInfo? recordBase = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.Cache2.RecordPart")?.GetMethod("GetBaseClassType", Declared, Type.EmptyTypes);
        MethodInfo? qualifier = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.Tree.ReferenceExpressionReference")
            ?.GetMethod("GetQualifierWithTypeElement", Declared, [typeof(IResolveContext)]);
        MethodInfo? completion = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.Tree.ReferenceExpressionReference")
            ?.GetMethod("GetCompletionSymbolTable", Declared, Type.EmptyTypes);
        MethodInfo? indexerQualifier = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.Tree.ElementAccessExpression+ElementAccessExpressionReference")
            ?.GetMethod("GetQualifierType", Declared, [typeof(IResolveContext)]);
        Type? conversions = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.CSharpTypeConversionRule");
        MethodInfo? cast = conversions?.GetMethod("ClassifyExplicitBuiltInOnlyConversion", Declared, [typeof(IType), typeof(IType), typeof(bool), typeof(bool)]);
        MethodInfo? unionConversion = conversions?.GetMethod("AnalyzeImplicitUnionConversions", Declared, [typeof(IExpressionType), typeof(IType), typeof(IType)]);
        MethodInfo? receiver = conversions?.GetMethod("ClassifyImplicitExtensionMethodThisArgumentConversion", Declared, [typeof(IExpressionType), typeof(IType), typeof(bool)]);
        MethodInfo? receiverTypes = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.Resolve.ExtensionMethods.CSharpExtensionMembersRequest")
            ?.GetMethod("CollectPossibleReceiverTypes", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, [typeof(IType), typeof(IPsiModule), typeof(HashSet<IType>)]);
        MethodInfo? referenceEquality = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.ReferenceEqualityOperator")
            ?.GetMethod("IsApplicable", Declared, [typeof(ISubstitution), typeof(IList<IExpressionType>), typeof(IPsiModule)]);
        MethodInfo? view = conversions?.GetMethod("ImplicitReferenceConversionExistImpl", Declared, [typeof(IType), typeof(IType)]);
        Type? inferenceState = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Resolve.OverloadResolution.OverloadResolutionEngine+TypeInferenceState");
        MethodInfo? inference = inferenceState?.GetMethod("LowerBoundInference", Declared, [typeof(IExpressionType), typeof(IType), typeof(bool)]);
        Type? constraints = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.CSharpTypeConstraintsVerifier");
        MethodInfo? typeArgument = constraints?.GetMethod("ValidateTypeArgument", Declared, [typeof(ITypeParameter), typeof(ISubstitution), typeof(IType), typeof(bool), typeof(bool)]);
        MethodInfo? constraint = constraints?.GetMethod("SatisfiesSuperTypeConstraint", Declared, [typeof(IType), typeof(IType), typeof(bool)]);
        Type? methodNames = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.Types.CSharpMethodGroupTypeUtil");
        MethodInfo? methodNameParameters = methodNames?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .SingleOrDefault(m => m.Name == "CheckArgumentTypes" && new[] { "targetFunction", "targetSubstitution", "sourceFunction", "sourceSubstitution", "context" }.All(p => m.GetParameters().Any(q => q.Name == p)));
        MethodInfo? methodNameReturn = methodNames?.GetMethod("CheckReturnType", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(IType), typeof(bool), typeof(IParametersOwner), typeof(ISubstitution), typeof(IPsiModule)]);
        _inferenceModule = inferenceState?.GetField("myModule", Declared);
        _constraintModule = constraints?.GetProperty("PsiModule", Declared);
        if (_inferenceModule is null || _constraintModule is null)
        {
            return "TypeInferenceState.myModule or CSharpTypeConstraintsVerifier.PsiModule";
        }

        _conversionModule = conversions?.GetField("myModule", Declared);
        if (_conversionModule is null || Known("ExplicitReference") is not { } explicitReference || Known("ImplicitReference") is not { } implicitReference)
        {
            return "CSharpTypeConversionRule.myModule or reference conversion";
        }

        _explicitReference = explicitReference;
        _implicitReference = implicitReference;

        MethodInfo? inheritedTypeParameter = csharp.GetType("JetBrains.ReSharper.Psi.CSharp.Impl.DeclaredElement.CSharpTypeParameterOfMethod")
            ?.GetMethod("FindInheritedTypeParameter", Declared, Type.EmptyTypes);
        MethodInfo? consume = typeof(DefaultHighlightingConsumer).GetMethod("ConsumeHighlighting", Declared, [typeof(HighlightingInfo)]);

        (string Name, MethodInfo? Method, Type Returns, string Patch)[] plan =
        [
            ("ClassLikeDeclarationBase.SuperTypes", superTypes, typeof(IEnumerable<IDeclaredType>), nameof(SuperTypesPostfix)),
            ("ClassPart.GetBaseClassType", classBase, typeof(IDeclaredType), nameof(BaseClassPostfix)),
            ("RecordPart.GetBaseClassType", recordBase, typeof(IDeclaredType), nameof(BaseClassPostfix)),
            ("ReferenceExpressionReference.GetQualifierWithTypeElement", qualifier, typeof(IQualifierWithTypeElement), nameof(QualifierPostfix)),
            ("ReferenceExpressionReference.GetCompletionSymbolTable", completion, typeof(ISymbolTable), nameof(CompletionPrefix)),
            ("ReferenceExpressionReference.GetCompletionSymbolTable", completion, typeof(ISymbolTable), nameof(CompletionPostfix)),
            ("ReferenceExpressionReference.GetCompletionSymbolTable", completion, typeof(ISymbolTable), nameof(CompletionFinalizer)),
            ("ElementAccessExpressionReference.GetQualifierType", indexerQualifier, typeof(IType), nameof(IndexerQualifierPostfix)),
            ("CSharpTypeConversionRule.ClassifyExplicitBuiltInOnlyConversion", cast, typeof(Conversion), nameof(CastPostfix)),
            ("CSharpTypeConversionRule.AnalyzeImplicitUnionConversions", unionConversion, typeof(Conversion), nameof(UnionConversionPostfix)),
            ("CSharpTypeConversionRule.ClassifyImplicitExtensionMethodThisArgumentConversion", receiver, typeof(Conversion), nameof(ReceiverPostfix)),
            ("CSharpTypeConversionRule.ImplicitReferenceConversionExistImpl", view, typeof(bool), nameof(ViewPostfix)),
            ("TypeInferenceState.LowerBoundInference", inference, typeof(bool), nameof(InferencePostfix)),
            ("CSharpTypeConstraintsVerifier.ValidateTypeArgument", typeArgument, typeof(TypeArgumentValidationResult), nameof(TypeArgumentPrefix)),
            ("CSharpTypeConstraintsVerifier.ValidateTypeArgument", typeArgument, typeof(TypeArgumentValidationResult), nameof(TypeArgumentPostfix)),
            ("CSharpTypeConstraintsVerifier.SatisfiesSuperTypeConstraint", constraint, typeof(bool), nameof(ConstraintPostfix)),
            ("CSharpMethodGroupTypeUtil.CheckArgumentTypes", methodNameParameters, typeof(bool), nameof(MethodNameParametersPostfix)),
            ("CSharpMethodGroupTypeUtil.CheckReturnType", methodNameReturn, typeof(bool), nameof(MethodNameReturnPostfix)),
            ("CSharpExtensionMembersRequest.CollectPossibleReceiverTypes", receiverTypes, typeof(void), nameof(ReceiverTypesPostfix)),
            ("ReferenceEqualityOperator.IsApplicable", referenceEquality, typeof(bool), nameof(ReferenceEqualityPostfix)),
            ("CSharpTypeParameterOfMethod.FindInheritedTypeParameter", inheritedTypeParameter, typeof(DeclaredElementInstance<ITypeParameter>), nameof(InheritedTypeParameterPostfix)),
            ("DefaultHighlightingConsumer.ConsumeHighlighting", consume, typeof(void), nameof(ConsumePrefix)),
        ];
        foreach (var step in plan)
        {
            if (step.Method?.ReturnType != step.Returns)
            {
                return step.Name;
            }
        }

        foreach (var step in plan)
        {
            var patch = new HarmonyMethod(typeof(EnginePatches).GetMethod(step.Patch, BindingFlags.NonPublic | BindingFlags.Static));
            harmony.Patch(
                step.Method,
                prefix: step.Patch.EndsWith("Prefix", StringComparison.Ordinal) ? patch : null,
                postfix: step.Patch.EndsWith("Postfix", StringComparison.Ordinal) ? patch : null,
                finalizer: step.Patch.EndsWith("Finalizer", StringComparison.Ordinal) ? patch : null);
        }

        return null;

        static Conversion? Known(string name) =>
            (typeof(Conversion).GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
                ?? typeof(Conversion).GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)) as Conversion?;
    }

    /// <summary>
    /// <c>class AmphibiousCar : Car, Boat, Engine</c>: the engine takes all three as base types and then finds no single
    /// base class. Leaves out the embedded ones, so that <c>Car</c> is the base class, as for the compiler. The members of
    /// the others come from the generated part of the type.
    /// </summary>
    private static void SuperTypesPostfix(object __instance, ref IEnumerable<IDeclaredType> __result)
    {
        try
        {
            if (__instance is not (IClassDeclaration or IStructDeclaration or IRecordDeclaration))
            {
                return;
            }

            IDeclaredType[] types = __result.ToArray();
            bool isStruct = __instance is IStructDeclaration or IRecordDeclaration { IsStruct: true };
            bool[]? embedded = types.Length == 0 ? null : BaseList.FindEmbedded(types.Select(t => t.GetTypeElement()).ToArray(), isStruct);
            if (embedded is not null && Package.IsUsedBy(((ITreeNode)__instance).GetPsiModule()))
            {
                __result = types.Where((_, i) => !embedded[i]).ToArray();
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary><c>class Seahorse : IThing, Horse</c>: Rider looks for the base class only in the first place.</summary>
    private static void BaseClassPostfix(object __instance, ref IDeclaredType? __result)
    {
        try
        {
            // The common case first: one name or none.
            if (__instance is TypePart { ExtendsListShortNames.Length: > 1, TypeElement: IClass owner } and ClassLikeTypeElement.IClassLikePart part
                && (__result?.GetTypeElement() is not IClass found || found.IsObjectClass())
                && BaseList.FindBaseClass(part.GetSuperTypes()) is { } baseClass
                && Package.IsUsedBy(owner.Module))
            {
                __result = baseClass;
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary><c>base.WriteLine(…)</c> in a type that overrides <c>WriteLine</c> of an embedded base.</summary>
    private static void QualifierPostfix(object __instance, ref IQualifierWithTypeElement? __result)
    {
        try
        {
            if (__result is not null && !_completing
                && (__instance as IReference)?.GetTreeNode() is IReferenceExpression { QualifierExpression: IBaseExpression } access
                && EmbeddedOverrides.FindBase(access, access.NameIdentifier?.Name) is { } embedded)
            {
                __result = new EmbeddedBaseQualifier(embedded, access.GetPsiModule());
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary>Whether this thread is making a completion list. What is typed so far may be the name of a member, but isn't meant to be one yet.</summary>
    [ThreadStatic]
    private static bool _completing;

    private static void CompletionPrefix() => _completing = true;

    private static void CompletionFinalizer() => _completing = false;

    /// <summary>The list after <c>base.</c>: the members of embedded bases that the class overrides, next to those of the real base class.</summary>
    private static void CompletionPostfix(object __instance, ref ISymbolTable __result)
    {
        try
        {
            if ((__instance as IReference)?.GetTreeNode() is IReferenceExpression { QualifierExpression: IBaseExpression } access
                && EmbeddedOverrides.FindCallable(access).ToList() is { Count: > 0 } members)
            {
                var embedded = new SymbolTable(access.GetPsiServices(), null);
                foreach (OverridableMemberInstance member in members)
                {
                    embedded.AddSymbol(member.Member, member.Substitution, 1);
                }

                __result = __result.Merge(embedded);
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary><c>base[key]</c> in a type that overrides the indexer of an embedded base.</summary>
    private static void IndexerQualifierPostfix(object __instance, ref IType? __result)
    {
        try
        {
            if ((__instance as IReference)?.GetTreeNode() is IElementAccessExpression { Operand: IBaseExpression } access
                && EmbeddedOverrides.FindBase(access, memberName: null) is { } embedded)
            {
                __result = embedded;
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    private static FieldInfo? _conversionModule;
    private static Conversion _explicitReference;
    private static Conversion _implicitReference;

    /// <summary>
    /// A base doesn't convert implicitly to a type that inherits it, although that type is a union. The compiler extension has
    /// the same rule, and explains it.
    /// </summary>
    private static void UnionConversionPostfix(object __instance, IType? from, IType to, ref Conversion __result)
    {
        try
        {
            if (__result.Kind != ConversionKind.NoConversion && from is not null
                && _conversionModule!.GetValue(__instance) is IPsiModule module
                && TypeRelations.MayEmbed(to, from, module))
            {
                __result = Conversion.NoConversion;
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary>
    /// <c>(AmphibiousTruck)boat</c>, where <c>AmphibiousTruck : AmphibiousCar</c>, or <c>(Car)boat</c>. The compiler extension
    /// has the same rule, and explains it.
    /// </summary>
    private static void CastPostfix(object __instance, IType from, IType to, bool fallbackToImplicitIfAmbiguous, ref Conversion __result)
    {
        try
        {
            if (!fallbackToImplicitIfAmbiguous && !__result.IsValid
                && _conversionModule!.GetValue(__instance) is IPsiModule module
                && (TypeRelations.CanCast(from, to, module)
                    || TypeRelations.HasView(to, from, (ITypeConversionRule)__instance) && Package.HasGenerics(module))) // (AmphibiousCar[])boats
            {
                __result = _explicitReference;
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary>
    /// <c>amphibian.Moor()</c>, where <c>static void Moor(this Boat boat)</c>. Rider generates no code, so the kind of conversion
    /// only has to be one that it accepts here. The name of such a method, as in <c>Action moor = amphibian.Moor</c>, needs the weaver.
    /// </summary>
    private static void ReceiverPostfix(object __instance, IExpressionType? fromExpressionType, IType? to, bool isMethodGroupConversion, ref Conversion __result)
    {
        try
        {
            if (!__result.IsValid
                && fromExpressionType?.ToIType() is { } from && to is not null
                && _conversionModule!.GetValue(__instance) is IPsiModule module
                && TypeRelations.HasBase(from, to, module)
                && (!isMethodGroupConversion || to.IsReferenceType() && Package.HasGenerics(module)))
            {
                __result = _implicitReference;
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    // ------------------------------------------------------------------ generic code

    private static FieldInfo? _inferenceModule;
    private static PropertyInfo? _constraintModule;

    /// <summary>
    /// <c>Launch(toolBox)</c>, where <c>void Launch&lt;T&gt;(Crate&lt;T&gt; crate)</c> and <c>class ToolBox : Car, Crate&lt;int&gt;</c>:
    /// tries again with the base that fits.
    /// </summary>
    private static void InferencePostfix(MethodBase __originalMethod, object __instance, IExpressionType expressionType, IType parameterType, bool subtypingOk, ref bool __result)
    {
        try
        {
            if (!__result
                && (parameterType as IDeclaredType)?.GetTypeElement() is (IClass or IStruct) and { TypeParameters.Count: > 0 } definition
                && _inferenceModule!.GetValue(__instance) is IPsiModule module && Package.IsUsedBy(module)
                && TypeRelations.OnlyBase(expressionType.ToIType(), definition) is { } found)
            {
                __result = (bool)__originalMethod.Invoke(__instance, BindingFlags.DoNotWrapExceptions, null, [found, parameterType, subtypingOk], null)!;
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary>
    /// <c>IEnumerable&lt;Boat&gt; boats = fleet</c>, where <c>fleet</c> is a <c>List&lt;AmphibiousCar&gt;</c>. The compiler
    /// extension has the same rule, and explains it.
    /// </summary>
    private static void ViewPostfix(object __instance, IType from, IType to, ref bool __result)
    {
        try
        {
            if (!__result && TypeRelations.HasView(from, to, (ITypeConversionRule)__instance)
                && Package.HasGenerics(_conversionModule!.GetValue(__instance) as IPsiModule))
            {
                __result = true;
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary>The type parameter whose constraints are being checked: they only give way if its method or type can adapt.</summary>
    [ThreadStatic]
    private static ITypeParameter? _constrained;

    private static void TypeArgumentPrefix(ITypeParameter typeParameter, out ITypeParameter? __state) => (__state, _constrained) = (_constrained, typeParameter);

    private static void TypeArgumentPostfix(ITypeParameter? __state) => _constrained = __state;

    /// <summary>
    /// <c>Repair(amphibian)</c>, where <c>void Repair&lt;T&gt;(T boat) where T : Boat</c>: in this project, or a library that the
    /// weaver has been through.
    /// </summary>
    private static void ConstraintPostfix(object __instance, IType typeArgument, IType superType, ref bool __result)
    {
        try
        {
            if (!__result && _constrained is { } parameter
                && _constraintModule!.GetValue(__instance) is IPsiModule module && Package.HasGenerics(module)
                && TypeRelations.Embeds(typeArgument, superType)
                && (Equals(parameter.Module, module) || Package.HasGenerics(parameter.Module)))
            {
                __result = true;
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary><c>amphibians.ForEach(Moor)</c>, where <c>void Moor(Boat boat)</c>. The compiler extension has the same rule, and explains it.</summary>
    private static void MethodNameParametersPostfix(
        IParametersOwner targetFunction, ISubstitution targetSubstitution, IParametersOwner sourceFunction, ISubstitution sourceSubstitution, IPsiModule context, ref bool __result)
    {
        try
        {
            if (__result || !Package.HasGenerics(context))
            {
                return;
            }

            // The first parameter of an extension method has the object before the dot.
            IList<IParameter> given = targetFunction.Parameters, taken = sourceFunction.Parameters;
            int receivers = taken.Count - given.Count;
            __result = (receivers == 0 || receivers == 1 && sourceFunction is IMethod { IsExtensionMethod: true })
                && given.Zip(taken.Skip(receivers), (from, to) =>
                    from.Kind == to.Kind && Converts(targetSubstitution[from.Type], sourceSubstitution[to.Type], from.Kind != ParameterKind.VALUE, context)).All(c => c);
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary><c>Func&lt;Boat&gt; make = Make</c>, where <c>AmphibiousCar Make()</c>.</summary>
    private static void MethodNameReturnPostfix(IType targetReturnType, bool isReturnByReference, IParametersOwner method, ISubstitution substitution, IPsiModule context, ref bool __result)
    {
        try
        {
            __result = __result || !isReturnByReference && Package.HasGenerics(context) && Converts(substitution[method.ReturnType], targetReturnType, isReference: false, context);
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    private static bool Converts(IType from, IType to, bool isReference, IPsiModule module) =>
        TypeEqualityComparer.Default.Equals(from, to)
        || !isReference && (module.GetTypeConversionRule().ImplicitReferenceConversionExist(from, to) || TypeRelations.Embeds(from, to));

    // ------------------------------------------------------------------ operators, extension methods, overrides, errors

    /// <summary>
    /// <c>amphibian == boat</c>: C# compares two objects when one of their types can be cast to the other, but Rider looks
    /// for that cast without <see cref="CastPostfix"/>.
    /// </summary>
    private static void ReferenceEqualityPostfix(IList<IExpressionType> argumentTypes, IPsiModule module, ref bool __result)
    {
        try
        {
            if (!__result && argumentTypes is [{ } left, { } right])
            {
                __result = TypeRelations.CanCast(left.ToIType(), right.ToIType(), module)
                    || TypeRelations.CanCast(right.ToIType(), left.ToIType(), module);
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary>The types whose extension methods Rider considers for an object: the embedded bases too.</summary>
    private static void ReceiverTypesPostfix(IType type, IPsiModule? forModule, HashSet<IType> consumer)
    {
        try
        {
            if (forModule is not null)
            {
                consumer.UnionWith(TypeRelations.EmbeddedBasesAndAncestors(type, forModule));
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary>
    /// <c>override void Moor&lt;T&gt;(T boat)</c> has the constraints of the method that it overrides. All that Rider asks about
    /// them starts here. For a member of an embedded base, it finds nothing to override.
    /// </summary>
    private static void InheritedTypeParameterPostfix(object __instance, ref DeclaredElementInstance<ITypeParameter>? __result)
    {
        try
        {
            if (__instance is ITypeParameter { OwnerFunction: IMethod { IsOverride: true } method } parameter
                && (__result is null || Equals(__result.Element, parameter)))
            {
                __result = EmbeddedOverrides.FindInherited(parameter, method) ?? __result;
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    /// <summary>Drops errors and warnings that are wrong with multiple inheritance.</summary>
    private static bool ConsumePrefix(HighlightingInfo highlightingInfo)
    {
        try
        {
            return !FalseErrors.Contains(highlightingInfo.Highlighting);
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
            return true;
        }
    }
}
