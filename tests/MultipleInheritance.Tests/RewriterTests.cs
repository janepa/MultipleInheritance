using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using MultipleInheritance.SourceGenerator;
using MultipleInheritance.Weaver;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// Compiles sources the way the IDE sees them (generator + suppressor, no rewriter) and runs the
/// build-time source rewriter in-process.
/// </summary>
public class RewriterTests
{
    [StringSyntax(Language.CSharp)]
    private const string Mustang = """
        [Inherits<Horse>, Inherits<int>]
        public partial class Mustang
        {
        """;

    [Fact]
    public async Task TypeTestsOnTheDerivedType_AreValidCSharp()
    {
        ImmutableArray<Diagnostic> diagnostics = await CompileAsIde(Mustang + /*lang=c#-test*/ """
                public bool Is() => this is int or Horse;
                public bool IsAncestor() => this is Animal { Name: "x" } a && a.Name.Length > 0;
                public bool IsSelf() => this is Mustang;
                public string Switch() => this switch { Horse { Speed: > 3 } h => "fast", int n and > 5 => "big", _ => "other" };
                public Animal Cast() => (Animal)this;
                public Horse Convert() => this;
                public string Statement()
                {
                    switch (this)
                    {
                        case Horse h when h.Speed > 1: return "horse";
                        case int: return "int";
                        default: return "other";
                    }
                }
            }
            """);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task SwitchWithAnArmForABase_IsExhaustive()
    {
        ImmutableArray<Diagnostic> diagnostics = await CompileAsIde(Mustang + /*lang=c#-test*/ """
                public int Exhaustive() => this switch { int n and > 5 => n, Horse h => h.Speed };
                public int Ancestor() => this switch { Animal a => 1 };
                public int BareType() => this switch { Horse { Speed: > 3 } => 1, int and > 5 => 2, Animal => 3 };
            }
            """);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task SwitchWithoutAnArmForABase_StillWarns()
    {
        ImmutableArray<Diagnostic> diagnostics = await CompileAsIde(Mustang + /*lang=c#-test*/ """
                public int NotExhaustive() => this switch { Horse { Speed: > 3 } => 1, int and > 5 => 2 };
            }
            """);

        Assert.Contains(diagnostics, d => d.Id == "CS8509");
    }

    [Fact]
    public async Task ExplicitDowncasts_Compile_ImplicitOnesAndImpossibleTestsDoNot()
    {
        ImmutableArray<Diagnostic> diagnostics = await CompileAsIde(Mustang + /*lang=c#-test*/ """
                public static Mustang Downcast(Horse horse) => (Mustang)horse;
                public static Mustang? DowncastAncestor(Horse? horse) => (Mustang?)horse;
                public static bool IsDowncast(Animal animal) => animal is Mustang;
                public bool Impossible() => this is string { Length: 1 };
                public static Mustang Implicit(Horse horse) => horse;
                public static Mustang FromStructBase(int number) => (Mustang)number;
            }
            """);

        Assert.Equal(["CS8121", "MI0008", "MI0009"], diagnostics.Select(d => d.Id).Order());
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
    }

    [Fact]
    public void IsTypeDowncast_GoesThroughObject()
    {
        (string? text, _, ImmutableArray<Diagnostic> errors) = RewriteAndCompile(Mustang + /*lang=c#-test*/ """
                public static bool IsMustang(Animal animal) => animal is Mustang;
            }
            """);

        Assert.Empty(errors);
        Assert.Contains("(new global::MultipleInheritance.TypeTestInput(animal).Value) is Mustang", text);
    }

    [Fact]
    public void DerivedTypeSwitch_WithCorrelatedTests_GetsSeparateInputs()
    {
        (string? text, string header, ImmutableArray<Diagnostic> errors) = RewriteAndCompile(Mustang + /*lang=c#-test*/ """
                public string Switch() => this switch { Horse { Speed: > 3 } => "fast", int n and > 5 => "big", Animal a => a.Name };
            }
            """);

        Assert.Empty(errors);
        Assert.Equal("", header);
        Assert.Contains("(new global::MultipleInheritance.TypeTestInput(this) switch", text);
        Assert.Contains("{ Next.Next.Value: Animal a }", text);
    }

    [Fact]
    public void ObjectSwitch_WithCorrelatedTests_GetsSeparateInputs()
    {
        (string? text, _, ImmutableArray<Diagnostic> errors) = RewriteAndCompile(Mustang + /*lang=c#-test*/ """
                public static string Correlated(object o) => o switch { Horse { Speed: > 9 } => "fast", int => "int", _ => "?" };
            }
            """);

        Assert.Empty(errors);
        Assert.Contains("{ Value: Horse { Speed: > 9 } }", text);
        Assert.Contains("{ Next.Value: int }", text);
    }

    [Fact]
    public void PropertySubpattern_WithCorrelatedTests_UsesTheTypeTestsExtension()
    {
        (string? text, string header, ImmutableArray<Diagnostic> errors) = RewriteAndCompile(Mustang + /*lang=c#-test*/ """
                public static bool Nested(Stable stable) => stable is { Resident: Horse { Speed: > 9 } or int or null };
            }

            public sealed record Stable(Mustang Resident);
            """);

        Assert.Empty(errors);
        Assert.Contains("using global::MultipleInheritance.Rewriting;", header);
        Assert.Contains("{ Resident: { __TypeTests.Value: Horse { Speed: > 9 } } or { __TypeTests.Next.Value: int } or null }", text);
    }

    [Fact]
    public void ConstructsWithErrors_AreNotRewritten_SoTheBuildReportsWhatTheIdeReports()
    {
        (string? text, _, ImmutableArray<Diagnostic> errors) = RewriteAndCompile(Mustang + /*lang=c#-test*/ """
                public bool Mixed() => this is string or Horse or int;
            }
            """);

        Assert.Null(text);
        Assert.Contains(errors, d => d.Id == "CS8121");
    }

    [Fact]
    public void Switch_WithUnrelatedTests_IsLeftAlone()
    {
        (string? text, _, ImmutableArray<Diagnostic> errors) = RewriteAndCompile(Mustang + /*lang=c#-test*/ """
                public static string Unrelated(object o) => o switch { string => "s", Point => "p", _ => "?" };
            }
            """);

        Assert.Null(text);
        Assert.Empty(errors);
    }

    [Fact]
    public void AndChain_GivesEveryTypeTestTheOriginalObject()
    {
        MultipleInheritance.CompilerExtension.CompilerExtension.Apply();
        (string? text, string header, ImmutableArray<Diagnostic> errors) = RewriteAndCompile("""
            [Inherits<Horse>, Inherits<Point>, Inherits<System.DateTime>]
            public partial class Carousel { }

            public static class Uses
            {
                public static bool Chain(object o) => o is Horse h and System.DateTime { Day: > 0 } s and Point p;
                public static bool Negated(Carousel c) => c is Point and not System.DateTime;
                public static bool Classes(Carousel c) => c is Horse { Speed: 1 } and Animal;
            }
            """, optOut: false);

        Assert.Empty(errors);
        Assert.Contains("using global::MultipleInheritance.Rewriting;", header);
        Assert.Contains("o is { __TypeTests.Value: Horse h } and { __TypeTests.Next.Value: System.DateTime { Day: > 0 } s } and { __TypeTests.Next.Next.Value: Point p }", text);
        Assert.Contains("c is { __TypeTests.Value: Point } and { __TypeTests.Next.Value: not System.DateTime }", text);
        Assert.Contains("c is { __TypeTests.Value: Horse { Speed: 1 } } and { __TypeTests.Next.Value: Animal };", text);
    }

    /// <summary>
    /// A breakpoint goes to the statement on its line. Inside a rewritten statement, columns may be off, but never lines.
    /// </summary>
    [Theory]
    [InlineData(true, /*lang=c#-test*/ """
                if (o is Horse or int) x++; else x--;
                switch (o) { case Horse { Speed: 9 }: x++; break; case int: x += 2; break; }
                while (o is Horse or int) { x++; break; }
                int Local() { if (o is Horse or int) return 1; return 2; }
                return x + Local();
        """)]
    [InlineData(false, /*lang=c#-test*/ """
                System.Func<int> f = () => { if (o is Horse or int) x++; return x; };
                x += o switch { Horse => 1, int => 2, _ => f() }; x++;
                return o is Horse or int
                    ? x : f();
        """)]
    public void Breakpoints_StayOnTheirStatement(bool columns, [StringSyntax(Language.CSharp)] string body)
    {
        CSharpCompilation compilation = CreateCompilation(
            Mustang + "}\npublic static class Uses\n{\n    public static int M(object o, int x)\n    {\n" + body + "\n    }\n}\n", out SyntaxTree code);
        RewrittenDocument document = SourceRewriter.Rewrite(compilation, TestContext.Current.CancellationToken).Single(d => d.Original == code);
        CSharpCompilation rewritten = compilation.ReplaceSyntaxTree(
            code, Parse(document.Header + $"#line 1 \"{code.FilePath}\"\n" + document.Text));

        Assert.Equal(Breakpoints(compilation.ReplaceSyntaxTree(code, Parse(code.ToString()))), Breakpoints(rewritten));

        SyntaxTree Parse(string text) => CSharpSyntaxTree.ParseText(text, (CSharpParseOptions)code.Options, code.FilePath, Encoding.UTF8, TestContext.Current.CancellationToken);

        List<(int Line, int Column, int EndLine)> Breakpoints(CSharpCompilation compilation)
        {
            using var symbols = new MemoryStream();
            EmitResult result = Generate(compilation).Emit(new MemoryStream(), symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
            Assert.True(result.Success, string.Join("\n", result.Diagnostics));
            symbols.Position = 0;
            using MetadataReaderProvider provider = MetadataReaderProvider.FromPortablePdbStream(symbols);
            MetadataReader reader = provider.GetMetadataReader();
            return
            [
                .. reader.MethodDebugInformation.Select(reader.GetMethodDebugInformation)
                    .Where(m => !m.Document.IsNil && reader.GetString(reader.GetDocument(m.Document).Name) == code.FilePath)
                    .SelectMany(m => m.GetSequencePoints())
                    .Where(p => !p.IsHidden)
                    .Select(p => (p.StartLine, columns ? p.StartColumn : 0, p.EndLine))
                    .Distinct().Order(),
            ];
        }
    }

    [Fact]
    public void LineThatIsTooLongForADirective_StillCompiles()
    {
        (string? text, _, ImmutableArray<Diagnostic> errors) = RewriteAndCompile(
            Mustang + "}\nclass Long { bool M(object o) { bool b = o is Horse or int; return b; } /*" + new string('-', 70_000) + "*/ }");

        Assert.Contains("TypeTestInput", text);
        Assert.Empty(errors);
    }

    private static CSharpCompilation CreateCompilation(string source, out SyntaxTree code, bool optOut = true)
    {
        // Standard type rules unless asked: most of these tests are about the generator, suppressor and rewriter on their own.
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        if (optOut)
        {
            options = options.WithPreprocessorSymbols(MultipleInheritance.CompilerExtension.CompilerExtension.OptOutSymbol);
        }

        SyntaxTree bases = CSharpSyntaxTree.ParseText(GeneratorTests.Bases, options, "Bases.cs", Encoding.UTF8);
        code = CSharpSyntaxTree.ParseText("using MultipleInheritance;\n" + source, options, "Code.cs", Encoding.UTF8);
        return CSharpCompilation.Create(
            "RewriterTest",
            [bases, code],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    }

    private static Compilation Generate(Compilation compilation)
    {
        var options = (CSharpParseOptions)compilation.SyntaxTrees.First().Options;
        CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return output;
    }

    /// <summary>Warnings and errors the IDE would show: generator and suppressor run, the rewriter does not.</summary>
    private static async Task<ImmutableArray<Diagnostic>> CompileAsIde([StringSyntax(Language.CSharp)] string source)
    {
        Compilation compilation = Generate(CreateCompilation(source, out _));
        ImmutableArray<Diagnostic> diagnostics = await compilation
            .WithAnalyzers(
                [new TypeTestSuppressor(), new ImplicitDowncastAnalyzer()],
                new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), null, concurrentAnalysis: false, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false))
            .GetAllDiagnosticsAsync(TestContext.Current.CancellationToken);
        return diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning && !d.IsSuppressed).ToImmutableArray();
    }

    private static (string? Text, string Header, ImmutableArray<Diagnostic> Errors) RewriteAndCompile([StringSyntax(Language.CSharp)] string source, bool optOut = true)
    {
        CSharpCompilation compilation = CreateCompilation(source, out SyntaxTree code, optOut);
        RewrittenDocument? document = SourceRewriter.Rewrite(compilation).SingleOrDefault(d => d.Original == code);
        if (document is not null)
        {
            compilation = compilation.ReplaceSyntaxTree(code, CSharpSyntaxTree.ParseText(document.Header + document.Text, (CSharpParseOptions)code.Options, "Code.cs"));
        }

        ImmutableArray<Diagnostic> errors = Generate(compilation).GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        return (document?.Text, document?.Header ?? "", errors);
    }
}
