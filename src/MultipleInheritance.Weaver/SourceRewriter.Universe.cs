using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace MultipleInheritance.Weaver;

/// <content>What the types with several bases can be.</content>
public static partial class SourceRewriter
{
    /// <summary>All multiple-inheritance types visible to the compilation and what they can be tested as.</summary>
    private sealed class Universe
    {
        private readonly ConcurrentDictionary<ITypeSymbol, HashSet<ITypeSymbol>> _reach = new(SymbolEqualityComparer.Default);

        /// <summary>The types that pass a test for a type, by its definition. The type arguments can still differ.</summary>
        private readonly Dictionary<ITypeSymbol, List<INamedTypeSymbol>> _reachedBy = [with(SymbolEqualityComparer.Default)];

        public Universe(Compilation compilation)
        {
            var assemblies = new List<IAssemblySymbol> { compilation.Assembly };
            assemblies.AddRange(compilation.References
                .Select(compilation.GetAssemblyOrModuleSymbol)
                .OfType<IAssemblySymbol>()
                .Where(a => a.Modules.Any(m => m.ReferencedAssemblies.Any(r => r.Name == "MultipleInheritance"))));

            foreach (IAssemblySymbol assembly in assemblies)
            {
                foreach (INamedTypeSymbol type in AllTypes(assembly.GlobalNamespace))
                {
                    if (DeclaredBases.OfHierarchy(type).Any())
                    {
                        Types.Add(type);
                        foreach (ITypeSymbol reached in Reach(type).Select(r => r.OriginalDefinition).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default))
                        {
                            if (!_reachedBy.TryGetValue(reached, out List<INamedTypeSymbol>? types))
                            {
                                _reachedBy.Add(reached, types = []);
                            }

                            types.Add(type);
                        }
                    }
                }
            }
        }

        public List<INamedTypeSymbol> Types { get; } = [];

        /// <summary>Whether an object of some multiple-inheritance type leads to a value of the class.</summary>
        public bool MayHold(ITypeSymbol type) =>
            ReachedBy(type).Any(t => DerivesFrom(t, type) || (t.TypeKind == TypeKind.Class && CanBe(t, type)));

        /// <summary>Whether values of the types, which C# itself doesn't relate, can be the same object or parts of the same one.</summary>
        public bool MayBePartsOfOneObject(ITypeSymbol a, ITypeSymbol b)
        {
            if (!IsClassOrInterface(a) || !IsClassOrInterface(b) || a.IsSameAs(b) || DerivesFrom(a, b) || DerivesFrom(b, a))
            {
                return false;
            }

            return WithSubclasses(a).Any(t => t.TypeKind == TypeKind.Class && (CanBe(t, b) || ReachedClasses(t).Any(r => DerivesFrom(b, r))));

            static bool IsClassOrInterface(ITypeSymbol type) =>
                type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Interface, SpecialType: not (SpecialType.System_Object or SpecialType.System_String) };

            // A Vehicle that is a Car may be the one in an AmphibiousCar, and so may a PoliceCar.
            IEnumerable<INamedTypeSymbol> WithSubclasses(ITypeSymbol type)
            {
                for (ITypeSymbol? t = type; t is { SpecialType: not SpecialType.System_Object }; t = t.BaseType)
                {
                    foreach (INamedTypeSymbol inheritor in ReachedBy(t))
                    {
                        yield return inheritor;
                    }
                }
            }
        }

        private List<INamedTypeSymbol> ReachedBy(ITypeSymbol type) =>
            _reachedBy.TryGetValue(type.WithoutNullable.OriginalDefinition, out List<INamedTypeSymbol>? types) ? types : [];

        public bool IsMultipleInheritance(ITypeSymbol type) => DeclaredBases.OfHierarchy(type.WithoutNullable).Any();

        /// <summary>Every type an instance of <paramref name="type"/> passes a type test for.</summary>
        public HashSet<ITypeSymbol> Reach(ITypeSymbol type) => _reach.GetOrAdd(type.WithoutNullable, DeclaredBases.AllTypesOf);

        /// <summary>The classes among them, without <c>object</c>, <c>ValueType</c> and the like.</summary>
        public IEnumerable<ITypeSymbol> ReachedClasses(ITypeSymbol type) =>
            Reach(type).Where(r => r is { TypeKind: TypeKind.Class, SpecialType: SpecialType.None });

        public bool CanBe(ITypeSymbol source, ITypeSymbol tested)
        {
            if (CanBeAnything(tested))
            {
                return true;
            }

            tested = tested.WithoutNullable;
            HashSet<ITypeSymbol> reach = Reach(source);

            // A generic type is found as its definition ('Labeled<T> : List<T>, Label'), whose ICollection<T> may be
            // the ICollection<int> tested for.
            return reach.Contains(tested)
                || (tested is INamedTypeSymbol { IsGenericType: true } generic
                    && reach.Any(r => r is INamedTypeSymbol { IsGenericType: true } open
                        && open.OriginalDefinition.IsSameAs(generic.OriginalDefinition)
                        && open.MentionsTypeParameter));
        }

        private static bool CanBeAnything(ITypeSymbol tested) => tested is ITypeParameterSymbol || tested.TypeKind == TypeKind.Error;

        /// <summary>
        /// Whether the compiler would look for the tested type in a base that is only a copy. It tests a union for a
        /// type through the case type nearest to it: <c>PoliceCar</c> through <c>Car</c>. The Car of a class leads back
        /// to the object, which finds the other base that is a PoliceCar; the Car of a struct leads nowhere.
        /// </summary>
        public bool IsHiddenByCopy(ITypeSymbol input, ITypeSymbol tested) =>
            input.WithoutNullable.IsValueType
            && tested.TypeKind == TypeKind.Class
            && IsMultipleInheritance(input)
            && CanBe(input, tested)
            && ReachedClasses(input).Any(r => DerivesFrom(tested, r));

        /// <summary>True when one multiple-inheritance type that the input can hold passes at least two of the tests.</summary>
        public bool CanCorrelate(ITypeSymbol input, IReadOnlyCollection<ITypeSymbol> tested)
        {
            if (tested.Any(t => IsHiddenByCopy(input, t)))
            {
                return true;
            }

            if (tested.Count < 2)
            {
                return false;
            }

            // Only the types that one of the tests finds.
            List<ITypeSymbol> known = tested.Where(t => !CanBeAnything(t)).ToList();
            IEnumerable<INamedTypeSymbol> types = tested.Count - known.Count >= 2 ? Types : known.SelectMany(ReachedBy);
            return IsMultipleInheritance(input)
                // The type itself, one derived from it, or one that embeds it (its value leads there).
                ? types.Any(type => (type.IsSameAs(input.WithoutNullable) || (type.TypeKind == TypeKind.Class && CanBe(type, input))) && tested.Count(t => CanBe(type, t)) >= 2)
                : types.Any(type => tested.Count(t => CanBe(type, t)) >= 2);
        }

        private static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns)
        {
            foreach (INamespaceOrTypeSymbol member in ns.GetMembers())
            {
                IEnumerable<INamedTypeSymbol> types = member switch
                {
                    INamespaceSymbol child => AllTypes(child),
                    INamedTypeSymbol type => Nested(type),
                    _ => [],
                };

                foreach (INamedTypeSymbol type in types)
                {
                    yield return type;
                }
            }

            static IEnumerable<INamedTypeSymbol> Nested(INamedTypeSymbol type) =>
                new[] { type }.Concat(type.GetTypeMembers().SelectMany(Nested));
        }
    }
}
