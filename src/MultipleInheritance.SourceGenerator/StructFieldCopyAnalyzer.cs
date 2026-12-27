using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace MultipleInheritance.SourceGenerator;

/// <summary>
/// Reports MI0014 for <c>amphibian.Position.Move(1)</c>, where <c>Position</c> is a field of an embedded base that holds a
/// struct. The type has the field as a property, so the call would change a copy of the struct without a word. For
/// <c>amphibian.Position.X = 1</c> C# has an error (CS1612).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StructFieldCopyAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Diagnostics.ChangesCopy];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName(InheritsGenerator.InheritsAttributeMetadataName) is not null)
            {
                start.RegisterOperationAction(Analyze, OperationKind.Invocation);
            }
        });
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        if (call.Instance is not IPropertyReferenceOperation { Property: { IsIndexer: false, RefKind: RefKind.None } property }
            || property.Type is not INamedTypeSymbol { TypeKind: TypeKind.Struct, IsReadOnly: false }
            || call.TargetMethod is not { IsStatic: false, IsReadOnly: false, IsExtensionMethod: false, ContainingType.TypeKind: TypeKind.Struct }
            || FindField(property) is not { IsReadOnly: false } field
            || !ChangesItsStruct(call.TargetMethod, context))
        {
            return;
        }

        // The base has an accessor, unless its type is less accessible than the property.
        bool isPublic = field.DeclaredAccessibility is Accessibility.Public;
        string hint = !field.IsStatic && isPublic && property.ContainingType.GetMembers().OfType<IPropertySymbol>()
                .FirstOrDefault(p => p.Name.StartsWith("As", System.StringComparison.Ordinal) && Derives(p.Type, field.ContainingType)) is { } accessor
            ? $"call it on '{accessor.Name}.{field.Name}'"
            : field.IsStatic && isPublic ? "call it on '" + field.ContainingType.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) + "." + field.Name + "'"
            : "change it in a variable, and assign that back";
        context.ReportDiagnostic(Diagnostic.Create(
            Diagnostics.ChangesCopy,
            call.Syntax.GetLocation(),
            call.TargetMethod.Name,
            field.Name,
            field.ContainingType.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
            property.ContainingType.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
            hint));
    }

    /// <summary>The field of an embedded base that the property stands for.</summary>
    private static IFieldSymbol? FindField(IPropertySymbol property)
    {
        // Written by hand, it is a property like any other.
        if (property.DeclaringSyntaxReferences.Any(r => !r.SyntaxTree.FilePath.EndsWith(".Inherits.g.cs", System.StringComparison.Ordinal)))
        {
            return null;
        }

        return DeclaredBases.Of(property.ContainingType).Select(b => FindField(b, property)).FirstOrDefault(f => f is not null);
    }

    private static IFieldSymbol? FindField(INamedTypeSymbol type, IPropertySymbol property)
    {
        foreach (INamedTypeSymbol current in type.SelfAndBaseTypes)
        {
            if (current.GetMembers(property.Name).FirstOrDefault() is { } member)
            {
                return member switch
                {
                    IFieldSymbol field => field,
                    IPropertySymbol nested => FindField(nested), // of a base that uses multiple inheritance itself
                    _ => null,
                };
            }
        }

        return null;
    }

    private static bool Derives(ITypeSymbol type, INamedTypeSymbol ancestor) => type.IsSameAs(ancestor) || type.BaseTypes.Any(t => t.IsSameAs(ancestor));

    /// <summary>
    /// Many structs don't mark their harmless methods <c>readonly</c>. With the source at hand, it has to assign to one of its
    /// members. Without it, returning nothing means that it changes something, and so does an enumerator's MoveNext.
    /// </summary>
    private static bool ChangesItsStruct(IMethodSymbol method, OperationAnalysisContext context)
    {
        if (method.DeclaringSyntaxReferences.IsEmpty)
        {
            return method.ReturnsVoid || method.Name == "MoveNext";
        }

        foreach (SyntaxReference reference in method.DeclaringSyntaxReferences)
        {
            SyntaxNode declaration = reference.GetSyntax(context.CancellationToken);
            foreach (SyntaxNode node in declaration.DescendantNodes())
            {
                ExpressionSyntax? changed = node switch
                {
                    AssignmentExpressionSyntax assignment => assignment.Left,
                    PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression } postfix => postfix.Operand,
                    PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } prefix => prefix.Operand,
                    ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) => argument.Expression,
                    _ => null,
                };
                if (changed is not null && IsOwnMember(changed, method.ContainingType))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>By name, which needs no semantic model of another file: <c>X</c>, <c>this.X</c>, <c>this</c>, <c>X.Y</c> of a struct in it.</summary>
    private static bool IsOwnMember(ExpressionSyntax expression, INamedTypeSymbol type)
    {
        while (true)
        {
            switch (expression)
            {
                case ThisExpressionSyntax:
                    return true;
                case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax }:
                    return true;
                case MemberAccessExpressionSyntax access:
                    expression = access.Expression;
                    continue;
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                case TupleExpressionSyntax tuple:
                    return tuple.Arguments.Any(a => IsOwnMember(a.Expression, type));
                case IdentifierNameSyntax name:
                    return type.GetMembers(name.Identifier.ValueText).Any(m => !m.IsStatic
                        && m is IFieldSymbol { Type.IsReferenceType: false } or IFieldSymbol { IsReadOnly: false } or IPropertySymbol { SetMethod: not null });
                default:
                    return false;
            }
        }
    }
}
