using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using MultipleInheritance.SourceGenerator;
using MultipleInheritance.Weaver;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// Generic code of a library, used with a type that only embeds what its constraint asks for: through the reference assembly,
/// as projects and NuGet packages do. And the errors where it can't work.
/// </summary>
public sealed class GenericLibraryTests : IDisposable
{
    [StringSyntax(Language.CSharp)]
    private const string Library = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using MultipleInheritance;

        public class Car { public int Speed = 90; }

        public interface IFloating { string Float(); }

        public class Boat : IFloating, IFormattable
        {
            public double Draft { get; set; } = 0.5;
            public string Float() => "floats " + Draft;
            public string ToString(string? format, IFormatProvider? provider) => "boat " + Draft;
        }

        public class Harbor<T> where T : Boat
        {
            private readonly List<T> _boats = [];
            public void Dock(T boat) { boat.Draft++; _boats.Add(boat); }
            public double Total => _boats.Sum(b => b.Draft);
            public T First => _boats[0];
            public class Berth { public T? Boat; public double Draft => Boat is null ? 0 : Boat.Draft; }
        }

        public interface IRepairer<T> where T : Boat { double Repair(T boat); }

        public abstract class Shipyard
        {
            public abstract string Paint<T>(T boat) where T : Boat;
            public virtual string Clean<T>(T boat) where T : Boat => "library " + boat.Draft;
            public string Run() => Paint(new LibraryCar()) + ", " + Clean(new LibraryCar());
        }

        public partial class LibraryCar : Car, Boat { }

        public static class Tools
        {
            public static T Deepen<T>(this T boat) where T : Boat { boat.Draft *= 2; return boat; }
            public static async Task<double> LaterAsync<T>(T boat) where T : Boat { await Task.Yield(); return boat.Draft; }
            public static double Sum<T>(T[] boats) where T : Boat { Boat[] all = boats; return all.Sum(b => b.Draft); }
            private static double DraftOf(Boat boat) => boat.Draft;
            public static double Total<T>(List<T> boats) where T : Boat => boats.Sum(DraftOf);
            public static string Trip<T>(T boat) where T : Boat => Float(boat);
            private static string Float<T>(T item) where T : IFloating => item.Float();
            public static string Describe<T>(T boat) where T : Boat => Format(boat);
            private static string Format<T>(T item) where T : IFormattable => item.ToString(null, null);
            public static double Indirect<T>(T boat) where T : Boat => Sum(new[] { boat });
            public static Harbor<LibraryCar> Make() { var harbor = new Harbor<LibraryCar>(); harbor.Dock(new LibraryCar()); return harbor; }
        }
        """;

    [StringSyntax(Language.CSharp)]
    private const string Program = """
        using System;
        using MultipleInheritance;

        public partial class AmphibiousCar : Car, Boat { }

        public static class Program
        {
            public static string Main()
            {
                var amphibian = new AmphibiousCar();
                %
            }
        }

        """;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mi-generic-library");

    public void Dispose() => _folder.Delete(recursive: true);

    // lang=c#-test
    [Theory]
    [InlineData("var harbor = new Harbor<AmphibiousCar>(); harbor.Dock(amphibian); return harbor.Total + \" \" + harbor.First.Speed;", "1.5 90")]
    [InlineData("return new Harbor<AmphibiousCar>.Berth { Boat = amphibian }.Draft.ToString();", "0.5")]
    [InlineData("return amphibian.Deepen().Speed + \" \" + amphibian.Draft;", "90 1")]
    [InlineData("return Tools.Trip(amphibian);", "floats 0.5")]
    [InlineData("return Tools.LaterAsync(amphibian).Result.ToString();", "0.5")]
    [InlineData("return Tools.Total(new System.Collections.Generic.List<AmphibiousCar> { amphibian, amphibian }).ToString();", "1")]
    [InlineData("Harbor<LibraryCar> made = Tools.Make(); return made.Total + \" \" + made.First.Speed;", "1.5 90")]
    public void ALibraryAcceptsTheTypesOfAProgram(string code, string expected) =>
        Assert.Equal(expected, Run(Program.Replace("%", code)));

    [Fact]
    public void ALibraryCallsTheOverridesOfAProgram() => Assert.Equal("my 0.5, my 0.5; 3", Run("""
        using MultipleInheritance;

        public class MyYard : Shipyard
        {
            public override string Paint<T>(T boat) => "my " + boat.Draft;
            public override string Clean<T>(T boat) => "my " + boat.Draft;
        }

        public class Repairer : IRepairer<LibraryCar> { public double Repair(LibraryCar boat) => boat.Draft = 3; }

        public static class Program
        {
            private static double Use<T>(IRepairer<T> repairer, T boat) where T : Boat => repairer.Repair(boat);

            public static string Main() => new MyYard().Run() + "; " + Use(new Repairer(), new LibraryCar());
        }
        """));

    /// <summary>A project without the package can use the library as before.</summary>
    [Fact]
    public void AProgramWithoutThePackage_SeesTheOriginals() => Assert.Equal("1 True", Run("""
        public class Yacht : Boat { }

        public static class Program
        {
            public static string Main()
            {
                var harbor = new Harbor<Yacht>();
                harbor.Dock(new Yacht());
                return new Yacht().Deepen().Draft + " " + (harbor.GetType().GetGenericTypeDefinition() == typeof(Harbor<>));
            }
        }
        """, withPackage: false));

    /// <summary>.NET would throw at run time, so the compiler has to say it.</summary>
    [Fact]
    public void ALibraryBuiltWithoutThePackage_KeepsItsConstraints()
    {
        string library = Build("Library", """
            public class Boat { }

            public static class Tools { public static void Moor<T>(T boat) where T : Boat { } }
            """, withPackage: false);

        Diagnostic error = Assert.Throws<CompilationException>(() => Build("Program", """
            public class Car { }

            public partial class AmphibiousCar : Car, Boat { }

            public static class Program { public static void Main() => Tools.Moor(new AmphibiousCar()); }
            """, withPackage: true, library)).Error;

        Assert.Equal("CS0311", error.Id);
    }

    /// <summary>Without the weaver, only finding type arguments works: .NET and the list itself would throw.</summary>
    [Fact]
    public void AProjectThatTurnsGenericsOff_HasTheRulesOfCSharp()
    {
        CompilerExtension.CompilerExtension.Apply();
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Off",
            [
                CSharpSyntaxTree.ParseText(/*lang=c#-test*/ """
                    using System;
                    using System.Collections.Generic;

                    public class Car { }

                    public class Boat { }

                    public class Crate<T> { }

                    public partial class AmphibiousCar : Car, Boat, Crate<int> { }

                    public static class Program
                    {
                        static void Open<T>(Crate<T> crate) { }
                        static void Moor<T>(T boat) where T : Boat { }
                        static void Dock(Boat boat) { }
                        static AmphibiousCar Make() => new();

                        static void M(AmphibiousCar amphibian, List<AmphibiousCar> all, Func<AmphibiousCar> make)
                        {
                            Open(amphibian);
                            Moor(amphibian);
                            IEnumerable<Boat> boats = all;
                            Func<Boat> makeBoat = make;
                            Action<AmphibiousCar> dock = Dock;
                            Func<Boat> byName = Make;
                        }
                    }
                    """, new CSharpParseOptions(LanguageVersion.Latest), cancellationToken: TestContext.Current.CancellationToken),
            ],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new InheritsGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation generated, out _, TestContext.Current.CancellationToken);

        Assert.Equal(
            ["CS0311", "CS0266", "CS0029", "CS0123", "CS0407"],
            generated.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error)
                .OrderBy(d => d.Location.SourceSpan.Start).Select(d => d.Id));
    }

    /// <summary>What can't work is an error in the program that needs it, and none in the library, which works for others.</summary>
    // lang=c#-test
    [Theory]
    [InlineData("Sum(new[] { amphibian })", "Sum")]
    [InlineData("Indirect(amphibian)", "Indirect")]
    public void WhatALibraryCantDoWithTheType_IsAnError(string call, string method)
    {
        WeavingProblem problem = Assert.Single(Assert.Throws<WeavingException>(() => Run(Program.Replace("%", $"return Tools.{call}.ToString();"))).Problems);

        Assert.Equal(
            $"'Tools.{method}<T>' of the library 'Library' only works with classes that derive from 'Boat', not with 'AmphibiousCar', which only embeds it. Use it with 'Boat' instead",
            problem.Message);
        Assert.Equal(("MIW009", true, "Program.cs", 11), (problem.Code, problem.IsError, problem.File, problem.Line));
    }

    /// <summary>The library's code formats boats, and an amphibious car keeps its own <c>ToString()</c>, so it isn't an <see cref="IFormattable"/>.</summary>
    [Fact]
    public void AnInterfaceThatTheTypeDoesNotInherit_IsAnError()
    {
        WeavingProblem problem = Assert.Single(Assert.Throws<WeavingException>(() => Run(Program.Replace("%", "return Tools.Describe(amphibian);"))).Problems);

        Assert.Equal(
            "'AmphibiousCar' doesn't implement 'IFormattable', which 'Tools.Describe<T>' needs. Its embedded base does, but 'AmphibiousCar' doesn't inherit that interface",
            problem.Message);
        Assert.Equal(("MIW009", true, "Program.cs", 11), (problem.Code, problem.IsError, problem.File, problem.Line));
    }

    [StringSyntax(Language.CSharp)]
    private const string Tools = """


        public interface IDock<out T> { T Next { get; } }

        public class Pier<T> where T : Boat { }

        public static class Own
        {
            public static object Array<T>(T boat) where T : Boat
            {
                T[] all = [boat];
                Boat[] boats = all;
                return boats;
            }

            public static object Dock<T>(T boat, IDock<T>? dock = null) where T : Boat
            {
                IDock<Boat>? boats = dock;
                return boats ?? new object();
            }

            public static object Query<T>(T boat) where T : Boat =>
                new[] { boat }.AsQueryable().Where(b => b.Draft > 1);
        }
        """;

    // The line in Tools.
    // lang=c#-test
    [Theory]
    [InlineData("Own.Array(amphibian)", 12, "'T[]' is used as 'Boat[]'")]
    [InlineData("Own.Dock(amphibian)", 18, "'IDock<T>' is used as 'IDock<Boat>'")]
    [InlineData("Own.Query(amphibian)", 23, "An expression tree uses 'T'")]
    public void WhatTheWeaverCantMakeWork_IsAnErrorAtItsLine(string call, int line, string problemText)
    {
        string code = "using System.Linq;\n" + Program.Replace("%", $"return {call}.ToString()!;") + Tools;
        WeavingProblem problem = Assert.Single(Assert.Throws<WeavingException>(() => Run(code)).Problems);

        Assert.Equal(
            problemText + ". That only works if 'T' derives from 'Boat', but the program uses it with 'AmphibiousCar', which only embeds it. Use this code with 'Boat' instead, or change this line",
            problem.Message);
        string[] lines = code.ReplaceLineEndings("\n").Split('\n');
        int start = Array.FindIndex(lines, l => l.Contains("interface IDock")) - 2;
        Assert.Equal(("MIW009", start + line), (problem.Code, problem.Line));
    }

    /// <summary>The same code is fine as long as only real boats use it.</summary>
    [Fact]
    public void WhatTheWeaverCantMakeWork_IsNoErrorForDerivedClasses() =>
        Assert.Equal("Boat[]", Run("using System.Linq;\n" + Program.Replace("%", "Own.Dock(new Boat()); Own.Query(new Boat()); return Own.Array(new Boat()).ToString()!;") + Tools));

    // lang=c#-test
    [Theory]
    [InlineData("new Pier<AmphibiousCar>().GetType().GetGenericTypeDefinition() == typeof(Pier<>)", "False", 1)]
    [InlineData("new Pier<Boat>().GetType().GetGenericTypeDefinition() == typeof(Pier<>)", "True", 0)]
    [InlineData("new Pier<AmphibiousCar>().GetType() == typeof(Pier<AmphibiousCar>)", "True", 0)]
    public void TheOpenTypeOfAHiddenCopy_IsAWarning(string code, string expected, int warnings)
    {
        Assert.Equal(expected, Run("using System.Linq;\n" + Program.Replace("%", $"return ({code}).ToString();") + Tools));

        Assert.Equal(warnings, _warnings.Count);
        Assert.All(_warnings, w => Assert.Equal(
            "'typeof(Pier<>)' isn't the definition of 'Pier<AmphibiousCar>': .NET doesn't allow that type, so at run time it's made from a hidden copy of 'Pier'", w.Message));
    }

    /// <summary>A debugger needs the names of the variables, and a stack trace the lines and the names of async methods.</summary>
    /// <summary>Code that registers every type of an assembly usually leaves out those of the compiler.</summary>
    [Fact]
    public void TheCopyOfAType_IsMarkedAsGenerated() => Assert.Equal("Dock`1", Run("""
        using System.Linq;
        using System.Runtime.CompilerServices;
        using MultipleInheritance;

        public partial class AmphibiousCar : Car, Boat { }

        public class Dock<T> where T : Boat { public T? Moored; }

        public static class Program
        {
            public static string Main()
            {
                object dock = new Dock<AmphibiousCar>();
                if (dock.GetType() == typeof(Dock<>)) return "";
                return string.Join(" ", typeof(Program).Assembly.GetExportedTypes()
                    .Where(t => t.Name.StartsWith("Dock") && !t.IsDefined(typeof(CompilerGeneratedAttribute), false)).Select(t => t.Name));
            }
        }
        """));

    [Fact]
    public void AHiddenCopyCanBeDebugged()
    {
        string path = Build("Program", """
            using System;
            using System.Threading.Tasks;
            using MultipleInheritance;

            public class Car { }

            public class Boat { public double Draft = 0.5; }

            public partial class AmphibiousCar : Car, Boat { }

            public static class Program
            {
                static async Task<double> Sink<T>(T boat) where T : Boat
                {
                    double before = boat.Draft;
                    await Task.Yield();
                    throw new InvalidOperationException("sunk " + before);
                }

                public static string Main()
                {
                    try { return Sink(new AmphibiousCar()).Result.ToString(); }
                    catch (AggregateException e) { return e.InnerException!.StackTrace!; }
                }
            }
            """, withPackage: true);

        Assert.Matches(@"at Program\.Sink__Embedded\[T\]\(T boat\) in .*Program\.cs:line 17", Load(path));

        using var module = Mono.Cecil.ModuleDefinition.ReadModule(path, new Mono.Cecil.ReaderParameters { ReadSymbols = true });
        Mono.Cecil.MethodDefinition copy = module.GetTypes().Single(t => t.Name.StartsWith("<Sink>") && t.Name.Contains("__Embedded")).Methods.Single(m => m.Name == "MoveNext");
        Assert.Equal("Sink__Embedded", copy.DebugInformation.StateMachineKickOffMethod?.Name);
        Assert.Contains(copy.CustomDebugInformations, i => i is Mono.Cecil.Cil.AsyncMethodBodyDebugInformation { Yields.Count: 1 });
    }

    // ------------------------------------------------------------------ building

    private readonly List<WeavingProblem> _warnings = [];

    private string Run([StringSyntax(Language.CSharp)] string program, bool withPackage = true) =>
        Load(Build("Program", program, withPackage, Build("Library", Library, withPackage: true)));

    private string Load(string path)
    {
        var context = new AssemblyLoadContext("generic library", isCollectible: true);
        context.Resolving += (c, name) => name.Name == "Library" ? c.LoadFromStream(new MemoryStream(File.ReadAllBytes(Path.Combine(_folder.FullName, "Library.dll")))) : null;
        try
        {
            using var pdb = new MemoryStream(File.ReadAllBytes(Path.ChangeExtension(path, ".pdb")));
            Type program = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(path)), pdb).GetType("Program")!;
            return (string)program.GetMethod("Main")!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, null, null)!;
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>Compiles against the reference assembly of the library, and weaves with the real one next to it.</summary>
    private string Build(string name, [StringSyntax(Language.CSharp)] string code, bool withPackage, string? library = null)
    {
        CompilerExtension.CompilerExtension.Apply();
        var options = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: withPackage ? [CompilerExtension.CompilerExtension.GenericsSymbol] : []);
        // As the package's targets add it.
        string mark = $"[assembly: System.Reflection.AssemblyMetadata(\"{CompilerExtension.CompilerExtension.GenericsMetadataKey}\", \"true\")]";
        Compilation compilation = CSharpCompilation.Create(
            name,
            [
                CSharpSyntaxTree.ParseText(code, options, path: name + ".cs", encoding: System.Text.Encoding.UTF8, cancellationToken: TestContext.Current.CancellationToken),
                CSharpSyntaxTree.ParseText(withPackage ? mark : "", options, cancellationToken: TestContext.Current.CancellationToken),
            ],
            library is null ? GeneratorTests.References.Value : GeneratorTests.References.Value.Append(MetadataReference.CreateFromFile(library + ".ref")),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        if (withPackage)
        {
            CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: options)
                .RunGeneratorsAndUpdateCompilation(compilation, out compilation, out _, TestContext.Current.CancellationToken);
        }

        string path = Path.Combine(_folder.FullName, name + ".dll");
        string pdb = Path.ChangeExtension(path, ".pdb");
        using (FileStream assembly = File.Create(path), symbols = File.Create(pdb), reference = File.Create(path + ".ref"))
        {
            EmitResult result = compilation.Emit(
                assembly,
                symbols,
                metadataPEStream: reference,
                options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: pdb, includePrivateMembers: false),
                cancellationToken: TestContext.Current.CancellationToken);
            if (!result.Success)
            {
                throw new CompilationException(result.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error));
            }
        }

        if (withPackage)
        {
            _warnings.AddRange(IlWeaver.Weave(path, typeof(InheritanceRuntime).Assembly.Location, GeneratorTests.References.Value.Select(r => r.Display!), null).Warnings);
        }

        return path;
    }

    private sealed class CompilationException(Diagnostic error) : Exception(error.ToString())
    {
        public Diagnostic Error { get; } = error;
    }
}
