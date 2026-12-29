using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MultipleInheritance.Weaver;

/// <summary>
/// Build tool behind build/MultipleInheritance.Weaver.targets:
/// <list type="bullet">
/// <item><c>rewrite &lt;args.rsp&gt;</c>: before CoreCompile, gives correlated type tests separate inputs
/// so the compiler cannot prune them (see <see cref="SourceRewriter"/>).</item>
/// <item><c>weave &lt;assembly.dll&gt; &lt;MultipleInheritance.dll&gt; [references.txt [key.snk | none]]</c>: after CoreCompile,
/// redirects isinst/castclass/unbox to the runtime helpers (see <see cref="IlWeaver"/>) and signs the assembly
/// again with the key; <c>none</c> says that the compiler didn't sign it either (public or delayed signing).</item>
/// <item><c>add-rider-plugin &lt;folder&gt;</c>: in JetBrains Rider, adds the plugin in the package's folder to Rider, and
/// prints what the user has to do (see <see cref="RiderPlugin"/>).</item>
/// </list>
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            return args switch
            {
                ["rewrite", string rsp] => RewriteCommand.Run(rsp),
                ["weave", string assembly, string runtime] => RunWeave(assembly, runtime, null, null),
                ["weave", string assembly, string runtime, string references] => RunWeave(assembly, runtime, references, null),
                ["weave", string assembly, string runtime, string references, string key] => RunWeave(assembly, runtime, references, key),
                ["add-rider-plugin", string folder] => RunAddRiderPlugin(folder),
                _ => Usage(),
            };
        }
        catch (Exception ex)
        {
            // MSBuild canonical error format, so the failure shows up in the error list.
            Console.Error.WriteLine($"MultipleInheritance.Weaver : error MIW001: {string.Join(' ', args.Take(1))} failed: {ex}");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: MultipleInheritance.Weaver rewrite <args.rsp>");
        Console.Error.WriteLine("       MultipleInheritance.Weaver weave <assembly.dll> <MultipleInheritance.dll> [references.txt [key.snk | none]]");
        Console.Error.WriteLine("       MultipleInheritance.Weaver add-rider-plugin <folder>");
        return 2;
    }

    /// <summary>The package's targets show the text, in error MIW008 if the plugin doesn't run.</summary>
    private static int RunAddRiderPlugin(string folder)
    {
        Console.WriteLine(RiderPlugin.Add(folder, Environment.GetEnvironmentVariable));
        return 0;
    }

    private static void Print(IReadOnlyList<WeavingProblem> problems)
    {
        foreach (WeavingProblem problem in problems)
        {
            Console.WriteLine(problem);
        }
    }

    private static int RunWeave(string assembly, string runtime, string? referencesFile, string? key)
    {
        string assemblyPath = Path.GetFullPath(assembly);
        string[] references = referencesFile is null ? [] : File.ReadAllLines(referencesFile);
        IlWeaver.Result result;
        try
        {
            result = IlWeaver.Weave(assemblyPath, Path.GetFullPath(runtime), references, key);
        }
        catch (WeavingException exception)
        {
            Print(exception.Problems);
            return 1;
        }

        Print(result.Warnings);

        // Tells the package's targets that a NuGet package of the project needs its reference assembly.
        if (!result.AlreadyWoven)
        {
            string marker = Path.ChangeExtension(assemblyPath, ".mi-copies");
            if (result.HasCopiesForOthers)
            {
                File.WriteAllText(marker, "");
            }
            else
            {
                File.Delete(marker);
            }
        }

        Console.WriteLine(result.AlreadyWoven
            ? $"MultipleInheritance: {Path.GetFileName(assemblyPath)} is already woven."
            : $"MultipleInheritance: rewrote {result.Rewritten} type test(s) in {Path.GetFileName(assemblyPath)}.");
        return 0;
    }
}
