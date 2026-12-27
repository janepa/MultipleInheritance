using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace MultipleInheritance.SourceGenerator;

/// <summary>
/// Reports MI0008 for an implicit conversion from a base to a type that inherits it
/// (<c>AmphibiousCar a = car;</c>), the multiple-inheritance counterpart of CS0266.
/// </summary>
/// <remarks>
/// The generator makes every multiple-inheritance type a C# 15 union of its bases, and a union
/// converts implicitly from each of its case types. With inheritance that conversion is a downcast,
/// which C# only allows with an explicit cast: <c>(AmphibiousCar)car</c> compiles and is checked at
/// run time; the implicit form is an error.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ImplicitDowncastAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Diagnostics.ImplicitDowncast];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName(InheritsGenerator.InheritsAttributeMetadataName) is null)
            {
                return;
            }

            start.RegisterOperationAction(
                operationContext =>
                {
                    var conversion = (IConversionOperation)operationContext.Operation;
                    if (!conversion.IsImplicit
                        || conversion.Type is not INamedTypeSymbol target
                        || conversion.Operand.Type is not { IsValueType: false } source
                        || source.IsSameAs(target)
                        || !conversion.GetConversion().IsUnion
                        || !UsesMultipleInheritance(target))
                    {
                        return;
                    }

                    operationContext.ReportDiagnostic(Diagnostic.Create(
                        Diagnostics.ImplicitDowncast,
                        conversion.Syntax.GetLocation(),
                        source.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                        target.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)));
                },
                OperationKind.Conversion);
        });
    }

    private static bool UsesMultipleInheritance(INamedTypeSymbol type) => DeclaredBases.OfHierarchy(type.WithoutNullable).Any();
}
