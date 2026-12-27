using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.RiderIde.Tests;

/// <summary>All tests use the same Rider, one after the other.</summary>
[CollectionDefinition(nameof(Rider))]
public sealed class RiderCollection : ICollectionFixture<Rider>;

/// <summary>What a user sees in Rider with the package and the plugin installed, without building.</summary>
[Collection(nameof(Rider))]
public sealed class ProblemTests(Rider rider)
{
    /// <summary>
    /// Every marked line is reported, and nothing else. All projects at once: the errors of <c>Invalid</c> show that Rider
    /// has looked at the code, so that no errors in <c>Valid</c> means something.
    /// </summary>
    [Fact]
    public async Task ShowsTheMarkedLinesOnly()
    {
        List<Problem> expected = rider.Solution.Expected.ToList();
        Assert.NotEmpty(expected);

        List<Problem> shown = await rider.WaitForProblems([.. SampleSolution.Projects, .. SampleSolution.Program], problems => problems.ToHashSet().SetEquals(expected));

        Assert.True(
            shown.ToHashSet().SetEquals(expected),
            $"Unexpected:\n{string.Join("\n", shown.Except(expected))}\nMissing:\n{string.Join("\n", expected.Except(shown))}");
    }

    [Fact]
    public async Task FollowsThePackageReference()
    {
        string[] toggled = [SampleSolution.Toggled];
        Assert.Empty(await rider.WaitForProblems(toggled, problems => problems.Count == 0));

        rider.Solution.ReferencePackage(false);
        Assert.NotEmpty(await rider.WaitForProblems(toggled, problems => problems.Count > 0, stableSeconds: 0));

        rider.Solution.ReferencePackage(true);
        Assert.Empty(await rider.WaitForProblems(toggled, problems => problems.Count == 0));
    }
}
