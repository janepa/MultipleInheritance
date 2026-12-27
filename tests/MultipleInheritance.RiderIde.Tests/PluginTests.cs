using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.RiderIde.Tests;

/// <summary>How the plugin gets along with the rest of Rider.</summary>
[Collection(nameof(Rider))]
public sealed class PluginTests(Rider rider)
{
    /// <summary>
    /// Rider only logs an exception in one of its inspections or in the plugin, so nobody would notice it. Not counted is
    /// <c>RoslynCompletionProvider</c>: with any package that has completion providers for Roslyn, Rider also asks those,
    /// sometimes before they have the text that was just typed.
    /// </summary>
    [Fact]
    public async Task RiderLogsNoErrors()
    {
        var errors = new List<string>();
        foreach (string log in Directory.GetFiles(rider.Logs, "backend.*.log"))
        {
            using var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            while (await reader.ReadLineAsync(TestContext.Current.CancellationToken) is { } line)
            {
                if (line.Contains(" |E| ") && !line.Contains(" |E| RoslynCompletionProvider "))
                {
                    errors.Add(line);
                }
            }
        }

        Assert.Empty(errors);
    }

    /// <summary>
    /// <c>BackendEnvironment.java</c> explains why the plugin needs this list. If this fails for a new version of Rider, the
    /// file has to have the names that are expected here.
    /// </summary>
    [Fact]
    public void KnowsAllAssembliesThatBuildOnThePatchedOnes()
    {
        var references = new Dictionary<string, HashSet<string>>();
        string engine = Path.Combine(Rider.Find(), "lib", "ReSharperHost");
        foreach (string file in Directory.GetFiles(engine).Where(f => Path.GetExtension(f) is ".dll" or ".exe"))
        {
            using var image = new PEReader(File.OpenRead(file));
            if (HasMetadata(image) && image.GetMetadataReader() is { IsAssembly: true } metadata)
            {
                references[metadata.GetString(metadata.GetAssemblyDefinition().Name)] =
                    [.. metadata.AssemblyReferences.Select(r => metadata.GetString(metadata.GetAssemblyReference(r).Name))];
            }
        }

        HashSet<string> expected = ["JetBrains.ReSharper.Psi.CSharp", "JetBrains.ReSharper.Feature.Services"];
        while (references.Where(r => !expected.Contains(r.Key) && r.Value.Overlaps(expected)).Select(r => r.Key).ToList() is { Count: > 0 } more)
        {
            expected.UnionWith(more);
        }

        string list = Path.Combine(
            SampleSolution.Repository, "src", "MultipleInheritance.Rider", "Rider", "org", "janepa", "multipleinheritance", "AssembliesToCompile.txt");
        Assert.Equal(expected.Order(StringComparer.Ordinal), File.ReadAllLines(list));
    }

    private static bool HasMetadata(PEReader image)
    {
        try
        {
            return image.HasMetadata;
        }
        catch (BadImageFormatException)
        {
            return false; // not a .NET assembly
        }
    }
}
