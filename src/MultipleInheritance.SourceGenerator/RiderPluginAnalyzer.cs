using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace MultipleInheritance.SourceGenerator;

/// <summary>
/// Says in Rider's editor why it shows errors, while the plugin that the package added waits for Rider's restart. The
/// package's targets set the property only in Rider, and only until the plugin runs.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RiderPluginAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Diagnostics.RiderPluginMissing);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!start.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.MultipleInheritanceRiderPluginMissing", out string? missing)
                || missing != "true"
                || start.Compilation.GetTypeByMetadataName("MultipleInheritance.IMultipleInheritance") is not { } marker)
            {
                return;
            }

            start.RegisterSymbolAction(
                symbol =>
                {
                    // The generator's part of a type with several bases names this interface.
                    var type = (INamedTypeSymbol)symbol.Symbol;
                    if (type.Interfaces.Contains(marker, SymbolEqualityComparer.Default)
                        && type.Locations.FirstOrDefault(l => l.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == false) is { } location)
                    {
                        symbol.ReportDiagnostic(Diagnostic.Create(Diagnostics.RiderPluginMissing, location, type.Name));
                    }
                },
                SymbolKind.NamedType);
        });
    }
}
