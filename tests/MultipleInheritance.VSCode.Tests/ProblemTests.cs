using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.VSCode.Tests;

/// <summary>What a user sees in Visual Studio Code with the package installed, without building.</summary>
public sealed class ProblemTests(VSCode code) : IClassFixture<VSCode>
{
    /// <summary>
    /// Every marked line is reported, and nothing else. All projects at once: the errors of <c>Invalid</c> show that Visual
    /// Studio Code has looked at the code, so that no errors in <c>Valid</c> means something.
    /// </summary>
    [Fact]
    public async Task ShowsTheMarkedLinesOnly()
    {
        List<Problem> expected = code.Solution.Expected.ToList();
        Assert.NotEmpty(expected);

        List<Problem> shown = await code.WaitForProblems(problems => problems.ToHashSet().SetEquals(expected));

        Assert.True(
            shown.ToHashSet().SetEquals(expected),
            $"Unexpected:\n{string.Join("\n", shown.Except(expected))}\nMissing:\n{string.Join("\n", expected.Except(shown))}");
    }
}
