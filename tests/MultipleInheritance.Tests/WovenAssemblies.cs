using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using MultipleInheritance.SourceGenerator;
using MultipleInheritance.Weaver;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// Builds a library and a program that uses it, each with the generator and the weaver, and runs the program. They are files in
/// a folder of their own, because the weaver finds the library next to the program.
/// </summary>
internal sealed class WovenAssemblies : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mi-woven");

    /// <summary>What the weaver reported about all of them.</summary>
    public List<WeavingProblem> Warnings { get; } = [];

    public void Dispose() => _folder.Delete(recursive: true);

    /// <summary>Compiles against the reference assembly of the library, as in a real build, and weaves with the real one next to it.</summary>
    /// <returns>The path of the assembly. The next one takes it as its <paramref name="library"/>.</returns>
    /// <exception cref="CompilationException">The compiler found an error.</exception>
    public string Build(string name, [StringSyntax(Language.CSharp)] string code, string? library = null, bool withPackage = true)
    {
        CompilerExtension.CompilerExtension.Apply();
        var options = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: withPackage ? [CompilerExtension.CompilerExtension.GenericsSymbol] : []);
        // As the package's targets add it.
        string mark = $"[assembly: System.Reflection.AssemblyMetadata(\"{CompilerExtension.CompilerExtension.GenericsMetadataKey}\", \"true\")]";
        Compilation compilation = CSharpCompilation.Create(
            name,
            [
                CSharpSyntaxTree.ParseText(code, options, name + ".cs", Encoding.UTF8, TestContext.Current.CancellationToken),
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
            Warnings.AddRange(IlWeaver.Weave(path, typeof(InheritanceRuntime).Assembly.Location, GeneratorTests.References.Value.Select(r => r.Display!), null).Warnings);
        }

        return path;
    }

    /// <summary>Returns what <c>Program.Main()</c> of the assembly returns.</summary>
    public string Run(string path)
    {
        var context = new AssemblyLoadContext("woven", isCollectible: true);
        context.Resolving += (c, name) =>
            Path.Combine(_folder.FullName, name.Name + ".dll") is var other && File.Exists(other) ? c.LoadFromStream(new MemoryStream(File.ReadAllBytes(other))) : null;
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
}

internal sealed class CompilationException(Diagnostic error) : Exception(error.ToString())
{
    public Diagnostic Error { get; } = error;
}
