using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace MultipleInheritance;

/// <summary>
/// What C# tells members apart by, as text. A type parameter of a method counts by its position, and the names in tuples
/// don't count. Like <see cref="DeclaredBases"/>, this file is compiled into every component that compares members, so that
/// an override that one of them accepts is an override for the others too.
/// </summary>
internal static class Signatures
{
    public static string MethodKey(IMethodSymbol method) =>
        $"{method.Name}`{method.Arity}({string.Join(",", method.Parameters.Select(ParameterKey))})";

    public static string IndexerKey(IPropertySymbol indexer) =>
        $"({string.Join(",", indexer.Parameters.Select(ParameterKey))})";

    /// <summary>Two methods can't differ only in <c>ref</c>, <c>in</c> and <c>out</c>, so those are the same here.</summary>
    public static string ParameterKey(IParameterSymbol parameter) =>
        (parameter.RefKind == RefKind.None ? "" : "&") + TypeKey(parameter.Type);

    public static string TypeKey(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } t => "!!" + t.Ordinal.ToString(CultureInfo.InvariantCulture),
        IArrayTypeSymbol array => $"{TypeKey(array.ElementType)}[{new string(',', array.Rank - 1)}]",
        IPointerTypeSymbol pointer => TypeKey(pointer.PointedAtType) + "*",
        // 'List<T>.Enumerator' has the type argument on the type around it.
        INamedTypeSymbol { IsGenericType: true } named =>
            $"{named.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}[{string.Join(",", named.SelfAndContainingTypes.Reverse().SelectMany(t => t.TypeArguments).Select(TypeKey))}]",
        _ => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
    };

    /// <summary>Whether one member could override the other, or hide it as a member of the same kind.</summary>
    public static bool AreSame(ISymbol a, ISymbol b) => a.Name == b.Name && (a, b) switch
    {
        (IMethodSymbol x, IMethodSymbol y) => x.MethodKind == MethodKind.Ordinary && MethodKey(x) == MethodKey(y),
        (IPropertySymbol x, IPropertySymbol y) => x.IsIndexer == y.IsIndexer && (!x.IsIndexer || IndexerKey(x) == IndexerKey(y)),
        (IEventSymbol, IEventSymbol) => true,
        _ => false,
    };
}
