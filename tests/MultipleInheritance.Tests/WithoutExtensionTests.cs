using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>Projects with <c>MultipleInheritanceCompilerExtension</c> off, where only the rewriter keeps the compiler from leaving out tests.</summary>
public sealed class WithoutExtensionTests : ProgramTests
{
    [StringSyntax(Language.CSharp)]
    private const string Types = """
        [Inherits<Boat>] public partial class Duck : Car { }
        public record Garage(object It, int Number) { public Car? Car { get; set; } public Garage? Next { get; set; } }

        """;

    /// <summary>The Duck is no deep boat, so the next arm decides, which tests the same member for a Car.</summary>
    // lang=c#-test
    [Theory]
    [InlineData("garage switch { { It: Boat { Draft: > 5 } } => 1, { It: Car } => 2, _ => 0 }")]
    [InlineData("garage switch { { It: Boat { Draft: > 5 } b } => (int)b.Draft, { It: Car c } => c.Seats - 2, _ => 0 }")]
    [InlineData("garage switch { { It: Boat { Draft: > 5 } } => 1, { It: not Car } => 0, _ => 2 }")]
    [InlineData("garage switch { { It: Boat b } when b.Draft > 5 => 1, { It: Car } => 2, _ => 0 }")]
    [InlineData("garage switch { { Next: { It: Boat { Draft: > 5 } } } => 1, { Next.It: Car } => 2, _ => 0 }")]
    [InlineData("garage switch { { Car: Boat2 { Draft: > 5 } } => 1, { Car: { Seats: 4 } } => 2, _ => 0 }")]
    [InlineData("garage switch { (Boat { Draft: > 5 }, _) => 1, (Car, 1) => 2, _ => 0 }")]
    [InlineData("(garage.It, 1) switch { (Boat { Draft: > 5 }, 1) => 1, (Car, 1) => 2, _ => 0 }")]
    [InlineData("new[] { 1, garage.It } switch { [.., Boat { Draft: > 5 }] => 1, [_, Car] => 2, _ => 0 }")]
    [InlineData("new[] { 1, garage.It } switch { [_, .. [Boat { Draft: > 5 }]] => 1, [_, .. [Car]] => 2, _ => 0 }")]
    [InlineData("garage is { It: Boat { Draft: < 5 } } and { Next.It: Car } ? 2 : 0")]
    [InlineData("garage is { It: Boat { Draft: > 5 } or Car } ? 2 : 0")]
    [InlineData("Statement(garage)")]
    public Task TestsOfOneMemberInSeveralArms(string expression) => Runs(Types + $$"""
        public interface Boat2 { double Draft => 0; }

        static class P
        {
            static int Statement(Garage garage)
            {
                switch (garage)
                {
                    case { It: Boat { Draft: > 5 } }: return 1;
                    case { It: Car }: return 2;
                    default: return 0;
                }
            }

            static void Main()
            {
                var duck = new Duck();
                var garage = new Garage(duck, 1) { Car = duck, Next = new(duck, 2) };
                Chk.Eq(2, {{expression}});
                _ = Statement(garage);
            }
        }
        """);

    /// <summary>Tests for the same type stay together, so that the compiler still sees that they cover everything.</summary>
    [Fact]
    public Task ExhaustiveSwitch() => Runs(Types + """
        static class P
        {
            static void Main() =>
                Chk.Eq(2, new Garage(new Duck(), 1) switch { { It: Boat { Draft: > 5 } } => 1, { It: Car } => 2, { It: not Car } => 3 });
        }
        """);

    private protected override async Task Test(string[] expected, string[] files)
    {
        CompilerExtension.CompilerExtension.Apply();
        CSharpCompilation compilation = OptOut(Compile(files, runs: true));
        (_, List<Diagnostic> diagnostics) = await Check(compilation);
        Assert.Empty(diagnostics);

        CSharpCompilation rewritten = OptOut(Rewrite(compilation));
        (Compilation generated, diagnostics) = await Check(rewritten);
        Assert.Empty(diagnostics);
        Assert.Empty(await Run(generated, weave: true, assembly => (List<string>)assembly.GetType("Chk")!.GetField("Failures")!.GetValue(null)!));
    }

    private static CSharpCompilation OptOut(CSharpCompilation compilation)
    {
        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            var options = ((CSharpParseOptions)tree.Options).WithPreprocessorSymbols(CompilerExtension.CompilerExtension.OptOutSymbol);
            compilation = compilation.ReplaceSyntaxTree(tree, CSharpSyntaxTree.ParseText(tree.GetText(), options, tree.FilePath));
        }

        return compilation;
    }
}
