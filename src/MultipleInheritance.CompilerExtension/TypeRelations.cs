using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;

namespace MultipleInheritance.CompilerExtension;

/// <summary>Which class types multiple inheritance relates, on the public symbol model.</summary>
internal static class TypeRelations
{
    private const string RuntimeAssemblyName = "MultipleInheritance";

    private static readonly ConditionalWeakTable<Compilation, Inheritors> InheritorsByCompilation = new();
    private static readonly ConditionalWeakTable<IAssemblySymbol, Inheritors> InheritorsByAssembly = new();
    private static readonly ConditionalWeakTable<INamedTypeSymbol, List<INamedTypeSymbol>> BasesByType = new();

    /// <summary>
    /// Whether a value of type <paramref name="source"/> can, through multiple inheritance, also be a
    /// <paramref name="target"/> (and C# itself says it never can). <paramref name="sameObject"/>: the value
    /// is the object a pattern started from, only narrowed to <paramref name="source"/> by <c>and</c>.
    /// </summary>
    public static bool Related(INamedTypeSymbol source, INamedTypeSymbol target, Compilation? compilation, bool sameObject = false)
    {
        if (source.TypeKind == TypeKind.Interface || target.TypeKind == TypeKind.Interface)
        {
            return RelatedToInterface(source, target, compilation, sameObject);
        }

        // Derived to base: 'amphibian as Boat'.
        if (Bases(source).Any(b => Relates(target, b)))
        {
            return true;
        }

        // Base to derived: 'boat as AmphibiousCar', 'car is AmphibiousCar a'. A struct that inherits is
        // copied into whatever holds it, so it is never found that way.
        if (!target.IsValueType && Bases(target).Any(b => Relates(source, b)))
        {
            return true;
        }

        // Base to another base of the same object: 'amphibian is Car and Boat' (after 'Car' the value is a Car).
        // The real base class counts too: in 'class AmphibiousCar : Car, Boat', a Car may also be a Boat.
        foreach (INamedTypeSymbol type in InheritorsIn(compilation, source, target).SelectMany(i => i.RelatedToBoth(source, target)).Where(t => Holds(t, sameObject)))
        {
            List<INamedTypeSymbol> bases = WithRealBases(type);
            if (bases.Any(b => Relates(source, b)) && bases.Any(b => Relates(target, b)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// An interface and a struct (or sealed class) that doesn't implement it: C# says no value can be both.
    /// The object that embeds them can: <c>amphibian is Engine e and IAmphibious a</c> (after <c>Engine</c> the value
    /// is an Engine), <c>amphibious is Engine e</c> (the IAmphibious may be an AmphibiousCar).
    /// </summary>
    private static bool RelatedToInterface(INamedTypeSymbol source, INamedTypeSymbol target, Compilation? compilation, bool sameObject)
    {
        INamedTypeSymbol @interface = source.TypeKind == TypeKind.Interface ? source : target;
        INamedTypeSymbol other = source.TypeKind == TypeKind.Interface ? target : source;
        return InheritorsIn(compilation, source, target).SelectMany(i => i.RelatedTo(other)).Any(type =>
        {
            // An interface value can be the boxed struct itself: 'swimmer is Engine', of a struct that implements ISwimmer.
            bool boxed = source.TypeKind == TypeKind.Interface && type.AllInterfaces.Any(i => MayBeSame(i, source));
            if (!Holds(type, sameObject) && !boxed)
            {
                return false;
            }

            List<INamedTypeSymbol> bases = WithRealBases(type);
            return (Relates(other, type) || bases.Any(b => Relates(other, b)))
                && (MayImplement(type, @interface) || bases.Any(b => MayImplement(b, @interface)));
        });
    }

    /// <summary>Whether a <paramref name="source"/> embeds a <paramref name="target"/> class, or a class derived from it: exactly this type, not one that only may be it.</summary>
    public static bool Embeds(INamedTypeSymbol source, INamedTypeSymbol target) =>
        source.TypeKind == TypeKind.Class && target is { TypeKind: TypeKind.Class, SpecialType: not SpecialType.System_Object }
        && Bases(source).Any(b => b.TypeKind == TypeKind.Class && b.SelfAndBaseTypes.Any(t => t.IsSameAs(target)));

    /// <summary>
    /// Whether the type, or the class that a type parameter is constrained to, is a <paramref name="target"/> only because it embeds
    /// one: in C# itself, it isn't derived from it.
    /// </summary>
    public static bool OnlyEmbeds(ITypeSymbol source, INamedTypeSymbol target) =>
        ClassOf(source) is { } type && Embeds(type, target) && !type.SelfAndBaseTypes.Any(t => t.IsSameAs(target));

    /// <summary>Whether the type, or a real base class of it, embeds anything.</summary>
    public static bool HasBases(INamedTypeSymbol type) => Bases(type).Count > 0;

    /// <summary>Whether both types are records with a common base record, which at least one of them embeds.</summary>
    public static bool ShareRecord(INamedTypeSymbol a, INamedTypeSymbol b)
    {
        return a.IsRecord && b.IsRecord && (HasBases(a) || HasBases(b)) && Records(a).Any(x => Records(b).Any(y => x.IsSameAs(y)));

        static IEnumerable<INamedTypeSymbol> Records(INamedTypeSymbol type) =>
            Bases(type).Prepend(type).SelectMany(t => t.SelfAndBaseTypes).Where(t => t is { IsRecord: true, TypeKind: TypeKind.Class });
    }

    /// <summary>
    /// The one embedded base (or ancestor of one) that is a <paramref name="definition"/>: <c>Crate&lt;int&gt;</c> for
    /// <c>Crate&lt;T&gt;</c>. Null if there is none or, as with interfaces in C#, more than one.
    /// </summary>
    public static INamedTypeSymbol? OnlyBase(ITypeSymbol source, INamedTypeSymbol definition)
    {
        if (ClassOf(source) is not { } type)
        {
            return null;
        }

        INamedTypeSymbol[] found = Bases(type)
            .SelectMany(b => b.SelfAndBaseTypes)
            .Where(b => b.OriginalDefinition.IsSameAs(definition.OriginalDefinition))
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .ToArray();
        return found.Length == 1 ? found[0] : null;
    }

    /// <summary>The type itself, or the class that a type parameter is constrained to.</summary>
    public static INamedTypeSymbol? ClassOf(ITypeSymbol type) => type is ITypeParameterSymbol parameter
        ? parameter.ConstraintTypes.Select(ClassOf).FirstOrDefault(c => c?.TypeKind == TypeKind.Class)
        : type as INamedTypeSymbol;

    /// <summary>
    /// Whether a <paramref name="source"/> is a <paramref name="target"/> once a type argument also counts as its embedded
    /// bases: <c>List&lt;AmphibiousCar&gt;</c> as <c>IEnumerable&lt;Boat&gt;</c>, <c>Action&lt;Boat&gt;</c> as
    /// <c>Action&lt;AmphibiousCar&gt;</c>. Only for delegates and <see cref="GenericViews"/>, which the runtime can convert.
    /// </summary>
    public static bool HasView(ITypeSymbol source, INamedTypeSymbol target)
    {
        if (!target.IsGenericType
            || !(target.TypeKind == TypeKind.Delegate
                || target.TypeKind == TypeKind.Interface && GenericViews.Includes(target.Name) && target.ContainingNamespace.ToDisplayString() == GenericViews.Namespace))
        {
            return false;
        }

        IEnumerable<INamedTypeSymbol> candidates = source is INamedTypeSymbol type ? source.AllInterfaces.Prepend(type) : source.AllInterfaces;
        return candidates.Where(c => c.OriginalDefinition.IsSameAs(target.OriginalDefinition)).Any(candidate =>
        {
            bool embeds = false;
            for (int i = 0; i < target.TypeArguments.Length; i++)
            {
                ITypeSymbol from = candidate.TypeArguments[i], to = target.TypeArguments[i];
                if (from.IsSameAs(to))
                {
                    continue;
                }

                switch (target.TypeParameters[i].Variance)
                {
                    case VarianceKind.None:
                        return false;
                    case VarianceKind.In:
                        (from, to) = (to, from);
                        break;
                }

                if (to is INamedTypeSymbol named && (ClassOf(from) is { } @class && Embeds(@class, named) || HasView(from, named)))
                {
                    embeds = true;
                }
                else if (!IsReferenceTo(from, to))
                {
                    return false;
                }
            }

            return embeds;
        });
    }

    /// <summary>The conversions that variance allows in C# itself.</summary>
    private static bool IsReferenceTo(ITypeSymbol from, ITypeSymbol to) =>
        from.IsReferenceType && to.IsReferenceType
        && (to.SpecialType == SpecialType.System_Object || from.BaseTypes.Concat(from.AllInterfaces).Any(t => t.IsSameAs(to)));

    /// <summary>Derived to base only: whether a <paramref name="source"/> has a base that is a <paramref name="target"/>, or may be one.</summary>
    public static bool Inherits(INamedTypeSymbol source, INamedTypeSymbol target) =>
        Bases(source).Any(b => target.TypeKind == TypeKind.Interface ? MayImplement(b, target) : Relates(target, b));

    /// <summary>Base to derived: whether an object of class <paramref name="target"/> may embed the <paramref name="source"/>.</summary>
    public static bool IsDowncast(INamedTypeSymbol source, INamedTypeSymbol target) =>
        source.TypeKind == TypeKind.Class && target.TypeKind == TypeKind.Class && Bases(target).Any(b => Relates(source, b));

    /// <summary>
    /// Whether a value of one base may also be another base of <paramref name="type"/>. A class links its bases back
    /// to itself. A struct target links nothing (it is copied wherever it goes): its bases meet only in one 'and'
    /// pattern on the same boxed value, <c>o is Point { X: 4 } and Color { R: 255 }</c>.
    /// </summary>
    private static bool Holds(INamedTypeSymbol type, bool sameObject) => !type.IsValueType || sameObject;

    /// <summary>The embedded bases of <paramref name="type"/>, and its real base classes (not <c>object</c> or a struct's <c>ValueType</c>).</summary>
    private static List<INamedTypeSymbol> WithRealBases(INamedTypeSymbol type) => [.. Bases(type), .. type.BaseTypes.ExceptRootTypes];

    /// <summary>Whether a <paramref name="type"/> can implement the interface: it does, or (a class that isn't sealed) a subclass may.</summary>
    private static bool MayImplement(INamedTypeSymbol type, INamedTypeSymbol @interface) =>
        type.AllInterfaces.Any(i => MayBeSame(i, @interface))
        || type is { TypeKind: TypeKind.Class, IsSealed: false };

    /// <summary>The same type, a subclass (it may be the instance passed in as the base) or an ancestor.</summary>
    private static bool Relates(INamedTypeSymbol type, INamedTypeSymbol baseType) =>
        MayBeSame(type, baseType) || DerivesFrom(type, baseType) || DerivesFrom(baseType, type);

    /// <summary>
    /// The same type, or two constructions of one generic type of which either has type parameters: the scan finds
    /// <c>Crate&lt;T&gt; : Car, Stack&lt;T&gt;</c>, whose <c>Stack&lt;T&gt;</c> may be the <c>Stack&lt;int&gt;</c> tested for.
    /// </summary>
    private static bool MayBeSame(INamedTypeSymbol a, INamedTypeSymbol b) =>
        a.IsSameAs(b)
        || (a.IsGenericType && b.IsGenericType
            && a.OriginalDefinition.IsSameAs(b.OriginalDefinition)
            && (a.MentionsTypeParameter || b.MentionsTypeParameter));

    private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol ancestor) =>
        type.BaseTypes.Any(t => t.OriginalDefinition.IsSameAs(ancestor.OriginalDefinition));

    /// <summary>Everything <paramref name="type"/> (or a real base class of it) inherits with <c>[Inherits&lt;T&gt;]</c>, bases of bases included.</summary>
    /// <remarks>Remembered: the compiler asks often, and the symbols of a compilation don't change.</remarks>
    private static IReadOnlyList<INamedTypeSymbol> Bases(INamedTypeSymbol type) => BasesByType.GetValue(type, FindBases);

    private static List<INamedTypeSymbol> FindBases(INamedTypeSymbol type)
    {
        var bases = new List<INamedTypeSymbol>();
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var pending = new Queue<INamedTypeSymbol>();
        pending.Enqueue(type);
        while (pending.Count > 0)
        {
            for (INamedTypeSymbol? current = pending.Dequeue(); current is not null; current = current.BaseType)
            {
                foreach (INamedTypeSymbol declared in DeclaredBases.Of(current))
                {
                    if (seen.Add(declared))
                    {
                        bases.Add(declared);
                        pending.Enqueue(declared);
                    }
                }
            }
        }

        return bases;
    }

    /// <summary>
    /// The types that use multiple inheritance and could hold both types: those of the compilation and of
    /// the assemblies it references that use the runtime (or, without a compilation, of the types' own assemblies).
    /// </summary>
    private static IEnumerable<Inheritors> InheritorsIn(Compilation? compilation, INamedTypeSymbol source, INamedTypeSymbol target)
    {
        if (compilation is not null)
        {
            return
            [
                InheritorsByCompilation.GetValue(compilation, c => new Inheritors(
                    c.SourceModule.ReferencedAssemblySymbols
                        .Where(a => a.Modules.Any(m => m.ReferencedAssemblies.Any(r => r.Name == RuntimeAssemblyName)))
                        .Prepend(c.Assembly)
                        .SelectMany(Scan))),
            ];
        }

        return new[] { source.ContainingAssembly, target.ContainingAssembly }
            .Where(a => a is not null)
            .Distinct<IAssemblySymbol>(SymbolEqualityComparer.Default)
            .Select(a => InheritorsByAssembly.GetValue(a, x => new Inheritors(Scan(x))));
    }

    /// <summary>
    /// The types that use multiple inheritance, by what they inherit from. The compiler asks about many pairs of types:
    /// looking at every type for each of them would take minutes in a large project.
    /// </summary>
    private sealed class Inheritors
    {
        private static readonly List<INamedTypeSymbol> None = [];

        /// <summary>By the type itself and each of its bases.</summary>
        private readonly Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> _byBase = [with(SymbolEqualityComparer.Default)];

        /// <summary>By the ancestors of those.</summary>
        private readonly Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> _byAncestor = [with(SymbolEqualityComparer.Default)];

        public Inheritors(IEnumerable<INamedTypeSymbol> types)
        {
            foreach (INamedTypeSymbol type in types)
            {
                foreach (INamedTypeSymbol baseType in WithRealBases(type).Prepend(type))
                {
                    Add(_byBase, baseType, type);
                    foreach (INamedTypeSymbol ancestor in baseType.BaseTypes)
                    {
                        Add(_byAncestor, ancestor, type);
                    }
                }
            }
        }

        /// <summary>All types that are, or have a base that is, in one hierarchy with the <paramref name="type"/>. The type arguments can still differ.</summary>
        public IEnumerable<INamedTypeSymbol> RelatedTo(INamedTypeSymbol type) => Lists(type).SelectMany(l => l);

        /// <summary>All types related to both, and some that are related to one only.</summary>
        public IEnumerable<INamedTypeSymbol> RelatedToBoth(INamedTypeSymbol a, INamedTypeSymbol b)
        {
            List<List<INamedTypeSymbol>> first = Lists(a), second = Lists(b);
            return (first.Sum(l => l.Count) <= second.Sum(l => l.Count) ? first : second).SelectMany(l => l);
        }

        private List<List<INamedTypeSymbol>> Lists(INamedTypeSymbol type)
        {
            var lists = new List<List<INamedTypeSymbol>> { Get(_byAncestor, type) };
            foreach (INamedTypeSymbol current in type.SelfAndBaseTypes)
            {
                lists.Add(Get(_byBase, current));
            }

            return lists;
        }

        private static void Add(Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> index, INamedTypeSymbol key, INamedTypeSymbol type)
        {
            if (!index.TryGetValue(key.OriginalDefinition, out List<INamedTypeSymbol>? types))
            {
                index.Add(key.OriginalDefinition, types = []);
            }

            if (types.Count == 0 || !ReferenceEquals(types[types.Count - 1], type))
            {
                types.Add(type);
            }
        }

        private static List<INamedTypeSymbol> Get(Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> index, INamedTypeSymbol key) =>
            index.TryGetValue(key.OriginalDefinition, out List<INamedTypeSymbol>? types) ? types : None;
    }

    private static IEnumerable<INamedTypeSymbol> Scan(IAssemblySymbol assembly)
    {
        var stack = new Stack<INamespaceOrTypeSymbol>();
        stack.Push(assembly.GlobalNamespace);
        while (stack.Count > 0)
        {
            INamespaceOrTypeSymbol current = stack.Pop();
            if (current is INamespaceSymbol ns)
            {
                foreach (INamespaceOrTypeSymbol member in ns.GetMembers())
                {
                    stack.Push(member);
                }
            }
            else if (current is INamedTypeSymbol type)
            {
                if (type.TypeKind is TypeKind.Class or TypeKind.Struct && DeclaredBases.Of(type).Any())
                {
                    yield return type;
                }

                foreach (INamedTypeSymbol nested in type.GetTypeMembers())
                {
                    stack.Push(nested);
                }
            }
        }
    }
}
