using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Tags;

namespace MultipleInheritance.CodeFixes;

/// <summary>A member of an embedded class base that the type can override (the rules of the generator).</summary>
internal sealed class Overridable(INamedTypeSymbol baseType, ISymbol member, Accessibility access, string key)
{
    /// <summary>The embedded base.</summary>
    public INamedTypeSymbol Base { get; } = baseType;

    /// <summary>Its most derived declaration in the base's hierarchy.</summary>
    public ISymbol Member { get; } = member;

    /// <summary>The accessibility an override must have.</summary>
    public Accessibility Access { get; } = access;

    /// <summary>Name and parameter types: what an override must match.</summary>
    public string Key { get; } = key;

    /// <summary>What a completion list picks the icon by.</summary>
    public ImmutableArray<string> CompletionTags =>
    [
        Member switch
        {
            IPropertySymbol => WellKnownTags.Property,
            IEventSymbol => WellKnownTags.Event,
            _ => WellKnownTags.Method,
        },
        Access switch
        {
            Accessibility.Public => WellKnownTags.Public,
            Accessibility.Internal => WellKnownTags.Internal,
            _ => WellKnownTags.Protected,
        },
    ];
}

/// <summary>What the IDE components need to know about a type's embedded class bases.</summary>
internal static class EmbeddedBases
{
    /// <summary>
    /// The class bases embedded in <paramref name="type"/>: its <c>[Inherits&lt;T&gt;]</c> attributes, and the classes
    /// after the real base class in its base lists. The base lists are read too because the IDE completes on a quick
    /// snapshot of the project, which may not have the attributes the generator adds yet.
    /// </summary>
    public static List<INamedTypeSymbol> ClassBases(INamedTypeSymbol type, Compilation compilation, CancellationToken ct)
    {
        var bases = new List<INamedTypeSymbol>();
        if (type.TypeKind != TypeKind.Class)
        {
            return bases;
        }

        bases.AddRange(DeclaredBases.Of(type));
        foreach (SyntaxReference reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(ct) is TypeDeclarationSyntax { BaseList: { } list } && compilation.ContainsSyntaxTree(reference.SyntaxTree))
            {
                SemanticModel model = compilation.GetSemanticModel(reference.SyntaxTree);
                bases.AddRange(list.Types.Select(b => model.GetTypeInfo(b.Type, ct).Type).OfType<INamedTypeSymbol>());
            }
        }

        return bases
            .Where(b => b.TypeKind == TypeKind.Class && !b.IsSameAs(type.BaseType) && !b.IsSameAs(type))
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .ToList();
    }

    /// <summary>
    /// The members of the embedded class bases that an override in <paramref name="type"/> overrides (the rules of the
    /// generator): virtual, abstract or override, not sealed, accessible, and not matched by a member of a real base
    /// class (that one is overridden instead).
    /// </summary>
    public static IEnumerable<Overridable> Overridables(INamedTypeSymbol type, Compilation compilation, CancellationToken ct)
    {
        var real = new HashSet<string>(StringComparer.Ordinal);
        foreach (INamedTypeSymbol ancestor in type.BaseTypes)
        {
            foreach (ISymbol member in ancestor.GetMembers())
            {
                real.Add(Signature(member));
            }
        }

        foreach (INamedTypeSymbol baseType in ClassBases(type, compilation, ct))
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (INamedTypeSymbol current in baseType.SelfAndBaseTypes.ExceptObject)
            {
                foreach (ISymbol member in current.GetMembers())
                {
                    bool candidate = !member.IsStatic && member switch
                    {
                        IMethodSymbol { MethodKind: MethodKind.Ordinary, CanBeReferencedByName: true } => true,
                        IPropertySymbol => true,
                        IEventSymbol => true,
                        _ => false,
                    };
                    string signature = Signature(member);

                    // The most derived declaration decides (a sealed override hides the virtual below it).
                    if (!candidate || !seen.Add(signature) || real.Contains(signature)
                        || member.IsSealed || member.IsRecordEquality || !(member.IsVirtual || member.IsAbstract || member.IsOverride)
                        || member.OverrideAccessibility(compilation) is not { } access)
                    {
                        continue;
                    }

                    yield return new Overridable(baseType, member, access, signature);
                }
            }
        }
    }

    /// <summary>The signatures of the members <paramref name="type"/> overrides.</summary>
    public static HashSet<string> Overridden(INamedTypeSymbol type) =>
        new(type.GetMembers().Where(m => m.IsOverride).Select(Signature), StringComparer.Ordinal);

    public static string Signature(ISymbol member) => member switch
    {
        IMethodSymbol method => $"{method.Name}`{method.Arity}(" + string.Join(",", method.Parameters.Select(p => $"{p.RefKind} {ParameterTypeKey(p.Type)}")) + ")",
        IPropertySymbol { IsIndexer: true } indexer => $"this[{string.Join(",", indexer.Parameters.Select(p => ParameterTypeKey(p.Type)))}]",
        _ => member.Name,
    };

    private static string ParameterTypeKey(ITypeSymbol type) =>
        type is ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } t ? $"!!{t.Ordinal}" : type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
}
