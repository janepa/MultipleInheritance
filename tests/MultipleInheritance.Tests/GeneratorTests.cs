using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MultipleInheritance.SourceGenerator;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>Runs the generator in-process against small sources and checks its diagnostics.</summary>
public class GeneratorTests
{
    [StringSyntax(Language.CSharp)]
    internal const string Bases = """
        using MultipleInheritance;
        public class Animal { public string Name { get; set; } = ""; }
        public class Horse : Animal { public int Speed { get; set; } }
        public class Bird : Animal { public int Wings { get; set; } }
        public struct Point { public int X; }
        public class NeedsArgs(string name) { public string Name2 { get; } = name; }
        public interface IThing { }
        """;

    /// <summary>Without it, a second class in a base list is an error. Applied here, so that the tests also pass on their own.</summary>
    public GeneratorTests() => CompilerExtension.CompilerExtension.Apply();

    [Fact]
    public void ValidType_CompilesWithoutDiagnostics()
    {
        var (diagnostics, generated) = Run("""
            [Inherits<Horse>, Inherits<Point>]
            public partial class Rider { }
            """);

        Assert.Empty(diagnostics);
        Assert.Contains("public int Speed", generated);
        Assert.Contains("public int X", generated);
        Assert.Contains("public static implicit operator global::Horse?(Rider? value)", generated);
    }

    [Fact]
    public void NonPartialType_ReportsMI0001()
    {
        var (diagnostics, _) = Run("[Inherits<Horse>] public class Rider { }");
        Assert.Contains(diagnostics, d => d.Id == "MI0001");
    }

    [Fact]
    public void AmbiguousMember_ReportsMI0002_AndIsNotForwarded()
    {
        var (diagnostics, generated) = Run("[Inherits<Horse>, Inherits<Bird>] public partial class Showjumper { }");

        Diagnostic ambiguity = Assert.Single(diagnostics, d => d.Id == "MI0002");
        Assert.Contains("'Name'", ambiguity.GetMessage());
        Assert.DoesNotContain(" Name\n", generated);
    }

    [Fact]
    public void DeclaringTheMember_ResolvesTheAmbiguity()
    {
        var (diagnostics, _) = Run("""
            [Inherits<Horse>, Inherits<Bird>]
            public partial class Showjumper { public string Name => AsHorse.Name; }
            """);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void InterfaceBase_ReportsMI0003()
    {
        var (diagnostics, _) = Run("[Inherits<IThing>] public partial class Thing { }");
        Assert.Contains(diagnostics, d => d.Id == "MI0003");
    }

    [Fact]
    public void ConstructorThatSkipsBases_ReportsMI0005()
    {
        var (diagnostics, _) = Run("""
            [Inherits<NeedsArgs>]
            public partial class Service
            {
                public Service() { }
                public Service(int _) : this(new NeedsArgs("ok")) { }
            }
            """);

        Assert.Single(diagnostics, d => d.Id == "MI0005");
        Assert.DoesNotContain(diagnostics, d => d.Id == "CS8618"); // it would name the generated field
    }

    [Fact]
    public void BasesWithoutParameterlessConstructor_GetTheirOwnDefault()
    {
        var (diagnostics, generated) = Run("""
            [Inherits<Horse>, Inherits<System.Text.Encoding>, Inherits<System.TimeProvider>, Inherits<System.WeakReference>]
            public partial class Clock { }
            public static class Uses { public static Clock M() => new Clock(); }
            """);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id is "MI0005" or "MI0011");
        Assert.Contains("= global::System.Text.Encoding.Default;", generated);
        Assert.Contains("= global::System.TimeProvider.System;", generated);
        Assert.Contains(" new global::System.WeakReference(default(object?))", generated);
        Assert.Contains("public Clock()", generated);
    }

    [Fact]
    public void BasesWithoutAnyDefault_GetAShorterConstructor_AndMI0011()
    {
        var (diagnostics, generated) = Run("""
            [Inherits<Horse>, Inherits<System.Uri>, Inherits<NeedsArgs>, Inherits<Point>]
            public partial class Link { }
            public static class Uses
            {
                public static Link Short() => new Link(new System.Uri("https://example.com"), new NeedsArgs("n")) { Speed = 2 };
                public static Link Full() => new Link(new Horse(), new System.Uri("https://example.com"), new NeedsArgs("n"), default);
                public static Link None() => new Link();
            }
            """);

        Assert.Contains("public Link([global::MultipleInheritance.EmbeddedBase(1)] global::System.Uri uri, global::NeedsArgs needsArgs)", generated);
        Assert.Single(diagnostics, d => d.Id == "CS1729");
        Diagnostic info = Assert.Single(diagnostics, d => d.Id == "MI0011");
        Assert.Equal(DiagnosticSeverity.Info, info.Severity);
        Assert.Contains("Uri', 'NeedsArgs'", info.GetMessage());
        Assert.Contains("new Link(uri, needsArgs)", info.GetMessage());
    }

    [Fact]
    public void HandWrittenConstructors_GetNoShorterConstructor_NorMI0011()
    {
        var (diagnostics, generated) = Run("""
            [Inherits<Horse>, Inherits<NeedsArgs>]
            public partial class Service { public Service() : this(new Horse(), new NeedsArgs("ok")) { } }
            """);

        Assert.Empty(diagnostics);
        Assert.DoesNotContain("public Service(global::NeedsArgs needsArgs)", generated);
    }

    [Fact]
    public void InterfacesOfBases_AreInherited()
    {
        var (diagnostics, generated) = Run("""
            public class Kennel : System.IDisposable { void System.IDisposable.Dispose() { } }
            public partial class Shelter : Horse, Kennel, System.Collections.Generic.List<Bird> { }
            """);

        Assert.Empty(diagnostics);
        Assert.Contains(", global::System.IDisposable", generated);
        Assert.Contains("void global::System.IDisposable.Dispose()", generated);
        Assert.Contains("global::System.Collections.Generic.IList<global::Bird>", generated);
    }

    [Fact]
    public void DisposableBase_NextToADisposableBaseClass_ReportsMI0016()
    {
        var (diagnostics, _) = Run("""
            public class Kennel : System.IDisposable { public void Dispose() { } }
            public class Stable : System.IDisposable { public void Dispose() { } }
            public partial class Shelter : Stable, Kennel { }
            public partial class Safe : Stable, Kennel { public new void Dispose() { base.Dispose(); AsKennel.Dispose(); } }
            """);

        Diagnostic warning = Assert.Single(diagnostics);
        Assert.Equal("MI0016", warning.Id);
        Assert.Equal(
            "Disposing 'Shelter' disposes its base class 'Stable', but not its base 'Kennel'. Declare 'Dispose' in 'Shelter' and call it on both.",
            warning.GetMessage());
    }

    [Fact]
    public void InterfaceOfTwoBases_ReportsMI0017_ForTheWidestOne()
    {
        var (diagnostics, _) = Run("""
            public interface IFeed { void Feed(); }
            public interface IGroom : IFeed { void Groom(); }
            public class Kennel : IGroom { void IFeed.Feed() { } void IGroom.Groom() { } }
            public class Stable : IGroom { void IFeed.Feed() { } void IGroom.Groom() { } }
            public partial class Farm : Horse, Kennel, Stable { }
            public partial class Zoo : Horse, Kennel, Stable { public void Feed() { } public void Groom() { } }
            """);

        Diagnostic warning = Assert.Single(diagnostics);
        Assert.Equal("MI0017", warning.Id);
        Assert.Equal(
            "'IGroom' is implemented by both 'Kennel' and 'Stable', so 'Farm' does not inherit it. Declare its members in 'Farm' to decide what they do.",
            warning.GetMessage());
    }

    [Fact]
    public void InterfacesThatCannotBeInherited_ReportMI0018_WithTheReason()
    {
        var (diagnostics, _) = Run("""
            public struct Tally : System.IDisposable { public int Count; void System.IDisposable.Dispose() => Count++; }
            public interface IFeed<T> { }
            public interface IPack { static abstract int Size { get; } }
            public class Kennel : IFeed<int>, IPack, System.IFormattable
            {
                static int IPack.Size => 3;
                string System.IFormattable.ToString(string? format, System.IFormatProvider? provider) => "";
            }
            public partial class Farm<T> : Horse, Kennel, Tally, IFeed<T> { }
            public partial class Day : Horse, System.DateTime { }
            """);

        Assert.All(diagnostics, d => Assert.Equal((DiagnosticSeverity.Info, "MI0018"), (d.Severity, d.Id)));
        string[] messages = diagnostics.Select(d => d.GetMessage()).ToArray();
        Assert.Contains("'Farm<T>' does not inherit 'System.IDisposable' from 'Tally': 'Tally' is a struct that can change, and calls through the interface would change a copy of it", messages);
        Assert.Contains("'Farm<T>' does not inherit 'IFeed<int>' from 'Kennel': 'IFeed<int>' and 'IFeed<T>' can be the same interface", messages);
        Assert.Contains("'Farm<T>' does not inherit 'IPack' from 'Kennel': its static members can't be inherited", messages);
        Assert.Contains(messages, m => m.StartsWith("'Farm<T>' does not inherit 'System.IFormattable' from 'Kennel': 'Farm<T>' has a 'ToString()' of its own"));
        Assert.Contains(messages, m => m.StartsWith("'Day' does not inherit ") && m.EndsWith("its static members are only meant for 'System.DateTime' itself"));
        Assert.Equal(6, messages.Length);
    }

    [Fact]
    public void TwoEnumerableBases_AreAmbiguousForForeach_UntilTheTypePicksOne()
    {
        // List<string> and Stack<string> both have GetEnumerator(), so neither is forwarded (like C++).
        var (ambiguous, _) = Run("""
            [Inherits<System.Collections.Generic.List<string>>, Inherits<System.Collections.Generic.Stack<string>>]
            public partial class Words { }
            public static class Uses { public static int M(Words w) { int n = 0; foreach (var x in w) n++; return n; } }
            """);
        Assert.Contains(ambiguous, d => d.Id == "MI0002" && d.GetMessage().Contains("'GetEnumerator'"));
        Assert.Contains(ambiguous, d => d.Id == "CS1579");

        var (resolved, _) = Run("""
            [Inherits<System.Collections.Generic.List<string>>, Inherits<System.Collections.Generic.Stack<string>>]
            public partial class Words { public System.Collections.Generic.List<string>.Enumerator GetEnumerator() => AsList.GetEnumerator(); }
            public static class Uses { public static int M(Words w) { int n = 0; foreach (string x in w) n++; return n; } }
            """);
        Assert.DoesNotContain(resolved, d => d.Severity == DiagnosticSeverity.Error || d.Id == "MI0002" && d.GetMessage().Contains("'GetEnumerator'"));
    }

    [Theory]
    [InlineData("string")]
    [InlineData("System.Version")]
    [InlineData("SealedHorse")]
    public void SealedClasses_CannotBeInherited_MI0003(string type)
    {
        var (diagnostics, generated) = Run($$"""
            public sealed class SealedHorse : Horse { }
            [Inherits<Horse>, Inherits<{{type}}>]
            public partial class Box { }
            """);

        Diagnostic invalid = Assert.Single(diagnostics, d => d.Id == "MI0003");
        Assert.Equal(DiagnosticSeverity.Error, invalid.Severity);
        Assert.Contains("it is sealed", invalid.GetMessage());
        Assert.DoesNotContain("__base1", generated);
    }

    [Fact]
    public void BaseList_EmbedsEveryClassOrStructButTheRealBase_AndDeclaresThemWithInherits()
    {
        var (diagnostics, generated) = Run("""
            public partial class Amphibian : Horse, Bird, Point, IThing { }
            """);

        Assert.Equal("MI0023", Assert.Single(diagnostics, d => d.Id.StartsWith("MI", StringComparison.Ordinal) && d.Severity >= DiagnosticSeverity.Warning).Id);
        Assert.Contains("[global::MultipleInheritance.Inherits<global::Bird>]", generated);
        Assert.Contains("[global::MultipleInheritance.Inherits<global::Point>]", generated);
        Assert.DoesNotContain("Inherits<global::Horse>", generated);
        Assert.Contains("public int Wings", generated);
        Assert.Contains("public int X", generated);
    }

    [Fact]
    public void BaseList_AndAttributes_Combine_BaseListFirst()
    {
        var (diagnostics, generated) = Run("""
            [Inherits<Point>]
            public partial class Amphibian : Horse, Bird { }
            """);

        Assert.Equal("MI0023", Assert.Single(diagnostics, d => d.Id.StartsWith("MI", StringComparison.Ordinal) && d.Severity >= DiagnosticSeverity.Warning).Id);
        Assert.Contains("[global::MultipleInheritance.Inherits<global::Bird>]", generated);
        Assert.DoesNotContain("Inherits<global::Point>]", generated); // already declared by the attribute
        Assert.Contains("global::Bird? __base0", generated);
        Assert.Contains("global::Point __base1", generated);
    }

    [Fact]
    public void BaseList_ParentAlreadyARealBase_ReportsMI0003()
    {
        var (diagnostics, _) = Run("public partial class Colt : Horse, Animal { }");

        Diagnostic invalid = Assert.Single(diagnostics, d => d.Id == "MI0003");
        Assert.Contains("already a real base class", invalid.GetMessage());
    }

    // lang=c#-test
    [Theory]
    [InlineData("public class Box : string { }")]
    [InlineData("public sealed class Locked { } public class Box : Horse, Locked { }")]
    [InlineData("public class Box : Horse, IThing { }")]
    [InlineData("public struct Box : IThing { }")]
    public void BaseList_WithNothingToEmbed_GeneratesNothing(string source)
    {
        var (diagnostics, generated) = Run(source);

        Assert.DoesNotContain(diagnostics, d => d.Id.StartsWith("MI", StringComparison.Ordinal));
        Assert.Equal("", generated);
    }

    [Fact]
    public void BasesWithTheSameBaseClass_ReportMI0023()
    {
        var (diagnostics, _) = Run("public partial class Amphibian : Horse, Bird { }");

        Diagnostic warning = Assert.Single(diagnostics);
        Assert.Equal("MI0023", warning.Id);
        Assert.Equal(
            "'Amphibian' contains 'Animal' twice, from 'Horse' and from 'Bird'. Members such as 'Name' only use the one from 'Horse'. "
                + "To use both, declare them in 'Amphibian', with 'AsBird' for the other one.",
            warning.GetMessage());
    }

    [Fact]
    public void BaseList_OnTwoPartsOfAType_IsGeneratedOnce()
    {
        var (diagnostics, generated) = Run("""
            public partial class Amphibian : Horse, Bird { }
            public partial class Amphibian : Point { }
            """);

        Assert.Equal("MI0023", Assert.Single(diagnostics, d => d.Id.StartsWith("MI", StringComparison.Ordinal) && d.Severity >= DiagnosticSeverity.Warning).Id);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(generated, "partial class Amphibian"));
        Assert.Contains("global::Point __base1", generated);
    }

    [Fact]
    public void ObsoleteMembers_AreForwardedAsObsolete()
    {
        // StringWriter inherits MarshalByRefObject.GetLifetimeService(), obsolete with SYSLIB0010.
        var (diagnostics, generated) = Run("""
            public class Legacy
            {
                [System.Obsolete("use New")] public void Old() { }
                [System.Obsolete("gone", DiagnosticId = "LEG001")] public int OldField;
                [System.Obsolete] public event System.Action? OldEvent { add { } remove { } }
            }

            [Inherits<Legacy>, Inherits<System.IO.StringWriter>]
            public partial class Modern { }

            [Inherits<Legacy>]
            public partial struct Cleaner { }
            """);

        Assert.DoesNotContain(diagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
        Assert.Contains("[global::System.ObsoleteAttribute(\"use New\")]", generated);
        Assert.Contains("[global::System.ObsoleteAttribute(\"gone\", DiagnosticId = \"LEG001\")]", generated);
    }

    [Fact]
    public void WithoutUnions_ReportsMI0007_AndTheMembersStillWork()
    {
        var (diagnostics, _) = Run("""
            [Inherits<Point>]
            public partial class Showjumper : Horse { }
            public static class Uses { public static int M(Showjumper jumper) => jumper.X + jumper.Speed; }
            """, LanguageVersion.CSharp14);

        Assert.Equal((DiagnosticSeverity.Warning, "MI0007"), Assert.Single(diagnostics.Select(d => (d.Severity, d.Id)).Distinct()));
    }

    /// <summary>The generator runs on every key press in an IDE, where it must not do the work for all types again.</summary>
    [Fact]
    public void AnEditElsewhere_GeneratesNothingAgain()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree other = CSharpSyntaxTree.ParseText(/*lang=c#-test*/ "class Other { void M() { } }", options, cancellationToken: ct);
        SyntaxTree types = CSharpSyntaxTree.ParseText(/*lang=c#-test*/ """
            public partial class Showjumper : Horse, Point { }
            public partial class Flock<T> : Horse, Point, System.Collections.Generic.List<T> { }
            public partial class Diary : Horse, System.IO.StringWriter { public override void Write(char c) { } }
            """, options, cancellationToken: ct);
        var compilation = CSharpCompilation.Create(
            "Caching",
            [CSharpSyntaxTree.ParseText(Bases, options, cancellationToken: ct), types, other],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new InheritsGenerator().AsSourceGenerator()],
            parseOptions: options,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        driver = driver.RunGenerators(compilation, ct);
        SyntaxTree edited = CSharpSyntaxTree.ParseText(/*lang=c#-test*/ "class Other { void M() { int a = 1; } }", options, cancellationToken: ct);
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(other, edited), ct);

        GeneratorRunResult result = Assert.Single(driver.GetRunResult().Results);
        Assert.True(result.GeneratedSources.Length >= 3);
        Assert.All(
            result.TrackedOutputSteps.SelectMany(o => o.Value).SelectMany(s => s.Outputs),
            o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason));
    }

    internal static (ImmutableArray<Diagnostic> Diagnostics, string Generated) Run(
        [StringSyntax(Language.CSharp)] string source, LanguageVersion version = LanguageVersion.Preview)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(version);
        var compilation = CSharpCompilation.Create(
            "GeneratorTest",
            [CSharpSyntaxTree.ParseText(Bases, options), CSharpSyntaxTree.ParseText(/*lang=c#-test*/ "using MultipleInheritance;\n" + source, options)],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        GeneratorDriver driver = CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: options);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out ImmutableArray<Diagnostic> generatorDiagnostics);

        ImmutableArray<Diagnostic> all = generatorDiagnostics
            .Concat(output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning))
            .ToImmutableArray();
        string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(t => t.ToString()));
        return (all, generated);
    }

    internal static readonly Lazy<MetadataReference[]> References = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal)
                || Path.GetFileName(path) is "netstandard.dll" or "mscorlib.dll" or "Microsoft.CSharp.dll")
            .Append(typeof(InheritsAttribute<>).Assembly.Location)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());
}
