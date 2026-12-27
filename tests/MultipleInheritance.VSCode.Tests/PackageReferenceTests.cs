using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.VSCode.Tests;

public sealed class PackageReferenceTests(VSCode code) : IClassFixture<VSCode>
{
    [Fact]
    public async Task TheProblemsFollowThePackageReference()
    {
        // The errors of another project show that the solution is loaded.
        List<Problem> shown = await code.WaitForProblems(problems => problems.Any(p => p.Project == "Invalid") && HasNoErrors(problems));
        Assert.DoesNotContain(shown, IsToggled);

        code.Solution.ReferencePackage(false);
        Assert.Contains(await code.WaitForProblems(problems => !HasNoErrors(problems), stableSeconds: 0), IsToggled);

        code.Solution.ReferencePackage(true);
        Assert.DoesNotContain(await code.WaitForProblems(HasNoErrors), IsToggled);

        static bool IsToggled(Problem problem) => problem.Project == SampleSolution.Toggled;

        static bool HasNoErrors(IReadOnlyCollection<Problem> problems) => !problems.Any(IsToggled);
    }
}
