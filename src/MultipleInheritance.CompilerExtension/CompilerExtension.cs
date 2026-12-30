using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;

namespace MultipleInheritance.CompilerExtension;

/// <summary>
/// Extends the C# type rules for multiple inheritance. C# only accepts <c>x as T</c>, <c>x is T t</c>,
/// <c>case T:</c> and <c>P1 and P2</c> between types related by real inheritance; this makes the compiler
/// also treat these as related:
/// <list type="bullet">
/// <item>a type with <c>[Inherits&lt;T&gt;]</c> and each of its bases (in both directions), and</item>
/// <item>two bases of the same such type (a cross-cast, like C++ <c>dynamic_cast</c>).</item>
/// </list>
/// Such tests compile to ordinary <c>isinst</c> instructions, which the IL weaver redirects to the
/// multiple-inheritance runtime. The base list, casts, <c>==</c>, extension methods, and <c>override</c> and <c>base.</c> for
/// members of embedded bases follow the same rules. Generic code accepts a type for its embedded bases too, where the weaver
/// can make that work (<see cref="GenericsSymbol"/>).
/// </summary>
/// <remarks>
/// The compiler offers no extension point for this, so internal methods are patched in the host
/// process (Harmony). The patch is process-wide (a compiler server or IDE serves many projects), so each
/// compilation checks for itself whether it opted out (<see cref="OptOutSymbol"/>). If the compiler's
/// internals change, nothing is patched and MI0010 reports it: the code then follows the standard rules,
/// it is never compiled with half of the patch.
/// </remarks>
public static class CompilerExtension
{
    /// <summary>
    /// Defined (through DefineConstants) by projects that set
    /// <c>&lt;MultipleInheritanceCompilerExtension&gt;false&lt;/MultipleInheritanceCompilerExtension&gt;</c>.
    /// </summary>
    public const string OptOutSymbol = SharedNames.OptOutSymbol;

    /// <summary>
    /// Defined by the package's targets where the weaver runs. Only then does the compiler accept <c>AmphibiousCar</c> for
    /// <c>where T : Boat</c>, or a <c>List&lt;AmphibiousCar&gt;</c> as an <c>IEnumerable&lt;Boat&gt;</c>: .NET itself accepts neither.
    /// </summary>
    public const string GenericsSymbol = SharedNames.GenericsSymbol;

    /// <summary>The <c>[assembly: AssemblyMetadata]</c> key that says the same of a compiled library.</summary>
    public const string GenericsMetadataKey = SharedNames.GenericsMetadataKey;

    // Which build of this assembly patched the compiler in this process (its MVID).
    private const string AppliedMarker = "MultipleInheritance.CompilerExtension.Applied";

    private static readonly string Build = typeof(CompilerExtension).Assembly.ManifestModule.ModuleVersionId.ToString();

    private static readonly object Lock = new();
    private static bool _attempted;
    private static readonly ConditionalWeakTable<Compilation, object> OptedOut = new();
    private static readonly ConditionalWeakTable<Compilation, object> WithGenerics = new();
    private static readonly ConditionalWeakTable<IAssemblySymbol, object> LibrariesWithGenerics = new();

    /// <summary>Whether the compiler in this process has been extended.</summary>
    public static bool IsApplied { get; private set; }

    /// <summary>Why the compiler could not be extended, when <see cref="IsApplied"/> is false after <see cref="Apply"/>.</summary>
    public static string? FailureReason { get; private set; }

    /// <summary>The first unexpected exception in a patch. The tests check that there is none.</summary>
    internal static Exception? SwallowedException { get; private set; }

    /// <summary>
    /// For the <c>catch</c> of a patch. It accepts every exception, because the compiler has to go on, with C#'s own rules.
    /// Without this, a bug in a patch would only show as one of C#'s errors.
    /// </summary>
    internal static bool IsSwallowed(Exception exception)
    {
        if (exception is not OperationCanceledException and not TargetInvocationException { InnerException: OperationCanceledException })
        {
            SwallowedException ??= exception;
        }

        return true;
    }

    /// <summary>Extends the compiler loaded in this process. Safe to call any number of times, from any thread.</summary>
    public static void Apply()
    {
        lock (Lock)
        {
            if (_attempted)
            {
                return;
            }

            _attempted = true;
            object? applied = AppDomain.CurrentDomain.GetData(AppliedMarker);
            if (applied is string build && build == Build)
            {
                IsApplied = true; // another copy of this same build (another analyzer folder) already did it
                return;
            }

            try
            {
                // An IDE or compiler server reloads an analyzer that changed on disk, but keeps running. A
                // different build's patches are replaced, so the process doesn't keep the rules it started with.
                HarmonyLoader.Register();
                FailureReason = Patches.Apply(replace: applied is not null);
                IsApplied = FailureReason is null;
                if (IsApplied)
                {
                    AppDomain.CurrentDomain.SetData(AppliedMarker, Build);
                }
            }
            catch (Exception e)
            {
                FailureReason = $"{e.GetType().Name}: {e.Message}";
            }
        }
    }

    /// <summary>Whether <paramref name="compilation"/> uses the extended rules (it did not opt out).</summary>
    public static bool IsEnabled(Compilation compilation) => !(bool)OptedOut.GetValue(compilation, static c => Defines(c, OptOutSymbol));

    /// <summary>Whether <paramref name="compilation"/> is woven, so that its generic code can take a type for its embedded bases.</summary>
    internal static bool HasGenerics(Compilation compilation) =>
        (bool)WithGenerics.GetValue(compilation, static c => Defines(c, GenericsSymbol) && IsEnabled(c));

    /// <summary>The same for a compiled library.</summary>
    internal static bool HasGenerics(IAssemblySymbol library) =>
        (bool)LibrariesWithGenerics.GetValue(library, static l => l.GetAttributes().Any(a =>
            a is { AttributeClass.Name: "AssemblyMetadataAttribute", ConstructorArguments.Length: 2 } && a.ConstructorArguments[0].Value is GenericsMetadataKey));

    private static bool Defines(Compilation compilation, string symbol) =>
        compilation.SyntaxTrees.FirstOrDefault()?.Options.PreprocessorSymbolNames.Contains(symbol) == true;
}
