using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.Weaver;

/// <summary>
/// Build tool behind build/MultipleInheritance.Weaver.targets:
/// <list type="bullet">
/// <item><c>rewrite &lt;args.rsp&gt;</c>: before CoreCompile, gives correlated type tests separate inputs
/// so the compiler cannot prune them (see <see cref="SourceRewriter"/>).</item>
/// <item><c>weave &lt;assembly.dll&gt; &lt;MultipleInheritance.dll&gt; [references.txt [key.snk | none]]</c>: after CoreCompile,
/// redirects isinst/castclass/unbox to the runtime helpers (see <see cref="IlWeaver"/>) and signs the assembly
/// again with the key; <c>none</c> says that the compiler didn't sign it either (public or delayed signing).</item>
/// <item><c>add-rider-plugin &lt;folder&gt;</c>: in JetBrains Rider, adds the plugin in the package's folder to Rider, and
/// prints what the user has to do (see <see cref="RiderPlugin"/>).</item>
/// </list>
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            return args switch
            {
                ["rewrite", string rsp] => RunRewrite(rsp),
                ["weave", string assembly, string runtime] => RunWeave(assembly, runtime, null, null),
                ["weave", string assembly, string runtime, string references] => RunWeave(assembly, runtime, references, null),
                ["weave", string assembly, string runtime, string references, string key] => RunWeave(assembly, runtime, references, key),
                ["add-rider-plugin", string folder] => RunAddRiderPlugin(folder),
                _ => Usage(),
            };
        }
        catch (Exception ex)
        {
            // MSBuild canonical error format, so the failure shows up in the error list.
            Console.Error.WriteLine($"MultipleInheritance.Weaver : error MIW001: {string.Join(' ', args.Take(1))} failed: {ex}");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: MultipleInheritance.Weaver rewrite <args.rsp>");
        Console.Error.WriteLine("       MultipleInheritance.Weaver weave <assembly.dll> <MultipleInheritance.dll> [references.txt [key.snk | none]]");
        Console.Error.WriteLine("       MultipleInheritance.Weaver add-rider-plugin <folder>");
        return 2;
    }

    /// <summary>The package's targets show the text, in error MIW008 if the plugin doesn't run.</summary>
    private static int RunAddRiderPlugin(string folder)
    {
        Console.WriteLine(RiderPlugin.Add(folder, Environment.GetEnvironmentVariable));
        return 0;
    }

    private static void Print(IReadOnlyList<WeavingProblem> problems)
    {
        foreach (WeavingProblem problem in problems)
        {
            Console.WriteLine(problem);
        }
    }

    private static int RunWeave(string assembly, string runtime, string? referencesFile, string? key)
    {
        string assemblyPath = Path.GetFullPath(assembly);
        string[] references = referencesFile is null ? [] : File.ReadAllLines(referencesFile);
        IlWeaver.Result result;
        try
        {
            result = IlWeaver.Weave(assemblyPath, Path.GetFullPath(runtime), references, key);
        }
        catch (WeavingException exception)
        {
            Print(exception.Problems);
            return 1;
        }

        Print(result.Warnings);

        // Tells the package's targets that a NuGet package of the project needs its reference assembly.
        if (!result.AlreadyWoven)
        {
            string marker = Path.ChangeExtension(assemblyPath, ".mi-copies");
            if (result.HasCopiesForOthers)
            {
                File.WriteAllText(marker, "");
            }
            else
            {
                File.Delete(marker);
            }
        }

        Console.WriteLine(result.AlreadyWoven
            ? $"MultipleInheritance: {Path.GetFileName(assemblyPath)} is already woven."
            : $"MultipleInheritance: rewrote {result.Rewritten} type test(s) in {Path.GetFileName(assemblyPath)}.");
        return 0;
    }

    /// <summary>
    /// The response file has one <c>key=value</c> per line: projectDir, outDir, removedList,
    /// addedList, langVersion, defines, nullable, unsafe, assemblyName, keyFile, and repeated src / ref (<c>aliases|path</c>) / analyzer /
    /// additional / config entries.
    /// </summary>
    private static int RunRewrite(string rsp)
    {
        var settings = File.ReadAllLines(rsp)
            .Where(l => l.Contains('='))
            .Select(l => (Key: l[..l.IndexOf('=')], Value: l[(l.IndexOf('=') + 1)..]))
            .ToLookup(p => p.Key, p => p.Value);

        string projectDir = settings["projectDir"].Single();
        // The obj folder is relative to the project, or absolute (UseArtifactsOutput, 'dotnet run app.cs').
        string InProject(string key) => Path.GetFullPath(settings[key].Single().Replace('\\', Path.DirectorySeparatorChar), projectDir);
        string outDir = InProject("outDir");
        string langVersion = settings["langVersion"].FirstOrDefault() ?? "";
        if (!LanguageVersionFacts.TryParse(langVersion, out LanguageVersion languageVersion) && langVersion.Length > 0)
        {
            Console.WriteLine(
                $"MultipleInheritance.Weaver : warning MIW006: The MultipleInheritance build tool's C# compiler ({OwnCompilerVersion()}) " +
                $"does not know LangVersion '{langVersion}', so it reads the code as its latest version. Update the MultipleInheritance package.");
        }

        var parseOptions = new CSharpParseOptions(
            languageVersion == LanguageVersion.Default ? LanguageVersion.Latest : languageVersion,
            DocumentationMode.None,
            preprocessorSymbols: (settings["defines"].FirstOrDefault() ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .WithFeatures([new("FileBasedProgram", "true")]); // '#:package' in 'dotnet run app.cs'; other projects have none

        var sources = settings["src"].Where(s => s.Length > 0).ToList();
        var trees = sources.Select(item =>
        {
            string path = Path.GetFullPath(item, projectDir);
            using FileStream stream = File.OpenRead(path);
            return CSharpSyntaxTree.ParseText(SourceText.From(stream), parseOptions, path);
        }).ToList();

        WarnAboutNewerSyntax(trees, settings["compilerDir"].FirstOrDefault());

        // The name and the key let the project see the internal types of one that has InternalsVisibleTo for it.
        string? keyFile = settings["keyFile"].FirstOrDefault(k => k.Length > 0);
        var compilation = CSharpCompilation.Create(
            settings["assemblyName"].FirstOrDefault(n => n.Length > 0) ?? "MultipleInheritanceRewrite",
            trees,
            settings["ref"].Select(Reference).OfType<MetadataReference>(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: ParseNullable(settings["nullable"].FirstOrDefault()),
                allowUnsafe: string.Equals(settings["unsafe"].FirstOrDefault(), "true", StringComparison.OrdinalIgnoreCase),
                cryptoKeyFile: keyFile is null ? null : Path.GetFullPath(keyFile, projectDir),
                publicSign: keyFile is not null)); // the public key is enough

        // Bind like the real compiler: with the multiple-inheritance type rules, unless the project opted
        // out (each compilation checks its own defines).
        MultipleInheritance.CompilerExtension.CompilerExtension.Apply();

        IReadOnlyList<RewrittenDocument> documents = SourceRewriter.Rewrite(
            compilation,
            new ProjectGenerators(settings["analyzer"].ToList(), settings["additional"].ToList(), settings["config"].ToList()));

        Directory.CreateDirectory(outDir);
        var removed = new List<string>();
        var added = new List<string>();
        var copies = new List<(string Folder, string Original)>();
        foreach (RewrittenDocument document in documents)
        {
            string originalPath = document.Original.FilePath;
            string item = sources[trees.FindIndex(t => t == document.Original)];

            // A folder for each, so that the copy keeps its name: the compiler takes 'Form.Designer.cs' for generated code.
            string folder = ShortHash(originalPath);
            string target = Path.Combine(outDir, folder, Path.GetFileName(originalPath));
            Directory.CreateDirectory(Path.Combine(outDir, folder));

            // #line maps every diagnostic, breakpoint and caller-info value back to the original file.
            string content = document.Header + $"#line 1 \"{originalPath}\"\n" + document.Text;
            if (!File.Exists(target) || File.ReadAllText(target) != content)
            {
                File.WriteAllText(target, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            }

            removed.Add(item);
            added.Add(target);
            copies.Add((folder, originalPath));
        }

        string config = Path.Combine(outDir, ".editorconfig");
        WriteIfChanged(config, EditorConfig.ForCopies(EditorConfig.Read(settings["config"]), copies));
        foreach (string stale in Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories).Except([.. added, config], StringComparer.OrdinalIgnoreCase).ToList())
        {
            File.Delete(stale);
        }

        WriteIfChanged(InProject("removedList"), removed);
        WriteIfChanged(InProject("addedList"), added);
        Console.WriteLine($"MultipleInheritance: rewrote type tests in {documents.Count} file(s).");
        return 0;
    }

    /// <summary>
    /// <c>aliases|path</c>. A reference that doesn't exist (its project didn't build) is left out: the compiler reports it (CS0006).
    /// </summary>
    private static PortableExecutableReference? Reference(string entry)
    {
        int bar = entry.IndexOf('|');
        string path = entry[(bar + 1)..];
        string[] aliases = entry[..Math.Max(bar, 0)].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return File.Exists(path)
            ? MetadataReference.CreateFromFile(path, new MetadataReferenceProperties(aliases: aliases.ToImmutableArray()))
            : null;
    }

    /// <summary>
    /// The rewriter parses with its own copy of the C# compiler. When the SDK's compiler is newer, code that uses
    /// syntax this copy doesn't know has parse errors here, and the rewriter leaves code with errors as it is:
    /// say so, instead of silently compiling those files without the rewrite.
    /// </summary>
    private static void WarnAboutNewerSyntax(List<SyntaxTree> trees, string? compilerDir)
    {
        Version own = typeof(Compilation).Assembly.GetName().Version ?? new Version();
        Version? sdk = SdkCompilerVersion(compilerDir);
        if (sdk is null || sdk <= own)
        {
            return;
        }

        foreach (SyntaxTree tree in trees)
        {
            if (tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error) is { } error)
            {
                FileLinePositionSpan line = error.Location.GetLineSpan();
                Console.WriteLine(
                    $"{tree.FilePath}({line.StartLinePosition.Line + 1},{line.StartLinePosition.Character + 1}): warning MIW006: " +
                    $"The MultipleInheritance build tool's C# compiler ({OwnCompilerVersion()}) is older than the SDK's ({FileVersion(compilerDir!)}) " +
                    $"and cannot read this file ({error.Id}), so its type tests are not rewritten. Update the MultipleInheritance package.");
            }
        }
    }

    /// <summary>The version of Microsoft.CodeAnalysis in the SDK's (or Visual Studio's) Roslyn folder.</summary>
    private static Version? SdkCompilerVersion(string? compilerDir)
    {
        if (string.IsNullOrEmpty(compilerDir) || CompilerAssembly(compilerDir) is not { } path)
        {
            return null;
        }

        try
        {
            return System.Reflection.AssemblyName.GetAssemblyName(path).Version;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? CompilerAssembly(string compilerDir) =>
        new[] { Path.Combine(compilerDir, "bincore", "Microsoft.CodeAnalysis.dll"), Path.Combine(compilerDir, "Microsoft.CodeAnalysis.dll") }
            .FirstOrDefault(File.Exists);

    private static string FileVersion(string compilerDir) =>
        System.Diagnostics.FileVersionInfo.GetVersionInfo(CompilerAssembly(compilerDir)!).ProductVersion?.Split('+')[0] ?? "?";

    private static string OwnCompilerVersion() =>
        System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Compilation).Assembly.Location).ProductVersion?.Split('+')[0] ?? "?";

    private static NullableContextOptions ParseNullable(string? value) => value?.ToLowerInvariant() switch
    {
        "enable" => NullableContextOptions.Enable,
        "warnings" => NullableContextOptions.Warnings,
        "annotations" => NullableContextOptions.Annotations,
        _ => NullableContextOptions.Disable,
    };

    private static string ShortHash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToUpperInvariant())))[..8];

    private static void WriteIfChanged(string path, List<string> lines) => WriteIfChanged(path, string.Join(Environment.NewLine, lines));

    private static void WriteIfChanged(string path, string content)
    {
        if (!File.Exists(path) || File.ReadAllText(path) != content)
        {
            File.WriteAllText(path, content);
        }
    }
}
