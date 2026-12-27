using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using MultipleInheritance.SourceGenerator;
using MultipleInheritance.Weaver;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// Takes the code of a test through everything the build does (compiler extension, generator, analyzers, suppressor,
/// rewriter, weaver), and runs it. The tests are in the Programs folder. Their code can use the types in Prelude.cs,
/// and checks its results with <c>Chk</c>.
/// </summary>
public abstract class ProgramTests
{
    [StringSyntax(Language.CSharp)]
    private const string Usings = """
        global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq;
        global using System.Text; global using System.Threading; global using System.Threading.Tasks; global using MultipleInheritance;
        """;

    // Woven, as with the package.
    private static readonly CSharpParseOptions ParseOptions = new(
        LanguageVersion.Latest, DocumentationMode.Diagnose, preprocessorSymbols: [CompilerExtension.CompilerExtension.GenericsSymbol]);

    /// <summary>The code gives no errors or warnings, and the checks in its <c>Main</c> hold.</summary>
    protected Task Runs([StringSyntax(Language.CSharp)] string code)
    {
        Assert.True(HasMain(code), "The code has no Main. Use Compiles instead.");
        return Test([], [code]);
    }

    /// <summary>The code gives no errors or warnings. It has no <c>Main</c>.</summary>
    protected Task Compiles([StringSyntax(Language.CSharp)] string code)
    {
        Assert.False(HasMain(code), "The code has a Main. Use Runs instead.");
        return Test([], [code]);
    }

    /// <summary>
    /// The code gives exactly these errors and warnings, separated by spaces: no others are accepted, neither in the code
    /// as written (what an IDE shows) nor in the rewritten code. If there are only warnings, a <c>Main</c> runs too.
    /// </summary>
    protected Task Reports(string diagnostics, [StringSyntax(Language.CSharp)] string code, [StringSyntax(Language.CSharp)] params string[] otherFiles) =>
        Test(diagnostics.Split(' '), [code, .. otherFiles]);

    private protected static bool HasMain(string code) => code.Contains("static void Main()") || code.Contains("static async Task Main()");

    private protected virtual async Task Test(string[] expected, string[] files)
    {
        CompilerExtension.CompilerExtension.Apply();
        Assert.True(CompilerExtension.CompilerExtension.IsApplied);
        bool runs = files.Any(HasMain);
        CSharpCompilation compilation = Compile(files, runs);

        (Compilation generated, List<Diagnostic> diagnostics) = await Check(compilation);
        Assert.True(
            expected.Order().SequenceEqual(diagnostics.Select(d => d.Id).Distinct().Order()),
            $"Expected '{string.Join(" ", expected)}', but got:\n{string.Join("\n", diagnostics)}");
        if (!runs || diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return;
        }

        (generated, List<Diagnostic> rewritten) = await Check(Rewrite(compilation));
        Assert.DoesNotContain(rewritten, d => diagnostics.All(o => o.Id != d.Id));
        Assert.Empty(await Run(generated, weave: true, assembly => (List<string>)assembly.GetType("Chk")!.GetField("Failures")!.GetValue(null)!));
    }

    private protected static CSharpCompilation Rewrite(CSharpCompilation compilation)
    {
        foreach (RewrittenDocument document in SourceRewriter.Rewrite(compilation, TestContext.Current.CancellationToken))
        {
            string text = document.Header + $"#line 1 \"{document.Original.FilePath}\"\n" + document.Text;
            compilation = compilation.ReplaceSyntaxTree(document.Original, Parse(text, document.Original.FilePath + ".rewritten.cs"));
        }

        return compilation;
    }

    /// <param name="more">Code for another file.</param>
    private protected static CSharpCompilation Compile(string[] files, bool runs, string more = "") => CSharpCompilation.Create(
        "Program",
        files.Select((text, i) => Parse(text.ReplaceLineEndings("\n"), $@"C:\case\{i}.cs"))
            .Append(Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Programs", "Prelude.cs")), @"C:\case\Prelude.cs"))
            .Append(Parse(Usings + more, @"C:\case\Usings.cs")),
        GeneratorTests.References.Value,
        new CSharpCompilationOptions(
            runs ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable,
            allowUnsafe: true,
            warningLevel: 9999,
            specificDiagnosticOptions: [new("CS1591", ReportDiagnostic.Suppress)])); // the code of the tests has no documentation

    private protected static SyntaxTree Parse(string text, string path) =>
        CSharpSyntaxTree.ParseText(SourceText.From(text, Encoding.UTF8), ParseOptions, path);

    private protected static async Task<(Compilation Generated, List<Diagnostic> Diagnostics)> Check(CSharpCompilation compilation)
    {
        CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: ParseOptions)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation generated, out ImmutableArray<Diagnostic> reported, TestContext.Current.CancellationToken);
        ImmutableArray<Diagnostic> all = await generated
            .WithAnalyzers(
                [new ImplicitDowncastAnalyzer(), new StructFieldCopyAnalyzer(), new PassedBaseAnalyzer(), new TypeTestSuppressor(), LiveDiagnostics()],
                new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), null, concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false))
            .GetAllDiagnosticsAsync(TestContext.Current.CancellationToken);

        // Visual Studio Code shows what the analyzer reports, everything else what the generator reports.
        ILookup<bool, Diagnostic> live = all.ToLookup(d => reported.Any(r => r.Id == d.Id));
        Assert.Equal(string.Join("\n", reported.Select(d => d.ToString()).Order()), string.Join("\n", live[true].Select(d => d.ToString()).Order()));
        return (generated, live[false].Concat(reported).Where(d => !d.IsSuppressed && d.Severity >= DiagnosticSeverity.Warning && !IsAboutVehicle(d)).ToList());
    }

    /// <summary>Car and Boat of the prelude have the same base class on purpose, in many tests about something else.</summary>
    private static bool IsAboutVehicle(Diagnostic diagnostic) =>
        diagnostic.Id == "MI0023" && diagnostic.GetMessage().Contains("contains 'Vehicle' twice", StringComparison.Ordinal);

    /// <summary>The analyzer, as it is in Visual Studio Code.</summary>
    private static LiveDiagnosticsAnalyzer LiveDiagnostics()
    {
        typeof(LiveDiagnosticsAnalyzer).GetProperty("IsNeeded", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, true);
        return new LiveDiagnosticsAnalyzer();
    }

    /// <summary>Weaves the assembly (unless it has no several bases), runs its <c>Main</c> and returns what <paramref name="read"/> finds in it.</summary>
    private protected static async Task<T> Run<T>(Compilation compilation, bool weave, Func<Assembly, T> read)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("mi-program");
        var context = new AssemblyLoadContext("program", isCollectible: true);
        try
        {
            string path = Path.Combine(folder.FullName, "Program.dll");
            // Portable: the default is the format that only Windows can write.
            string pdb = Path.ChangeExtension(path, ".pdb");
            EmitResult result;
            await using (FileStream assemblyFile = File.Create(path), pdbFile = File.Create(pdb))
            {
                result = compilation.Emit(
                    assemblyFile,
                    pdbFile,
                    options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: pdb),
                    cancellationToken: TestContext.Current.CancellationToken);
            }

            Assert.True(result.Success, string.Join("\n", result.Diagnostics));
            if (weave)
            {
                IlWeaver.Weave(path, typeof(InheritanceRuntime).Assembly.Location, GeneratorTests.References.Value.Select(r => r.Display!), null);
            }

            Assembly assembly = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(path)));
            object?[]? arguments = assembly.EntryPoint!.GetParameters().Length == 0 ? null : [Array.Empty<string>()];
            if (assembly.EntryPoint.Invoke(null, BindingFlags.DoNotWrapExceptions, null, arguments, null) is Task task)
            {
                await task;
            }

            return read(assembly);
        }
        finally
        {
            context.Unload();
            folder.Delete(recursive: true);
        }
    }
}
