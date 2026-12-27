using System.Collections.Generic;
using System.Linq;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.VisualStudio.Tests;

/// <summary>
/// What the package does inside Visual Studio's own process (MultipleInheritance.CodeFixes): the unit tests can only run
/// it in other processes.
/// </summary>
public sealed class EditorTests(VisualStudio visualStudio) : IClassFixture<VisualStudio>
{
    private const string Mistake = "private int _wrong = noSuchName;", AnotherMistake = "\n    private int _alsoWrong = noOtherName;";

    private readonly string _file = visualStudio.Solution.PathOf(SampleSolution.Edited, "Edited.cs");

    /// <summary>Not the member in the generated code, which the compiler really calls.</summary>
    [Fact]
    public void GoToDefinitionOfABaseCallOpensTheEmbeddedBase()
    {
        (string, string) expected = ("Bases.cs", "public virtual void Sail() { }");
        Assert.Equal(expected, visualStudio.GoToDefinition(_file, "base.Sail", expected));
    }

    /// <summary>
    /// The generator has to run again before the override is valid, and by default Visual Studio only does that when the
    /// file is saved. The mistakes show when Visual Studio has looked at the code: one before the override, so that the
    /// generator has already run without it, and two after it, because Visual Studio moves the old one along at once.
    /// </summary>
    [Fact]
    public void AnOverrideIsValidBeforeItIsSaved()
    {
        try
        {
            int line = visualStudio.Replace(_file, "// more", Mistake);
            AssertOnlyErrors(line);

            visualStudio.Replace(_file, Mistake, "public override void Anchor() { }\n    " + Mistake + AnotherMistake);
            AssertOnlyErrors(line + 1, line + 2);
        }
        finally
        {
            visualStudio.Undo(_file);
        }
    }

    /// <summary>The members of the new base come from the generator, which has to run again.</summary>
    [Fact]
    public void TheMembersOfANewBaseCanBeUsedBeforeItIsSaved()
    {
        try
        {
            int line = visualStudio.Replace(_file, "// more", Mistake);
            visualStudio.Replace(_file, "Car, Boat", "Car, Boat, Plane");
            AssertOnlyErrors(line);

            visualStudio.Replace(_file, Mistake, "public void Start() => Fly();\n    " + Mistake + AnotherMistake);
            AssertOnlyErrors(line + 1, line + 2);
        }
        finally
        {
            visualStudio.Undo(_file);
        }
    }

    [Fact]
    public void ATypeThatIsNoLongerPartialIsReportedUntilItIsAgain()
    {
        try
        {
            int line = visualStudio.Replace(_file, "public partial class", "public class");
            Assert.Contains(visualStudio.WaitForErrorList(problems => problems.Any(IsHere), stableSeconds: 0), IsHere);

            visualStudio.Replace(_file, "public class", "public partial class");
            Assert.DoesNotContain(visualStudio.WaitForErrorList(problems => !problems.Any(IsHere)), IsHere);

            bool IsHere(Problem problem) => problem == new Problem(SampleSolution.Edited, "Edited.cs", line, "error");
        }
        finally
        {
            visualStudio.Undo(_file);
        }
    }

    [Theory]
    [InlineData("// more", "public override Anc", "public override void Anchor()")] // of the embedded base
    [InlineData("// more", "public string Read() => this.Dra", "public string Read() => this.Draft")] // forwarded
    [InlineData("// derived", "public override Anc", "public override void Anchor()")] // Amphibian doesn't override it itself
    public void CompletionKnowsTheEmbeddedBase(string place, string typed, string expected)
    {
        try
        {
            Assert.Contains(expected, visualStudio.Complete(_file, place, typed, expected));
        }
        finally
        {
            visualStudio.Undo(_file);
        }
    }

    private void AssertOnlyErrors(params int[] lines)
    {
        Problem[] expected = [.. lines.Select(line => new Problem(SampleSolution.Edited, "Edited.cs", line, "error"))];

        List<Problem> shown = visualStudio.WaitForErrorList(problems => InEdited(problems).SequenceEqual(expected), checkForQuickActions: true);

        Assert.Equal(expected, InEdited(shown));

        static IEnumerable<Problem> InEdited(IEnumerable<Problem> problems) => problems.Where(p => p.Project == SampleSolution.Edited).OrderBy(p => p.Line);
    }
}
