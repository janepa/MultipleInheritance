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
    /// <summary>
    /// The nested interface that names the bases which mention a type parameter (<c>class Crate&lt;T&gt; : Car, Stack&lt;T&gt;</c>):
    /// C# doesn't accept those as <c>[Inherits&lt;Stack&lt;T&gt;&gt;]</c> (CS8968). Its one method has a parameter for each of
    /// them, so on <c>Crate&lt;int&gt;</c> it says <c>Stack&lt;int&gt;</c>. Rider's plugin reads it too.
    /// </summary>
    public const string GenericBasesName = "__GenericBases";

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

        foreach (INamedTypeSymbol marker in named.GetTypeMembers(GenericBasesName, 0))
        {
            foreach (INamedTypeSymbol baseType in marker.GetMembers().OfType<IMethodSymbol>().SelectMany(m => m.Parameters).Select(p => p.Type).OfType<INamedTypeSymbol>())
            {
                yield return (INamedTypeSymbol)baseType.WithNullableAnnotation(NullableAnnotation.None);
            }
        }
    }

    /// <summary>The same, and then those of its real base classes.</summary>
    public static IEnumerable<INamedTypeSymbol> OfHierarchy(ITypeSymbol type) => Of(type).Concat(type.BaseTypes.SelectMany(Of));

    private static bool IsInherits(INamedTypeSymbol? type) =>
        type is { Name: "InheritsAttribute", Arity: 1, ContainingNamespace: { Name: "MultipleInheritance", ContainingNamespace.IsGlobalNamespace: true } };
}
