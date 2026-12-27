using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.RiderIde.Tests;

/// <summary>What Rider lists while a user types, and what it inserts.</summary>
[Collection(nameof(Rider))]
public sealed class CompletionTests(Rider rider)
{
    public static TheoryData<string> Cases => [.. CompletionCase.All.Select(c => c.Name)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void KnowsTheEmbeddedBase(string name)
    {
        int index = Array.FindIndex(CompletionCase.All, c => c.Name == name);
        CompletionCase test = CompletionCase.All[index];
        Assert.True(index < rider.CompletionLists.Count, "Rider didn't show this list.");
        string[] list = rider.CompletionLists[index];

        Assert.Contains(test.Listed, list);
        Assert.DoesNotContain(test.NotListed, list);
        Assert.DoesNotContain(list, item => item.StartsWith("__", StringComparison.Ordinal)); // what the generator needs
        string text = File.ReadAllText(test.PathIn(rider.Solution));
        Assert.Contains(test.Inserted, string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
    }
}

/// <summary>A file of its own in the project <see cref="SampleSolution.Edited"/>, whose bases are <c>Car</c> and <c>Boat</c>.</summary>
/// <param name="Code">What is typed goes below the line <c>// here</c>.</param>
/// <param name="Typed">Before the list is read.</param>
/// <param name="Then">Typed after that, so that <paramref name="Listed"/> is chosen.</param>
/// <param name="Inserted">What the file has at the end, with single spaces.</param>
internal sealed record CompletionCase(string Name, string Code, string Typed, string Listed, string NotListed, string Then, string Inserted)
{
    public static readonly CompletionCase[] All =
    [
        new("Override", /*lang=c#-test*/ """
            public partial class Barge : Car, Boat
            {
                public override void Sail() { }
                // here
            }
            """, "public override", "Anchor", "Sail", " Anc", "public override void Anchor() { base.Anchor(); }"),
        new("Base", /*lang=c#-test*/ """
            public partial class Raft : Car, Boat
            {
                public override void Sail()
                {
                    // here
                }
            }
            """, "base.", "Sail", "Anchor", "Sai", "base.Sail()"),
        new("Forwarded", /*lang=c#-test*/ """
            public partial class Canoe : Car, Boat
            {
                public string Read()
                {
                    // here
                }
            }
            """, "return this.", "Draft", "Fly", "Dra", "return this.Draft"),
        new("Derived", /*lang=c#-test*/ """
            public partial class Kayak : Car, Boat { }
            public class Dinghy : Kayak
            {
                // here
            }
            """, "public override", "Anchor", "Draft", " Anc", "public override void Anchor() { base.Anchor(); }"),
    ];

    public string PathIn(SampleSolution solution) => solution.PathOf(SampleSolution.Edited, Name + ".cs");

    /// <summary>Before Rider opens the solution.</summary>
    public static void WriteFiles(SampleSolution solution)
    {
        foreach (CompletionCase test in All)
        {
            File.WriteAllText(test.PathIn(solution), test.Code);
        }
    }

    /// <summary>Types it all as soon as Rider has the solution. No command can wait until the generator has run, only for a time.</summary>
    public static IEnumerable<string> Script =>
    [
        "%delay 15000",
        .. All.SelectMany(test => new[]
        {
            $"%openFile {SampleSolution.Edited}/{test.Name}.cs",
            "%delay 1500",
            $"%goto {Array.FindIndex(test.Code.Split('\n'), line => line.Trim() == "// here") + 1} 1",
            "%executeEditorAction EditorLineEnd",
            "%executeEditorAction EditorEnter",
            "%delayType 50|" + test.Typed,
            "%doComplete",
            "%delay 200",
            "%delayType 50|" + test.Then,
            "%delay 1000",
            "%executeEditorAction EditorChooseLookupItem",
            "%delay 1000",
            "%executeEditorAction SaveAll",
        }),
    ];
}
