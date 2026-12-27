using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MultipleInheritance.SourceGenerator;

/// <summary>
/// Generates multiple-inheritance plumbing for every <c>partial</c> class or struct annotated with
/// <c>[MultipleInheritance.Inherits&lt;T&gt;]</c>, or naming several classes or structs in its base list.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class InheritsGenerator : IIncrementalGenerator
{
    internal const string InheritsAttributeMetadataName = "MultipleInheritance.InheritsAttribute`1";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<GenerationResult> results = context.SyntaxProvider.ForAttributeWithMetadataName(
            InheritsAttributeMetadataName,
            static (node, _) => node is TypeDeclarationSyntax,
            static (ctx, ct) => TypeEmitter.Generate(ctx.TargetNode, ctx.SemanticModel, ct));

        // The optional base-list syntax, 'class AmphibiousCar : Car, Boat, Engine', for types without the attribute.
        IncrementalValuesProvider<GenerationResult> baseLists = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => node is TypeDeclarationSyntax { BaseList: not null }
                && node.Kind() is SyntaxKind.ClassDeclaration or SyntaxKind.StructDeclaration
                    or SyntaxKind.RecordDeclaration or SyntaxKind.RecordStructDeclaration,
            static (ctx, ct) => TypeEmitter.GenerateFromBaseList(ctx.Node, ctx.SemanticModel, ct));

        Register(context, results);
        Register(context, baseLists);
    }

    private static void Register(IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<GenerationResult> results)
    {
        context.RegisterSourceOutput(results, static (spc, result) => Output(spc, result));

        // Apart from the source, and only for types that have any: these need the compilation, which every edit changes.
        context.RegisterSourceOutput(
            results.Where(static r => r.Diagnostics.Any()).Combine(context.CompilationProvider),
            static (spc, pair) =>
            {
                foreach (DiagnosticInfo diagnostic in pair.Left.Diagnostics)
                {
                    spc.ReportDiagnostic(diagnostic.ToDiagnostic(pair.Right));
                }
            });
    }

    private static void Output(SourceProductionContext spc, GenerationResult result)
    {
        if (result.HintName is not null && result.Source is not null)
        {
            spc.AddSource(result.HintName, result.Source);
        }
    }
}
