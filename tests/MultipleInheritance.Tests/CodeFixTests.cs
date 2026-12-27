using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using MultipleInheritance.CodeFixes;
using MultipleInheritance.SourceGenerator;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>Applies the IDE quick fixes in a workspace and checks that the result compiles.</summary>
public class CodeFixTests
{
    [StringSyntax(Language.CSharp)]
    private const string Showjumper = """
        [Inherits<Horse>, Inherits<Bird>]
        public partial class Showjumper { public string Name => AsHorse.Name; }

        public static class Uses
        {

        """;

    // lang=c#-test
    [Theory]
    // Base to derived in a pattern (CS8121): test through object.
    [InlineData("public static bool M(Animal x) => x is Showjumper p;", "public static bool M(Animal x) => x is object and Showjumper p;")]
    [InlineData("public static bool M(Horse h) => h is Showjumper { Wings: 2 } p && p.Speed > 0;",
        "public static bool M(Horse h) => h is object and Showjumper { Wings: 2 } p && p.Speed > 0;")]
    [InlineData("public static bool M(Horse h) => h is not Showjumper;", "public static bool M(Horse h) => h is not (object and Showjumper);")]
    [InlineData("public static int M(Horse h) => h switch { Showjumper p => 1, _ => 0 };",
        "public static int M(Horse h) => h switch { object and Showjumper p => 1, _ => 0 };")]
    [InlineData("public static int M(Horse h) { switch (h) { case Showjumper: return 1; default: return 0; } }",
        "public static int M(Horse h) { switch (h) { case object and Showjumper: return 1; default: return 0; } }")]
    // Two unrelated bases combined with 'and' (CS8121): one test per base.
    [InlineData("public static bool M(Showjumper p) => p is Horse and Bird;", "public static bool M(Showjumper p) => p is Horse && p is Bird;")]
    [InlineData("public static bool M(Showjumper p) => !(p is Horse { Speed: > 1 } h and Bird b);",
        "public static bool M(Showjumper p) => !(p is Horse { Speed: > 1 } h && p is Bird b);")]
    [InlineData("public static bool M(Showjumper p) => p is Horse and Bird == true;",
        "public static bool M(Showjumper p) => (p is Horse && p is Bird) == true;")]
    [InlineData("public static bool M(object o) => o is Horse { Speed: > 1 } and not Bird;",
        "public static bool M(object o) => o is Horse { Speed: > 1 } && o is not Bird;")]
    // 'as' (CS0039): a cast for derived to base, through object for base to derived.
    [InlineData("public static Bird? M(Showjumper p) => p as Bird;", "public static Bird? M(Showjumper p) => (Bird)p;")]
    [InlineData("public static Showjumper? M(Horse h) => h as Showjumper;", "public static Showjumper? M(Horse h) => (object)h as Showjumper;")]
    // Implicit downcast (MI0008): add the cast.
    [InlineData("public static Showjumper M(Horse h) => h;", "public static Showjumper M(Horse h) => (Showjumper)h;")]
    // The parts around the test keep their meaning.
    [InlineData("public static int M(Showjumper p) => p is Horse and Bird ? 1 : 2;", "=> p is Horse && p is Bird ? 1 : 2;")]
    [InlineData("public static bool M(Showjumper p) => p is (Horse h and Bird b);", "=> p is Horse h && p is Bird b;")]
    [InlineData("public static bool M(Showjumper p) => p is Horse and Bird and { Wings: 2 };", "=> p is Horse && p is Bird && p is { Wings: 2 };")]
    [InlineData("public static Showjumper? M(Horse h, bool b) => (b ? h : null) as Showjumper;", "=> (object)(b ? h : null) as Showjumper;")]
    public async Task QuickFix_RewritesToAFormThatCompiles(string before, string after)
    {
        (Document document, ImmutableArray<Diagnostic> diagnostics) = await OpenAsync(Showjumper + before + "\n}\n");
        Diagnostic diagnostic = Assert.Single(diagnostics, d => new TypeTestCodeFixProvider().FixableDiagnosticIds.Contains(d.Id));

        CodeAction? action = await FirstFixAsync(document, diagnostic);
        Assert.NotNull(action);
        Document fixedDocument = await ApplyAsync(document, action);
        SourceText text = await fixedDocument.GetTextAsync(TestContext.Current.CancellationToken);
        Assert.Contains(after, text.ToString());

        (_, ImmutableArray<Diagnostic> remaining) = await DiagnoseAsync(fixedDocument);
        Assert.Empty(remaining.Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    // lang=c#-test
    [Theory]
    [InlineData("public static bool M(Horse h) => h is Bird b;")]
    [InlineData("public static Bird? M(Horse h) => h as Bird;")]
    public async Task ErrorsWithoutMultipleInheritance_GetNoFix(string code)
    {
        (Document document, ImmutableArray<Diagnostic> diagnostics) = await OpenAsync(Showjumper + code + "\n}\n");
        Diagnostic diagnostic = Assert.Single(diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        Assert.Null(await FirstFixAsync(document, diagnostic));
    }

    [StringSyntax(Language.CSharp)]
    private const string Generic = """
        using System;
        using System.Collections.Generic;

        public class Crate<T> { public T? Content; }

        public partial class Showjumper : Horse, Bird { }

        public partial class Two : Horse, Crate<int>, Crate<string> { public new int Content; }

        public partial class Marker : Horse, Point { }

        public static class Uses
        {
            static void Open<T>(Crate<T> crate) { }
            static void Load<T>(this Crate<T> crate, int count) { }
            static void Feed(Bird bird) { }
            static void Plot(Point point) { }
            static void FeedAll(List<Bird> birds, int count = 1) { }

        """;

    // lang=c#-test
    [Theory]
    // CS0411: one fix for each base that could be meant.
    [InlineData("static void M(Two two) => Open(two);", "=> Open<int>(two);", "Use 'Open<int>'")]
    [InlineData("static void M(Two two) => Open(two);", "=> Open<string>(two);", "Use 'Open<string>'")]
    [InlineData("static void M(Two two) => Uses.Open(crate: two);", "=> Uses.Open<int>(crate: two);", "Use 'Open<int>'")]
    [InlineData("static void M(Two two) => two.Load(3);", "=> two.Load<int>(3);", "Use 'Load<int>'")]
    [InlineData("static void M(Two? two) => two?.Load(3);", "=> two?.Load<string>(3);", "Use 'Load<string>'")]
    // Arrays and lists of another type: a copy.
    [InlineData("static Bird[] M(Showjumper[] all) => all;", "=> [.. all];", "Copy with '[.. all]'")]
    [InlineData("static void M(List<Showjumper> all) { IList<Bird> birds = all; }", "IList<Bird> birds = [.. all];", "Copy with '[.. all]'")]
    [InlineData("static void M(List<Showjumper> all) => FeedAll(all);", "FeedAll([.. all]);", "Copy with '[.. all]'")]
    [InlineData("static void M(List<Showjumper> all) => FeedAll(count: 2, birds: all);", "FeedAll(count: 2, birds: [.. all]);", "Copy with '[.. all]'")]
    // A method for a struct base as a delegate for the type.
    [InlineData("static void M(List<Marker> all) => all.ForEach(Plot);", "all.ForEach(obj => Plot(obj));", "Use 'obj => Plot(obj)'")]
    [InlineData("static Action<Marker> M() => Uses.Plot;", "=> obj => Uses.Plot(obj);", "Use 'obj => Uses.Plot(obj)'")]
    [InlineData("static event Action<Marker>? Hit; static void M() => Hit += Plot;", "Hit += obj => Plot(obj);", "Use 'obj => Plot(obj)'")]
    public async Task GenericsFix_MakesTheCodeCompile(string before, string after, string title)
    {
        (Document document, ImmutableArray<Diagnostic> diagnostics) = await OpenAsync(Generic + before + "\n}\n", withExtension: true);
        Diagnostic diagnostic = Assert.Single(diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        CodeAction action = Assert.Single(await FixesAsync(new GenericsCodeFixProvider(), document, diagnostic), a => a.Title == title);
        Document fixedDocument = await ApplyAsync(document, action);
        SourceText text = await fixedDocument.GetTextAsync(TestContext.Current.CancellationToken);
        Assert.Contains(after, text.ToString());

        (_, ImmutableArray<Diagnostic> remaining) = await DiagnoseAsync(fixedDocument);
        Assert.Empty(remaining.Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    // lang=c#-test
    [Theory]
    [InlineData(
        "public class A\n    : Horse, // real\n      Bird // embedded\n{ }",
        "public class A\n    : Bird, // real\n      Horse // embedded\n{ }")]
    public async Task GenericsFix_MovesTheConstraintsClassFirst(string before, string after)
    {
        // A library without the package: .NET checks its constraint.
        MetadataReference library = Library("public static class Aviary { public static void Add<T>() where T : System.Exception { } }");
        string Code(string bases) => bases.Replace("Bird", "System.Exception").Replace("class A", "partial class A") + "\npublic static class Uses { static void M() => Aviary.Add<A>(); }\n";
        (Document document, ImmutableArray<Diagnostic> diagnostics) = await OpenAsync(Code(before), withExtension: true, library);
        Diagnostic diagnostic = Assert.Single(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("CS0311", diagnostic.Id);

        CodeAction action = Assert.Single(await FixesAsync(new GenericsCodeFixProvider(), document, diagnostic));
        Assert.Equal("Move 'System.Exception' first in 'class A', to make it the real base class", action.Title);
        string text = (await (await ApplyAsync(document, action)).GetTextAsync(TestContext.Current.CancellationToken)).ToString();
        Assert.Contains(Code(after), text);

        (_, ImmutableArray<Diagnostic> remaining) = await OpenAsync(Code(after), withExtension: true, library);
        Assert.Empty(remaining.Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    // lang=c#-test
    [Theory]
    [InlineData("static Bird[] M(Horse[] all) => all;")]
    [InlineData("static void M(Horse horse) => Open(horse);")]
    [InlineData("static void M(List<Horse> all) => all.ForEach(Feed);")]
    public async Task GenericsFix_IsNotOfferedWithoutMultipleInheritance(string code)
    {
        (Document document, ImmutableArray<Diagnostic> diagnostics) = await OpenAsync(Generic + code + "\n}\n", withExtension: true);
        Diagnostic diagnostic = Assert.Single(diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        Assert.Empty(await FixesAsync(new GenericsCodeFixProvider(), document, diagnostic));
    }

    // lang=c#-test
    [Theory]
    [InlineData(
        "public class Amphibian : Horse, Bird, Point, IThing { }",
        "[Inherits<Bird>, Inherits<Point>]\npublic partial class Amphibian : Horse, IThing { }")]
    [InlineData(
        "/// <summary>Floats.</summary>\npublic readonly struct Raft : Point\n{\n}",
        "/// <summary>Floats.</summary>\n[Inherits<Point>]\npublic readonly partial struct Raft\n{\n}")]
    [InlineData(
        "namespace Stable\n{\n    [System.Serializable]\n    partial class Colt : Bird, Horse\n    {\n    }\n}",
        "namespace Stable\n{\n    [Inherits<Horse>]\n    [System.Serializable]\n    partial class Colt : Bird\n    {\n    }\n}")]
    public async Task BaseListFix_MovesTheEmbeddedBasesToInherits(string before, string after)
    {
        (Document document, ImmutableArray<Diagnostic> diagnostics) = await OpenAsync(before);
        Diagnostic diagnostic = diagnostics.First(d => d.Id is "CS1721" or "CS0527" or "CS0509");

        CodeAction? action = await FirstFixAsync(new BaseListCodeFixProvider(), document, diagnostic);
        Assert.NotNull(action);
        Document fixedDocument = await ApplyAsync(document, action);
        string text = (await fixedDocument.GetTextAsync(TestContext.Current.CancellationToken)).ToString();
        Assert.Equal("using MultipleInheritance;\n" + after, text);

        // Generate again from the fixed code: it compiles under the standard rules.
        (_, ImmutableArray<Diagnostic> remaining) = await OpenAsync(after);
        Assert.Empty(remaining.Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    // lang=c#-test
    [Theory]
    [InlineData("public sealed class Locked { } public class Box : Horse, Locked { }")]
    [InlineData("public enum Color { Red } public class Box : Horse, Color { }")]
    [InlineData("public class Box : string { }")]
    public async Task BaseListFix_IsNotOfferedForWhatCannotBeInherited(string code)
    {
        (Document document, ImmutableArray<Diagnostic> diagnostics) = await OpenAsync(code);
        Diagnostic diagnostic = Assert.Single(diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        Assert.Null(await FirstFixAsync(new BaseListCodeFixProvider(), document, diagnostic));
    }

    private static PortableExecutableReference Library(string code)
    {
        using var library = new MemoryStream();
        Assert.True(CSharpCompilation.Create("Library", [CSharpSyntaxTree.ParseText(code)], GeneratorTests.References.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .Emit(library).Success);
        return MetadataReference.CreateFromImage(library.ToArray());
    }

    /// <param name="withExtension">Most quick fixes are for the standard rules, i.e. projects that turned the compiler extension off.</param>
    private static async Task<(Document Document, ImmutableArray<Diagnostic> Diagnostics)> OpenAsync(string code, bool withExtension = false, params MetadataReference[] libraries)
    {
        CompilerExtension.CompilerExtension.Apply();
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview)
            .WithPreprocessorSymbols(withExtension ? CompilerExtension.CompilerExtension.GenericsSymbol : CompilerExtension.CompilerExtension.OptOutSymbol);
        MetadataReference[] references = [.. GeneratorTests.References.Value, .. libraries];
        var compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
        string source = "using MultipleInheritance;\n" + code;

        // The generator's output goes in as ordinary documents.
        CSharpCompilation compilation = CSharpCompilation.Create(
            "CodeFixTest",
            [CSharpSyntaxTree.ParseText(GeneratorTests.Bases, parseOptions), CSharpSyntaxTree.ParseText(source, parseOptions)],
            references,
            compilationOptions);
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: parseOptions)
            .RunGenerators(compilation, TestContext.Current.CancellationToken);

        var workspace = new AdhocWorkspace();
        Project project = workspace.AddProject(ProjectInfo.Create(
            ProjectId.CreateNewId(), VersionStamp.Default, "CodeFixTest", "CodeFixTest", LanguageNames.CSharp,
            compilationOptions: compilationOptions, parseOptions: parseOptions, metadataReferences: references));
        project = project.AddDocument("Bases.cs", GeneratorTests.Bases).Project;
        int index = 0;
        foreach (SyntaxTree generated in driver.GetRunResult().GeneratedTrees)
        {
            project = project.AddDocument("Generated" + index++ + ".cs", generated.GetText()).Project;
        }

        Document document = project.AddDocument("Code.cs", source);
        return await DiagnoseAsync(document);
    }

    /// <summary>Compiler errors plus MI0008, in the document under test.</summary>
    private static async Task<(Document, ImmutableArray<Diagnostic>)> DiagnoseAsync(Document document)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Compilation compilation = (await document.Project.GetCompilationAsync(ct))!;
        SyntaxTree tree = (await document.GetSyntaxTreeAsync(ct))!;
        ImmutableArray<Diagnostic> diagnostics = await compilation
            .WithAnalyzers([new ImplicitDowncastAnalyzer()])
            .GetAllDiagnosticsAsync(ct);
        return (document, diagnostics.Where(d => d.Location.SourceTree == tree && d.Severity >= DiagnosticSeverity.Warning).ToImmutableArray());
    }

    private static Task<CodeAction?> FirstFixAsync(Document document, Diagnostic diagnostic) =>
        FirstFixAsync(new TypeTestCodeFixProvider(), document, diagnostic);

    private static async Task<CodeAction?> FirstFixAsync(CodeFixProvider provider, Document document, Diagnostic diagnostic) =>
        (await FixesAsync(provider, document, diagnostic)).FirstOrDefault();

    private static async Task<List<CodeAction>> FixesAsync(CodeFixProvider provider, Document document, Diagnostic diagnostic)
    {
        var actions = new List<CodeAction>();
        var context = new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), TestContext.Current.CancellationToken);
        await provider.RegisterCodeFixesAsync(context);
        return actions;
    }

    private static async Task<Document> ApplyAsync(Document document, CodeAction action)
    {
        ImmutableArray<CodeActionOperation> operations = await action.GetOperationsAsync(TestContext.Current.CancellationToken);
        Solution solution = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution;
        return solution.GetDocument(document.Id)!;
    }
}
