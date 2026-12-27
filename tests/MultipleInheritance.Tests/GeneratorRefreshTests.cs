using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;
using MultipleInheritance.CodeFixes;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>Changes a setting of the whole process (how IDE workspaces run generators): nothing runs alongside.</summary>
[CollectionDefinition(nameof(GeneratorExecution), DisableParallelization = true)]
public sealed class GeneratorExecution;

/// <summary>
/// Visual Studio's "Balanced" setting for source generators (its default) runs them again only on save or build. The
/// IDE components ask for a run when a type's overrides change. Roslyn's own workspace here, set to Balanced.
/// </summary>
[Collection(nameof(GeneratorExecution))]
public class GeneratorRefreshTests
{
    [StringSyntax(Language.CSharp)]
    private const string Bases = """
        public class Animal { }
        public class Log
        {
            public virtual void Write(string text) { }
            public virtual string Prefix => "log";
        }
        public class Radio { public int Channel; }
        public class Box<T> { public T? Content; }
        public struct Point { public int X; }
        """;

    [StringSyntax(Language.CSharp)]
    private const string Robot = """
        using MultipleInheritance;
        public partial class Robot : Animal, Log
        {
            public override string Prefix => "robot";
        }
        """;

    // lang=c#-test
    [Theory]
    [InlineData("CS0111", Robot, "    public override string", "    public override void Write(string text) => base.Write(text);\n    public override string")] // written or completed
    [InlineData("CS0103", Robot, "Log\n{", "Log, Radio\n{ public int M() => Channel;")]
    [InlineData("CS0103", "public partial class Robot : Animal { }", "Animal { }", "Animal, Radio { public int M() => Channel; }")] // the second base
    [InlineData("CS1061", "public partial class Robot : Animal, Box<int> { }", "<int> { }", "<string> { public int M() => Content.Length; }")]
    [InlineData("CS0103", "public partial class Robot<T> : Animal { }", "Animal { }", "Animal, Box<T> { public T? M() => Content; }")]
    [InlineData("CS0103", "public partial struct Robot : Point { }", "Point { }", "Point, Radio { public int M() => Channel; }")]
    public async Task InBalancedMode_AChangedType_HasTheGeneratorRunAgain(string before, string code, string replaced, string text)
    {
        using var balanced = new BalancedGenerators();
        (Workspace workspace, Document robot) = await Open(code);

        // After the generator ran: its code from before doesn't fit.
        string old = (await robot.GetTextAsync(TestContext.Current.CancellationToken)).ToString();
        string written = old.Replace(replaced, text, StringComparison.Ordinal);
        Assert.NotEqual(old, written);
        Write(workspace, robot, written);
        Assert.Contains(before, await Errors(workspace, robot.Project.Id));   // what Visual Studio showed until a save

        await Check(workspace, robot);

        Assert.Empty(await ErrorsAfterAWhile(workspace, robot));

        // Now they agree, so the IDE isn't asked again and again.
        Compilation compilation = (await workspace.CurrentSolution.GetProject(robot.Project.Id)!.GetCompilationAsync(TestContext.Current.CancellationToken))!;
        (string generated, string current) = GeneratorRefresh.ListedBases(
            compilation.GetSymbolsWithName("Robot", SymbolFilter.Type, TestContext.Current.CancellationToken).OfType<INamedTypeSymbol>().Single(),
            compilation,
            TestContext.Current.CancellationToken);
        Assert.Equal(generated, current);
        Assert.NotEmpty(current);
    }

    /// <summary>The request for the first time comes when the override is gone again, so the second time needs its own.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the IDE didn't look at the code in between
    public async Task InBalancedMode_AChangeThatWasUndone_CanBeMadeAgain(bool checkedBetween)
    {
        using var balanced = new BalancedGenerators();
        (Workspace workspace, Document robot) = await Open(Robot);
        string old = (await robot.GetTextAsync(TestContext.Current.CancellationToken)).ToString();
        string written = old.Replace("    public override string", "    public override void Write(string text) { }\n    public override string", StringComparison.Ordinal);
        Write(workspace, robot, written);
        await Check(workspace, robot);
        Write(workspace, robot, old);
        if (checkedBetween)
        {
            await Check(workspace, robot);
        }

        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        Assert.Empty(await Errors(workspace, robot.Project.Id));

        Write(workspace, robot, written);
        Assert.Contains("CS0111", await Errors(workspace, robot.Project.Id));
        await Check(workspace, robot);

        Assert.Empty(await ErrorsAfterAWhile(workspace, robot));
    }

    private static async Task<(Workspace Workspace, Document Robot)> Open([StringSyntax(Language.CSharp)] string code)
    {
        CompilerExtension.CompilerExtension.Apply();
        var workspace = new AdhocWorkspace(MefHostServices.Create(MefHostServices.DefaultAssemblies));
        Project project = workspace.AddProject("Refresh", LanguageNames.CSharp)
            .WithParseOptions(CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithMetadataReferences(GeneratorTests.References.Value)
            .AddAnalyzerReference(new AnalyzerFileReference(typeof(SourceGenerator.InheritsGenerator).Assembly.Location, new Loader()));
        project = project.AddDocument("Bases.cs", Bases).Project;
        Document robot = project.AddDocument("Robot.cs", "#nullable enable\n" + code.ReplaceLineEndings("\n"));
        Assert.True(workspace.TryApplyChanges(robot.Project.Solution));
        Assert.Empty(await Errors(workspace, robot.Project.Id));
        return (workspace, robot);
    }

    private static void Write(Workspace workspace, Document document, string text) =>
        Assert.True(workspace.TryApplyChanges(workspace.CurrentSolution.WithDocumentText(document.Id, SourceText.From(text))));

    /// <summary>What the IDE does after an edit.</summary>
    private static Task Check(Workspace workspace, Document document) =>
        GeneratorRefresh.RequestIfStaleAsync(workspace.CurrentSolution.GetDocument(document.Id)!, TestContext.Current.CancellationToken);

    private static async Task<string[]> ErrorsAfterAWhile(Workspace workspace, Document document)
    {
        string[] errors = [];
        for (int attempt = 0; attempt < 100; attempt++)   // the workspace handles requests after 1.5 seconds
        {
            errors = await Errors(workspace, document.Project.Id);
            if (errors.Length == 0)
            {
                break;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        return errors;
    }

    private static async Task<string[]> Errors(Workspace workspace, ProjectId project)
    {
        Compilation? compilation = await workspace.CurrentSolution.GetProject(project)!.GetCompilationAsync(TestContext.Current.CancellationToken);
        return compilation!.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id).ToArray();
    }

    /// <summary>
    /// Sets Roslyn's default workspace configuration (internal: <c>WorkspaceConfigurationOptions.Default</c>) to the
    /// Balanced generator setting, and back when disposed.
    /// </summary>
    private sealed class BalancedGenerators : IDisposable
    {
        private readonly object _options;
        private readonly FieldInfo _field;
        private readonly object _previous;

        public BalancedGenerators()
        {
            Type type = typeof(Workspace).Assembly.GetType("Microsoft.CodeAnalysis.Host.WorkspaceConfigurationOptions", throwOnError: true)!;
            _options = type.GetField("Default", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            _field = type.GetField("<SourceGeneratorExecution>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!;
            _previous = _field.GetValue(_options)!;
            _field.SetValue(_options, Enum.Parse(_field.FieldType, "Balanced"));
        }

        public void Dispose() => _field.SetValue(_options, _previous);
    }

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath)
        {
        }

        public Assembly LoadFromPath(string fullPath) => Assembly.LoadFrom(fullPath);
    }
}
