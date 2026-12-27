using System;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace MultipleInheritance.SourceGenerator;

/// <summary>
/// Reports the generator's diagnostics (MI0001 and so on) while the user types in Visual Studio Code, whose language
/// server shows those of compilers and analyzers, but not those of source generators. It does nothing anywhere else:
/// builds, Visual Studio and Rider show what the generator reports.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LiveDiagnosticsAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The language server of the C# extension for Visual Studio Code, or a test.</summary>
    internal static bool IsNeeded { get; set; } = Assembly.GetEntryAssembly()?.GetName().Name == "Microsoft.CodeAnalysis.LanguageServer";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
        Diagnostics.MustBePartial, Diagnostics.AmbiguousMember, Diagnostics.InvalidBase, Diagnostics.DuplicateBase, Diagnostics.BaseNotInitialized,
        Diagnostics.UnsupportedTarget, Diagnostics.UnionsUnavailable, Diagnostics.NoParameterlessConstructor, Diagnostics.InvalidOverride,
        Diagnostics.AbstractMemberNotOverridden, Diagnostics.BaseNotDisposed, Diagnostics.AmbiguousInterface, Diagnostics.InterfaceNotInherited,
        Diagnostics.AbstractBaseNotCreated, Diagnostics.HidesVirtualMember, Diagnostics.OverrideLosesAccessor,
        Diagnostics.SharedBaseClass);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        if (!IsNeeded)
        {
            return;
        }

        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName(InheritsGenerator.InheritsAttributeMetadataName) is null)
            {
                return;
            }

            // What the generator saw: the code without its own output.
            var written = new Lazy<Compilation>(
                () => start.Compilation.RemoveSyntaxTrees(start.Compilation.SyntaxTrees.Where(t => t.FilePath.EndsWith(".Inherits.g.cs", StringComparison.Ordinal))),
                LazyThreadSafetyMode.ExecutionAndPublication);
            start.RegisterSyntaxNodeAction(
                node =>
                {
                    if (node.Node is not TypeDeclarationSyntax { BaseList: not null } and not TypeDeclarationSyntax { AttributeLists.Count: > 0 })
                    {
                        return;
                    }

#pragma warning disable RS1030 // The model at hand is of the code with the generator's output.
                    SemanticModel model = written.Value.GetSemanticModel(node.Node.SyntaxTree);
#pragma warning restore RS1030
                    bool hasAttribute = model.GetDeclaredSymbol(node.Node, node.CancellationToken) is INamedTypeSymbol type
                        && type.GetAttributes().Any(a => a.AttributeClass is { MetadataName: "InheritsAttribute`1", ContainingNamespace.Name: "MultipleInheritance" });
                    GenerationResult result = hasAttribute
                        ? TypeEmitter.Generate(node.Node, model, node.CancellationToken)
                        : TypeEmitter.GenerateFromBaseList(node.Node, model, node.CancellationToken);
                    foreach (DiagnosticInfo diagnostic in result.Diagnostics)
                    {
                        node.ReportDiagnostic(diagnostic.ToDiagnostic(node.Compilation));
                    }
                },
                SyntaxKind.ClassDeclaration, SyntaxKind.StructDeclaration, SyntaxKind.RecordDeclaration, SyntaxKind.RecordStructDeclaration);
        });
    }
}
