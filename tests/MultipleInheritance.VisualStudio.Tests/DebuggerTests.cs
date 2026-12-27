using System.Collections.Generic;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.VisualStudio.Tests;

/// <summary>The build compiles rewritten copies of the source files, and then changes the assembly. The debugger must not notice.</summary>
public sealed class DebuggerTests(VisualStudio visualStudio) : IClassFixture<VisualStudio>
{
    private readonly string _program = visualStudio.Solution.PathOf(SampleSolution.Started, "Program.cs");

    [Fact]
    public void StepsThroughTheUsersCode()
    {
        (List<string> lines, List<string> values) = visualStudio.Debug(
            SampleSolution.Started,
            _program,
            "object vehicle",
            "// stop here",
            ["text", "floats", "amphibian.Draft", "amphibian.Seats"]);

        Assert.Equal(["\"sails\"", "true", "2", "4"], values);
        Assert.Equal("object vehicle = new Amphibian();", lines[0]);
        Assert.Contains("bool floats = vehicle is Boat; // the build rewrites and weaves this", lines);
        Assert.Contains("var amphibian = (Amphibian)vehicle;", lines);
        Assert.DoesNotContain(lines, line => line.Contains(".g.cs") || line.Contains("MultipleInheritance"));
    }

    /// <summary>
    /// Visual Studio could put the edited method into the running program, but it would compile it without the weaver, and
    /// the type test would miss the base. The package turns that off.
    /// </summary>
    [Fact]
    public void AnEditWhileDebuggingDoesNotBreakTypeTests()
    {
        string file = visualStudio.Solution.PathOf(SampleSolution.Started, "Plain.cs");
        visualStudio.WaitForPackage();
        try
        {
            (_, List<string> values) = visualStudio.Debug(
                SampleSolution.Started,
                _program,
                "object vehicle",
                "// stop here",
                ["described"],
                () => visualStudio.Replace(file, "\"first", "\"second"));

            Assert.EndsWith(" True\"", Assert.Single(values));
        }
        finally
        {
            visualStudio.Undo(file);
        }
    }
}
