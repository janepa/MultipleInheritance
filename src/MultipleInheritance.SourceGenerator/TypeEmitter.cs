using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MultipleInheritance.SourceGenerator;

/// <summary>Turns one annotated type into the source of its generated partial declaration.</summary>
internal static partial class TypeEmitter
{
    private const string InterfaceName = "global::MultipleInheritance.IMultipleInheritance";
    private const string RuntimeName = "global::MultipleInheritance.InheritanceRuntime";
    private const string UnionAttributeName = "System.Runtime.CompilerServices.UnionAttribute";
    private const string UnionInterfaceName = "System.Runtime.CompilerServices.IUnion";
    private const string JsonConverterAttributeName = "System.Text.Json.Serialization.JsonConverterAttribute";
    private const string JsonIgnoreAttributeName = "System.Text.Json.Serialization.JsonIgnoreAttribute";
    private const string IgnoreDataMemberAttributeName = "System.Runtime.Serialization.IgnoreDataMemberAttribute";
    private const string InheritanceJsonConverterName = "MultipleInheritance.InheritanceJsonConverter";
    internal const string RegisterBasesMethodName = "__RegisterBases";

    /// <summary>Registers the bases that exist from the start. The IL weaver calls it as soon as a constructor has stored them.</summary>
    private const string LinkBasesMethodName = "__LinkBases";
    private const string TryGetBaseMethodName = "__TryGetBase";

    /// <summary>Copies the bases a type embeds itself. The IL weaver has a record's copy constructor call it.</summary>
    private const string CopyBasesMethodName = "__CopyBases";
    private const string CopyAllBasesMethodName = "__CopyAllBases";
    private const string MaybeNullWhenFalse = "[global::System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] ";

    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly SymbolDisplayFormat KeyFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    private static readonly SymbolDisplayFormat MessageFormat = SymbolDisplayFormat.CSharpErrorMessageFormat;

    // Attributes copied from a base member to its forwarder: nullable-analysis and caller-info
    // attributes (the forwarder would otherwise produce bogus warnings or wrong caller info) and
    // trimming/AOT requirements (so they keep propagating to callers).
    private static readonly HashSet<string> ExcludedCodeAnalysisAttributes =
    [
        with(StringComparer.Ordinal),
        "UnscopedRefAttribute",
        "SetsRequiredMembersAttribute", "SuppressMessageAttribute", "UnconditionalSuppressMessageAttribute",
        "FeatureGuardAttribute", "FeatureSwitchDefinitionAttribute",
    ];

    private static readonly HashSet<string> CopiedCompilerServicesAttributes =
    [
        with(StringComparer.Ordinal),
        "CallerMemberNameAttribute", "CallerFilePathAttribute", "CallerLineNumberAttribute", "CallerArgumentExpressionAttribute",
        "InterpolatedStringHandlerArgumentAttribute",
    ];

    /// <summary>A class or struct with <c>[Inherits&lt;T&gt;]</c>.</summary>
    public static GenerationResult Generate(SyntaxNode node, SemanticModel model, CancellationToken ct)
    {
        if (model.GetDeclaredSymbol(node, ct) is not INamedTypeSymbol target)
        {
            return GenerationResult.None;
        }

        Compilation compilation = model.Compilation;
        INamedTypeSymbol? inheritsAttribute = compilation.GetTypeByMetadataName(InheritsGenerator.InheritsAttributeMetadataName);
        if (inheritsAttribute is null)
        {
            return GenerationResult.None;
        }

        List<AttributeData> attributes = target.GetAttributes()
            .Where(a => (a.AttributeClass?.OriginalDefinition).IsSameAs(inheritsAttribute))
            .ToList();

        // A partial type whose parts each carry [Inherits<T>] is reported once per part; only the
        // part with the first attribute generates, the others return nothing.
        SyntaxReference? firstApplication = attributes
            .Select(a => a.ApplicationSyntaxReference)
            .Where(r => r is not null)
            .OrderBy(r => r!.SyntaxTree.FilePath, StringComparer.Ordinal)
            .ThenBy(r => r!.Span.Start)
            .FirstOrDefault();
        if (firstApplication is not null)
        {
            SyntaxNode? owner = firstApplication.GetSyntax(ct).FirstAncestorOrSelf<TypeDeclarationSyntax>();
            if (owner is null || owner.SyntaxTree != node.SyntaxTree || owner.Span != node.Span)
            {
                return GenerationResult.None;
            }
        }

        List<BaseEntry> entries = BaseListEntries(target, compilation, ct);
        entries.AddRange(attributes.Select(a => new BaseEntry(
            a.AttributeClass?.TypeArguments.FirstOrDefault(),
            a.ApplicationSyntaxReference?.GetSyntax(ct).GetLocation(),
            FromBaseList: false)));
        return Run(target, node, compilation, inheritsAttribute, entries, ct);
    }

    /// <summary>
    /// A class or struct that names other classes or structs in its base list
    /// (<c>class AmphibiousCar : Car, Boat, Engine</c>) and has no <c>[Inherits&lt;T&gt;]</c>; types with the
    /// attribute are generated by <see cref="Generate(SyntaxNode, SemanticModel, CancellationToken)"/>.
    /// </summary>
    public static GenerationResult GenerateFromBaseList(SyntaxNode node, SemanticModel model, CancellationToken ct)
    {
        if (model.GetDeclaredSymbol(node, ct) is not INamedTypeSymbol target)
        {
            return GenerationResult.None;
        }

        Compilation compilation = model.Compilation;
        INamedTypeSymbol? inheritsAttribute = compilation.GetTypeByMetadataName(InheritsGenerator.InheritsAttributeMetadataName);
        if (inheritsAttribute is null
            || target.GetAttributes().Any(a => (a.AttributeClass?.OriginalDefinition).IsSameAs(inheritsAttribute)))
        {
            return GenerationResult.None;
        }

        // 'class Box : string' is only a C# error, not a request for multiple inheritance.
        List<BaseEntry> entries = BaseListEntries(target, compilation, ct);
        if (!entries.Any(e => ((INamedTypeSymbol)e.Type!).IsEmbeddableIn(target)))
        {
            return GenerationResult.None;
        }

        // Every part of a partial type with such a base list gets here; the first one generates.
        Location? first = entries[0].Location;
        if (first?.SourceTree != node.SyntaxTree || !node.Span.Contains(first.SourceSpan))
        {
            return GenerationResult.None;
        }

        return Run(target, node, compilation, inheritsAttribute, entries, ct);
    }

    private static GenerationResult Run(
        INamedTypeSymbol target, SyntaxNode targetNode, Compilation compilation, INamedTypeSymbol inheritsAttribute, List<BaseEntry> entries, CancellationToken ct)
    {
        // C# 15 union types make type patterns on the derived type itself (`car is Boat or Engine`)
        // legal C#, so the IDE and the compiler both accept them.
        bool unions = compilation.GetTypeByMetadataName(UnionAttributeName) is not null
            && compilation.GetTypeByMetadataName(UnionInterfaceName) is not null
            && targetNode.SyntaxTree.Options is CSharpParseOptions { LanguageVersion: >= LanguageVersion.CSharp15 };

        var builder = new Builder(target, compilation, inheritsAttribute, unions, ct);
        return builder.Run(entries);
    }

    /// <summary>A base named by <c>[Inherits&lt;T&gt;]</c> or in the base list.</summary>
    private sealed record BaseEntry(ITypeSymbol? Type, Location? Location, bool FromBaseList);

    /// <summary>
    /// The classes and structs in the base lists of <paramref name="type"/>'s declarations, other than its
    /// real base class (<c>Boat</c> and <c>Engine</c> in <c>class AmphibiousCar : Car, Boat, Engine</c>). C#
    /// reports these (CS1721, CS0527, CS1722, CS0509); the compiler extension removes the errors for the
    /// ones multiple inheritance can embed. Nothing for a type of another project, whose source code Visual Studio has at
    /// hand too: its generated part says which bases it has (<see cref="DeclaredBases"/>).
    /// </summary>
    private static List<BaseEntry> BaseListEntries(INamedTypeSymbol type, Compilation compilation, CancellationToken ct)
    {
        var entries = new List<BaseEntry>();
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct) || !type.ContainingAssembly.IsSameAs(compilation.Assembly))
        {
            return entries;
        }

        IEnumerable<SyntaxReference> parts = type.DeclaringSyntaxReferences
            .OrderBy(r => r.SyntaxTree.FilePath, StringComparer.Ordinal)
            .ThenBy(r => r.Span.Start);
        foreach (SyntaxReference part in parts)
        {
            if (part.GetSyntax(ct) is not TypeDeclarationSyntax { BaseList: { } baseList })
            {
                continue;
            }

            SemanticModel model = compilation.GetSemanticModel(part.SyntaxTree);
            foreach (BaseTypeSyntax entry in baseList.Types)
            {
                // The base list of 'Crate<T>' says 'Stack<T>'; for 'Crate<int>' that is 'Stack<int>'.
                if (model.GetTypeInfo(entry.Type, ct).Type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } declared
                    && Substitute(declared, type, compilation) is INamedTypeSymbol named
                    && !named.IsSameAs(type.BaseType))
                {
                    entries.Add(new BaseEntry(named, entry.GetLocation(), FromBaseList: true));
                }
            }
        }

        return entries;
    }

    /// <summary><paramref name="type"/> with the type parameters of the definition of <paramref name="owner"/> replaced by the arguments it has.</summary>
    private static ITypeSymbol Substitute(ITypeSymbol type, INamedTypeSymbol owner, Compilation compilation)
    {
        if (owner.IsSameAs(owner.OriginalDefinition))
        {
            return type;
        }

        switch (type)
        {
            case ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type } parameter:
                foreach (INamedTypeSymbol current in owner.SelfAndContainingTypes)
                {
                    if (current.OriginalDefinition.IsSameAs(parameter.ContainingType))
                    {
                        ITypeSymbol argument = current.TypeArguments[parameter.Ordinal];
                        return parameter.NullableAnnotation == NullableAnnotation.Annotated ? argument.WithNullableAnnotation(NullableAnnotation.Annotated) : argument;
                    }
                }

                return type;

            case IArrayTypeSymbol array:
                return compilation.CreateArrayTypeSymbol(Substitute(array.ElementType, owner, compilation), array.Rank, array.ElementNullableAnnotation)
                    .WithNullableAnnotation(array.NullableAnnotation);

            case INamedTypeSymbol { IsTupleType: true, TupleElements.Length: > 1 } tuple when tuple.MentionsTypeParameter: // not 'ValueTuple<T>'
                return compilation.CreateTupleTypeSymbol(
                    tuple.TupleElements.Select(e => Substitute(e.Type, owner, compilation)).ToImmutableArray(),
                    tuple.TupleElements.Select(e => e.IsExplicitlyNamedTupleElement ? e.Name : null).ToImmutableArray());

            case INamedTypeSymbol named when named.MentionsTypeParameter:
                INamedTypeSymbol definition = named.OriginalDefinition;
                if (named.ContainingType is { } outer && Substitute(outer, owner, compilation) is INamedTypeSymbol newOuter)
                {
                    definition = newOuter.GetTypeMembers(named.Name, named.Arity).FirstOrDefault() ?? definition;
                }

                return named.Arity == 0
                    ? definition
                    : definition.Construct(
                        named.TypeArguments.Select(a => Substitute(a, owner, compilation)).ToImmutableArray(),
                        named.TypeArgumentNullableAnnotations);

            default:
                return type;
        }
    }

    private static string MethodKey(IMethodSymbol method) =>
        $"{method.Name}`{method.Arity}"
        + "(" + string.Join(",", method.Parameters.Select(ParameterKey)) + ")";

    private static string IndexerKey(IPropertySymbol indexer) =>
        $"({string.Join(",", indexer.Parameters.Select(ParameterKey))})";

    private static string ParameterKey(IParameterSymbol parameter) =>
        (parameter.RefKind == RefKind.None ? "" : "&") + TypeKey(parameter.Type);

    private static string TypeKey(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } t => "!!" + t.Ordinal.ToString(CultureInfo.InvariantCulture),
        IArrayTypeSymbol array => $"{TypeKey(array.ElementType)}[{new string(',', array.Rank - 1)}]",
        INamedTypeSymbol { IsGenericType: true } named =>
            $"{named.ConstructedFrom.ToDisplayString(KeyFormat)}[{string.Join(",", named.TypeArguments.Select(TypeKey))}]",
        _ => type.ToDisplayString(KeyFormat),
    };

    private static int Rank(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => 5,
        Accessibility.ProtectedOrInternal => 4,
        Accessibility.Internal or Accessibility.Protected => 3,
        Accessibility.ProtectedAndInternal => 2,
        Accessibility.Private => 1,
        _ => 5,
    };

    private static int EffectiveRank(ITypeSymbol type)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return EffectiveRank(array.ElementType);
            case ITypeParameterSymbol:
                return 5;
            case INamedTypeSymbol named:
                int rank = 5;
                foreach (INamedTypeSymbol current in named.SelfAndContainingTypes)
                {
                    rank = Math.Min(rank, Rank(current.DeclaredAccessibility));
                }

                foreach (ITypeSymbol argument in named.TypeArguments)
                {
                    rank = Math.Min(rank, EffectiveRank(argument));
                }

                return rank;
            default:
                return 5;
        }
    }
}
