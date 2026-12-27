using System.Collections.Generic;
using System.Linq;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.VisualStudio.Tests;

/// <summary>What a user sees in Visual Studio with the package installed, without building.</summary>
public sealed class ErrorListTests(VisualStudio visualStudio) : IClassFixture<VisualStudio>
{
    /// <summary>
    /// Every marked line is reported, and nothing else. All projects at once: the errors of <c>Invalid</c> show that Visual
    /// Studio has looked at the code, so that no errors in <c>Valid</c> means something.
    /// </summary>
    [Fact]
    public void ShowsTheMarkedLinesOnly()
    {
        List<Problem> expected = visualStudio.Solution.Expected.ToList();
        Assert.NotEmpty(expected);

        List<Problem> shown = visualStudio.WaitForErrorList(problems => problems.ToHashSet().SetEquals(expected));

        Assert.True(
            shown.ToHashSet().SetEquals(expected),
            $"Unexpected:\n{string.Join("\n", shown.Except(expected))}\nMissing:\n{string.Join("\n", expected.Except(shown))}");
    }

    [Fact]
    public void BuildsValidCode() => Assert.Equal(0, visualStudio.Build("Valid"));
}
