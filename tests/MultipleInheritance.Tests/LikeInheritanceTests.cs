using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// An embedded base should be like a real base class. So the code of each test in the LikeInheritance folder is compiled and
/// run twice: as written, with <c>class X : object, B</c>, which embeds B, and with <c>class X : B</c>, which is plain C#.
/// Both must give the same errors and warnings (those that the test expects), and the same output.
/// </summary>
/// <remarks>Tests where the two differ on purpose are in the Programs folder.</remarks>
public abstract class LikeInheritanceTests : ProgramTests
{
    /// <summary>The tests run in one process at the same time, so each writes to a console of its own.</summary>
    [StringSyntax(Language.CSharp)]
    private const string Output = """

        global using Console = Output;

        public static class Output
        {
            public static readonly System.IO.StringWriter Text = new();
            public static void WriteLine() => Text.WriteLine();
            public static void WriteLine(object? value) => Text.WriteLine(value);
            public static void WriteLine(string? value) => Text.WriteLine(value);
            public static void WriteLine(bool value) => Text.WriteLine(value);
            public static void WriteLine(char value) => Text.WriteLine(value);
            public static void WriteLine(int value) => Text.WriteLine(value);
            public static void WriteLine(long value) => Text.WriteLine(value);
            public static void WriteLine(double value) => Text.WriteLine(value);
            public static void WriteLine(decimal value) => Text.WriteLine(value);
            public static void Write(object? value) => Text.Write(value);
        }
        """;

    private protected override async Task Test(string[] expected, string[] files)
    {
        CompilerExtension.CompilerExtension.Apply();
        bool runs = files.Any(HasMain);
        Assert.Contains(files, code => code.Contains(": object, "));

        CSharpCompilation plain = Compile([.. files.Select(code => code.Replace(": object, ", ": "))], runs, Output);
        List<Diagnostic> plainDiagnostics = plain.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity >= DiagnosticSeverity.Warning && !d.IsSuppressed).ToList();
        Assert.Equal(expected.Order(), plainDiagnostics.Select(d => d.Id).Distinct().Order());

        CSharpCompilation embedded = Compile(files, runs, Output);
        (_, List<Diagnostic> embeddedDiagnostics) = await Check(embedded);
        Assert.Equal(plainDiagnostics.Select(Describe).Order(), embeddedDiagnostics.Select(Describe).Order());
        if (!runs || plainDiagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return;
        }

        (Compilation generated, _) = await Check(Rewrite(embedded));
        Assert.Equal(await RunAndRead(plain, weave: false), await RunAndRead(generated, weave: true));

        static string Describe(Diagnostic d) => $"{d.Id} in line {d.Location.GetMappedLineSpan().StartLinePosition.Line + 1}: {d.GetMessage()}";

        static Task<string> RunAndRead(Compilation compilation, bool weave) =>
            Run(compilation, weave, assembly => assembly.GetType("Output")!.GetField("Text")!.GetValue(null)!.ToString()!);
    }
}
