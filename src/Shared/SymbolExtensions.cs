using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace MultipleInheritance;

/// <summary>
/// Questions about symbols that several components ask. Like <see cref="DeclaredBases"/>, this file is compiled into each of
/// them, so that they agree.
/// </summary>
internal static class SymbolExtensions
{
    extension(ISymbol? symbol)
    {
        public bool IsSameAs(ISymbol? other) => SymbolEqualityComparer.Default.Equals(symbol, other);
    }

    extension(ISymbol member)
    {
        /// <summary>The member that a method, property or event overrides; null if C# sees none.</summary>
        public ISymbol? OverriddenMember => member switch
        {
            IMethodSymbol m => m.OverriddenMethod,
            IPropertySymbol p => p.OverriddenProperty,
            IEventSymbol e => e.OverriddenEvent,
            _ => null,
        };

        /// <summary>Whether it's a member declared with <c>override</c> for which C# found nothing to override.</summary>
        public bool OverridesNothing =>
            member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IEventSymbol
            && member is { IsOverride: true, OverriddenMember: null };

        /// <summary>Whether it's <c>Equals(Point)</c> of <c>record Point</c>, which C# alone can override in a derived record.</summary>
        public bool IsRecordEquality =>
            member is IMethodSymbol { Name: "Equals", Parameters.Length: 1, ContainingType.IsRecord: true } equals
            && equals.Parameters[0].Type.IsSameAs(equals.ContainingType);

        /// <summary>The accessibility that an override of the member has in the assembly; null if it can't be overridden there.</summary>
        public Accessibility? OverrideAccessibility(Compilation compilation)
        {
            bool sameAssembly = member.ContainingAssembly is { } assembly
                && (assembly.IsSameAs(compilation.Assembly) || assembly.GivesAccessTo(compilation.Assembly));
            return member.DeclaredAccessibility switch
            {
                Accessibility.Public => Accessibility.Public,
                Accessibility.Protected => Accessibility.Protected,
                Accessibility.ProtectedOrInternal => sameAssembly ? Accessibility.ProtectedOrInternal : Accessibility.Protected,
                Accessibility.Internal when sameAssembly => Accessibility.Internal,
                Accessibility.ProtectedAndInternal when sameAssembly => Accessibility.ProtectedAndInternal,
                _ => null,
            };
        }
    }

    extension(ITypeSymbol type)
    {
        /// <summary>The real base class, its base class and so on, up to <c>object</c>.</summary>
        public IEnumerable<INamedTypeSymbol> BaseTypes
        {
            get
            {
                for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
                {
                    yield return current;
                }
            }
        }

        /// <summary><c>Point</c> for <c>Point?</c>; any other type is itself.</summary>
        public ITypeSymbol WithoutNullable =>
            type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type;

        /// <summary>Whether a type parameter occurs in the type, its containing types included.</summary>
        public bool MentionsTypeParameter => type switch
        {
            ITypeParameterSymbol => true,
            IArrayTypeSymbol array => array.ElementType.MentionsTypeParameter,
            INamedTypeSymbol named => named.TypeArguments.Any(a => a.MentionsTypeParameter) || named.ContainingType?.MentionsTypeParameter == true,
            _ => false,
        };
    }

    extension(ITypeSymbol type)
    {
        /// <summary>Whether <c>T?</c> of the type parameter occurs in the type.</summary>
        public bool MentionsNullable(ITypeParameterSymbol parameter) => type switch
        {
            ITypeParameterSymbol t => t.NullableAnnotation == NullableAnnotation.Annotated && t.IsSameAs(parameter),
            IArrayTypeSymbol array => array.ElementType.MentionsNullable(parameter),
            INamedTypeSymbol named => named.TypeArguments.Any(a => a.MentionsNullable(parameter)) || named.ContainingType?.MentionsNullable(parameter) == true,
            _ => false,
        };
    }

    extension(INamedTypeSymbol type)
    {
        /// <summary>The type, then its <see cref="extension(ITypeSymbol).BaseTypes"/>.</summary>
        public IEnumerable<INamedTypeSymbol> SelfAndBaseTypes => type.BaseTypes.Prepend(type);

        /// <summary>The type, then those that it's nested in, from the inside out.</summary>
        public IEnumerable<INamedTypeSymbol> SelfAndContainingTypes
        {
            get
            {
                for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
                {
                    yield return current;
                }
            }
        }

        /// <summary>
        /// Whether the type can stand in the base list of <paramref name="target"/> as an embedded base:
        /// <c>Boat</c> and <c>Engine</c> in <c>class AmphibiousCar : Car, Boat, Engine</c>.
        /// </summary>
        public bool IsEmbeddableIn(INamedTypeSymbol target) =>
            !type.IsSameAs(target)
            && type.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum)
            && type is { TypeKind: TypeKind.Class, IsSealed: false, IsStatic: false } or { TypeKind: TypeKind.Struct, IsRefLikeType: false };
    }

    extension(IEnumerable<INamedTypeSymbol> types)
    {
        /// <summary>All of them except <c>object</c>.</summary>
        public IEnumerable<INamedTypeSymbol> ExceptObject => types.Where(t => t.SpecialType != SpecialType.System_Object);

        /// <summary>All of them except <c>object</c>, <c>ValueType</c> and <c>Enum</c>.</summary>
        public IEnumerable<INamedTypeSymbol> ExceptRootTypes =>
            types.Where(t => t.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum));
    }
}
