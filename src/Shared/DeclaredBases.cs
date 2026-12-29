using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace MultipleInheritance;

/// <summary>
/// The embedded bases a type declares, as its symbol shows them. This file is compiled into every component that asks
/// (generator and analyzers, code fixes, compiler extension, source rewriter), so they agree.
/// </summary>
internal static class DeclaredBases
{
    /// <summary>The bases from the <c>[Inherits&lt;T&gt;]</c> attributes of <paramref name="type"/> itself, and its generic ones.</summary>
    public static IEnumerable<INamedTypeSymbol> Of(ITypeSymbol type)
    {
        foreach (AttributeData attribute in type.GetAttributes())
        {
            if (IsInherits(attribute.AttributeClass) && attribute.AttributeClass!.TypeArguments[0] is INamedTypeSymbol baseType)
            {
                yield return baseType;
            }
        }

        if (type is not INamedTypeSymbol named)
        {
            yield break;
        }

        foreach (INamedTypeSymbol marker in named.GetTypeMembers(SharedNames.GenericBasesInterface, 0))
        {
            foreach (INamedTypeSymbol baseType in marker.GetMembers().OfType<IMethodSymbol>().SelectMany(m => m.Parameters).Select(p => p.Type).OfType<INamedTypeSymbol>())
            {
                yield return (INamedTypeSymbol)baseType.WithNullableAnnotation(NullableAnnotation.None);
            }
        }
    }

    /// <summary>The same, and then those of its real base classes.</summary>
    public static IEnumerable<INamedTypeSymbol> OfHierarchy(ITypeSymbol type) => Of(type).Concat(type.BaseTypes.SelectMany(Of));

    /// <summary>
    /// Every type that an object of the <paramref name="type"/> passes a type test for: the type itself, its real and
    /// embedded bases, those of its bases, and all their interfaces.
    /// </summary>
    public static HashSet<ITypeSymbol> AllTypesOf(ITypeSymbol type)
    {
        var all = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        var pending = new Queue<ITypeSymbol>();
        pending.Enqueue(type);
        while (pending.Count > 0)
        {
            ITypeSymbol current = pending.Dequeue();
            if (!all.Add(current))
            {
                continue;
            }

            all.UnionWith(current.BaseTypes);
            all.UnionWith(current.AllInterfaces);
            foreach (INamedTypeSymbol baseType in OfHierarchy(current))
            {
                pending.Enqueue(baseType);
            }
        }

        return all;
    }

    private static bool IsInherits(INamedTypeSymbol? type) =>
        type is { Name: "InheritsAttribute", Arity: 1, ContainingNamespace: { Name: "MultipleInheritance", ContainingNamespace.IsGlobalNamespace: true } };
}
