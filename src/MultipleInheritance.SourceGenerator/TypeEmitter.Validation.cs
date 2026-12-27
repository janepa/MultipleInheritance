using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MultipleInheritance.SourceGenerator;

/// <content>Which types can have several bases, and which can be one.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        private bool ValidateTarget()
        {
            foreach (INamedTypeSymbol type in _target.SelfAndContainingTypes)
            {
                foreach (SyntaxReference reference in type.DeclaringSyntaxReferences)
                {
                    if (reference.GetSyntax(_ct) is TypeDeclarationSyntax declaration
                        && !declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
                    {
                        Report(Diagnostics.MustBePartial, LocationInfo.From(declaration.Identifier.GetLocation()), type.ToDisplayString(MessageFormat));
                        return false;
                    }
                }
            }

            string? reason = _target switch
            {
                _ when IsFileLocal(_target) => "generated code is another file, which cannot see a 'file' type",
                { IsStatic: true } => "static classes cannot have instances",
                { IsRefLikeType: true } => "ref structs cannot be boxed, so type tests could never see their bases",
                { TypeKind: not (TypeKind.Class or TypeKind.Struct) } => "only classes and structs are supported",
                _ => null,
            };

            if (reason is not null)
            {
                Report(Diagnostics.UnsupportedTarget, null, TargetMessageName, reason);
                return false;
            }

            return true;
        }

        /// <summary>Whether <c>file</c> hides the type, or a type it is nested in or constructed with, from other files.</summary>
        private static bool IsFileLocal(ITypeSymbol type) => type switch
        {
            IArrayTypeSymbol array => IsFileLocal(array.ElementType),
            INamedTypeSymbol named => named.IsFileLocal || named.TypeArguments.Any(IsFileLocal) || (named.ContainingType is { } outer && IsFileLocal(outer)),
            _ => false,
        };

        private List<BaseInfo> CollectBases(List<BaseEntry> entries)
        {
            var bases = new List<BaseInfo>();
            foreach (BaseEntry entry in entries)
            {
                ITypeSymbol? baseType = entry.Type;
                if (baseType is null || baseType.TypeKind == TypeKind.Error)
                {
                    continue; // the compiler already reports this
                }

                LocationInfo? location = LocationInfo.From(entry.Location);
                string? reason = ValidateBase(baseType);
                if (reason is not null)
                {
                    // In a base list, what C# itself rejects (a sealed class, an enum…) keeps its compiler error.
                    if (!entry.FromBaseList || ((INamedTypeSymbol)baseType).IsEmbeddableIn(_target))
                    {
                        Report(Diagnostics.InvalidBase, location, baseType.ToDisplayString(MessageFormat), TargetMessageName, reason);
                    }

                    continue;
                }

                var named = (INamedTypeSymbol)baseType;
                if (bases.Any(b => b.Type.IsSameAs(named)))
                {
                    Report(Diagnostics.DuplicateBase, location, baseType.ToDisplayString(MessageFormat), TargetMessageName);
                    continue;
                }

                bases.Add(new BaseInfo(named, bases.Count) { FromBaseList = entry.FromBaseList });
            }

            return bases;
        }

        private string? ValidateBase(ITypeSymbol baseType)
        {
            if (baseType is not INamedTypeSymbol named || named.TypeKind is not (TypeKind.Class or TypeKind.Struct))
            {
                return baseType.TypeKind == TypeKind.Interface
                    ? "interfaces are implemented with ': IInterface', not inherited"
                    : "only classes and structs can be inherited";
            }

            if (named.IsStatic)
            {
                return "static classes have no instances to embed";
            }

            if (named.TypeKind == TypeKind.Class && named.IsSealed)
            {
                return "it is sealed";
            }

            if (named.IsRefLikeType)
            {
                return "ref structs cannot be stored in a field of a heap object";
            }

            if (named.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum)
            {
                return "every type already derives from it";
            }

            if (named.IsSameAs(_target) || InheritsFrom(named, _target))
            {
                return "a type cannot inherit from itself";
            }

            if (IsFileLocal(named))
            {
                return "generated code is another file, which cannot see a 'file' type";
            }

            if (Embeds(named, _target))
            {
                return $"it inherits '{TargetMessageName}' itself";
            }

            if (ProtectedInside(named) is { } protectedIn && ProtectedInside(_target) is null && EffectiveRank(_target) > 1)
            {
                return $"it is a protected member of '{protectedIn.ToDisplayString(MessageFormat)}', so it is less accessible than '{TargetMessageName}'";
            }

            if (InheritsFrom(_target, named))
            {
                return "it is already a real base class of the type";
            }

            return null;
        }

        /// <summary>The type whose protected nested type <paramref name="type"/> is, or is nested in; null if it is none.</summary>
        private static INamedTypeSymbol? ProtectedInside(INamedTypeSymbol type)
        {
            foreach (INamedTypeSymbol current in type.SelfAndContainingTypes)
            {
                if (current.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedAndInternal)
                {
                    return current.ContainingType;
                }
            }

            return null;
        }

        /// <summary>
        /// Whether creating a <paramref name="type"/> creates a <paramref name="target"/>, which would create another one, and
        /// so on: <c>class A : Car, B</c> and <c>class B : Car, A</c>, also through further types.
        /// </summary>
        /// <param name="exactly">Whether the type arguments matter too.</param>
        private bool Embeds(INamedTypeSymbol type, INamedTypeSymbol target, bool exactly = false)
        {
            var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            var pending = new Queue<INamedTypeSymbol>([type]);
            while (pending.Count > 0)
            {
                INamedTypeSymbol current = pending.Dequeue();
                if (!seen.Add(current.OriginalDefinition))
                {
                    continue;
                }

                foreach (INamedTypeSymbol baseType in InheritedBases(current))
                {
                    if (exactly ? baseType.SelfAndBaseTypes.Any(b => b.IsSameAs(target)) : baseType.OriginalDefinition.IsSameAs(target.OriginalDefinition) || InheritsFrom(baseType, target))
                    {
                        return true;
                    }

                    pending.Enqueue(baseType);
                }
            }

            return false;
        }
    }
}
