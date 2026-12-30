using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.CompilerExtension;

/// <content>Generic code, and the names of methods as delegates.</content>
internal static partial class Patches
{
    private static MethodInfo _exactInference = null!;
    private static FieldInfo _inferrerCompilation = null!;
    private static FieldInfo _constraintCompilation = null!;
    private static PropertyInfo _annotatedType = null!;

    private static Patch[] GenericCodePatches()
    {
        Type binder = CSharpType("Binder");
        Type inferrer = CSharpType("MethodTypeInferrer");
        _exactInference = Method(inferrer, "ExactTypeArgumentInference");
        if (_exactInference.GetParameters().Length != 3)
        {
            throw new MissingMemberException("'MethodTypeInferrer.ExactTypeArgumentInference' has other parameters");
        }

        _inferrerCompilation = Field(inferrer, "_compilation");
        MethodInfo checkConstraint = Method(CSharpType("Symbols.ConstraintsHelper"), "CheckConstraintType");
        _constraintCompilation = Field(Parameter(checkConstraint, "args").ParameterType.GetElementType() ?? throw Missing("args of ConstraintsHelper.CheckConstraintType"), "CurrentCompilation");
        _annotatedType = Property(CSharpType("Symbols.TypeWithAnnotations"), "Type");

        MethodInfo resolveGroup = Method(binder, "ResolveMethodGroupInternal");
        _overloadResult = Field(resolveGroup.ReturnType, "OverloadResolutionResult");
        _overloadSucceeded = Property(_overloadResult.FieldType, "Succeeded");
        _validResult = Property(_overloadResult.FieldType, "ValidResult");
        _overloadMember = Property(_validResult.PropertyType, "Member");
        _returnTypeIndex = Parameter(resolveGroup, "returnType").Position;
        return
        [
            // Generic code accepts a type for its embedded bases: finding T, 'where T : Boat', and a List<AmphibiousCar> as an
            // IEnumerable<Boat>.
            Postfix(Method(inferrer, "LowerBoundClassInference"), nameof(InferencePostfix)),
            Prefix(checkConstraint, nameof(ConstraintPrefix)),
            Postfix(Method(CSharpType("ConversionsBase"), "ClassifyImplicitBuiltInConversionSlow"), nameof(ViewPostfix)),

            // The name of a method as a delegate, 'amphibians.ForEach(Moor)': one that takes a Boat can be an
            // Action<AmphibiousCar> (CS0123, CS0407).
            Prefix(Method(binder, "MethodIsCompatibleWithDelegateOrFunctionPointer"), nameof(MethodNamePrefix)),
            Postfix(resolveGroup, nameof(MethodGroupPostfix)),
        ];
    }

    /// <summary>
    /// <c>Launch(toolBox)</c>, where <c>void Launch&lt;T&gt;(Crate&lt;T&gt; crate)</c> and <c>class ToolBox : Car, Crate&lt;int&gt;</c>:
    /// C# looks for <c>T</c> in the base classes, and this in the embedded ones.
    /// </summary>
    private static void InferencePostfix(object __instance, object source, object target, ref bool __result)
    {
        if (__result)
        {
            return;
        }

        try
        {
            if (_inferrerCompilation.GetValue(__instance) is CSharpCompilation compilation && CompilerExtension.IsEnabled(compilation)
                && PublicSymbol(source) is ITypeSymbol from
                && PublicSymbol(target) is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } to
                && TypeRelations.OnlyBase(from, to) is { } found)
            {
                _exactInference.Invoke(__instance, [_underlying.GetValue(found), target, Activator.CreateInstance(_useSiteInfo)]);
                __result = true;
            }
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            // never break the compiler: T stays unknown
        }
    }

    /// <summary>The constraints that this thread is checking, by the declarations of the type argument and the constraint.</summary>
    [ThreadStatic]
    private static HashSet<(ISymbol Argument, ISymbol Constraint)>? _checkedConstraints;

    /// <summary>
    /// <c>Repair(amphibian)</c>, where <c>void Repair&lt;T&gt;(T boat) where T : Boat</c>. .NET checks the constraint too, so this is
    /// only for generic code that gets a version for embedded bases from the weaver: in this project or a library that is
    /// woven. False skips the check.
    /// </summary>
    private static bool ConstraintPrefix(object containingSymbol, object args, object typeArgument, object constraintType)
    {
        (ISymbol, ISymbol)? check = null;
        try
        {
            if (_constraintCompilation.GetValue(args) is not CSharpCompilation compilation || !CompilerExtension.HasGenerics(compilation)
                || PublicSymbol(_annotatedType.GetValue(constraintType)) is not INamedTypeSymbol { TypeKind: TypeKind.Class } constraint
                || PublicSymbol(_annotatedType.GetValue(typeArgument)) is not ITypeSymbol argument)
            {
                return true;
            }

            // 'class Leaf : Car, Node<Leaf>', where 'Node<T> where T : Node<T>', asks again while its bases are read. The first check decides.
            _checkedConstraints ??= [];
            if (!_checkedConstraints.Add((argument.OriginalDefinition, constraint.OriginalDefinition)))
            {
                return false;
            }

            check = (argument.OriginalDefinition, constraint.OriginalDefinition);
            return !(TypeRelations.OnlyEmbeds(argument, constraint)
                && (_declaringCompilation.GetValue(containingSymbol) is CSharpCompilation declaring
                    ? CompilerExtension.HasGenerics(declaring)
                    : PublicSymbol(containingSymbol) is ISymbol { ContainingAssembly: { } library } && CompilerExtension.HasGenerics(library)));
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            return true; // never break the compiler: the error stays
        }
        finally
        {
            if (check is { } done)
            {
                _checkedConstraints!.Remove(done);
            }
        }
    }

    /// <summary>
    /// <c>IEnumerable&lt;Boat&gt; boats = fleet</c>, where <c>fleet</c> is a <c>List&lt;AmphibiousCar&gt;</c>. For the compiler this is
    /// one more variant conversion, for which it generates no code. The weaver adds the cast that makes a view of the list.
    /// </summary>
    private static void ViewPostfix(object __instance, object? source, object destination, ref Conversion __result)
    {
        if (__result.Exists || source is null)
        {
            return;
        }

        try
        {
            if (HasView(__instance, source, destination))
            {
                __result = _implicitReference;
            }
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            // never break the compiler: the error stays
        }
    }

    private static FieldInfo _overloadResult = null!;
    private static PropertyInfo _overloadSucceeded = null!;
    private static PropertyInfo _validResult = null!;
    private static PropertyInfo _overloadMember = null!;
    private static int _returnTypeIndex;

    /// <summary>
    /// <c>amphibians.ForEach(Moor)</c>, where <c>void Moor(Boat boat)</c>: C# only takes a method whose parameters are the same
    /// object. The weaver puts a method in between that converts them.
    /// </summary>
    private static bool MethodNamePrefix(object __instance, bool isExtensionMethod, object method, object delegateType, ref bool __result)
    {
        try
        {
            if (PublicSymbol(delegateType) is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke }
                || PublicSymbol(method) is not IMethodSymbol named
                || _binderCompilation.GetValue(__instance) is not CSharpCompilation compilation || !CompilerExtension.HasGenerics(compilation))
            {
                return true;
            }

            // The receiver of an extension method was checked before.
            ImmutableArray<IParameterSymbol> parameters = isExtensionMethod ? named.Parameters.RemoveAt(0) : named.Parameters;
            if (parameters.Length != invoke.Parameters.Length || named.RefKind != invoke.RefKind || named.ReturnsVoid != invoke.ReturnsVoid)
            {
                return true;
            }

            List<bool?> converts = [named.ReturnsVoid ? false : Converts(compilation, named.ReturnType, invoke.ReturnType, named.RefKind)];
            converts.AddRange(parameters.Zip(invoke.Parameters, (parameter, given) =>
                parameter.RefKind == given.RefKind ? Converts(compilation, given.Type, parameter.Type, parameter.RefKind) : null));
            if (!converts.Contains(null) && converts.Contains(true))
            {
                __result = true;
            }

            return !__result;
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            return true; // never break the compiler: the error stays
        }
    }

    /// <summary>
    /// <c>Func&lt;Boat&gt; make = Make</c>, where <c>AmphibiousCar Make()</c>: C# leaves out the methods with another return type
    /// before it looks for the best one. If that leaves none, this looks again among all of them. The methods that do the
    /// work are too small for a patch: the SDK's compiler has them inlined.
    /// </summary>
    private static void MethodGroupPostfix(object __instance, MethodBase __originalMethod, object?[] __args, object? returnType, ref object __result)
    {
        try
        {
            if (returnType is null || Found(__result) is not null || PublicSymbol(returnType) is not ITypeSymbol wanted
                || _binderCompilation.GetValue(__instance) is not CSharpCompilation compilation || !CompilerExtension.HasGenerics(compilation))
            {
                return;
            }

            object?[] arguments = [.. __args];
            arguments[_returnTypeIndex] = null;
            if (__originalMethod.Invoke(__instance, arguments) is { } resolution && Found(resolution) is { } method
                && Converts(compilation, method.ReturnType, wanted, method.RefKind) == true)
            {
                __result = resolution;
            }
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            // never break the compiler: the error stays
        }

        static IMethodSymbol? Found(object resolution) =>
            _overloadResult.GetValue(resolution) is { } result && _overloadSucceeded.GetValue(result) is true
                ? PublicSymbol(_overloadMember.GetValue(_validResult.GetValue(result))) as IMethodSymbol
                : null;
    }

    /// <summary>Whether one type can be the other: false if it is in C# itself, true if only by its embedded bases, null if it can't.</summary>
    private static bool? Converts(CSharpCompilation compilation, ITypeSymbol source, ITypeSymbol destination, RefKind refKind)
    {
        if (refKind == RefKind.None && destination is INamedTypeSymbol target
            && (TypeRelations.OnlyEmbeds(source, target) || TypeRelations.HasView(source, target)))
        {
            return true;
        }

        Conversion conversion = compilation.ClassifyConversion(source, destination);
        return conversion.IsIdentity || refKind == RefKind.None && conversion is { IsImplicit: true, IsReference: true } ? false : null;
    }
}
