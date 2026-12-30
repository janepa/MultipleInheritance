using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.CompilerExtension;

/// <content>The base list: <c>class AmphibiousCar : Car, Boat, Engine</c>.</content>
internal static partial class Patches
{
    private static FieldInfo _bindingBag = null!;
    private static MethodInfo _toReadOnly = null!;
    private static MethodInfo _clear = null!;
    private static MethodInfo _add = null!;
    private static PropertyInfo _arguments = null!;
    private static FieldInfo _diagnosticInfo = null!;
    private static Type _lazyInfo = null!;

    private static Patch[] BaseListPatches()
    {
        MethodInfo declaredBases = Method(CSharpType("Symbols.SourceNamedTypeSymbol"), "MakeOneDeclaredBases");
        _bindingBag = Field(Parameter(declaredBases, "diagnostics").ParameterType, "DiagnosticBag");
        Type bag = CommonType("DiagnosticBag");
        _toReadOnly = bag.GetMethods(Instance)
            .FirstOrDefault(m => m.Name == "ToReadOnly" && !m.IsGenericMethodDefinition && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(bool))
            ?? throw Missing("DiagnosticBag.ToReadOnly(Boolean)");
        _clear = Overload(bag, "Clear", []);
        _add = Overload(bag, "Add", [typeof(Diagnostic)]);
        _arguments = Property(typeof(Diagnostic), "Arguments");
        _diagnosticInfo = Field(CommonType("DiagnosticWithInfo"), "_info");
        _lazyInfo = CSharpType("LazyDiagnosticInfo");
        return [PrefixAndPostfix(declaredBases, nameof(CountDiagnostics), nameof(BasesPostfix))];
    }

    /// <summary>What C# reports for a second class, or a struct, in a base list.</summary>
    private static readonly HashSet<string> BaseListErrors =
    [
        "CS1721", // cannot have multiple base classes
        "CS0527", // type in interface list is not an interface
        "CS1722", // base class must come before any interfaces
        "CS0509", // cannot derive from sealed type (a struct; a sealed class stays an error)
    ];

    /// <summary>Before the compiler adds its errors, so that the postfix knows which ones are new.</summary>
    private static void CountDiagnostics(object? diagnostics, out int __state) =>
        __state = Bag(diagnostics) is { } bag ? Diagnostics(bag).Length : -1;

    /// <summary>
    /// Removes the errors for classes and structs in the base list that multiple inheritance embeds:
    /// <c>class AmphibiousCar : Car, Boat, Engine</c>. C# keeps the first class as the real base and drops the
    /// others; the generator embeds them. Sealed classes, static classes, ref structs and so on keep their error.
    /// </summary>
    private static void BasesPostfix(object __instance, object? diagnostics, int __state)
    {
        try
        {
            if (__state < 0 || Bag(diagnostics) is not { } bag
                || PublicSymbol(__instance) is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } target
                || _declaringCompilation.GetValue(__instance) is not CSharpCompilation compilation
                || compilation.GetTypeByMetadataName(SharedNames.InheritsAttribute) is null
                || !CompilerExtension.IsEnabled(compilation))
            {
                return;
            }

            RemoveErrors(bag, __state, d => IsEmbeddedBaseError(d, target));
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            // never break the compiler: the errors stay
        }
    }

    /// <summary>Removes the errors that multiple inheritance makes wrong from the bag, except for its first <paramref name="start"/> diagnostics.</summary>
    private static void RemoveErrors(object bag, int start, Func<Diagnostic, bool> isWrong)
    {
        ImmutableArray<Diagnostic> all = Diagnostics(bag);
        if (!all.Skip(start).Any(isWrong))
        {
            return;
        }

        _clear.Invoke(bag, null);
        for (int i = 0; i < all.Length; i++)
        {
            if (i < start || !isWrong(all[i]))
            {
                _add.Invoke(bag, [all[i]]);
            }
        }
    }

    private static bool IsEmbeddedBaseError(Diagnostic diagnostic, INamedTypeSymbol target) =>
        !IsLazy(diagnostic) && BaseListErrors.Contains(diagnostic.Id) && Offending(diagnostic)?.IsEmbeddableIn(target) == true && !NamesTheBaseClassAgain(diagnostic);

    /// <summary><c>class AmphibiousCar : Car, Car</c>: the second one adds nothing, so C#'s error stays (CS1721: class, base class, second class).</summary>
    private static bool NamesTheBaseClassAgain(Diagnostic diagnostic) =>
        diagnostic.Id == "CS1721"
        && _arguments.GetValue(diagnostic) is IReadOnlyList<object?> { Count: 3 } args
        && AsSymbol(args[1]) is { } baseClass
        && baseClass.IsSameAs(AsSymbol(args[2]));

    private static ISymbol? AsSymbol(object? argument) =>
        argument as ISymbol ?? (argument is not null && _publicSymbol.DeclaringType!.IsInstanceOfType(argument) ? PublicSymbol(argument) as ISymbol : null);

    /// <summary>
    /// A diagnostic resolved later (an obsolete check): resolving it now would look at attributes, which may need
    /// the base list being bound. The base-list errors are never lazy.
    /// </summary>
    private static bool IsLazy(Diagnostic diagnostic) =>
        _diagnosticInfo.DeclaringType!.IsInstanceOfType(diagnostic) && _lazyInfo.IsInstanceOfType(_diagnosticInfo.GetValue(diagnostic));

    private static object? Bag(object? diagnostics) => diagnostics is null ? null : _bindingBag.GetValue(diagnostics);

    private static ImmutableArray<Diagnostic> Diagnostics(object bag) => (ImmutableArray<Diagnostic>)_toReadOnly.Invoke(bag, [false])!;

    /// <summary>The base type an error is about: its last type argument.</summary>
    private static INamedTypeSymbol? Offending(Diagnostic diagnostic)
    {
        if (_arguments.GetValue(diagnostic) is not IReadOnlyList<object?> args)
        {
            return null;
        }

        for (int i = args.Count - 1; i >= 0; i--)
        {
            if (AsSymbol(args[i]) is INamedTypeSymbol type)
            {
                return type;
            }
        }

        return null;
    }
}
