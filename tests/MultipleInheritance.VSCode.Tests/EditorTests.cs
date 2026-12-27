using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.VSCode.Tests;

/// <summary>What the package does in the language server of the C# extension while the user types.</summary>
public sealed class EditorTests(VSCode code) : IClassFixture<VSCode>
{
    private const string Mistake = "private int _wrong = noSuchName;", AnotherMistake = "\n    private int _alsoWrong = noOtherName;";

    private readonly string _file = code.Solution.PathOf(SampleSolution.Edited, "Edited.cs");

    /// <summary>Not the member in the generated code, which the compiler really calls.</summary>
    [Fact]
    public async Task GoToDefinitionOfABaseCallOpensTheEmbeddedBase() =>
        Assert.Equal([("Bases.cs", "public virtual void Sail() { }")], await code.GoToDefinition(_file, "base.Sail"));

    /// <summary>
    /// The generator has to run again before the override is valid. The mistakes show when the language server has looked at
    /// the code: one before the override, so that the generator has already run without it, and two after it, because
    /// Visual Studio Code moves the old one along at once.
    /// </summary>
    [Fact]
    public async Task AnOverrideIsValidBeforeItIsSaved()
    {
        try
        {
            int line = await code.Replace(_file, "// more", Mistake);
            await AssertOnlyErrors(line);

            await code.Replace(_file, Mistake, "public override void Anchor() { }\n    " + Mistake + AnotherMistake);
            await AssertOnlyErrors(line + 1, line + 2);
        }
        finally
        {
            await code.Revert(_file);
        }
    }

    /// <summary>The members of the new base come from the generator, which has to run again.</summary>
    [Fact]
    public async Task TheMembersOfANewBaseCanBeUsedBeforeItIsSaved()
    {
        try
        {
            int line = await code.Replace(_file, "// more", Mistake);
            await code.Replace(_file, "Car, Boat", "Car, Boat, Plane");
            await AssertOnlyErrors(line);

            await code.Replace(_file, Mistake, "public void Start() => Fly();\n    " + Mistake + AnotherMistake);
            await AssertOnlyErrors(line + 1, line + 2);
        }
        finally
        {
            await code.Revert(_file);
        }
    }

    [Fact]
    public async Task ATypeThatIsNoLongerPartialIsReportedUntilItIsAgain()
    {
        try
        {
            int line = await code.Replace(_file, "public partial class", "public class");
            Assert.Contains(await code.WaitForProblems(problems => problems.Any(IsHere), stableSeconds: 0), IsHere);

            await code.Replace(_file, "public class", "public partial class");
            Assert.DoesNotContain(await code.WaitForProblems(problems => !problems.Any(IsHere)), IsHere);

            bool IsHere(Problem problem) => problem == new Problem(SampleSolution.Edited, "Edited.cs", line, "error");
        }
        finally
        {
            await code.Revert(_file);
        }
    }

    [Theory]
    [InlineData("// more", "public override Anc", "Anchor()")] // of the embedded base
    [InlineData("// more", "public string Read() => this.Dra", "Draft")] // forwarded
    [InlineData("// derived", "public override Anc", "Anchor()")] // Amphibian doesn't override it itself
    public async Task CompletionKnowsTheEmbeddedBase(string place, string typed, string expected)
    {
        try
        {
            Assert.Contains(expected, await code.Complete(_file, place, typed, expected));
        }
        finally
        {
            await code.Revert(_file);
        }
    }

    private async Task AssertOnlyErrors(params int[] lines)
    {
        Problem[] expected = [.. lines.Select(line => new Problem(SampleSolution.Edited, "Edited.cs", line, "error"))];

        List<Problem> shown = await code.WaitForProblems(problems => InEdited(problems).SequenceEqual(expected));

        Assert.Equal(expected, InEdited(shown));

        static IEnumerable<Problem> InEdited(IEnumerable<Problem> problems) => problems.Where(p => p.Project == SampleSolution.Edited).OrderBy(p => p.Line);
    }
}
