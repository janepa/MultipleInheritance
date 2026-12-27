using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MultipleInheritance.SourceGenerator;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// Overriding members of embedded bases: compiled in-process with the compiler extension and the generator, then
/// run. No IL weaving here, so this also shows that overrides don't depend on it.
/// </summary>
public class OverrideTests
{
    [StringSyntax(Language.CSharp)]
    private const string Bases = """
        using System;
        using System.Collections.ObjectModel;
        using MultipleInheritance;

        public class Animal { public string Name { get; set; } = "animal"; }

        public class Log
        {
            public System.Collections.Generic.List<string> Lines { get; } = new();
            public virtual string Prefix => "log";
            public virtual void Write(string text) => Lines.Add(Prefix + ": " + Format(text));
            protected virtual string Format(string text) => text;
            public virtual T Echo<T>(T value) => value;
            public void Plain() { }
            public sealed override string ToString() => string.Join("|", Lines);
        }

        public class Meter
        {
            public virtual void Write(string text) => Count++;
            public int Count { get; set; }
        }

        public abstract class Shape
        {
            public abstract double Area();
            public virtual string Describe() => "shape of " + Area();
        }

        public class Greeter
        {
            public string Greeting { get; }
            public Greeter() => Greeting = Hello();   // a virtual call from the base's own constructor
            protected virtual string Hello() => "hello";
        }

        public class SealedWrite : Log { public sealed override void Write(string text) { } }

        public class Table
        {
            private readonly System.Collections.Generic.Dictionary<string, int> _cells = new();
            private EventHandler? _changed;
            public System.Collections.Generic.List<string> Calls { get; } = new();
            public virtual int this[string key] { get => _cells.TryGetValue(key, out int value) ? value : 0; set => _cells[key] = value; }
            public virtual event EventHandler? Changed { add { Calls.Add("add"); _changed += value; } remove { Calls.Add("remove"); _changed -= value; } }
            public void Set(string key, int value) { this[key] = value; _changed?.Invoke(this, EventArgs.Empty); }
        }
        """;

    public OverrideTests() => CompilerExtension.CompilerExtension.Apply();

    [Fact]
    public void AnOverride_IsCalledByTheBasesOwnCode_AndBaseCallsReachTheBase()
    {
        object result = Run("""
            public partial class Robot : Animal, Log
            {
                public override string Prefix => "robot";
                protected override string Format(string text) => base.Format(text).ToUpperInvariant();
                public override void Write(string text) { base.Write(text); base.Write("again"); }
            }

            public static class Test
            {
                public static object Run()
                {
                    var robot = new Robot();
                    robot.Write("hi");             // the override
                    Log log = robot;               // the embedded Log...
                    log.Write("bye");              // ...dispatches to the override too
                    return log.ToString();
                }
            }
            """);

        Assert.Equal("robot: HI|robot: AGAIN|robot: BYE|robot: AGAIN", result);
    }

    [Fact]
    public void AGenericMethod_CanBeOverridden()
    {
        object result = Run("""
            public partial class Robot : Animal, Log
            {
                public override T Echo<T>(T value) => value is string s ? (T)(object)(s + "!") : base.Echo(value);
            }

            public static class Test
            {
                public static object Run() => ((Log)new Robot()).Echo("hey") + ((Log)new Robot()).Echo(4);
            }
            """);

        Assert.Equal("hey!4", result);
    }

    [Fact]
    public void AMemberOfTwoBases_OverridesBoth()
    {
        object result = Run("""
            public partial class Recorder : Animal, Log, Meter
            {
                public override void Write(string text) { ((Log)this).Lines.Add("both"); }
            }

            public static class Test
            {
                public static object Run()
                {
                    var r = new Recorder();
                    ((Log)r).Write("a");
                    ((Meter)r).Write("b");
                    return r.AsLog.Lines.Count + "," + r.AsMeter.Count;
                }
            }
            """);

        Assert.Equal("2,0", result);
    }

    [Fact]
    public void AnAbstractBase_IsCreated_WhenEveryAbstractMemberIsOverridden()
    {
        object result = Run("""
            public partial class Tile : Animal, Shape
            {
                public override double Area() => 4;
            }

            public static class Test
            {
                public static object Run() => ((Shape)new Tile()).Describe();
            }
            """);

        Assert.Equal("shape of 4", result);
    }

    [Fact]
    public void TheBaseConstructor_AlreadySeesTheOverride()
    {
        object result = Run("""
            public partial class Butler : Animal, Greeter
            {
                protected override string Hello() => "good evening, " + Name;
            }

            public static class Test
            {
                public static object Run() => new Butler().Greeting;
            }
            """);

        Assert.Equal("good evening, animal", result);
    }

    [Fact]
    public void ADerivedClass_OverridesTheOverride()
    {
        object result = Run("""
            public partial class Robot : Animal, Log
            {
                public override void Write(string text) => base.Write("robot " + text);
            }

            public class Android : Robot
            {
                public override void Write(string text) => base.Write("android " + text);
            }

            public static class Test
            {
                public static object Run()
                {
                    Log log = new Android();
                    log.Write("hi");
                    return log.ToString();
                }
            }
            """);

        Assert.Equal("log: robot android hi", result);
    }

    [Fact]
    public void OverridingTheRealBase_LeavesTheEmbeddedBasesAlone()
    {
        object result = Run("""
            public partial class Robot : Animal, Log
            {
                public override string ToString() => "robot";
            }

            public static class Test
            {
                public static object Run()
                {
                    var robot = new Robot();
                    robot.Write("x");
                    return robot + " " + (Log)robot;
                }
            }
            """);

        Assert.Equal("robot log: x", result);
    }

    [Theory]
    [InlineData(/*lang=c#-test*/ "public override void Plain() { }", "it is not marked virtual, abstract, or override")]
    [InlineData(/*lang=c#-test*/ "public override string Prefix => \"\"; public override void Write(string text) { }", null)]
    [InlineData(/*lang=c#-test*/ "public override string Format(string text) => text;", "the override must be 'protected'")]
    [InlineData(/*lang=c#-test*/ "public override int Echo<T>(T value) => 0;", "its return type is 'T'")]
    public void InvalidOverrides_ReportMI0012_AndKeepCS0115(string member, string? reason)
    {
        var (diagnostics, _) = Compile("public partial class Robot : Animal, Log { " + member + " }");

        if (reason is null)
        {
            Assert.DoesNotContain(diagnostics, d => d.Id is "MI0012" or "CS0115");
            return;
        }

        Assert.Contains(diagnostics, d => d.Id == "MI0012" && d.GetMessage().Contains(reason));
        Assert.Contains(diagnostics, d => d.Id == "CS0115");
    }

    [Fact]
    public void ASealedMember_ReportsMI0012()
    {
        var (diagnostics, _) = Compile("public partial class Robot : Animal, SealedWrite { public override void Write(string text) { } }");

        Assert.Contains(diagnostics, d => d.Id == "MI0012" && d.GetMessage().Contains("it is sealed"));
    }

    [Fact]
    public void AnAbstractMemberLeftOut_ReportsMI0013()
    {
        var (diagnostics, _) = Compile("public partial class Tile : Animal, Shape { public override string Describe() => \"\"; }");

        Assert.Contains(diagnostics, d => d.Id == "MI0013" && d.GetMessage().Contains("Shape.Area()"));
        Assert.DoesNotContain(diagnostics, d => d.Id == "CS0115"); // Describe is right
    }

    [Fact]
    public void AnAbstractBaseWithNothingOverridden_ReportsMI0019_WithTheMissingMembers()
    {
        var (diagnostics, _) = Compile("""
            public abstract class Many
            {
                public abstract void A();
                public abstract int B { get; }
                public abstract void C(int n);
                public abstract void D();
                public abstract void E();
            }

            public partial class Tile : Animal, Shape { }
            public partial class Tiles : Animal, Many { }
            """);

        Assert.Equal(
            [
                "'Tile' does not override 'Shape.Area()' of its abstract base 'Shape', so it can't create that base. Override it, or pass a 'Shape' to the constructor.",
                "'Tiles' does not override 'Many.A()', 'Many.B', 'Many.C(int)' and 2 more of its abstract base 'Many', so it can't create that base. Override them, or pass a 'Many' to the constructor.",
            ],
            diagnostics.Where(d => d.Id == "MI0019").Select(d => d.GetMessage()).Order());
        Assert.All(diagnostics, d => Assert.Equal("MI0019", d.Id));
    }

    [Fact]
    public void WithoutTheCompilerExtension_AForgottenOverrideIsNotReported()
    {
        const string Source = "public partial class Robot : Animal { public void Write(string text) { } }";

        Assert.Contains(Compile("[Inherits<Log>] " + Source).Diagnostics, d => d.Id == "MI0020");
        Assert.DoesNotContain(Compile("[Inherits<Log>] " + Source, optOut: true).Diagnostics, d => d.Id == "MI0020");
    }

    /// <summary>What the generated part of a type leaves abstract is an ordinary abstract member to other assemblies.</summary>
    [Fact]
    public void AbstractMembersLeftOpen_CanBeOverriddenInAnotherAssembly()
    {
        Compile(/*lang=c#-test*/ """
            public abstract partial class Tile : Animal, Shape { }
            public abstract class Tagged { public string Tag = ""; }
            public partial class Label : Animal, Tagged { }
            """, optOut: false, out byte[] library, out _);
        Assert.NotEmpty(library);
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation consumer = CSharpCompilation.Create(
            "Consumer",
            [CSharpSyntaxTree.ParseText(/*lang=c#-test*/ """
                public class Square : Tile { public override double Area() => 4; }
                public partial class Wall : Meter, Tile { public override double Area() => 5; }
                public partial class Sign : Meter, Label, Tagged2 { }
                public abstract class Tagged2 { public int Two; }
                public partial class Forgot : Meter, Tile { }
                """, options, cancellationToken: TestContext.Current.CancellationToken)],
            [.. GeneratorTests.References.Value, MetadataReference.CreateFromImage(library)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(consumer, out Compilation output, out ImmutableArray<Diagnostic> diagnostics, TestContext.Current.CancellationToken);

        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity >= DiagnosticSeverity.Warning));
        Diagnostic forgotten = Assert.Single(diagnostics);
        Assert.Contains("'Forgot' does not override 'Tile.Area()'", forgotten.GetMessage());
    }

    [Fact]
    public void AStruct_CannotOverride_MI0012()
    {
        var (diagnostics, _) = Compile("public partial struct Plate : Log { public override void Write(string text) { } }");

        Assert.Contains(diagnostics, d => d.Id == "MI0012" && d.GetMessage().Contains("is a struct"));
    }

    [Fact]
    public void OptedOutCompilations_KeepCS0115()
    {
        var (diagnostics, _) = Compile(
            "[Inherits<Log>] public partial class Robot : Animal { public override void Write(string text) { } }",
            optOut: true);

        Assert.Contains(diagnostics, d => d.Id == "CS0115");
    }

    [Fact]
    public void AnOverriddenBase_IsNotAConstructorParameter()
    {
        var (diagnostics, generated) = Compile("public partial class Robot : Animal, Log, Meter { public override string Prefix => \"r\"; }");

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("public Robot(global::Meter meter)", generated);
        Assert.DoesNotContain("global::Log log", generated);
    }

    [Fact]
    public void IndexersAndEvents_CanBeOverridden_WithBaseCalls()
    {
        object result = Run("""
            public partial class Sheet : Animal, Table
            {
                public int Reads { get; private set; }

                public override int this[string key]
                {
                    get { Reads++; return base[key] * 10; }
                    set => base[key] = value + 1;
                }

                public override event System.EventHandler? Changed
                {
                    add { Calls.Add("sheet"); base.Changed += value; }
                    remove => base.Changed -= value;
                }
            }

            public static class Test
            {
                public static object Run()
                {
                    var sheet = new Sheet();
                    Table table = sheet;
                    table.Set("a", 1);                   // the base's own code: this[key] = value, through the override
                    int viaTable = table["a"];           // 2 * 10
                    int raised = 0;
                    table.Changed += (_, _) => raised++; // through the override, then the base's own add
                    sheet.Set("b", 5);
                    return string.Join(",", viaTable, sheet["b"], raised, sheet.Reads, string.Join("+", sheet.Calls));
                }
            }
            """);

        Assert.Equal("20,60,1,2,sheet+add", result);
    }

    [Fact]
    public void BaseCalls_ShowTheRightBase_WhenAnotherNameStartsTheSame()
    {
        Compilation compilation = Generate("""
            public class Lo { int Num; void Plain() => Num++; }
            public class LoAd { public int Num; public void Plain() { } }
            public partial class Robot : Animal, Lo, LoAd
            {
                public new void Plain() => base.Plain();
                public new int Num => base.Num;
            }
            """);

        string[] called = [.. compilation.SyntaxTrees
            .Where(t => !t.FilePath.EndsWith(".g.cs", StringComparison.Ordinal))
            .SelectMany(t => t.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<MemberAccessExpressionSyntax>())
            .Where(a => a.Expression is BaseExpressionSyntax)
            .Select(a => compilation.GetSemanticModel(a.SyntaxTree).GetSymbolInfo(a, TestContext.Current.CancellationToken).Symbol!.ToString()!)];
        Assert.Equal(["LoAd.Plain()", "LoAd.Num"], called);
    }

    [Fact]
    public void BaseCalls_ShowTheEmbeddedBasesMember_InTheSemanticModel()
    {
        Compilation compilation = Generate("""
            public partial class Robot : Animal, Log
            {
                public override string Prefix => base.Prefix + "!";
                public override void Write(string text) => base.Write(text);
                public override T Echo<T>(T value) => base.Echo(value);
            }
            """);
        SyntaxTree tree = compilation.SyntaxTrees.Single(t => t.ToString().Contains("partial class Robot", StringComparison.Ordinal) && !t.FilePath.EndsWith(".g.cs", StringComparison.Ordinal));
        SemanticModel model = compilation.GetSemanticModel(tree);
        var accesses = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax>().ToDictionary(a => a.Name.Identifier.ValueText);

        // What hover and go to definition ask for: the name, and the whole access.
        foreach (string name in new[] { "Prefix", "Write", "Echo" })
        {
            ISymbol? viaName = model.GetSymbolInfo(accesses[name].Name, TestContext.Current.CancellationToken).Symbol;
            ISymbol? viaAccess = model.GetSymbolInfo(accesses[name], TestContext.Current.CancellationToken).Symbol;
            Assert.Equal("Log", viaName?.ContainingType.Name);
            Assert.Equal(name, viaName?.Name);
            Assert.Equal(viaName, viaAccess, SymbolEqualityComparer.Default);
        }

        // An indexer and an event.
        Compilation sheet = Generate("""
            public partial class Sheet : Animal, Table
            {
                public override int this[string key] { get => base[key]; set => base[key] = value; }
                public override event System.EventHandler? Changed { add => base.Changed += value; remove => base.Changed -= value; }
            }
            """);
        SyntaxTree sheetTree = sheet.SyntaxTrees.Single(t => t.ToString().Contains("partial class Sheet", StringComparison.Ordinal) && !t.FilePath.EndsWith(".g.cs", StringComparison.Ordinal));
        SemanticModel sheetModel = sheet.GetSemanticModel(sheetTree);
        var element = sheetTree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ElementAccessExpressionSyntax>().First();
        var changed = sheetTree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax>().First();
        Assert.Equal("Table.this[string]", sheetModel.GetSymbolInfo(element, TestContext.Current.CancellationToken).Symbol?.ToDisplayString());
        Assert.Equal("Table.Changed", sheetModel.GetSymbolInfo(changed, TestContext.Current.CancellationToken).Symbol?.ToDisplayString());
        Assert.DoesNotContain(sheet.GetDiagnostics(TestContext.Current.CancellationToken), d => d.Severity == DiagnosticSeverity.Error);

        // A generic method: constructed with the type argument of the call, the override's own T.
        var echo = (IMethodSymbol)model.GetSymbolInfo(accesses["Echo"], TestContext.Current.CancellationToken).Symbol!;
        Assert.Equal("Robot", echo.TypeArguments.Single().ContainingSymbol.ContainingType?.Name);
    }

    /// <summary>
    /// Visual Studio may run the generator again only on save or build. The generated code names the overrides it
    /// decided on, so the IDE components notice when the type's overrides changed since, and ask for a run.
    /// </summary>
    [Fact]
    public void TheGeneratedCode_NamesTheOverridesItDecidedOn_SoTheIdeNoticesNewOnes()
    {
        const string Decided = /*lang=c#-test*/ """
            public partial class Robot : Animal, Log
            {
                public override string Prefix => "r";
                public override void Plain() { }   // rejected (MI0012): decided on too
            }
            """;
        Compilation generated = Generate(Decided);
        (string Checked, string Current) Overrides(Compilation compilation) =>
            CodeFixes.GeneratorRefresh.Overrides(compilation.GetTypeByMetadataName("Robot")!)!.Value;

        var upToDate = Overrides(generated);
        Assert.Equal("M:Robot.Plain\nP:Robot.Prefix", upToDate.Checked);
        Assert.Equal(upToDate.Checked, upToDate.Current);

        // Then edited, and not generated again yet: an override added, one removed.
        SyntaxTree written = generated.SyntaxTrees.Single(t => t.ToString().Contains("partial class Robot", StringComparison.Ordinal) && !t.FilePath.EndsWith(".g.cs", StringComparison.Ordinal));
        string edited = "using MultipleInheritance;\n" + Decided
            .Replace("public override void Plain() { }", "public override void Write(string text) => base.Write(text);", StringComparison.Ordinal)
            .Replace("public override string Prefix => \"r\";", "", StringComparison.Ordinal);
        var stale = Overrides(generated.ReplaceSyntaxTree(written, written.WithChangedText(Microsoft.CodeAnalysis.Text.SourceText.From(edited))));
        Assert.Equal(upToDate.Checked, stale.Checked);
        Assert.Equal("M:Robot.Write(System.String)", stale.Current);

        Assert.True(CodeFixes.GeneratorRefresh.IsAvailable, "Roslyn's request to run generators again is not there (Workspace.EnqueueUpdateSourceGeneratorVersion)");
    }

    private static Compilation Generate([StringSyntax(Language.CSharp)] string source)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "OverrideTest" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Bases, options), CSharpSyntaxTree.ParseText("using MultipleInheritance;\n" + source, options)],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _, TestContext.Current.CancellationToken);
        return output;
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, string Generated) Compile([StringSyntax(Language.CSharp)] string source, bool optOut = false) =>
        Compile(source, optOut, out _, out string generated) is var diagnostics ? (diagnostics, generated) : default;

    private static ImmutableArray<Diagnostic> Compile(string source, bool optOut, out byte[] image, out string generated)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        if (optOut)
        {
            options = options.WithPreprocessorSymbols(CompilerExtension.CompilerExtension.OptOutSymbol);
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            "OverrideTest" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Bases, options), CSharpSyntaxTree.ParseText("using MultipleInheritance;\n" + source, options)],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out ImmutableArray<Diagnostic> generatorDiagnostics, TestContext.Current.CancellationToken);
        generated = string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(t => t.ToString()));

        var stream = new MemoryStream();
        image = output.Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success ? stream.ToArray() : [];
        return generatorDiagnostics
            .Concat(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity >= DiagnosticSeverity.Warning))
            .ToImmutableArray();
    }

    /// <summary>Compiles, checks there are no warnings, loads the assembly and returns what <c>Test.Run()</c> returns.</summary>
    private static object Run([StringSyntax(Language.CSharp)] string source)
    {
        ImmutableArray<Diagnostic> diagnostics = Compile(source, optOut: false, out byte[] image, out string generated);
        Assert.True(diagnostics.IsEmpty, string.Join("\n", diagnostics) + "\n\n" + generated);

        var context = new AssemblyLoadContext("OverrideTest", isCollectible: true);
        try
        {
            Assembly assembly = context.LoadFromStream(new MemoryStream(image));
            return assembly.GetType("Test")!.GetMethod("Run")!.Invoke(null, null)!;
        }
        finally
        {
            context.Unload();
        }
    }
}
