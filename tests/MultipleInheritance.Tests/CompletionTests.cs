using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;
using MultipleInheritance.CodeFixes;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// The completion list after <c>override</c>, through the IDE's completion service, with the provider loaded from an
/// analyzer reference the way an IDE loads it from the package.
/// </summary>
public class CompletionTests
{
    [StringSyntax(Language.CSharp)]
    private const string Bases = """
        using MultipleInheritance;
        public class Animal { public virtual string Sound() => ""; }
        public class Log
        {
            public virtual void Write(string text) { }
            public virtual string Prefix { get; set; } = "";
            public virtual int Level { get; init; }
            protected virtual string Format(string text) => text;
            public sealed override string ToString() => "";
            public void Plain() { }
        }
        public abstract class Shape { public abstract double Area(); }
        public class Table
        {
            public virtual int this[string key] { get => 0; set { } }
            public virtual event System.EventHandler Changed { add { } remove { } }
        }
        """;

    [Fact]
    public async Task AfterOverride_TheEmbeddedBasesMembersAreListed_NextToTheRealBases()
    {
        var (document, position) = Document("""
            public partial class Robot : Animal, Log, Shape   // read from the base list: no generated attributes needed
            {
                public override void Write(string text) { }
                override $$
            }
            """);

        CompletionList list = await Complete(document, position, ' ');
        string[] embedded = list.ItemsList.Where(i => i.InlineDescription is "Log" or "Shape").Select(i => i.DisplayText).ToArray();

        Assert.Contains("Prefix", embedded);
        Assert.Contains("Format(string text)", embedded);
        Assert.Contains("Area()", embedded);
        Assert.DoesNotContain("Write(string text)", embedded);   // already overridden
        Assert.DoesNotContain("Plain()", embedded);              // not virtual
        Assert.DoesNotContain("ToString()", embedded);           // sealed, and on the real base anyway
        Assert.Contains(list.ItemsList, i => i.DisplayText.StartsWith("Sound", StringComparison.Ordinal)); // the IDE's own list is still there
    }

    /// <summary>The IDE's own list, which shows members of the project's code even if they are marked as hidden.</summary>
    [Fact]
    public async Task AfterOverride_NothingThatIsOnlyGeneratedForTheRuntimeIsListed()
    {
        var (document, position) = Document("""
            public partial class Robot : Animal, Log
            {
            }

            public partial class Android : Robot, Table
            {
            }

            public partial class Replica : Android
            {
                override $$
            }
            """, withGenerator: true);

        // No embedded base, so no items of the package to wait for: the IDE's own are there at once.
        CompletionList list = await CompletionService.GetService(document)!.GetCompletionsAsync(
            document, position, CompletionTrigger.CreateInsertionTrigger(' '), cancellationToken: TestContext.Current.CancellationToken);
        string[] items = list.ItemsList.Select(i => i.DisplayText).ToArray();

        Assert.Contains(items, i => i.StartsWith("Sound", StringComparison.Ordinal));
        Assert.DoesNotContain(items, i => i.Contains("__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AfterAnAccessibility_OnlyMembersWithItAreListed()
    {
        var (document, position) = Document("""
            public partial class Robot : Animal, Log
            {
                public override $$
            }
            """);

        CompletionList list = await Complete(document, position, ' ');
        string[] embedded = list.ItemsList.Where(i => i.InlineDescription is "Log").Select(i => i.DisplayText).ToArray();

        Assert.Contains("Write(string text)", embedded);
        Assert.DoesNotContain("Format(string text)", embedded);   // protected, like the IDE's own list
    }

    // lang=c#-test
    [Theory]
    [InlineData("Format(string text)", "protected override string Format(string text)\n    {\n        return base.Format(text);\n    }")]
    [InlineData("Prefix", "public override string Prefix\n    {\n        get => base.Prefix;\n        set => base.Prefix = value;\n    }")]
    [InlineData("Level", "public override int Level\n    {\n        get => base.Level;\n        init => base.Level = value;\n    }")]
    [InlineData("Area()", "public override double Area()\n    {\n        throw new System.NotImplementedException();\n    }")]
    [InlineData("this[string key]", "public override int this[string key]\n    {\n        get => base[key];\n        set => base[key] = value;\n    }")]
    [InlineData("Changed", "public override event System.EventHandler Changed\n    {\n        add => base.Changed += value;\n        remove => base.Changed -= value;\n    }")]
    public async Task Committing_InsertsTheMember_WithABaseCall(string item, string expected)
    {
        var (document, position) = Document("""
            [Inherits<Log>, Inherits<Shape>, Inherits<Table>]
            public partial class Robot : Animal
            {
                override $$
            }
            """);

        CompletionService service = CompletionService.GetService(document)!;
        CompletionList list = await Complete(document, position, ' ');
        CompletionChange change = await service.GetChangeAsync(document, list.ItemsList.Single(i => i.DisplayText == item), cancellationToken: TestContext.Current.CancellationToken);
        SourceText text = (await document.GetTextAsync(TestContext.Current.CancellationToken)).WithChanges(change.TextChange);

        Assert.Contains("    " + expected + "\n}", text.ToString());
    }

    [StringSyntax(Language.CSharp)]
    private const string UnusualMembers = """
        #nullable enable
        namespace Tools { public class Hammer { } public struct Nail { public int Size; } }
        public abstract class Odd
        {
            public virtual T? Maybe<T>(T? value) => value;
            public virtual T? MaybeClass<T>(T? value) where T : class => value;
            public virtual T? MaybeStruct<T>(T? value) where T : struct => value;
            public virtual U Pick<T, U>(T from, U other) where T : System.Exception, new() where U : notnull => other;
            public virtual void Pass(ref int a, out string b, in long c, ref readonly double d, params int[] rest) => b = "";
            public virtual void Spans(scoped System.ReadOnlySpan<int> a, params System.ReadOnlySpan<string> rest) { }
            public virtual string? Words(string? @class = null, int @event = 3, char c = '\'', Tools.Nail nail = default) => @class;
            public virtual ref int Slot(int index) => ref _slot;
            public virtual ref readonly int ReadSlot => ref _slot;
            public virtual ref int this[int index] => ref _slot;
            public virtual string this[string @default, params int[] more] { get => ""; protected set { } }
            public virtual int WriteOnly { set { } }
            public virtual int Half { get; private set; }
            public virtual int Quarter { protected get; set; }
            protected internal virtual Tools.Hammer? Tool { get; set; }
            private protected virtual int Hidden() => 1;
            internal virtual int Inside => 1;
            public virtual int @object => 1;
            protected virtual System.Collections.Generic.Dictionary<string, (int A, Tools.Nail? B)[]>? Map() => null;
            public abstract int Open { get; set; }
            public abstract T Make<T>() where T : new();
            public abstract event System.Action<Tools.Hammer>? Hit;
            public virtual unsafe int* Raw(int* p) => p;
            public virtual async System.Threading.Tasks.Task<int> Later() { await System.Threading.Tasks.Task.Yield(); return 1; }
            public virtual dynamic? Dyn(dynamic d) => d;
            public virtual nint Native(System.IntPtr p) => p;
            private int _slot;
        }
        """;

    // lang=c#-test
    [Theory]
    [InlineData("public abstract partial class Robot : Animal, Odd")]
    [InlineData("public abstract partial record Robot : Chip, Odd")]
    public async Task Committing_InsertsCodeThatCompiles(string type)
    {
        CompilerExtension.CompilerExtension.Apply();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (document, position) = Document("public record Chip;\n" + type + "\n{\n    override $$\n}");
        document = document.Project.AddDocument("Odd.cs", UnusualMembers).Project.GetDocument(document.Id)!;

        CompletionService service = CompletionService.GetService(document)!;
        CompletionList list = await Complete(document, position, ' ');
        CompletionItem[] items = list.ItemsList.Where(i => i.InlineDescription == "Odd").ToArray();
        Assert.Equal(26, items.Length);

        foreach (CompletionItem item in items)
        {
            CompletionChange change = await service.GetChangeAsync(document, item, cancellationToken: ct);
            string text = (await document.GetTextAsync(ct)).WithChanges(change.TextChange).ToString();
            IEnumerable<Diagnostic> errors = Compile(text, Bases, UnusualMembers).Where(d => d.Severity == DiagnosticSeverity.Error);
            Assert.True(!errors.Any(), $"{change.TextChange.NewText}\n{string.Join("\n", errors)}");
        }
    }

    [Fact]
    public async Task AfterSealedOverride_TheInsertedMemberIsSealed()
    {
        var (document, position) = Document("""
            public partial class Robot : Animal, Log
            {
                public sealed override $$
            }
            """);

        CompletionList list = await Complete(document, position, ' ');
        CompletionChange change = await CompletionService.GetService(document)!.GetChangeAsync(
            document, list.ItemsList.Single(i => i.DisplayText == "Write(string text)"), cancellationToken: TestContext.Current.CancellationToken);

        Assert.StartsWith("public sealed override void Write(string text)", change.TextChange.NewText);
    }

    private static ImmutableArray<Diagnostic> Compile(params string[] files)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create(
            "Committed",
            files.Select(f => CSharpSyntaxTree.ParseText(f, options)),
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([new SourceGenerator.InheritsGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation generated, out _);
        return generated.GetDiagnostics();
    }

    [Fact]
    public async Task AfterBase_TheOverriddenMembersOfEmbeddedBasesAreListed_NextToTheRealBases()
    {
        var (document, position) = Document("""
            public partial class Robot : Animal, Log
            {
                public override string Prefix => "robot";
                public override void Write(string text) => base.$$
            }
            """, withGenerator: true);

        CompletionList list = await Complete(document, position, '.', BaseMemberKey);
        CompletionItem[] embedded = list.ItemsList.Where(i => i.Properties.ContainsKey(BaseMemberKey)).OrderBy(i => i.DisplayText).ToArray();

        Assert.Equal(["Prefix", "Write"], embedded.Select(i => i.DisplayText));   // overridden; not Format, Plain, ToString
        Assert.All(embedded, i => Assert.Equal("Log", i.InlineDescription));
        Assert.Contains(list.ItemsList, i => i.DisplayText == "Sound");           // the real base's, from the IDE

        CompletionDescription? description = await CompletionService.GetService(document)!.GetDescriptionAsync(document, embedded[1], TestContext.Current.CancellationToken);
        Assert.Equal("void Log.Write(string text)", description?.Text);
    }

    [Theory]
    [InlineData("base.", '.', true)]
    [InlineData("base . W", 'W', true)]
    [InlineData("database.", '.', false)]
    [InlineData("this.", '.', false)]
    [InlineData("base", 'e', false)]
    public void TypingAfterBase_TriggersTheList(string typed, char character, bool triggers)
    {
        SourceText text = SourceText.From("class C { void M() { " + typed);
        Assert.Equal(triggers, new EmbeddedBaseCompletionProvider().ShouldTriggerCompletion(text, text.Length, CompletionTrigger.CreateInsertionTrigger(character), null!));
    }

    [Theory]
    [InlineData("    public override ", ' ', true)]
    [InlineData("    override ", ' ', true)]
    [InlineData("    protected override async ", ' ', true)]
    [InlineData("    public override Wr", 'r', true)]
    [InlineData("    public overrid", 'd', false)]   // still typing the keyword
    [InlineData("    public override", 'e', false)]
    [InlineData("    public ", ' ', false)]
    [InlineData("    public void M() { var override2 = 1; x ", ' ', false)]
    public void TypingAfterOverride_TriggersTheList(string typed, char character, bool triggers)
    {
        SourceText text = SourceText.From("class C\n{\n" + typed);
        Assert.Equal(triggers, new EmbeddedOverrideCompletionProvider().ShouldTriggerCompletion(text, text.Length, CompletionTrigger.CreateInsertionTrigger(character), null!));
    }

    private const string BaseMemberKey = "MultipleInheritance.BaseMember";

    /// <summary>
    /// The IDE loads the completion providers of analyzer references in the background: the first lists of a project
    /// may not have them yet, so this asks again until the provider has answered (or 10 seconds passed). As in the editor, the
    /// list opens on the character just <paramref name="typed"/>.
    /// </summary>
    private static async Task<CompletionList> Complete(Document document, int position, char typed, string key = "MultipleInheritance.Member")
    {
        CompletionService service = CompletionService.GetService(document)!;
        CompletionList list = CompletionList.Empty;
        for (int attempt = 0; attempt < 100; attempt++)
        {
            list = await service.GetCompletionsAsync(document, position, CompletionTrigger.CreateInsertionTrigger(typed), cancellationToken: TestContext.Current.CancellationToken);
            if (list.ItemsList.Any(i => i.Properties.ContainsKey(key)))
            {
                break;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        return list;
    }

    private static (Document Document, int Position) Document([StringSyntax(Language.CSharp)] string source, bool withGenerator = false)
    {
        string text = source.Replace("\r\n", "\n");
        int position = text.IndexOf("$$", StringComparison.Ordinal);
        text = text.Remove(position, 2);

        var workspace = new AdhocWorkspace(MefHostServices.Create(MefHostServices.DefaultAssemblies));
        Project project = workspace.AddProject("Completion", LanguageNames.CSharp)
            .WithParseOptions(CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithMetadataReferences(GeneratorTests.References.Value)
            .AddAnalyzerReference(new AnalyzerFileReference(typeof(EmbeddedOverrideCompletionProvider).Assembly.Location, new Loader()));
        if (withGenerator)
        {
            // The generated members, as the IDE has them (base calls need the generated types).
            CompilerExtension.CompilerExtension.Apply();
            project = project.AddAnalyzerReference(new AnalyzerFileReference(typeof(SourceGenerator.InheritsGenerator).Assembly.Location, new Loader()));
        }

        project = project.AddDocument("Bases.cs", Bases).Project;
        Document document = project.AddDocument("Robot.cs", "using MultipleInheritance;\n" + text);
        return (document, position + "using MultipleInheritance;\n".Length);
    }

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath)
        {
        }

        public Assembly LoadFromPath(string fullPath) => Assembly.LoadFrom(fullPath);
    }
}
