using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace MultipleInheritance.SourceGenerator;

/// <summary>
/// Reports MI0015 for <c>class CarFerry(Boat boat) : Ferry(boat)</c>, where <c>Ferry</c> embeds a <c>Boat</c> and
/// <c>CarFerry</c> overrides one of its members. An object that exists already can't get overrides, so the override only
/// runs for calls on the <c>CarFerry</c>, not for those on its <c>Boat</c>. For <c>Ferry(new Boat())</c>, the IL weaver
/// creates one that has the overrides.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PassedBaseAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Diagnostics.PassedBaseIgnoresOverride];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName(SharedNames.InheritsAttribute) is not null)
            {
                start.RegisterOperationAction(Analyze, OperationKind.Invocation);
            }
        });
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        // ': base(boat)', also after a primary constructor, or ': this(boat)'.
        var call = (IInvocationOperation)context.Operation;
        INamedTypeSymbol? type = context.ContainingSymbol as INamedTypeSymbol ?? context.ContainingSymbol.ContainingType;
        if (type is null || call.TargetMethod is not { MethodKind: MethodKind.Constructor, ContainingType: { } embedding })
        {
            return;
        }

        bool isOwn = type.IsSameAs(embedding);
        if (!isOwn && !type.BaseType.IsSameAs(embedding))
        {
            return;
        }

        foreach (IArgumentOperation argument in call.Arguments)
        {
            if (argument.Parameter is not { Type: INamedTypeSymbol { TypeKind: TypeKind.Class } embedded } parameter
                || BaseIndex(parameter) is not { } index
                || IsCreatedHere(argument.Value, embedding, index))
            {
                continue;
            }

            // In the type itself, the compiler extension lets an override override nothing that C# sees.
            ISymbol? overridden = type.GetMembers()
                .Select(m => isOwn ? (m.IsOverride && Overridden(m) is null ? FindVirtual(embedded, m) : null)
                    : Overridden(m) is { } o && o.OriginalDefinition.ContainingType.IsSameAs(embedding.OriginalDefinition) ? FindVirtual(embedded, o)
                    : null)
                .FirstOrDefault(m => m is not null);
            if (overridden is not null)
            {
                string name = embedded.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
                context.ReportDiagnostic(Diagnostic.Create(
                    Diagnostics.PassedBaseIgnoresOverride,
                    argument.Syntax.GetLocation(),
                    type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                    overridden.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                    name));
            }
        }
    }

    /// <summary>Which embedded base the parameter of a generated constructor is; null for any other parameter.</summary>
    private static int? BaseIndex(IParameterSymbol parameter) =>
        parameter.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == SharedNames.EmbeddedBaseAttribute)
            ?.ConstructorArguments.FirstOrDefault().Value as int?;

    /// <summary>
    /// Whether the argument is a <c>new Boat(…)</c> for which the weaver finds a generated method, also in both parts of <c>x ? y : z</c>.
    /// </summary>
    private static bool IsCreatedHere(IOperation value, INamedTypeSymbol embedding, int index) => value switch
    {
        IConversionOperation { OperatorMethod: null } conversion => IsCreatedHere(conversion.Operand, embedding, index),
        IConditionalOperation { WhenFalse: { } other } conditional => IsCreatedHere(conditional.WhenTrue, embedding, index) && IsCreatedHere(other, embedding, index),
        IObjectCreationOperation { Constructor: { } created } => embedding.GetMembers($"{SharedNames.NewBasePrefix}{index}{SharedNames.NewBaseFromSuffix}").OfType<IMethodSymbol>().Any(m =>
            m.ReturnType.IsSameAs(created.ContainingType)
            && m.Parameters.Length == created.Parameters.Length + 1
            && created.Parameters.Zip(m.Parameters, (x, y) => x.Type.IsSameAs(y.Type)).All(same => same)),
        _ => false,
    };

    private static ISymbol? Overridden(ISymbol member) => member switch
    {
        IMethodSymbol { MethodKind: MethodKind.Ordinary } m => m.OverriddenMethod,
        IPropertySymbol p => p.OverriddenProperty,
        IEventSymbol e => e.OverriddenEvent,
        _ => null,
    };

    /// <summary>The virtual member of the embedded base that the generated <paramref name="member"/> stands for.</summary>
    private static ISymbol? FindVirtual(INamedTypeSymbol embedded, ISymbol member)
    {
        foreach (INamedTypeSymbol type in embedded.SelfAndBaseTypes.ExceptObject)
        {
            ISymbol? found = type.GetMembers(member.Name).FirstOrDefault(m => m.Kind == member.Kind && !m.IsStatic
                && (m as IMethodSymbol)?.Parameters.Length == (member as IMethodSymbol)?.Parameters.Length);
            if (found is not null)
            {
                return found.IsVirtual || found.IsOverride ? found : null;
            }
        }

        return null;
    }
}
