using System.Linq;
using System.Reflection;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>Tests that a test class can get from an embedded base.</summary>
public class SharedFacts
{
    protected int Prepared { get; } = 5;

    [Fact]
    public void FromTheBase() => Assert.Equal(5, Prepared);

    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 4)]
    public void FromTheBaseWithData(int smaller, int larger) => Assert.True(smaller < larger);
}

/// <summary>
/// A test class with several bases. xUnit accepts only one public constructor, so the generated one that takes the
/// bases is internal here; and it runs the tests of the bases.
/// </summary>
public sealed partial class InheritedFactsTests : Horse, SharedFacts
{
    [Fact]
    public void Own() => Assert.Equal(15, Speed + Prepared);

    [Fact]
    public void HasOnePublicConstructor() => Assert.Empty(Assert.Single(typeof(InheritedFactsTests).GetConstructors()).GetParameters());

    [Fact]
    public void TestsOfTheBase_AreItsOwn()
    {
        Assert.NotNull(typeof(InheritedFactsTests).GetMethod(nameof(FromTheBase))!.GetCustomAttribute<FactAttribute>());
        Assert.Equal(2, typeof(InheritedFactsTests).GetMethod(nameof(FromTheBaseWithData))!.GetCustomAttributes<InlineDataAttribute>().Count());
    }
}
