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

/// <summary>The build tool's <c>rewrite</c>: reads the project from a response file, and writes the files that <see cref="SourceRewriter"/> changes.</summary>
internal static class RewriteCommand
{
    /// <summary>
    /// The response file has one <c>key=value</c> per line: projectDir, outDir, removedList,
    /// addedList, langVersion, compilerDir, defines, codePage, nullable, unsafe, assemblyName, keyFile, and repeated src / ref
    /// (<c>aliases|path</c>) / analyzer / additional / config entries.
    /// </summary>
    public static int Run(string rsp)
    {
        ILookup<string, string> settings = File.ReadAllLines(rsp)
            .Where(l => l.Contains('='))
            .Select(l => (Key: l[..l.IndexOf('=')], Value: l[(l.IndexOf('=') + 1)..]))
            .ToLookup(p => p.Key, p => p.Value);

        string projectDir = settings["projectDir"].Single();
        // The obj folder is relative to the project, or absolute (UseArtifactsOutput, 'dotnet run app.cs').
        string InProject(string key) => Path.GetFullPath(settings[key].Single().Replace('\\', Path.DirectorySeparatorChar), projectDir);
        string outDir = InProject("outDir");

        CSharpParseOptions parseOptions = ParseOptions(settings);
        List<(string Item, SyntaxTree Tree)> sources = settings["src"].Where(s => s.Length > 0).Select(item =>
        {
            string path = Path.GetFullPath(item, projectDir);
            return (item, CSharpSyntaxTree.ParseText(ReadSource(path, settings["codePage"].FirstOrDefault()), parseOptions, path));
        }).ToList();
        List<SyntaxTree> trees = sources.Select(s => s.Tree).ToList();
        WarnAboutNewerSyntax(trees, settings["compilerDir"].FirstOrDefault());
        CSharpCompilation compilation = CreateCompilation(settings, projectDir, trees);

        // Bind like the real compiler: with the multiple-inheritance type rules, unless the project opted
        // out (each compilation checks its own defines).
        MultipleInheritance.CompilerExtension.CompilerExtension.Apply();

        IReadOnlyList<RewrittenDocument> documents = SourceRewriter.Rewrite(
            compilation,
            new ProjectGenerators(settings["analyzer"].ToList(), settings["additional"].ToList(), settings["config"].ToList()));

        List<string> added = WriteCopies(documents, outDir, settings["config"]);
        Dictionary<SyntaxTree, string> items = sources.ToDictionary(s => s.Tree, s => s.Item);
        WriteIfChanged(InProject("removedList"), documents.Select(d => items[d.Original]));
        WriteIfChanged(InProject("addedList"), added);
        Console.WriteLine($"MultipleInheritance: rewrote type tests in {documents.Count} file(s).");
        return 0;
    }

    /// <summary>
    /// Decodes the file as the compiler does: without a byte order mark, it's UTF-8, or the system's code page if it
    /// can't be UTF-8.
    /// </summary>
    /// <param name="codePage">The project's <c>CodePage</c>, for all files without a byte order mark.</param>
    private static SourceText ReadSource(string path, string? codePage)
    {
        using FileStream stream = File.OpenRead(path);
        if (int.TryParse(codePage, out int number))
        {
            return SourceText.From(stream, CodePagesEncodingProvider.Instance.GetEncoding(number) ?? Encoding.GetEncoding(number));
        }

        try
        {
            return SourceText.From(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true));
        }
        catch (DecoderFallbackException)
        {
            stream.Position = 0;
            return SourceText.From(stream, CodePagesEncodingProvider.Instance.GetEncoding(0) ?? Encoding.Latin1);
        }
    }

    private static CSharpParseOptions ParseOptions(ILookup<string, string> settings)
    {
        string langVersion = settings["langVersion"].FirstOrDefault() ?? "";
        if (!LanguageVersionFacts.TryParse(langVersion, out LanguageVersion languageVersion) && langVersion.Length > 0)
        {
            Console.WriteLine(
                $"MultipleInheritance.Weaver : warning MIW006: The MultipleInheritance build tool's C# compiler ({OwnCompilerVersion()}) " +
                $"does not know LangVersion '{langVersion}', so it reads the code as its latest version. Update the MultipleInheritance package.");
        }

        return new CSharpParseOptions(
            languageVersion == LanguageVersion.Default ? LanguageVersion.Latest : languageVersion,
            DocumentationMode.None,
            preprocessorSymbols: (settings["defines"].FirstOrDefault() ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .WithFeatures([new("FileBasedProgram", "true")]); // '#:package' in 'dotnet run app.cs'; other projects have none
    }

    private static CSharpCompilation CreateCompilation(ILookup<string, string> settings, string projectDir, List<SyntaxTree> trees)
    {
        // The name and the key let the project see the internal types of one that has InternalsVisibleTo for it.
        string? keyFile = settings["keyFile"].FirstOrDefault(k => k.Length > 0);
        return CSharpCompilation.Create(
            settings["assemblyName"].FirstOrDefault(n => n.Length > 0) ?? "MultipleInheritanceRewrite",
            trees,
            settings["ref"].Select(Reference).OfType<MetadataReference>(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: ParseNullable(settings["nullable"].FirstOrDefault()),
                allowUnsafe: string.Equals(settings["unsafe"].FirstOrDefault(), "true", StringComparison.OrdinalIgnoreCase),
                cryptoKeyFile: keyFile is null ? null : Path.GetFullPath(keyFile, projectDir),
                publicSign: keyFile is not null)); // the public key is enough
    }

    /// <summary>Writes the rewritten files to their folder, and deletes what an earlier run left there.</summary>
    /// <returns>The paths of the copies, in the order of the documents.</returns>
    private static List<string> WriteCopies(IReadOnlyList<RewrittenDocument> documents, string outDir, IEnumerable<string> configFiles)
    {
        Directory.CreateDirectory(outDir);
        var added = new List<string>();
        var copies = new List<(string Folder, string Original)>();
        foreach (RewrittenDocument document in documents)
        {
            string originalPath = document.Original.FilePath;

            // A folder for each, so that the copy keeps its name: the compiler takes 'Form.Designer.cs' for generated code.
            string folder = ShortHash(originalPath);
            string target = Path.Combine(outDir, folder, Path.GetFileName(originalPath));
            Directory.CreateDirectory(Path.Combine(outDir, folder));

            string content = document.ToSource();
            if (!HasContent(target, content))
            {
                File.WriteAllText(target, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            }

            added.Add(target);
            copies.Add((folder, originalPath));
        }

        string config = Path.Combine(outDir, ".editorconfig");
        WriteIfChanged(config, EditorConfig.ForCopies(EditorConfig.Read(configFiles), copies));
        foreach (string stale in Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories).Except([.. added, config], StringComparer.OrdinalIgnoreCase).ToList())
        {
            File.Delete(stale);
        }

        return added;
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

    private static void WriteIfChanged(string path, IEnumerable<string> lines) => WriteIfChanged(path, string.Join(Environment.NewLine, lines));

    private static void WriteIfChanged(string path, string content)
    {
        if (!HasContent(path, content))
        {
            File.WriteAllText(path, content);
        }
    }

    private static bool HasContent(string path, string content) => File.Exists(path) && File.ReadAllText(path) == content;
}
