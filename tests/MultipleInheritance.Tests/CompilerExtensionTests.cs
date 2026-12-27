using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MultipleInheritance.SourceGenerator;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// The compiler extension, applied to the compiler in this process. Run-time behaviour of the same forms
/// is covered by <see cref="RuntimeTests"/>, which the real build compiles with the extension.
/// </summary>
public class CompilerExtensionTests
{
    [StringSyntax(Language.CSharp)]
    private const string Showjumper = """
        [Inherits<Horse>, Inherits<Bird>]
        public partial class Showjumper { public string Name => AsHorse.Name; }

        [Inherits<Bird>, Inherits<System.DateTime>]
        public partial class Parrot { }

        public class Pony : Horse { }

        [Inherits<Horse>, Inherits<Point>]
        public partial class Rider { }

        [Inherits<Horse>, Inherits<Point>, Inherits<System.DateTime>]
        public partial class Carousel { }

        [Inherits<Horse>, Inherits<System.Guid>, Inherits<System.DateTime>]
        public partial class Racehorse { }

        // The base-list syntax: Horse is the real base class, Bird and Point are embedded.
        public partial class Seahorse : Horse, Bird, Point, IThing { }

        public partial struct Buoy : Point, Bird { }

        // Bases that only a struct target holds together.
        public struct Dial { public int Value; }
        public struct Needle { public int Angle; }
        public partial struct Gauge : Dial, Needle { }

        // A real base class that uses multiple inheritance itself.
        public class Antler { public int Points; }
        public partial class Elk : Seahorse, Antler { }

        public static class Uses
        {
        """;

    public CompilerExtensionTests() => CompilerExtension.CompilerExtension.Apply();

    [Fact]
    public void Extension_IsApplied()
    {
        Assert.True(CompilerExtension.CompilerExtension.IsApplied, CompilerExtension.CompilerExtension.FailureReason);
    }

    // lang=c#-test
    [Theory]
    [InlineData("public static bool M(Horse h) => h is Showjumper p && p.Wings > 0;")]
    [InlineData("public static bool M(Animal a) => a is Showjumper { Wings: 2 };")]
    [InlineData("public static bool M(Pony p) => p is Showjumper;")]
    [InlineData("public static Showjumper? M(Horse h) => h as Showjumper;")]
    [InlineData("public static Bird? M(Showjumper p) => p as Bird;")]
    [InlineData("public static bool M(Showjumper p) => p is Horse { Speed: > 1 } h and Bird { Wings: 2 } b && h.Speed + b.Wings > 0;")]
    [InlineData("public static bool M(object o) => o is Horse and not Bird;")]
    [InlineData("public static bool M(Horse h) => h is Bird;")]
    [InlineData("public static int M(Horse h) => h switch { Showjumper { Wings: > 1 } => 2, Showjumper => 1, _ => 0 };")]
    [InlineData("public static int M(Horse h) { switch (h) { case Showjumper p: return p.Wings; default: return 0; } }")]
    [InlineData("public static bool M(Parrot p) => p is System.DateTime d && d.Day > 0;")]
    [InlineData("public static bool M(Rider c) => c is Horse { Speed: > 1 } h and Point { X: 0 } p && h.Speed + p.X > 0;")]
    [InlineData("public static bool M(Horse h) => h is Point p && p.X == 0;")]
    [InlineData("public static int M(Horse h) => h switch { Point { X: > 0 } => 1, _ => 0 };")]
    [InlineData("public static Point? M(Rider c) => c as Point?;")]
    [InlineData("public static Point? M(Horse h) => h as Point?;")]
    // After a struct base, 'and' still tests the same object.
    [InlineData("public static bool M(Carousel c) => c is Horse h and System.DateTime s and Point p && h.Speed + s.Day + p.X > 0;")]
    [InlineData("public static bool M(Carousel c) => c is Point { X: 1 } and Horse { Speed: 2 };")]
    [InlineData("public static bool M(Carousel c) => c is System.DateTime { Day: > 0 } and (Point or Horse);")]
    [InlineData("public static bool M(Carousel c) => c is Point and not System.DateTime;")]
    [InlineData("public static bool M(object o) => o is Horse and Point and System.DateTime;")]
    [InlineData("public static int M(Carousel c) => c switch { System.DateTime and Point { X: > 0 } => 1, _ => 0 };")]
    [InlineData("public static int M(object o) => o switch { System.DateTime and Point { X: > 0 } => 1, _ => 0 };")]
    [InlineData("public static bool M(object o) => o is System.DateTime and Point { X: > 0 };")]
    [InlineData("public static bool M(Seahorse k) => k is Bird { Wings: 2 } b and Point p && b.Wings + p.X > 0;")]
    [InlineData("public static bool M(Horse h) => h is Seahorse k && k.Wings > 0;")]
    [InlineData("public static bool M(Bird b) => b is Seahorse or Horse;")]
    [InlineData("public static Bird M(Seahorse k) => k;")]
    // The real base class and an embedded base, in either order.
    [InlineData("public static bool M(Seahorse k) => k is Horse { Speed: > 0 } h and Bird { Wings: 2 } b && h.Speed + b.Wings > 0;")]
    [InlineData("public static bool M(Seahorse k) => k is Bird and Horse and Point { X: 1 };")]
    [InlineData("public static int M(Horse h) => h switch { Bird { Wings: 2 } => 2, _ => 0 };")]
    [InlineData("public static bool M(Buoy b) => b is Bird { Wings: > 0 } and Point { X: 1 };")]
    // Interfaces of the type that inherits, next to a struct base.
    [InlineData("public static bool M(Seahorse k) => k is Point { X: 1 } p and IThing t && p.X > 0 && t != null;")]
    [InlineData("public static bool M(object o) => o is Point and IThing;")]
    [InlineData("public static bool M(IThing t) => t is Point { X: 1 } p;")]
    [InlineData("public static int M(IThing t) => t switch { Point { X: 1 } => 1, _ => 0 };")]
    // Two bases of a struct target, in one pattern on the same boxed value.
    [InlineData("public static bool M(object o) => o is Dial { Value: 1 } and Needle { Angle: 2 };")]
    // Bases of a real base class that inherits too.
    [InlineData("public static bool M(Antler a) => a is Bird { Wings: 2 } b && b.Wings > 0;")]
    [InlineData("public static bool M(Elk e) => e is Point { X: 1 } and Antler { Points: 6 } and Bird;")]
    public void FormsThatNeedRealInheritance_CompileAsWritten(string member)
    {
        ImmutableArray<Diagnostic> diagnostics = Compile(member, optOut: false, out _);

        Assert.Empty(diagnostics);
    }

    // lang=c#-test
    [Theory]
    [InlineData("public static bool M(Horse h) => h is Showjumper p;", "CS8121")]
    [InlineData("public static Showjumper? M(Horse h) => h as Showjumper;", "CS0039")]
    [InlineData("public static Bird? M(Showjumper p) => p as Bird;", "CS0039")]
    [InlineData("public static bool M(Showjumper p) => p is Horse and Bird;", "CS8121")]
    [InlineData("public static bool M(Horse h) => h is Bird;", "CS0184")]
    [InlineData("public static bool M(Horse h) => h is Point p;", "CS8121")]
    public void OptedOutCompilations_KeepTheStandardRules(string member, string expected)
    {
        ImmutableArray<Diagnostic> diagnostics = Compile(member, optOut: true, out _);

        Assert.Contains(diagnostics, d => d.Id == expected);
    }

    // lang=c#-test
    [Theory]
    [InlineData("public static bool M(Horse h) => h is Unrelated u;", "CS8121")]
    [InlineData("public static bool M(Unrelated u) => u is string;", "CS0184")]
    [InlineData("public static bool M(string s) => s is Parrot p;", "CS8121")]
    [InlineData("public static Parrot? M(string s) => s as Parrot;", "CS0039")]
    [InlineData("public static bool M(Point p) => p is Rider c;", "CS8121")]
    [InlineData("public static bool M(Point p) => p is Rider;", "CS0184")]
    [InlineData("public static bool M(Bird b) => b is Buoy;", "CS0184")] // a struct is a copy: its bases do not lead back to it
    [InlineData("public static bool M(Point p) => p is IThing t;", "CS8121")] // on its own, a struct copy is only itself
    [InlineData("public static bool M(Point p) => p is IThing;", "CS0184")]
    // A struct on its own is a copy: it leads to no other base.
    [InlineData("public static bool M(Point p) => p is Horse h;", "CS8121")]
    [InlineData("public static bool M(System.DateTime s) => s is Point p;", "CS8121")]
    [InlineData("public static bool M(System.DateTime s) => s is Horse and Point;", "CS8121")]
    [InlineData("public static bool M(Dial d) => d is Needle n;", "CS8121")] // a copy of a struct target's base leads nowhere
    public void UnrelatedTypes_AndStructBasesOnTheirOwn_KeepTheStandardRules(string member, string expected)
    {
        ImmutableArray<Diagnostic> diagnostics = Compile("public class Unrelated { }\n" + member, optOut: false, out _);

        Assert.Contains(diagnostics, d => d.Id == expected);
    }

    // An earlier test already takes every value of the later one: multiple inheritance doesn't change that.
    // lang=c#-test
    [Theory]
    [InlineData("public class Plain : Horse { } public static int M(object o) => o switch { Horse => 1, Plain => 2, _ => 0 };", "CS8510")]
    [InlineData("public static int M(object o) => o switch { Horse => 1, Seahorse => 2, _ => 0 };", "CS8510")]
    [InlineData("public static int M(object o) => o switch { Animal => 1, Horse => 2, _ => 0 };", "CS8510")]
    [InlineData("public static int M(object o) => o switch { Horse => 1, Horse { Speed: 1 } => 2, _ => 0 };", "CS8510")]
    [InlineData("public static int M(object o) { switch (o) { case Horse: return 1; case Seahorse: return 2; default: return 0; } }", "CS8120")]
    [InlineData("public static bool M(object o) => o is Horse or Seahorse;", null)]
    public void UnreachableArms_KeepTheirError(string source, string? expected)
    {
        ImmutableArray<Diagnostic> diagnostics = Compile(source, optOut: false, out _);

        Assert.Equal(expected is null ? [] : [expected], diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id));
    }

    // Only multiple inheritance makes these reachable, or possible at all.
    [Theory]
    [InlineData("object", "Horse => 1, Bird => 2")]
    [InlineData("object", "Bird => 1, Seahorse => 2")]
    [InlineData("object", "Bird { Wings: 2 } => 1, Horse => 2, Bird => 3")]
    [InlineData("Horse", "Bird => 1, Showjumper => 2")]
    [InlineData("Horse", "Seahorse => 1, Bird => 2")]
    [InlineData("Bird", "Seahorse => 1, Horse => 2")]
    public void ReachableArms_Compile(string type, string arms)
    {
        ImmutableArray<Diagnostic> diagnostics = Compile($"public static int M({type} x) => x switch {{ {arms}, _ => 0 }};", optOut: false, out _);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    // lang=c#-test
    [Theory]
    [InlineData("public sealed class Locked { } public class Box : Horse, Locked { }", "CS1721")]
    [InlineData("public sealed class Locked { } public class Box : Locked { }", "CS0509")]
    [InlineData("public class Box : string { }", "CS0509")]
    [InlineData("public static class Util { } public class Box : Horse, Util { }", "CS1721")]
    [InlineData("public ref struct Span2 { } public class Box : Horse, Span2 { }", "CS0527")]
    [InlineData("public enum Color { Red } public class Box : Horse, Color { }", "CS0527")]
    [InlineData("public interface IBox : Horse { }", "CS0527")]
    public void BaseLists_KeepTheErrorsForWhatCannotBeInherited(string source, string expected)
    {
        var (diagnostics, _) = GeneratorTests.Run(source);

        Assert.Contains(diagnostics, d => d.Id == expected);
        Assert.DoesNotContain(diagnostics, d => d.Id.StartsWith("MI", StringComparison.Ordinal));
    }

    [Fact]
    public void BaseList_OfANonPartialType_ReportsMI0001()
    {
        var (diagnostics, _) = GeneratorTests.Run("public class Seal : Horse, Bird { }");

        Assert.Contains(diagnostics, d => d.Id == "MI0001");
        Assert.DoesNotContain(diagnostics, d => d.Id == "CS1721");
    }

    [Fact]
    public void OptedOutCompilations_KeepTheBaseListErrors()
    {
        ImmutableArray<Diagnostic> diagnostics = Compile("", optOut: true, out _);

        Assert.Contains(diagnostics, d => d.Id == "CS1721" && d.GetMessage().Contains("Seahorse"));
        Assert.Contains(diagnostics, d => d.Id == "CS0527" && d.GetMessage().Contains("Point"));
    }

    [Fact]
    public void TypeTests_CompileToRunTimeChecks_NotConstants()
    {
        Compile("""
            public static bool Cross(Horse h) => h is Bird;
            public static bool And(Showjumper p) => p is Horse and Bird;
            public static object? As(Horse h) => h as Showjumper;
            public static int Switch(Horse h) => h switch { Showjumper => 1, _ => 0 };
            """, optOut: false, out byte[] image);

        TypeDefinition uses = ModuleDefinition.ReadModule(new MemoryStream(image)).GetType("Uses");
        foreach (MethodDefinition method in uses.Methods.Where(m => !m.IsConstructor))
        {
            Assert.Contains(method.Body.Instructions, i => i.OpCode == OpCodes.Isinst);
        }

        Assert.Contains(uses.Methods.Single(m => m.Name == "Cross").Body.Instructions, i => i.OpCode == OpCodes.Isinst && ((TypeReference)i.Operand).Name == "Bird");
    }

    [Fact]
    public void CrossCasts_WorkWhenTheBasesComeFromAnotherAssembly()
    {
        // Horse and Bird in a library; the type that combines them, and the test, in this compilation.
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation library = CSharpCompilation.Create(
            "Animals",
            [CSharpSyntaxTree.ParseText(GeneratorTests.Bases, options, cancellationToken: TestContext.Current.CancellationToken)],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var stream = new MemoryStream();
        Assert.True(library.Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success);

        CSharpCompilation compilation = CSharpCompilation.Create(
            "Consumer",
            [CSharpSyntaxTree.ParseText(/*lang=c#-test*/ """
                using MultipleInheritance;
                [Inherits<Horse>, Inherits<Bird>] public partial class Showjumper { public string Name => AsHorse.Name; }
                public static class Uses { public static bool Cross(Horse h) => h is Bird; }
                """, options, cancellationToken: TestContext.Current.CancellationToken)],
            [.. GeneratorTests.References.Value, MetadataReference.CreateFromImage(stream.ToArray())],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Compilation generated = Generate(compilation);

        Assert.Empty(generated.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity >= DiagnosticSeverity.Warning));
        var image = new MemoryStream();
        Assert.True(generated.Emit(image, cancellationToken: TestContext.Current.CancellationToken).Success);
        MethodDefinition cross = ModuleDefinition.ReadModule(new MemoryStream(image.ToArray())).GetType("Uses").Methods.Single(m => m.Name == "Cross");
        Assert.Contains(cross.Body.Instructions, i => i.OpCode == OpCodes.Isinst);
    }

    /// <summary>
    /// An IDE compiles several projects in one process, and types from a library don't say which one it is. A project that
    /// turned the extension off must not turn it off for the next one on the same thread.
    /// </summary>
    // lang=c#-test
    [Theory]
    [InlineData("bool M(Horse h, Bird b) => h == b;")]
    [InlineData("Bird M(Horse h) => (Bird)h;")]
    [InlineData("object M(bool flag, Showjumper s, Horse h) => flag ? s : h;")]
    [InlineData("void M(Showjumper s) => s.Greet(); } static class Greeting { public static void Greet(this Bird bird) { }")]
    public void TypesOfALibrary_FollowTheProjectThatUsesThem(string member)
    {
        var stream = new MemoryStream();
        Assert.True(Create("Animals", GeneratorTests.Bases + "\n" + Showjumper + "\n}", optOut: false).Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success);
        MetadataReference library = MetadataReference.CreateFromImage(stream.ToArray());
        string code = $"class Uses {{ {member} }}";
        Compilation on = Create("On", code, optOut: false, library), off = Create("Off", code + " class Test { bool M(object o) => o is string; }", optOut: true, library);

        off.GetDiagnostics(TestContext.Current.CancellationToken);

        Assert.Empty(on.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));

        static Compilation Create(string name, string code, bool optOut, params MetadataReference[] references) => Generate(CSharpCompilation.Create(
            name,
            [
                CSharpSyntaxTree.ParseText(
                    code,
                    new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: optOut ? [CompilerExtension.CompilerExtension.OptOutSymbol] : []),
                    cancellationToken: TestContext.Current.CancellationToken),
            ],
            [.. GeneratorTests.References.Value, .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false))); // on this thread
    }

    /// <summary>
    /// The compiler asks how two types are related for each type test. Looking at every type with several bases for each
    /// question made a project with 600 of them take a minute to build. Compared with the same code without the
    /// extension, so that the speed of the computer doesn't matter.
    /// </summary>
    [Fact]
    public void ManyTypesWithSeveralBases_DontSlowTheCompilerDown()
    {
        const int Count = 600;
        string code = string.Concat(Enumerable.Range(0, Count).Select(i =>
            $"public class A{i} {{ }} public class B{i} {{ }} public partial class C{i} : A{i}, B{i} {{ }} public class D{i} {{ "
            + string.Concat(Enumerable.Range(1, 20).Select(k => $"public static bool M{k}(A{i} a) => a is A{(i + k) % Count}; ")) + "}\n"));
        TimeSpan plain = Time(CSharpParseOptions.Default.WithPreprocessorSymbols(CompilerExtension.CompilerExtension.OptOutSymbol));

        TimeSpan extended = Time(CSharpParseOptions.Default);

        Assert.True(extended < 3 * plain, $"{extended.TotalSeconds:0.0} s, but only {plain.TotalSeconds:0.0} s without the extension");

        TimeSpan Time(CSharpParseOptions options)
        {
            Compilation compilation = Generate(CSharpCompilation.Create(
                "Many",
                [CSharpSyntaxTree.ParseText(code, options.WithLanguageVersion(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken)],
                GeneratorTests.References.Value,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false)));
            var time = Stopwatch.StartNew();
            compilation.GetDiagnostics(TestContext.Current.CancellationToken);
            return time.Elapsed;
        }
    }

    internal static ImmutableArray<Diagnostic> Compile([StringSyntax(Language.CSharp)] string members, bool optOut, out byte[] image)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        if (optOut)
        {
            options = options.WithPreprocessorSymbols(CompilerExtension.CompilerExtension.OptOutSymbol);
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            "CompilerExtensionTest" + (optOut ? "OptOut" : ""),
            [
                CSharpSyntaxTree.ParseText(GeneratorTests.Bases, options),
                CSharpSyntaxTree.ParseText("using MultipleInheritance;\n" + Showjumper + members + "\n}\n", options),
            ],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Compilation generated = Generate(compilation);

        var stream = new MemoryStream();
        image = generated.Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success ? stream.ToArray() : [];
        return generated.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity >= DiagnosticSeverity.Warning).ToImmutableArray();
    }

    private static Compilation Generate(Compilation compilation)
    {
        var options = (CSharpParseOptions)compilation.SyntaxTrees.First().Options;
        CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _, TestContext.Current.CancellationToken);
        return output;
    }
}
