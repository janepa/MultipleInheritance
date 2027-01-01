using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using MultipleInheritance.SourceGenerator;
using MultipleInheritance.Weaver;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>The build tool with the settings a project can have: debug symbols, output folders, other generators.</summary>
public sealed class BuildToolTests : IDisposable
{
    private static readonly string Targets = Path.Combine(
        typeof(BuildToolTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "Repository").Value!,
        "src", "MultipleInheritance.Weaver", "build", "MultipleInheritance.Weaver.targets");

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mi-build-tool");

    public void Dispose()
    {
        try
        {
            _folder.Delete(recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // A generator that the tool loaded stays in use until this process ends.
        }
    }

    public static TheoryData<DebugInformationFormat> Formats => OperatingSystem.IsWindows()
        ? [DebugInformationFormat.PortablePdb, DebugInformationFormat.Embedded, DebugInformationFormat.Pdb] // the last is DebugType 'full'
        : [DebugInformationFormat.PortablePdb, DebugInformationFormat.Embedded];

    [Theory]
    [MemberData(nameof(Formats))]
    public void Weave_KeepsTheLineNumbers(DebugInformationFormat format)
    {
        string path = Emit(format);

        IlWeaver.Weave(path, typeof(InheritanceRuntime).Assembly.Location, [], null);

        Assert.Contains("Code.cs:line 7", RunAndCatch(path).StackTrace);
    }

    /// <summary>Hot reload compiles without the weaver, so type tests in edited methods would miss the bases.</summary>
    [Theory]
    [InlineData("", "false", "false", "false")]
    [InlineData("<SupportsHotReload>true</SupportsHotReload>", "true", "", "")]
    [InlineData("<EnableHotReloadInRuntimeConfigDevFile>true</EnableHotReloadInRuntimeConfigDevFile>", "false", "false", "true")]
    [InlineData("<MultipleInheritanceWeave>false</MultipleInheritanceWeave>", "", "", "")]
    public void Targets_TurnHotReloadOff(string properties, string supports, string updater, string enable)
    {
        JsonElement found = JsonDocument.Parse(Evaluate(properties, "-getProperty:SupportsHotReload,MetadataUpdaterSupport,EnableHotReloadInRuntimeConfigDevFile")).RootElement.GetProperty("Properties");
        Assert.Equal((supports, updater, enable), (Read("SupportsHotReload"), Read("MetadataUpdaterSupport"), Read("EnableHotReloadInRuntimeConfigDevFile")));

        string Read(string name) => found.GetProperty(name).GetString()!;
    }

    /// <summary>The compiler may only accept a type for a constraint where the weaver then makes it work.</summary>
    [Theory]
    [InlineData("", "true", 1)]
    [InlineData("<MultipleInheritanceGenerics>false</MultipleInheritanceGenerics>", "false", 0)]
    [InlineData("<MultipleInheritanceWeave>false</MultipleInheritanceWeave>", "false", 0)]
    [InlineData("<MultipleInheritanceCompilerExtension>false</MultipleInheritanceCompilerExtension>", "false", 0)]
    [InlineData("<MultipleInheritanceWeave>false</MultipleInheritanceWeave><MultipleInheritanceGenerics>true</MultipleInheritanceGenerics>", "false", 0)]
    public void Targets_TurnGenericsOff(string properties, string expected, int marks)
    {
        JsonElement found = JsonDocument.Parse(Evaluate(properties, "-getProperty:MultipleInheritanceGenerics", "-getItem:AssemblyMetadata")).RootElement;
        Assert.Equal(expected, found.GetProperty("Properties").GetProperty("MultipleInheritanceGenerics").GetString());
        Assert.Equal(marks, found.GetProperty("Items").GetProperty("AssemblyMetadata").GetArrayLength());
    }

    /// <summary>In a compiler server that has been running for a while, some of the extension's patches have no effect.</summary>
    [Theory]
    [InlineData("", "MultipleInheritance-?[0-9]+")]
    [InlineData("<SharedCompilationId>mine</SharedCompilationId>", "mine")]
    [InlineData("<MultipleInheritanceCompilerExtension>false</MultipleInheritanceCompilerExtension>", "")]
    public void Targets_UseACompilerServerOfTheirOwn(string properties, string expected)
    {
        Assert.Matches($"^{expected}$", Evaluate(properties, "-t:_MultipleInheritanceSetPaths", "-getProperty:SharedCompilationId").Trim());
    }

    [Fact]
    public void Weave_IgnoresAPdbLeftFromAnEarlierBuild()
    {
        string path = Emit(DebugInformationFormat.PortablePdb);
        string pdb = Path.ChangeExtension(path, ".pdb");
        byte[] old = File.ReadAllBytes(pdb);
        Emit(DebugInformationFormat.Embedded, "// changed");
        File.WriteAllBytes(pdb, old);

        IlWeaver.Weave(path, typeof(InheritanceRuntime).Assembly.Location, [], null);

        Assert.IsType<InvalidOperationException>(RunAndCatch(path));
    }

    /// <summary>The steps before and after the compiler run again for a change, and only then. Without them, the code gives other answers.</summary>
    [Fact]
    public void Build_AfterAnEdit_RunsTheStepsAgain()
    {
        WriteProject("app.csproj", "<OutputType>Exe</OutputType>");
        Write("Types.cs", /*lang=c#-test*/ """
            public class Car { public int Seats = 4; }
            public class Boat { public int Draft = 1; }
            public partial class Amphibian : Car, Boat { }
            """);
        string app = Path.Combine(_folder.FullName, "bin", "Debug", "net11.0", "app.dll");
        string obj = Path.Combine(_folder.FullName, "obj", "Debug", "net11.0");

        Assert.Equal("5", BuildAndRun("o switch { Boat { Draft: > 1 } => 0, Car car => car.Seats + 1, _ => -1 }"));
        DateTime[] steps = Steps();
        DotNet("build", _folder.FullName, "-nodeReuse:false", "-p:UseSharedCompilation=false");
        Assert.Equal(steps, Steps());

        Assert.Equal("3", BuildAndRun("o is Car and Boat { Draft: 1 } ? 3 : -1"));
        Assert.All(steps.Zip(Steps()), step => Assert.True(step.First < step.Second));

        string BuildAndRun(string expression)
        {
            Write("Program.cs", $"object o = new Amphibian();\nSystem.Console.Write({expression});\n");
            DotNet("build", _folder.FullName, "-nodeReuse:false", "-p:UseSharedCompilation=false");
            return DotNet("exec", app);
        }

        DateTime[] Steps() => [File.GetLastWriteTimeUtc(Path.Combine(obj, "app.mi-rewrite.stamp")), File.GetLastWriteTimeUtc(Path.Combine(obj, "app.mi-woven.stamp"))];
    }

    /// <summary>Another package can extend the compiler through its variables. The rewriter has to read the same code, so it gets them too.</summary>
    [Fact]
    public void Build_RunsTheRewriterWithTheVariablesOfTheCompiler()
    {
        string hook = Path.Combine(_folder.FullName, "Hook.dll");
        string log = Path.Combine(_folder.FullName, "hook.txt");
        Assert.True(CSharpCompilation.Create(
            "Hook",
            [CSharpSyntaxTree.ParseText(/*lang=c#-test*/ $$"""
                internal static class StartupHook
                {
                    public static void Initialize() => System.IO.File.AppendAllText(@"{{log}}", string.Join(" ", System.Environment.GetCommandLineArgs()) + "\n");
                }
                """, cancellationToken: TestContext.Current.CancellationToken)],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(hook, cancellationToken: TestContext.Current.CancellationToken).Success);
        Write("Code.cs", Source);
        WriteProject("app.csproj", $"<CscEnvironment>DOTNET_STARTUP_HOOKS={hook}</CscEnvironment>");

        DotNet("build", _folder.FullName, "-nodeReuse:false", "-p:UseSharedCompilation=false");

        Assert.Contains(File.ReadLines(log), line => line.Contains("MultipleInheritance.Weaver.dll rewrite"));
    }

    /// <summary>The rewritten copies are in the obj folder, but warnings are about the user's files, with the settings of those.</summary>
    [Fact]
    public async Task Build_ReportsTheSameWarningsAsWithoutTheRewrite()
    {
        string[] projects = ["with", "without"];
        foreach (string project in projects)
        {
            Directory.CreateDirectory(Path.Combine(_folder.FullName, project, "Legacy"));
            WriteProject($"{project}/app.csproj", $"""
                <Nullable>enable</Nullable>
                <NoWarn>$(NoWarn);CS0168</NoWarn>
                <MultipleInheritanceRewrite>{(project == "with" ? "true" : "false")}</MultipleInheritanceRewrite>
                """);
            Write($"{project}/.globalconfig", "is_global = true\ndotnet_diagnostic.CS0168.severity = warning\n"); // NoWarn is stronger
            Write($"{project}/.editorconfig", "root = true\n[*.cs]\ndotnet_diagnostic.CS0219.severity = warning\ndotnet_diagnostic.CS0162.severity = none\n");
            Write($"{project}/Legacy/.editorconfig", "[O*.cs]\ndotnet_diagnostic.CS0219.severity = none\n");
            Write($"{project}/Types.cs", /*lang=c#-test*/ """
                public class Car { public int Seats = 4; }
                public class Boat { public int Draft = 1; }
                public class Garage { public object? Content; }
                public partial class Amphibian : Car, Boat { }
                """);

            // CS0219: a variable that nothing reads. CS0168: one without a value. CS0162: code that never runs. CS8600: null in a string.
            Write($"{project}/Columns.cs", /*lang=c#-test*/ """
                static class Columns
                {
                    static int If(object o) { if (o is Car or Boat) { int a = 1; } int b = 1; return 0; int never; }
                    static void Case(object o) { switch (o) { case Car: int a = 1; break; case 5: int b = 1; break; case Boat: goto case 5; } }
                    static bool Next(object o) => o is Car or Boat; static void Method() { int a = 1; }
                    static bool Last(object o) => o is Car or Boat;
                    static void Below() { int a = 1; string s = null; }
                }
                """);
            Write($"{project}/Legacy/Old.cs", /*lang=c#-test*/ "static class Old { static bool M(object o) { int a = 1; return o is Car or Boat; } }");
            Write($"{project}/Legacy/New.cs", /*lang=c#-test*/ "static class New { static bool M(object o) { int a = 1; return o is Car or Boat; } }");
            Write($"{project}/Form.Designer.cs", /*lang=c#-test*/ "static class Form { static bool M(object o) { string s = null; return o is Car or Boat; } }");
            Write($"{project}/Marked.cs", /*lang=c#-test*/ """
                // <auto-generated/>
                static class Marked { static bool M(Garage g) { string s = null; return g is { Content: Car or Boat }; } }
                """);
        }

        string[][] warnings = await Task.WhenAll(projects.Select(project => Task.Run(() => Warnings(Path.Combine(RealPath(_folder.FullName), project)))));

        Assert.Equal(5, Directory.GetFiles(Path.Combine(_folder.FullName, "with", "obj"), "*.cs", SearchOption.AllDirectories).Count(f => File.ReadAllText(f).Contains("TypeTestInput") || File.ReadAllText(f).Contains("__TypeTests")));
        Assert.Contains(warnings[1], w => w.StartsWith("New.cs", StringComparison.Ordinal));
        Assert.Equal(warnings[1], warnings[0]);

        static string[] Warnings(string folder) =>
        [
            .. Regex.Matches(DotNet("build", folder, "-nodeReuse:false", "-p:UseSharedCompilation=false"), @"[^\\/\s]+\.cs\(\d+,\d+\): \w+ \w+")
                .Select(m => m.Value).Distinct().Order(StringComparer.Ordinal),
        ];

        // On macOS the temp folder is behind a link, /var -> /private/var. The compiler gets the .editorconfig with one path
        // and finds the source files with the other, so without the rewrite it doesn't use the settings.
        static string RealPath(string folder) =>
            OperatingSystem.IsMacOS() && Directory.Exists("/private" + folder) ? "/private" + folder : folder;
    }

    private void WriteProject(string name, string properties)
    {
        string bin = AppContext.BaseDirectory;
        Write(name, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <LangVersion>preview</LangVersion>
                <UseAppHost>false</UseAppHost>
                <MultipleInheritanceWeaverPath>{bin}MultipleInheritance.Weaver.dll</MultipleInheritanceWeaverPath>
                {properties}
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="{bin}MultipleInheritance.dll" />
                <Analyzer Include="{bin}MultipleInheritance.SourceGenerator.dll;{bin}MultipleInheritance.CompilerExtension.dll" />
              </ItemGroup>
              <Import Project="{Targets}" />
            </Project>
            """);
    }

    /// <summary>What MSBuild prints for a project that only has the properties and the package's targets.</summary>
    private string Evaluate(string properties, params string[] arguments)
    {
        string project = Path.Combine(_folder.FullName, "evaluated.proj");
        File.WriteAllText(project, $"<Project><PropertyGroup>{properties}</PropertyGroup><Import Project=\"{Targets}\" /></Project>");
        return DotNet(["msbuild", project, "-nologo", .. arguments]);
    }

    private static string DotNet(params string[] arguments)
    {
        using Process process = Process.Start(new ProcessStartInfo("dotnet", arguments) { RedirectStandardOutput = true })!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, output);
        return output;
    }

    /// <summary>Weaving changes the assembly, so the signature that the compiler gave it no longer fits.</summary>
    [Fact]
    public void Weave_SignsTheAssemblyAgain()
    {
        using var rsa = new RSACryptoServiceProvider(1024);
        string key = Path.Combine(_folder.FullName, "key.snk");
        File.WriteAllBytes(key, rsa.ExportCspBlob(includePrivateParameters: true));
        string path = Emit(DebugInformationFormat.Embedded, key: key);
        byte[] before = Signature(path);

        IlWeaver.Weave(path, typeof(InheritanceRuntime).Assembly.Location, [], key);

        byte[] after = Signature(path);
        Assert.NotEqual(before, after);
        Assert.Contains(after, b => b != 0);

        static byte[] Signature(string path)
        {
            using var reader = new PEReader(File.OpenRead(path));
            CorHeader header = reader.PEHeaders.CorHeader!;
            Assert.True(header.Flags.HasFlag(CorFlags.StrongNameSigned));
            Assert.True(reader.GetMetadataReader().GetAssemblyDefinition().Flags.HasFlag(AssemblyFlags.PublicKey));
            return [.. reader.GetSectionData(header.StrongNameSignatureDirectory.RelativeVirtualAddress).GetContent(0, header.StrongNameSignatureDirectory.Size)];
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // UseArtifactsOutput, and 'dotnet run app.cs'
    public void Rewrite_FindsTheOutputFolder(bool absolute)
    {
        string obj = absolute ? Path.Combine(_folder.FullName, "elsewhere") + "/" : "obj/";
        string code = Write("Code.cs", Source + "class Test { bool M(object o) => o is Boat { Draft: 9 } or Car; }");

        RunRewrite(obj, $"src={code}");

        string rewritten = File.ReadAllText(Path.Combine(_folder.FullName, obj, "added.txt"));
        Assert.Contains("TypeTestInput", File.ReadAllText(rewritten));
    }

    /// <summary>The name and the key of the project decide whether it sees the internal types of another one.</summary>
    [Theory]
    [InlineData("App", false, true)]
    [InlineData("App", true, true)]
    [InlineData("Other", false, false)]
    public void Rewrite_SeesTheInternalTypesOfAFriend(string name, bool signed, bool sees)
    {
        using var rsa = new RSACryptoServiceProvider(1024);
        string key = Path.Combine(_folder.FullName, "friend.snk");
        File.WriteAllBytes(key, rsa.ExportCspBlob(includePrivateParameters: true));
        var named = CSharpCompilation.Create("Key", options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, cryptoKeyFile: key, publicSign: true));
        string friend = signed ? "App, PublicKey=" + Convert.ToHexString([.. named.Assembly.Identity.PublicKey]) : "App";
        string library = Path.Combine(_folder.FullName, "Friendly.dll");
        Assert.True(CSharpCompilation.Create(
            "Friendly",
            [CSharpSyntaxTree.ParseText(/*lang=c#-test*/ $$"""
                [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("{{friend}}")]
                public class Plane { }
                public class Glider { }
                [MultipleInheritance.Inherits<Glider>] internal class Hybrid : Plane { }
                """, cancellationToken: TestContext.Current.CancellationToken)],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(library, cancellationToken: TestContext.Current.CancellationToken).Success);
        string code = Write("Code.cs", Source + "class Test { bool M(Hybrid hybrid, Glider glider) => hybrid == glider; }");

        RunRewrite("obj/", $"src={code}", $"ref=|{library}", $"assemblyName={name}", $"keyFile={(signed ? key : "")}");

        string rewritten = File.ReadAllText(Path.Combine(_folder.FullName, "obj", "added.txt")).Trim();
        Assert.Equal(sees, rewritten.Length > 0 && File.ReadAllText(rewritten).Contains("IsSameObject"));
    }

    [Theory]
    [InlineData("object", "SelectedItem is Boat { Draft: 9 } or Car")]
    [InlineData("Car", "SelectedItem == new Boat()")]
    public void Rewrite_SeesMembersThatOtherGeneratorsWrite(string type, string test)
    {
        string generator = Path.Combine(_folder.FullName, "Other.dll");
        Assert.True(CSharpCompilation.Create(
            "Other",
            [CSharpSyntaxTree.ParseText(/*lang=c#-test*/ """
                using System.Linq;
                using Microsoft.CodeAnalysis;

                [Generator]
                public class Other : IIncrementalGenerator
                {
                    public void Initialize(IncrementalGeneratorInitializationContext context) =>
                        context.RegisterSourceOutput(context.AdditionalTextsProvider.Collect().Combine(context.AnalyzerConfigOptionsProvider), (output, input) =>
                            output.AddSource("a.cs", "partial class Model { public " + input.Left[0].GetText()
                                + (input.Right.GlobalOptions.TryGetValue("build_property.Suffix", out var suffix) ? suffix : "") + " => null; }"));
                }
                """, cancellationToken: TestContext.Current.CancellationToken)],
            GeneratorTests.References.Value.Append(MetadataReference.CreateFromFile(typeof(Compilation).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(generator, cancellationToken: TestContext.Current.CancellationToken).Success);
        string code = Write("Code.cs", Source + $"partial class Model {{ bool M() => {test}; }}");

        RunRewrite(
            "obj/",
            $"src={code}",
            $"analyzer={generator}",
            $"additional={Write("name.txt", type + " Selected")}",
            $"config={Write("a.globalconfig", "is_global = true\nbuild_property.Suffix = Item")}");

        string rewritten = File.ReadAllText(File.ReadAllText(Path.Combine(_folder.FullName, "obj", "added.txt")));
        Assert.Contains("SelectedItem", rewritten);
        Assert.DoesNotContain(test, rewritten);
    }

    /// <summary>Old files are often not in UTF-8. The compiler reads the copy, which has to keep their text.</summary>
    [Theory]
    [InlineData("codePage=1251", "Чамец")]
    [InlineData("codePage=", null)]
    public void Rewrite_KeepsTheTextOfOldFiles(string codePage, string? expected)
    {
        string code = Path.Combine(_folder.FullName, "Code.cs");
        File.WriteAllBytes(code, CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetBytes(
            Source + "class Test { string Name = \"Чамец\"; bool M(object o) => o is Boat { Draft: 9 } or Car; }"));

        RunRewrite("obj/", codePage, $"src={code}");

        string rewritten = File.ReadAllText(File.ReadAllText(Path.Combine(_folder.FullName, "obj", "added.txt")));
        Assert.Contains(expected ?? "string Name = ", rewritten);
        Assert.DoesNotContain('\uFFFD', rewritten);
    }

    /// <summary>The copy is in the obj folder, which a relative path and '#line default' would lead to.</summary>
    [Fact]
    public void Rewrite_KeepsTheLineDirectives()
    {
        string code = Write("Code.cs", /*lang=c#-test*/ """
            #pragma checksum "grammar.y" "{406EA660-64CF-4C82-B6F0-42D48172A799}" "AB007F1D23D9"
            class Test
            {
            #line 50 "grammar.y"
                bool M(object o) => o is Boat { Draft: 9 } or Car;
            #line default
                int A;
            #line (3, 2) - (3, 9) 4 "sub/other.y"
                int B;
            #line hidden
                int C;
            #line default
                int D;
            }

            """ + Source);

        RunRewrite("obj/", $"src={code}");

        string copy = File.ReadAllText(Path.Combine(_folder.FullName, "obj", "added.txt")).Trim();
        SyntaxTree tree = CSharpSyntaxTree.ParseText(File.ReadAllText(copy), path: copy, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("TypeTestInput", tree.ToString());
        Assert.Contains($"checksum \"{Path.Combine(_folder.FullName, "grammar.y")}\"", tree.ToString());
        Assert.Equal(
            [("M", "grammar.y", 50), ("A", "Code.cs", 7), ("B", Path.Combine("sub", "other.y"), 3), ("D", "Code.cs", 13)],
            tree.GetRoot(TestContext.Current.CancellationToken).DescendantTokens()
                .Where(t => t.Text is "M" or "A" or "B" or "D" && t.Parent is VariableDeclaratorSyntax or MethodDeclarationSyntax)
                .Select(t => (t.Text, Span: t.GetLocation().GetMappedLineSpan()))
                .Select(t => (t.Text, Path.GetRelativePath(_folder.FullName, t.Span.Path), t.Span.StartLinePosition.Line + 1)));
    }

    [Theory]
    [InlineData("#:package Some.Package@1.0.0\n")]
    [InlineData("#!/usr/bin/env dotnet\n#:package Some.Package@1.0.0\n")]
    public void Rewrite_KeepsTheDirectivesOfFileBasedAppsFirst(string directives)
    {
        string code = Write("app.cs", directives + "using System;\nConsole.WriteLine(new object() is Boat and Car);\n" + Source);

        RunRewrite("obj/", $"src={code}");

        string text = File.ReadAllText(File.ReadAllText(Path.Combine(_folder.FullName, "obj", "added.txt")));
        Assert.Contains("__TypeTests", text);
        SyntaxTree tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Latest).WithFeatures([new("FileBasedProgram", "true")]), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(tree.GetDiagnostics(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Warnings_AreInTheUsersFile_AndPragmasTurnThemOff()
    {
        // As in the build: the rewritten copy, which leads back to the original with #line.
        const string Declaration = "[MultipleInheritance.Inherits<Car>, MultipleInheritance.Inherits<Boat>] public partial class ";
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Warnings",
            [
                CSharpSyntaxTree.ParseText(
                    "#line 1 \"C:\\original.cs\"\n" + Source.ReplaceLineEndings("\n")
                    + $"#pragma warning disable MI0002\n{Declaration} A {{ }}\n#pragma warning restore MI0002\n{Declaration} B {{ }}\n",
                    path: "obj/mi-rewrite/copy.cs",
                    cancellationToken: TestContext.Current.CancellationToken),
            ],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        CSharpGeneratorDriver.Create(new InheritsGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics, TestContext.Current.CancellationToken);

        Diagnostic warning = Assert.Single(diagnostics, d => d.Id == "MI0002" && !d.IsSuppressed);
        Assert.Contains("'B'", warning.GetMessage());
        Assert.Equal(@"C:\original.cs", warning.Location.GetMappedLineSpan().Path);
    }

    [StringSyntax(Language.CSharp)]
    private const string Source = """
        public class Vehicle { public string Name { get; set; } }
        public class Car : Vehicle { public int Seats = 4; }
        public class Boat : Vehicle { public double Draft = 1; }

        """;

    private string Write(string name, string text)
    {
        string path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, text);
        return path;
    }

    private void RunRewrite(string obj, params string[] inputs)
    {
        string amphibian = Write("Amphibian.cs", /*lang=c#-test*/ "[MultipleInheritance.Inherits<Boat>] public partial class Amphibian : Car { }");
        Directory.CreateDirectory(Path.Combine(_folder.FullName, obj));
        string arguments = Write("arguments.rsp", string.Join('\n', new[]
        {
            $"projectDir={_folder.FullName}", $"outDir={obj}mi-rewrite/", $"removedList={obj}removed.txt", $"addedList={obj}added.txt",
            "langVersion=latest", $"src={amphibian}",
        }.Concat(inputs).Concat(GeneratorTests.References.Value.Select(r => $"ref=|{r.Display}"))));

        MethodInfo main = typeof(IlWeaver).Assembly.EntryPoint!;
        Assert.Equal(0, main.Invoke(null, [new[] { "rewrite", arguments }]));
    }

    private string Emit(DebugInformationFormat format, string comment = "", string? key = null)
    {
        string path = Path.Combine(_folder.FullName, "Lines.dll");
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Lines",
            [
                CSharpSyntaxTree.ParseText(
                    SourceText.From(/*lang=c#-test*/ $$"""
                    public static class Program
                    {
                        public static void Main()
                        {
                            object o = "text";
                            try { if (o is string) throw new System.FormatException(); }
                            catch (System.FormatException) { throw new System.InvalidOperationException(); }
                        }
                    } {{comment}}
                    """, Encoding.UTF8),
                    path: "Code.cs"),
            ],
            GeneratorTests.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, cryptoKeyFile: key, strongNameProvider: new DesktopStrongNameProvider()));
        using FileStream assembly = File.Create(path);
        using FileStream? pdb = format == DebugInformationFormat.Embedded ? null : File.Create(Path.ChangeExtension(path, ".pdb"));
        EmitResult result = compilation.Emit(assembly, pdb, options: new EmitOptions(debugInformationFormat: format, pdbFilePath: Path.ChangeExtension(path, ".pdb")));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return path;
    }

    private static Exception RunAndCatch(string path)
    {
        // From its path: the runtime looks for a Windows PDB next to the file.
        var context = new AssemblyLoadContext("lines", isCollectible: true);
        try
        {
            using var assembly = new MemoryStream(File.ReadAllBytes(path));
            string pdb = Path.ChangeExtension(path, ".pdb");
            using MemoryStream? symbols = File.Exists(pdb) ? new MemoryStream(File.ReadAllBytes(pdb)) : null;
            MethodInfo main = context.LoadFromStream(assembly, symbols).GetType("Program")!.GetMethod("Main")!;
            Exception exception = Assert.ThrowsAny<Exception>(() => main.Invoke(null, BindingFlags.DoNotWrapExceptions, null, null, null));
            _ = new StackTrace(exception, fNeedFileInfo: true).GetFrame(0)!.GetFileLineNumber();
            _ = exception.StackTrace;
            return exception;
        }
        finally
        {
            context.Unload();
        }
    }
}
