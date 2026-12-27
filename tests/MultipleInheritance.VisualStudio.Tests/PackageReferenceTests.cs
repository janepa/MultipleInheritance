using System.Collections.Generic;
using System.Linq;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.VisualStudio.Tests;

/// <summary>A class of its own because Visual Studio takes a while to load a changed project: other tests run meanwhile.</summary>
public sealed class PackageReferenceTests(VisualStudio visualStudio) : IClassFixture<VisualStudio>
{
    [Fact]
    public void TheErrorListFollowsThePackageReference()
    {
        Assert.DoesNotContain(visualStudio.WaitForErrorList(HasNoErrors), IsToggled);

        visualStudio.Solution.ReferencePackage(false);
        Assert.Contains(visualStudio.WaitForErrorList(problems => !HasNoErrors(problems), stableSeconds: 0), IsToggled);

        visualStudio.Solution.ReferencePackage(true);
        Assert.DoesNotContain(visualStudio.WaitForErrorList(HasNoErrors), IsToggled);

        static bool IsToggled(Problem problem) => problem.Project == SampleSolution.Toggled;

        static bool HasNoErrors(IReadOnlyCollection<Problem> problems) => !problems.Any(IsToggled);
    }
}
