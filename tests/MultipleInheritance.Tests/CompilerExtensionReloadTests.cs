using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>Tests that change which copy of the extension patches the compiler in this process: run alone.</summary>
[CollectionDefinition(nameof(CompilerProcess), DisableParallelization = true)]
public sealed class CompilerProcess;

[Collection(nameof(CompilerProcess))]
public class CompilerExtensionReloadTests
{
    private const string Marker = "MultipleInheritance.CompilerExtension.Applied";

    [Fact]
    public void AnotherBuild_ReplacesThePatchesOfTheBuildBefore()
    {
        // An IDE that reloads the analyzer after a rebuild: the process was patched by another build, and a
        // new copy of the extension is loaded next to it.
        CompilerExtension.CompilerExtension.Apply();
        int patches = PatchOwners().Length;
        AppDomain.CurrentDomain.SetData(Marker, "an older build");
        Assembly copy = new AssemblyLoadContext("Reloaded").LoadFromAssemblyPath(typeof(CompilerExtension.CompilerExtension).Assembly.Location);
        Type extension = copy.GetType(typeof(CompilerExtension.CompilerExtension).FullName!)!;

        extension.GetMethod("Apply")!.Invoke(null, null);

        Assert.True((bool)extension.GetProperty("IsApplied")!.GetValue(null)!, (string?)extension.GetProperty("FailureReason")!.GetValue(null));
        Assert.Equal(copy.ManifestModule.ModuleVersionId.ToString(), AppDomain.CurrentDomain.GetData(Marker));
        // The old patches are gone: the new copy's replaced them, rather than being added next to them. (Which
        // copy owns each patch can't be checked here: both copies are the same file, so they have the same module
        // id, and Harmony may resolve a patch method to either. A real reload is another build, with another id.)
        Assert.NotEqual(0, patches);
        Assert.Equal(patches, PatchOwners().Length);

        // And the rules hold, now through the new copy.
        Assert.Empty(CompilerExtensionTests.Compile("public static bool M(Carousel c) => c is Horse h and System.DateTime s and Point p;", optOut: false, out _));
        Assert.Contains(CompilerExtensionTests.Compile("public static bool M(Point p) => p is Horse h;", optOut: false, out _), d => d.Id == "CS8121");
    }

    [Fact]
    public void MissingCompilerMember_IsNamed_AndNothingIsPatched()
    {
        // A build for another compiler: it looks for a method that this one doesn't have.
        using var build = AssemblyDefinition.ReadAssembly(typeof(CompilerExtension.CompilerExtension).Assembly.Location);
        Instruction name = build.MainModule.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Single(i => i.Operand is "GetOverriddenMethod");
        name.Operand = "GetReplacedMethod";
        build.MainModule.Mvid = Guid.NewGuid(); // Harmony tells builds apart by this
        var image = new MemoryStream();
        build.Write(image);
        image.Position = 0;
        CompilerExtension.CompilerExtension.Apply();
        int patches = PatchOwners().Length;
        object? applied = AppDomain.CurrentDomain.GetData(Marker);
        AppDomain.CurrentDomain.SetData(Marker, "an older build");
        try
        {
            Type extension = new AssemblyLoadContext("Other compiler").LoadFromStream(image).GetType(typeof(CompilerExtension.CompilerExtension).FullName!)!;

            extension.GetMethod("Apply")!.Invoke(null, null);

            Assert.False((bool)extension.GetProperty("IsApplied")!.GetValue(null)!);
            Assert.Equal("'OverriddenMethodTypeParameterMap.GetReplacedMethod' was not found", extension.GetProperty("FailureReason")!.GetValue(null));
            // The patches of the build before are still there: it finds out before it replaces them.
            Assert.Equal(patches, PatchOwners().Length);
        }
        finally
        {
            AppDomain.CurrentDomain.SetData(Marker, applied);
        }
    }

    [Fact]
    public void ChainsThroughFrameworkTypes_CompileWhenTheDagEntryHooksDontRun()
    {
        // The JIT of .NET Framework (Visual Studio) inlines the small DecisionDagBuilder.CreateDecisionDagFor*
        // methods, so their hooks never run. Guid and DateTime then tell nothing about the compilation.
        CompilerExtension.CompilerExtension.Apply();
        using (WithoutDagEntryHooks())
        {
            Assert.Empty(CompilerExtensionTests.Compile("public static bool M(Racehorse r) => r is System.Guid t and System.DateTime d;", optOut: false, out _));
            Assert.Empty(CompilerExtensionTests.Compile("public static int M(object o) => o switch { System.Guid and System.DateTime { Year: > 1 } => 1, _ => 0 };", optOut: false, out _));
        }
    }

    /// <summary>Removes the hooks on DecisionDagBuilder.CreateDecisionDagFor* until disposed.</summary>
    private static IDisposable WithoutDagEntryHooks()
    {
        Assembly harmonyAssembly = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "0Harmony");
        Type harmonyType = harmonyAssembly.GetType("HarmonyLib.Harmony")!;
        Type harmonyMethod = harmonyAssembly.GetType("HarmonyLib.HarmonyMethod")!;
        object harmony = Activator.CreateInstance(harmonyType, "MultipleInheritance.CompilerExtension")!;
        var removed = new List<(MethodBase Original, MethodInfo Prefix, MethodInfo Finalizer)>();
        foreach (MethodBase original in ((IEnumerable)harmonyType.GetMethod("GetAllPatchedMethods")!.Invoke(null, null)!).Cast<MethodBase>().ToList())
        {
            if (original.DeclaringType?.Name != "DecisionDagBuilder")
            {
                continue;
            }

            object info = harmonyType.GetMethod("GetPatchInfo")!.Invoke(null, [original])!;
            MethodInfo prefix = Patch(info, "Prefixes"), finalizer = Patch(info, "Finalizers");
            harmonyType.GetMethod("Unpatch", [typeof(MethodBase), typeof(MethodInfo)])!.Invoke(harmony, [original, prefix]);
            harmonyType.GetMethod("Unpatch", [typeof(MethodBase), typeof(MethodInfo)])!.Invoke(harmony, [original, finalizer]);
            removed.Add((original, prefix, finalizer));
        }

        Assert.NotEmpty(removed);
        return new Restore(() =>
        {
            MethodInfo patch = harmonyType.GetMethods().First(m => m.Name == "Patch" && m.GetParameters().Any(p => p.Name == "finalizer"));
            foreach (var (original, prefix, finalizer) in removed)
            {
                object?[] arguments = patch.GetParameters().Select(p => p.Name switch
                {
                    "original" => original,
                    "prefix" => Activator.CreateInstance(harmonyMethod, prefix),
                    "finalizer" => Activator.CreateInstance(harmonyMethod, finalizer),
                    _ => null,
                }).ToArray();
                patch.Invoke(harmony, arguments);
            }
        });

        static MethodInfo Patch(object info, string kind) =>
            (MethodInfo)Member(((IEnumerable)Member(info, kind)).Cast<object>().Single(), "PatchMethod");
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    /// <summary>The assembly of every patch method in the process (Harmony is loaded by the extension, so through reflection).</summary>
    private static Assembly[] PatchOwners()
    {
        Type harmony = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "0Harmony").GetType("HarmonyLib.Harmony")!;
        var methods = (IEnumerable)harmony.GetMethod("GetAllPatchedMethods")!.Invoke(null, null)!;
        return methods.Cast<MethodBase>()
            .Select(m => harmony.GetMethod("GetPatchInfo")!.Invoke(null, [m])!)
            .SelectMany(info => new[] { "Prefixes", "Postfixes", "Finalizers" }.SelectMany(kind => ((IEnumerable)Member(info, kind)).Cast<object>()))
            .Select(patch => ((MethodInfo)Member(patch, "PatchMethod")).DeclaringType!.Assembly)
            .ToArray();
    }

    private static object Member(object target, string name) =>
        target.GetType().GetProperty(name)?.GetValue(target) ?? target.GetType().GetField(name)!.GetValue(target)!;
}
