using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using MultipleInheritance.SourceGenerator;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// The rules of the .NET SDK, Visual Studio and VS Code that would advise something wrong about multiple inheritance, with
/// their own analyzers: the suppressor hides them there (MIS0005 to MIS0008) and leaves them alone elsewhere.
/// </summary>
public sealed class IdeRuleTests
{
    [StringSyntax(Language.CSharp)]
    private const string Types = """
        public class Car { public int Seats; }
        public class Boat { public int Draft; }
        public class Truck : Car { }
        public partial class Amphibian : Car, Boat { }
        public enum Color { Red, Green }

        """;

    // lang=c#-test
    [Theory]
    [InlineData("IDE0004", "public static Amphibian M(Boat b) => (Amphibian)b;", null)]
    [InlineData("IDE0004", "public static Car M(Truck t) => (Car)t;", false)]
    [InlineData("IDE0072", "public static int M(Amphibian a) => a switch { Boat => 1 };", true)]
    [InlineData("IDE0072", "public static int M(Color c) => c switch { Color.Red => 1 };", false)]
    [InlineData("IDE0010", "public static void M(Amphibian a) { switch (a) { case Boat: break; } }", true)]
    [InlineData("IDE0010", "public static void M(Amphibian a) { switch (a) { case Boat b: break; } }", true)]
    [InlineData("IDE0010", "public static void M(Color c) { switch (c) { case Color.Red: break; } }", false)]
    [InlineData("CA2021", "public static int M(List<Boat> b) => b.OfType<Amphibian>().Count();", true)]
    [InlineData("CA2021", "public static int M(Amphibian[] a) => a.Cast<Boat>().Count();", true)]
    [InlineData("CA2021", "public static int M(IEnumerable<Car> c) => Enumerable.OfType<Boat>(c).Count();", true)]
    [InlineData("CA2021", "public static int M(List<Truck> t) => t.OfType<Boat>().Count();", false)]
    [InlineData("CA1852", "internal class Hull { } public partial class Raft : Car, Hull { }", true)]
    [InlineData("CA1852", "internal class Hull { } public static object M() => new Hull();", false)]
    public async Task WrongAdvice_IsSuppressed(string id, string member, bool? suppressed)
    {
        CompilerExtension.CompilerExtension.Apply();
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "IdeRules",
            [CSharpSyntaxTree.ParseText("#nullable enable\nusing System.Collections.Generic;\nusing System.Linq;\n" + Types + "public static partial class Uses { " + member + " }", options, "Code.cs", cancellationToken: TestContext.Current.CancellationToken)],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, specificDiagnosticOptions: [new(id, ReportDiagnostic.Warn)]));
        CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation generated, out _, TestContext.Current.CancellationToken);

        ImmutableArray<Diagnostic> diagnostics = await generated
            .WithAnalyzers(
                [IdeAnalyzer(id), new TypeTestSuppressor()],
                new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), null, concurrentAnalysis: false, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: true))
            .GetAllDiagnosticsAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id == "AD0001");
        List<Diagnostic> found = diagnostics.Where(d => d.Id == id && d.Location.SourceTree?.FilePath == "Code.cs").ToList();
        if (suppressed is null)
        {
            Assert.Empty(found); // the compiler extension already prevents it
            return;
        }

        Assert.NotEmpty(found); // otherwise the IDE no longer says this, and the suppression isn't needed
        Assert.All(found, d => Assert.Equal(suppressed.Value, d.IsSuppressed));
    }

    private static DiagnosticAnalyzer IdeAnalyzer(string id) =>
        (id.StartsWith("CA", StringComparison.Ordinal) ? SdkAnalyzers() : Assembly.Load("Microsoft.CodeAnalysis.CSharp.Features")).GetTypes()
            .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(DiagnosticAnalyzer)) && t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t => (DiagnosticAnalyzer)Activator.CreateInstance(t)!)
            .First(a => a.SupportedDiagnostics.Any(d => d.Id == id));

    /// <summary>The analyzers that the SDK runs in every build.</summary>
    private static Assembly SdkAnalyzers()
    {
        string folder = typeof(IdeRuleTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "SdkAnalyzers").Value!;
        return Assembly.LoadFrom(Path.Combine(folder, "Microsoft.CodeAnalysis.NetAnalyzers.dll"));
    }
}
