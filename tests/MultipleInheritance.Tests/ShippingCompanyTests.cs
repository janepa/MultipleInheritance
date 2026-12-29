using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using MultipleInheritance.Weaver;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// A library and an app that use nearly all of C# together (tests/ShippingCompany). The app prints a report. Here, the code
/// runs in several forms, which must all print the same one: with real base classes, too.
/// </summary>
public sealed class ShippingCompanyTests : ProgramTests, IDisposable
{
    private static readonly string Folder = Path.Combine(
        typeof(ShippingCompanyTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "Repository").Value!, "tests", "ShippingCompany");

    /// <summary>Types with several bases can't have real ones, so with real bases the report ends before them.</summary>
    private const string SeveralBases = "# Several bases";
    private const string FolderWithSeveralBases = "Machines";

    /// <summary>Bases that have no members in common, so that their order doesn't matter.</summary>
    private static readonly (string First, string Second)[] Swapped = [("Truck", "Crane"), ("CraneTruck", "WorkBoat"), ("Letter", "Tint")];

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mi-shipping-company");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData(OptimizationLevel.Debug)]
    [InlineData(OptimizationLevel.Release)]
    public async Task EmbeddedBases_PrintTheReport(OptimizationLevel level) =>
        AssertSame(Expected, await Run(code => code, level));

    [Fact]
    public async Task SwappedBases_PrintTheSameReport() =>
        AssertSame(Expected, await Run(
            code => Swapped.Aggregate(code, (text, bases) => text.Replace($": {bases.First}, {bases.Second}", $": {bases.Second}, {bases.First}")),
            OptimizationLevel.Debug));

    [Fact]
    public async Task RealBases_PrintTheSameReport() =>
        AssertSame(Expected[..Expected.IndexOf(SeveralBases, StringComparison.Ordinal)], await Run(code => code.Replace(": object, ", ": "), OptimizationLevel.Debug, realBases: true));

    /// <summary>In Visual Studio, the app sees the source code of the library, not its assembly.</summary>
    [Fact]
    public async Task AReferenceToTheProject_WorksLikeOneToItsAssembly()
    {
        CompilerExtension.CompilerExtension.Apply();
        (Compilation library, List<Diagnostic> diagnostics) = await Check(Create("ShippingCompany.Core", code => code, OptimizationLevel.Debug));
        Assert.Empty(diagnostics);

        (_, diagnostics) = await Check(Create("ShippingCompany.App", code => code, OptimizationLevel.Debug, library: library.ToMetadataReference()));

        Assert.Empty(diagnostics);
    }

    /// <summary>
    /// If this fails after an update of the compiler, C# has something new: use it in the program, together with multiple
    /// inheritance, or add it here with the reason why not.
    /// </summary>
    [Fact]
    public void TheProgram_UsesTheWholeSyntaxOfCSharp()
    {
        string[] unused =
        [
            // Not in the syntax tree of code that compiles, or only used by the compiler itself.
            "None", "List", "BadToken", "BadDirectiveTrivia", "SkippedTokensTrivia", "ConflictMarkerTrivia", "IncompleteMember", "UnknownAccessorDeclaration",
            "DollarToken", "BackslashToken", "SingleQuoteToken", "NameOfKeyword", "InterpolatedStringToken", "RazorContentToken", "ScopedType",

            // Only for scripts and for programs of a single file.
            "ReferenceKeyword", "LoadKeyword", "ReferenceDirectiveTrivia", "LoadDirectiveTrivia", "ShebangDirectiveTrivia", "IgnoredDirectiveTrivia",

            // Only works on Windows: a method with a list of arguments as in C.
            "ArgListKeyword", "ArgListExpression",

            // Needs a reference with another name. SourceFileTests has it.
            "ExternAliasDirective", "AliasKeyword",

            // Not in this version of C# yet.
            "SafeKeyword", "UnsafeExpression",

            // Nothing to do with the bases of a type.
            "WarningsKeyword", "AnnotationsKeyword", "XmlNameAttribute", "ExtensionMemberCref", "PropertyKeyword",
        ];

        var used = new HashSet<string>();
        foreach (SyntaxNode root in SourceFiles("ShippingCompany.Core").Concat(SourceFiles("ShippingCompany.App")).Select(f => Parse(File.ReadAllText(f), f).GetRoot()))
        {
            used.UnionWith(root.DescendantNodesAndTokensAndSelf(descendIntoTrivia: true).Select(n => n.Kind().ToString()));
            used.UnionWith(root.DescendantTrivia(descendIntoTrivia: true).Select(t => t.Kind().ToString()));
        }

        Assert.Equal(unused.Order(), Enum.GetValues<SyntaxKind>().Select(k => k.ToString()).Distinct().Except(used).Order());
    }

    // ------------------------------------------------------------------ building

    private static string Expected { get; } = File.ReadAllText(Path.Combine(Folder, "Report.txt")).ReplaceLineEndings("\n");

    private static IEnumerable<string> SourceFiles(string project, bool realBases = false) =>
        Directory.GetDirectories(Path.Combine(Folder, project))
            .Where(f => Path.GetFileName(f) is not ("bin" or "obj") && !(realBases && Path.GetFileName(f) == FolderWithSeveralBases))
            .Append(Path.Combine(Folder, project))
            .SelectMany(f => Directory.GetFiles(f, "*.cs"));

    /// <summary>The first line that differs says more than two long texts.</summary>
    private static void AssertSame(string expected, string actual) => Assert.Equal(expected.TrimEnd().Split('\n'), actual.TrimEnd().Split('\n'));

    private async Task<string> Run(Func<string, string> change, OptimizationLevel level, bool realBases = false)
    {
        CompilerExtension.CompilerExtension.Apply();
        string library = await Build("ShippingCompany.Core", change, level, realBases);
        string app = await Build("ShippingCompany.App", change, level, realBases, library);

        var context = new AssemblyLoadContext("shipping company", isCollectible: true);
        try
        {
            context.LoadFromStream(new MemoryStream(await File.ReadAllBytesAsync(library, TestContext.Current.CancellationToken)));
            Assembly assembly = context.LoadFromStream(new MemoryStream(await File.ReadAllBytesAsync(app, TestContext.Current.CancellationToken)));
            await using var report = new StringWriter { NewLine = "\n" };
            await (Task)assembly.GetType("ShippingCompany.App.Office")!.GetMethod("WriteAsync")!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [report], null)!;
            return report.ToString();
        }
        finally
        {
            context.Unload();
        }
    }

    private async Task<string> Build(string project, Func<string, string> change, OptimizationLevel level, bool realBases, string? library = null)
    {
        CSharpCompilation compilation = Create(project, change, level, realBases, library is null ? null : MetadataReference.CreateFromFile(library + ".ref"));

        // As the IDE sees it, and as the build compiles it.
        (Compilation asWritten, List<Diagnostic> diagnostics) = await Check(compilation);
        Assert.Empty(diagnostics);
        (Compilation built, diagnostics) = realBases ? (asWritten, []) : await Check(Rewrite(compilation));
        Assert.Empty(diagnostics);

        string path = Path.Combine(_folder.FullName, project + ".dll");
        await using (FileStream assembly = File.Create(path))
        {
            EmitResult result = built.Emit(assembly, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded), cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        }

        await using (FileStream reference = File.Create(path + ".ref"))
        {
            Assert.True(asWritten.Emit(reference, options: new EmitOptions(metadataOnly: true, includePrivateMembers: false), cancellationToken: TestContext.Current.CancellationToken).Success);
        }

        if (!realBases)
        {
            IEnumerable<string> references = GeneratorTests.References.Value.Select(r => r.Display!);
            Assert.Empty(IlWeaver.Weave(path, typeof(InheritanceRuntime).Assembly.Location, library is null ? references : references.Append(library), null).Warnings);
        }

        return path;
    }

    private static CSharpCompilation Create(string project, Func<string, string> change, OptimizationLevel level, bool realBases = false, MetadataReference? library = null)
    {
        // As the package's targets add it.
        string mark = $"[assembly: System.Reflection.AssemblyMetadata(\"{CompilerExtension.CompilerExtension.GenericsMetadataKey}\", \"true\")]";
        return CSharpCompilation.Create(
            project,
            SourceFiles(project, realBases)
                .Select(f => Parse(change(File.ReadAllText(f)), f))
                .Append(Parse(mark, "Mark.cs")),
            library is null ? GeneratorTests.References.Value : GeneratorTests.References.Value.Append(library),
            new CSharpCompilationOptions(
                library is null ? OutputKind.DynamicallyLinkedLibrary : OutputKind.ConsoleApplication,
                nullableContextOptions: NullableContextOptions.Enable,
                allowUnsafe: true,
                optimizationLevel: level,
                warningLevel: 9999,
                specificDiagnosticOptions: [new("CS1591", ReportDiagnostic.Suppress)]));
    }
}
