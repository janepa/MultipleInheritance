using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.Weaver;

/// <summary>
/// The project's other source generators. The rewriter only touches type tests it understands, and a test on a member
/// that another generator writes (<c>viewModel.Selected is Boat { … } or Car</c>, with <c>Selected</c> from an MVVM
/// toolkit) is an error until that generator has run.
/// </summary>
internal sealed class ProjectGenerators(IReadOnlyList<string> analyzers, IReadOnlyList<string> additionalFiles, IReadOnlyList<string> configFiles)
{
    /// <summary>The generators in the project's analyzer assemblies, except this package's. One that doesn't load is left out.</summary>
    public ImmutableArray<ISourceGenerator> Load()
    {
        var loader = new Loader(analyzers);
        return analyzers
            .Where(path => File.Exists(path) && Path.GetFileNameWithoutExtension(path) != "MultipleInheritance.SourceGenerator")
            .SelectMany(path =>
            {
                try
                {
                    return new AnalyzerFileReference(path, loader).GetGenerators(LanguageNames.CSharp);
                }
                catch (Exception ex) when (ex is IOException or BadImageFormatException or ReflectionTypeLoadException or TypeLoadException)
                {
                    return [];
                }
            })
            .ToImmutableArray();
    }

    public ImmutableArray<AdditionalText> AdditionalTexts() =>
        additionalFiles.Where(File.Exists).Select(AdditionalText (path) => new TextFile(path)).ToImmutableArray();

    /// <summary>The project's MSBuild properties and .editorconfig values, which generators read.</summary>
    public AnalyzerConfigOptionsProvider ConfigOptions() => new OptionsProvider(EditorConfig.Read(configFiles));

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        private readonly AssemblyLoadContext _context = new("analyzers", isCollectible: false);

        public Loader(IReadOnlyList<string> analyzers)
        {
            ILookup<string, string> byName = analyzers.ToLookup(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase);

            // Called for what the tool itself doesn't have; Roslyn comes from the tool.
            _context.Resolving += (context, name) =>
                byName[name.Name ?? ""].Concat(analyzers.Select(p => Path.Combine(Path.GetDirectoryName(p)!, $"{name.Name}.dll")))
                    .FirstOrDefault(File.Exists) is { } path ? context.LoadFromAssemblyPath(path) : null;
        }

        public void AddDependencyLocation(string fullPath)
        {
        }

        public Assembly LoadFromPath(string fullPath) => _context.LoadFromAssemblyPath(fullPath);
    }

    private sealed class TextFile(string path) : AdditionalText
    {
        public override string Path => path;

        public override SourceText? GetText(CancellationToken cancellationToken = default)
        {
            using FileStream stream = File.OpenRead(path);
            return SourceText.From(stream, Encoding.UTF8);
        }
    }

    private sealed class OptionsProvider(AnalyzerConfigSet configs) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(configs.GlobalConfigOptions.AnalyzerOptions);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => For(tree.FilePath);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => For(textFile.Path);

        private Options For(string path) => new(configs.GetOptionsForSourcePath(path).AnalyzerOptions);
    }

    private sealed class Options(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        private readonly ImmutableDictionary<string, string> _values = values.WithComparers(KeyComparer);

        public override IEnumerable<string> Keys => _values.Keys;

        public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value) => _values.TryGetValue(key, out value);
    }
}
