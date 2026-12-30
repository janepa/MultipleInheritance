using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.CompilerExtension;

/// <summary>
/// The patched compiler internals (Roslyn 5.x). Most of them are checks that decide "a <c>T</c> can never be a
/// <c>U</c>", patched to answer "it can" for types multiple inheritance relates. Each of the other files of this class has
/// the patches for one topic, and a method such as <see cref="TypeTestPatches"/> that lists the patched methods.
/// The entry points of binding, decision-DAG building and lowering record which compilation is being
/// compiled, so the checks honour that compilation's opt-out.
/// </summary>
internal static partial class Patches
{
    private const string HarmonyId = "MultipleInheritance.CompilerExtension";
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    // The compiler's members that the patches use. All such fields, here and in the other files, have their value before the
    // first patch is applied, and nothing else reads them.
    private static PropertyInfo _publicSymbol = null!;
    private static PropertyInfo _declaringCompilation = null!;
    private static PropertyInfo _underlying = null!;
    private static Type _functionType = null!;

    /// <summary>
    /// Applies every patch, or none. Returns why not, or null on success. <paramref name="replace"/>: another
    /// build of this assembly patched the compiler before; its patches (same Harmony id) are removed first.
    /// </summary>
    public static string? Apply(bool replace = false)
    {
        Patch[] patches;
        try
        {
            // Finds everything that the patches need, before the first one is applied.
            _publicSymbol = Property(CSharpType("Symbol"), "ISymbol");
            _declaringCompilation = Property(CSharpType("Symbol"), "DeclaringCompilation");
            _functionType = CSharpType("Symbols.FunctionTypeSymbol");
            _underlying = Property(CSharpType("Symbols.PublicModel.Symbol"), "UnderlyingSymbol");
            patches = [.. ContextPatches(), .. TypeTestPatches(), .. ConversionPatches(), .. GenericCodePatches(), .. BaseListPatches(), .. OverridePatches()];
        }
        catch (MissingMemberException e)
        {
            return e.Message;
        }

        var harmony = new Harmony(HarmonyId);
        if (replace)
        {
            // Harmony keeps its patch state per process, shared by every copy of Harmony, so this also
            // removes patches made through another build's copy. Were it to miss some, those would only add
            // their own, older rules to these: each patch can only widen what the compiler accepts.
            harmony.UnpatchAll(HarmonyId);
        }

        try
        {
            foreach (Patch patch in patches)
            {
                harmony.Patch(patch.Original, Wrap(patch.Prefix), Wrap(patch.Postfix), Wrap(patch.Transpiler), Wrap(patch.Finalizer));
            }
        }
        catch (Exception e)
        {
            harmony.UnpatchAll(HarmonyId);
            return $"{e.GetType().Name}: {e.Message}";
        }

        return null;

        static HarmonyMethod? Wrap(MethodInfo? patch) => patch is null ? null : new HarmonyMethod(patch);
    }

    /// <summary>The public form of one of the compiler's symbols. The type of a lambda or method group without a target has none.</summary>
    private static object? PublicSymbol(object? symbol) => symbol is null || _functionType.IsInstanceOfType(symbol) ? null : _publicSymbol.GetValue(symbol);

    /// <summary>A method of the compiler, and the methods of this class that Harmony runs before or after it.</summary>
    private sealed class Patch(MethodInfo original)
    {
        public MethodInfo Original { get; } = original;
        public MethodInfo? Prefix { get; set; }
        public MethodInfo? Postfix { get; set; }
        public MethodInfo? Transpiler { get; set; }
        public MethodInfo? Finalizer { get; set; }
    }

    private static Patch Prefix(MethodInfo original, string prefix) => new(original) { Prefix = PatchMethod(prefix, original) };

    private static Patch Postfix(MethodInfo original, string postfix) => new(original) { Postfix = PatchMethod(postfix, original) };

    /// <summary>The two of one method can share a <c>__state</c>.</summary>
    private static Patch PrefixAndPostfix(MethodInfo original, string prefix, string postfix) =>
        new(original) { Prefix = PatchMethod(prefix, original), Postfix = PatchMethod(postfix, original) };

    private static Patch Transpiler(MethodInfo original, string transpiler) => new(original) { Transpiler = OwnMethod(transpiler) };

    /// <summary>Harmony gives a patch the parameters of the <paramref name="original"/> that have the same names, so those have to exist.</summary>
    private static MethodInfo PatchMethod(string name, MethodInfo original)
    {
        MethodInfo patch = OwnMethod(name);
        foreach (ParameterInfo parameter in patch.GetParameters())
        {
            // '__result' and the like are Harmony's own.
            if (!parameter.Name!.StartsWith("__", StringComparison.Ordinal))
            {
                Parameter(original, parameter.Name);
            }
        }

        return patch;
    }

    private static MethodInfo OwnMethod(string name) => typeof(Patches).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;

    // ------------------------------------------------------------------ the compiler's members, or an exception that names the missing one

    private static MissingMemberException Missing(string name) => new($"'{name}' was not found");

    /// <summary>A type of the C# compiler.</summary>
    private static Type CSharpType(string name) => typeof(CSharpCompilation).Assembly.GetType("Microsoft.CodeAnalysis.CSharp." + name) ?? throw Missing(name);

    /// <summary>A type that the compilers of C# and Visual Basic share.</summary>
    private static Type CommonType(string name) => typeof(Compilation).Assembly.GetType("Microsoft.CodeAnalysis." + name) ?? throw Missing(name);

    /// <summary>The only method of that name.</summary>
    private static MethodInfo Method(Type type, string name)
    {
        MethodInfo[] methods = type.GetMethods(Instance | Static | BindingFlags.DeclaredOnly).Where(m => m.Name == name).ToArray();
        return methods.Length switch
        {
            0 => throw Missing($"{type.Name}.{name}"),
            1 => methods[0],
            _ => throw new MissingMemberException($"'{type.Name}.{name}' has several overloads"),
        };
    }

    private static MethodInfo Overload(Type type, string name, Type[] parameters) =>
        type.GetMethod(name, Instance, null, parameters, null) ?? throw Missing($"{type.Name}.{name}({string.Join(", ", parameters.Select(p => p.Name))})");

    private static ParameterInfo Parameter(MethodInfo method, string name) =>
        method.GetParameters().FirstOrDefault(p => p.Name == name) ?? throw new MissingMemberException($"'{method.DeclaringType?.Name}.{method.Name}' has no parameter '{name}'");

    private static PropertyInfo Property(Type type, string name) => type.GetProperty(name, Instance) ?? throw Missing($"{type.Name}.{name}");

    /// <summary>A field of the type or, also if it's private, of a base class.</summary>
    private static FieldInfo Field(Type type, string name)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            if (current.GetField(name, Instance | BindingFlags.DeclaredOnly) is { } field)
            {
                return field;
            }
        }

        throw Missing($"{type.Name}.{name}");
    }

    /// <summary>The value of a static field or property.</summary>
    private static object StaticValue(Type type, string name) =>
        type.GetField(name, Static)?.GetValue(null) ?? type.GetProperty(name, Static)?.GetValue(null) ?? throw Missing($"{type.Name}.{name}");
}
