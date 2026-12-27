using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace MultipleInheritance.CompilerExtension;

/// <summary>
/// Extends the compiler as soon as a Roslyn host (csc, the compiler server, an IDE) loads the project's
/// generators, which happens before any method body is bound.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ExtensionLoader : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) => CompilerExtension.Apply();
}

/// <summary>Reports MI0010 when the compiler could not be extended, so the standard C# rules apply.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ExtensionStatusAnalyzer : DiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor NotApplied = new(
        "MI0010",
        "The multiple-inheritance compiler extension is not active",
        "The compiler could not be extended ({0}), so tests such as 'boat is AmphibiousCar a' follow the standard C# rules; use the quick fixes, or set MultipleInheritanceCompilerExtension to false to silence this",
        "MultipleInheritance",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [NotApplied];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        CompilerExtension.Apply();
        context.RegisterCompilationAction(compilationContext =>
        {
            Compilation compilation = compilationContext.Compilation;
            if (!CompilerExtension.IsApplied
                && CompilerExtension.IsEnabled(compilation)
                && compilation.GetTypeByMetadataName("MultipleInheritance.InheritsAttribute`1") is not null)
            {
                compilationContext.ReportDiagnostic(Diagnostic.Create(NotApplied, Location.None, CompilerExtension.FailureReason ?? "unknown reason"));
            }
        });
    }
}
