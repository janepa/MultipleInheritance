using System;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.CompilerExtension;

/// <content>Casts, <c>==</c> and the receivers of extension methods.</content>
internal static partial class Patches
{
    private static MethodInfo _implicitConversion = null!;
    private static Type _useSiteInfo = null!;
    private static FieldInfo _conversionsBinder = null!;
    private static Conversion _explicitReference;
    private static Conversion _implicitReference;
    private static MethodInfo _unionConversion = null!;
    private static Conversion _noConversion;

    private static Patch[] ConversionPatches()
    {
        Type conversions = CSharpType("ConversionsBase");
        _implicitConversion = Method(conversions, "ClassifyImplicitConversionFromType");
        _useSiteInfo = _implicitConversion.GetParameters().LastOrDefault()?.ParameterType is { IsByRef: true } useSiteInfo
            ? useSiteInfo.GetElementType()!
            : throw Missing("useSiteInfo of ConversionsBase.ClassifyImplicitConversionFromType");
        _unionConversion = Method(conversions, "AnalyzeImplicitUnionConversions");
        _conversionsBinder = Field(CSharpType("Conversions"), "_binder");
        _explicitReference = (Conversion)StaticValue(typeof(Conversion), "ExplicitReference");
        _implicitReference = (Conversion)StaticValue(typeof(Conversion), "ImplicitReference");
        _noConversion = (Conversion)StaticValue(typeof(Conversion), "NoConversion");
        return
        [
            // Casts between types that only an object with several bases has in common (CS0030).
            Postfix(Method(conversions, "ClassifyExplicitBuiltInOnlyConversion"), nameof(CastPostfix)),

            // Extension methods of embedded bases.
            Postfix(Method(conversions, "ClassifyImplicitExtensionMethodThisArgConversion"), nameof(ReceiverPostfix)),
            Postfix(Method(conversions, "IsValidExtensionMethodThisArgConversion"), nameof(ValidReceiverPostfix)),

            // '==' between such types.
            Postfix(Method(CSharpType("BuiltInOperators"), "IsValidObjectEquality"), nameof(ObjectEqualityPostfix)),

            // A base doesn't convert implicitly to a type that inherits it.
            Postfix(_unionConversion, nameof(UnionConversionPostfix)),
        ];
    }

    /// <summary>Set while <see cref="CastPostfix"/> asks for the conversion that <see cref="UnionConversionPostfix"/> hides.</summary>
    [ThreadStatic]
    private static bool _forCast;

    /// <summary>
    /// The generator makes a type a C# union of its bases, and a union converts implicitly from each of its case types.
    /// Between classes that is a downcast, which needs a cast. Without this, C# also counts the conversion where nobody
    /// asked for it: <c>flag ? amphibian : boat</c> has no type then, because each converts to the other, and an overload that
    /// takes an AmphibiousCar wins over the one that takes the Boat passed in. Where the extension is off, MI0008 reports
    /// the assignments.
    /// </summary>
    private static void UnionConversionPostfix(object __instance, object? source, object target, ref Conversion __result)
    {
        if (_forCast || !__result.IsUnion || source is null)
        {
            return;
        }

        try
        {
            if (PublicSymbol(source) is INamedTypeSymbol from
                && PublicSymbol(target) is INamedTypeSymbol to
                && TypeRelations.IsDowncast(from, to)
                && IsEnabledFor(__instance, target))
            {
                __result = _noConversion;
            }
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            // never break the compiler: MI0008 reports it
        }
    }

    private static Conversion UnionConversion(object conversions, object source, object destination)
    {
        _forCast = true;
        try
        {
            return (Conversion)_unionConversion.Invoke(conversions, [null, source, destination, Activator.CreateInstance(_useSiteInfo)])!;
        }
        finally
        {
            _forCast = false;
        }
    }

    /// <summary>
    /// <c>(AmphibiousTruck)boat</c>, where <c>AmphibiousTruck : AmphibiousCar</c>, or <c>(Car)boat</c>: C# knows no conversion
    /// (CS0030), but the object the boat belongs to can be one. It becomes a cast between classes, which the IL weaver
    /// has the runtime do. Casts to a type that embeds the base itself have a conversion in the generated code.
    /// </summary>
    private static void CastPostfix(object __instance, object source, object destination, bool forCast, ref Conversion __result)
    {
        if (__result.Exists)
        {
            return;
        }

        try
        {
            if (PublicSymbol(source) is INamedTypeSymbol { IsReferenceType: true, SpecialType: not SpecialType.System_Object }
                && PublicSymbol(destination) is INamedTypeSymbol { IsReferenceType: true }
                && Related(source, destination, CompiledBy(__instance)))
            {
                // The cast that the generated code has. Without one written, it only tells C# that a cast would do (CS0266),
                // or that 'foreach (AmphibiousCar car in boats)' can. An expression tree can only have a cast between classes.
                Conversion union = UnionConversion(__instance, source, destination);
                if (union.Exists)
                {
                    bool inExpressionTree = _conversionsBinder.DeclaringType!.IsInstanceOfType(__instance) && InExpressionTree(_conversionsBinder.GetValue(__instance));
                    __result = forCast && !inExpressionTree ? union : _explicitReference;
                }
                else if (forCast && !ImplicitConversion(__instance, source, destination).Exists)
                {
                    __result = _explicitReference;
                }
            }
            else if (HasView(__instance, destination, source))
            {
                __result = _explicitReference; // (AmphibiousCar[])boats, the way back from a view
            }
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            // never break the compiler: the error stays
        }
    }

    /// <summary>
    /// <c>amphibian == boat</c>: C# compares two objects when one of their types can be cast to the other. The rewriter has
    /// them compared as whole objects, because the boat is another object than the one that embeds it. Two records with the
    /// same base can be compared too, with the operator of that base. Records of different types are never equal.
    /// </summary>
    /// <param name="__0">The compiler's <c>Conversions</c>.</param>
    private static void ObjectEqualityPostfix(object? __0, object? leftType, object? rightType, ref bool __result)
    {
        if (__result || leftType is null || rightType is null)
        {
            return;
        }

        try
        {
            __result = PublicSymbol(leftType) is ITypeSymbol { IsReferenceType: true } left
                && PublicSymbol(rightType) is ITypeSymbol { IsReferenceType: true } right
                && (Related(leftType, rightType, CompiledBy(__0))
                    || left is INamedTypeSymbol a && right is INamedTypeSymbol b && TypeRelations.ShareRecord(a, b)
                        && (CompiledBy(__0) ?? Last) is { } compilation && CompilerExtension.IsEnabled(compilation));
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            // never break the compiler: the error stays
        }
    }

    /// <summary>
    /// <c>amphibian.Moor()</c>, where <c>static void Moor(this Boat boat)</c>: for the receiver of an extension method, C# only
    /// accepts conversions that keep the object. This adds the generated one from a type to its embedded base. For the name of
    /// such a method, as in <c>Action moor = amphibian.Moor</c>, the compiler generates no conversion: the weaver adds it.
    /// </summary>
    private static void ReceiverPostfix(object __instance, object? sourceType, object destination, bool isMethodGroupConversion, ref Conversion __result)
    {
        if (__result.Exists || sourceType is null)
        {
            return;
        }

        try
        {
            if (isMethodGroupConversion && !(_conversionsCompilation.GetValue(__instance) is CSharpCompilation current && CompilerExtension.HasGenerics(current)))
            {
                return;
            }

            // 'fleet.Sail()', where 'static void Sail(this IEnumerable<Boat> boats)'.
            if (HasView(__instance, sourceType, destination))
            {
                __result = _implicitReference;
                return;
            }

            if (PublicSymbol(sourceType) is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } source
                && PublicSymbol(destination) is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } target
                && TypeRelations.Inherits(source, target)
                && IsEnabledFor(__instance, sourceType)
                && ImplicitConversion(__instance, sourceType, destination) is { IsUserDefined: true } conversion
                && !(isMethodGroupConversion && target.IsValueType))
            {
                __result = isMethodGroupConversion ? _implicitReference : conversion;
            }
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            // never break the compiler: the extension method stays unavailable
        }
    }

    /// <summary>Only <see cref="ReceiverPostfix"/> comes up with a conversion operator here.</summary>
    private static void ValidReceiverPostfix(Conversion conversion, ref bool __result) => __result |= conversion is { IsUserDefined: true, IsImplicit: true };

    private static Conversion ImplicitConversion(object conversions, object source, object destination) =>
        (Conversion)_implicitConversion.Invoke(conversions, [source, destination, Activator.CreateInstance(_useSiteInfo)])!;

    private static bool HasView(object conversions, object source, object destination) =>
        PublicSymbol(destination) is INamedTypeSymbol { IsGenericType: true, TypeKind: TypeKind.Interface or TypeKind.Delegate } to
        && PublicSymbol(source) is ITypeSymbol from
        && _conversionsCompilation.GetValue(conversions) is CSharpCompilation compilation && CompilerExtension.HasGenerics(compilation)
        && TypeRelations.HasView(from, to);
}
