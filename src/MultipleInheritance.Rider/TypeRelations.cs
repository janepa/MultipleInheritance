using System.Collections.Generic;
using System.Linq;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.Caches;
using JetBrains.ReSharper.Psi.Modules;
using JetBrains.ReSharper.Psi.Resolve;
using JetBrains.ReSharper.Psi.Util;

namespace MultipleInheritance.Rider;

/// <summary>
/// Which types multiple inheritance relates: the rules of <c>TypeRelations</c> in MultipleInheritance.CompilerExtension,
/// on Rider's symbol model. Keep the two in step.
/// </summary>
internal static class TypeRelations
{
    /// <summary>
    /// Whether a value of type <paramref name="source"/> can also be a <paramref name="target"/> although C# says it never
    /// can. <paramref name="sameObject"/>: the value is the object a pattern started from, only narrowed to
    /// <paramref name="source"/> by <c>and</c>.
    /// </summary>
    public static bool OnlyRelatedByMultipleInheritance(IType? source, IType? target, IPsiModule module, bool sameObject)
    {
        if (AsClassStructOrInterface(source) is not { } from || AsClassStructOrInterface(target) is not { } to
            || from.Element is IInterface && to.Element is IInterface
            || RelatedInCSharp(from, to)
            || !Package.IsUsedBy(module))
        {
            return false;
        }

        // A struct is a copy, with nothing to go back to: only its own bases.
        if (from.Element is IStruct && !sameObject)
        {
            return EmbeddedBases(from).Any(b => to.Element is IInterface ? MayImplement(b.Element, to.Element) : SameHierarchy(to, b));
        }

        if (from.Element is IInterface || to.Element is IInterface)
        {
            (Node type, Node @interface) = from.Element is IInterface ? (to, from) : (from, to);
            return Inheritors(module).Any(owner =>
            {
                // An interface value can be the boxed struct itself: 'swimmer is Engine', of a struct that implements ISwimmer.
                if (!Holds(owner, sameObject) && !(from.Element is IInterface && owner.Element.IsDescendantOf(from.Element)))
                {
                    return false;
                }

                List<Node> all = AllBases(owner);
                return all.Prepend(owner).Any(b => SameHierarchy(type, b)) && all.Prepend(owner).Any(b => MayImplement(b.Element, @interface.Element));
            });
        }

        // Derived to base ('amphibian as Boat'), and base to derived ('boat as AmphibiousCar'): not to a struct, which is
        // copied into whatever holds it.
        if (EmbeddedBases(from).Any(b => SameHierarchy(to, b)) || to.Element is IClass && EmbeddedBases(to).Any(b => SameHierarchy(from, b)))
        {
            return true;
        }

        // Base to another base of the same object ('amphibian is Car and Boat').
        return Inheritors(module).Where(owner => Holds(owner, sameObject)).Select(AllBases)
            .Any(all => all.Any(b => SameHierarchy(from, b)) && all.Any(b => SameHierarchy(to, b)));
    }

    /// <summary>Whether a cast that C# doesn't allow can succeed: between classes, or a class and an interface.</summary>
    public static bool CanCast(IType? source, IType? target, IPsiModule module) =>
        (source as IDeclaredType)?.GetTypeElement() is IClass or IInterface && (target as IDeclaredType)?.GetTypeElement() is IClass or IInterface
        && OnlyRelatedByMultipleInheritance(source, target, module, sameObject: false);

    /// <summary>Whether <paramref name="target"/> is an embedded base of <paramref name="type"/>, or an ancestor of one: a class or struct the generated code converts to.</summary>
    public static bool HasBase(IType? type, IType? target, IPsiModule module) =>
        (type as IDeclaredType)?.GetTypeElement() is IClass or IStruct
        && AsClassStructOrInterface(type) is { } from && AsClassStructOrInterface(target) is { Element: IClass or IStruct } to
        && !to.Element.IsObjectClass()
        && Package.IsUsedBy(module)
        && EmbeddedBases(from).Any(b => Same(b, to) || b.Element is IClass && b.Element.IsDescendantOf(to.Element));

    /// <summary>
    /// Whether <paramref name="source"/>, or the class that a type parameter is constrained to, has <paramref name="target"/>
    /// as an embedded base (or ancestor of one), and not as a real one.
    /// </summary>
    public static bool OnlyEmbeds(IType? source, IType? target) =>
        ClassOf(source) is { Element: IClass } from && AsClassStructOrInterface(target) is { Element: IClass } to
        && !to.Element.IsObjectClass() && !from.Element.IsDescendantOf(to.Element)
        && EmbeddedBases(from).Any(b => b.Element is IClass && (Same(b, to) || SuperTypes(b.Type).Any(t => TypeEqualityComparer.Default.Equals(t, to.Type))));

    /// <summary>
    /// The one embedded base (or ancestor of one) that is a <paramref name="definition"/>: <c>Crate&lt;int&gt;</c> for
    /// <c>Crate&lt;T&gt;</c>. Null if there is none or, as with interfaces in C#, more than one.
    /// </summary>
    public static IDeclaredType? OnlyBase(IType? source, ITypeElement definition)
    {
        if (ClassOf(source) is not { } from || from.Element.IsDescendantOf(definition))
        {
            return null;
        }

        IDeclaredType[] found = EmbeddedBases(from)
            .SelectMany(b => SuperTypes(b.Type).Prepend(b.Type))
            .Where(t => Equals(t.GetTypeElement(), definition))
            .Distinct(t => t, TypeEqualityComparer.Default)
            .ToArray();
        return found.Length == 1 ? found[0] : null;
    }

    private static IEnumerable<IDeclaredType> SuperTypes(IDeclaredType type) => type.GetAllSuperTypes().Where(t => t.GetTypeElement() is IClass);

    /// <summary>The type itself, or the class that a type parameter is constrained to.</summary>
    private static Node? ClassOf(IType? type) => (type as IDeclaredType)?.GetTypeElement() is ITypeParameter parameter
        ? parameter.TypeConstraints.Select(ClassOf).FirstOrDefault(c => c?.Element is IClass)
        : AsClassStructOrInterface(type);

    /// <summary>
    /// Whether a <paramref name="source"/> is a <paramref name="target"/> once a type argument also counts as its embedded
    /// bases: <c>List&lt;AmphibiousCar&gt;</c> as <c>IEnumerable&lt;Boat&gt;</c>, <c>Action&lt;Boat&gt;</c> as
    /// <c>Action&lt;AmphibiousCar&gt;</c>. Only for delegates and <see cref="GenericViews"/>, which the runtime can convert.
    /// </summary>
    public static bool HasView(IType? source, IType? target, ITypeConversionRule rule)
    {
        if ((target as IDeclaredType)?.GetTypeElement() is not { TypeParameters: { Count: > 0 } parameters } definition
            || !(definition is IDelegate
                || definition is IInterface && GenericViews.Includes(definition.ShortName) && definition.GetContainingNamespace().QualifiedName == GenericViews.Namespace))
        {
            return false;
        }

        ISubstitution to = ((IDeclaredType)target).GetSubstitution();
        // An array implements the interfaces of its element type.
        if (source is IArrayType { Rank: 1 } array)
        {
            return definition is IInterface && definition.ShortName is "IEnumerable" or "IReadOnlyCollection" or "IReadOnlyList"
                && IsBaseOrView(array.ElementType, to[parameters[0]], rule);
        }

        return source is IDeclaredType type && type.GetAllSuperTypes().Prepend(type).Where(t => Equals(t.GetTypeElement(), definition)).Any(candidate =>
        {
            ISubstitution from = candidate.GetSubstitution();
            bool embeds = false;
            foreach (ITypeParameter parameter in parameters)
            {
                (IType less, IType more) = parameter.Variance == TypeParameterVariance.IN ? (to[parameter], from[parameter]) : (from[parameter], to[parameter]);
                if (TypeEqualityComparer.Default.Equals(less, more))
                {
                    continue;
                }

                if (parameter.Variance == TypeParameterVariance.INVARIANT)
                {
                    return false;
                }

                if (IsBaseOrView(less, more, rule))
                {
                    embeds = true;
                }
                else if (!(less.IsReferenceType() && more.IsReferenceType() && (more.IsObject() || less.IsSubtypeOf(more, rule))))
                {
                    return false;
                }
            }

            return embeds;
        });
    }

    private static bool IsBaseOrView(IType from, IType to, ITypeConversionRule rule) => OnlyEmbeds(from, to) || HasView(from, to, rule);

    /// <summary>The types for which <see cref="HasBase"/> holds.</summary>
    public static IEnumerable<IType> EmbeddedBasesAndAncestors(IType type, IPsiModule module)
    {
        if ((type as IDeclaredType)?.GetTypeElement() is not (IClass or IStruct) || AsClassStructOrInterface(type) is not { } from || !Package.IsUsedBy(module))
        {
            return [];
        }

        return EmbeddedBases(from).SelectMany(b => b.Type.GetAllSuperTypes().Prepend(b.Type)
            .Where(t => Equals(t, b.Type) || t.GetTypeElement() is IClass ancestor && !ancestor.IsObjectClass()));
    }

    /// <summary>Whether <paramref name="type"/> itself embeds classes or structs.</summary>
    public static bool HasSeveralBases(ITypeElement type) => DeclaredBases(type).Any();

    /// <summary>The classes that <paramref name="type"/> itself embeds.</summary>
    public static IEnumerable<IDeclaredType> EmbeddedClasses(ITypeElement type) =>
        DeclaredBases(type).OfType<IDeclaredType>().Where(b => b.GetTypeElement() is IClass);

    /// <summary>
    /// Whether a type that the project can see is both, counting all its bases. C# allows a test for an interface in any
    /// case, but Rider warns about it when it finds no such type.
    /// </summary>
    public static bool AnyTypeHasBoth(IType? source, IType? target, IPsiModule module)
    {
        // A type parameter can be any type that meets its constraints.
        if ((source as IDeclaredType)?.GetTypeElement() is ITypeParameter sourceParameter)
        {
            return Package.IsUsedBy(module) && sourceParameter.TypeConstraints.All(c => AnyTypeHasBoth(c, target, module));
        }

        if ((target as IDeclaredType)?.GetTypeElement() is ITypeParameter targetParameter)
        {
            return Package.IsUsedBy(module) && targetParameter.TypeConstraints.All(c => AnyTypeHasBoth(source, c, module));
        }

        return AsClassStructOrInterface(source) is { } from && AsClassStructOrInterface(target) is { } to && Package.IsUsedBy(module)
            && Inheritors(module).Any(owner =>
            {
                List<Node> all = [owner, .. AllBases(owner)];
                return all.Any(b => Is(b, from)) && all.Any(b => Is(b, to));
            });
    }

    /// <summary>Whether the conversion goes from a base class to a type that has it among several bases, and so can fail.</summary>
    public static bool CastCanFail(IType? source, IType? target, IPsiModule module) =>
        AsClassStructOrInterface(source) is { Element: IClass } from && AsClassStructOrInterface(target) is { } to && !Same(from, to)
        && Package.IsUsedBy(module)
        && EmbeddedBases(to).Any(b => Is(b, from));

    /// <summary>Whether an object of class <paramref name="target"/> may embed the <paramref name="source"/>: an object of a base class of it, or of a subclass of that.</summary>
    public static bool IsDowncast(IType? source, IType? target, IPsiModule module) =>
        AsClassStructOrInterface(source) is { Element: IClass } from && AsClassStructOrInterface(target) is { Element: IClass } to
        && Package.IsUsedBy(module)
        && EmbeddedBases(to).Any(b => SameHierarchy(from, b));

    /// <summary>Whether every instance of <paramref name="type"/>, which has several bases, passes a type test for <paramref name="tested"/>.</summary>
    public static bool Always(IType? type, IType? tested)
    {
        if (AsClassStructOrInterface(type) is not { } from || AsClassStructOrInterface(tested) is not { } to)
        {
            return false;
        }

        List<Node> embedded = EmbeddedBases(from);
        return embedded.Count > 0 && embedded.Prepend(from).Any(b => Is(b, to));
    }

    /// <summary>Whether <paramref name="tested"/> is <paramref name="type"/> or one of its real ancestors.</summary>
    public static bool IsSameOrAncestor(IType? tested, IType? type) =>
        AsClassStructOrInterface(tested) is { } to && AsClassStructOrInterface(type) is { } from && Is(from, to);

    private readonly record struct Node(ITypeElement Element, IDeclaredType Type);

    private static Node? AsClassStructOrInterface(IType? type)
    {
        IType? unwrapped = type is null ? null : type.IsNullable() ? type.GetNullableUnderlyingType() : type;
        return unwrapped is IDeclaredType declared && declared.GetTypeElement() is (IClass or IStruct or IInterface) and { } element ? new Node(element, declared) : null;
    }

    private static bool RelatedInCSharp(Node a, Node b) =>
        SameHierarchy(a, b)
        || a.Element is IInterface && MayImplement(b.Element, a.Element)
        || b.Element is IInterface && MayImplement(a.Element, b.Element);

    /// <summary>Only a class links its bases back to itself. The bases of a struct meet only in one 'and' pattern on the same boxed value.</summary>
    private static bool Holds(Node owner, bool sameObject) => owner.Element is IClass || sameObject;

    private static bool MayImplement(ITypeElement type, ITypeElement @interface) => type.IsDescendantOf(@interface) || type is IClass { IsSealed: false };

    /// <summary>
    /// The same type, or two constructions of one generic type of which either has type parameters: the search finds
    /// <c>Crate&lt;T&gt; : Car, Stack&lt;T&gt;</c>, whose <c>Stack&lt;T&gt;</c> may be the <c>Stack&lt;int&gt;</c> tested for.
    /// </summary>
    private static bool Same(Node a, Node b) =>
        TypeEqualityComparer.Default.Equals(a.Type, b.Type)
        || Equals(a.Element, b.Element) && (MentionsTypeParameter(a.Type) || MentionsTypeParameter(b.Type));

    private static bool MentionsTypeParameter(IType type) => type switch
    {
        IArrayType array => MentionsTypeParameter(array.ElementType),
        IDeclaredType declared => declared.GetTypeElement() is ITypeParameter
            || declared.GetSubstitution() is var substitution && substitution.Domain.Any(p => substitution[p] is { } argument && MentionsTypeParameter(argument)),
        _ => false,
    };

    /// <summary>The same type, a subclass, or an implementation of the interface.</summary>
    private static bool Is(Node type, Node ancestor) => Same(type, ancestor) || type.Element.IsDescendantOf(ancestor.Element);

    /// <summary>The same type, a subclass or an ancestor.</summary>
    private static bool SameHierarchy(Node a, Node b) =>
        Same(a, b) || !Equals(a.Element, b.Element) && a.Element is IClass && b.Element is IClass && !a.Element.IsObjectClass() && !b.Element.IsObjectClass()
        && (a.Element.IsDescendantOf(b.Element) || b.Element.IsDescendantOf(a.Element));

    /// <summary>The embedded bases, and the real base classes except <c>object</c>.</summary>
    private static List<Node> AllBases(Node type)
    {
        List<Node> bases = EmbeddedBases(type);
        for (IClass? ancestor = (type.Element as IClass)?.GetSuperClass(); ancestor is not null && !ancestor.IsObjectClass(); ancestor = ancestor.GetSuperClass())
        {
            bases.Add(new Node(ancestor, TypeFactory.CreateType(ancestor)));
        }

        return bases;
    }

    /// <summary>
    /// What <paramref name="type"/>, or a real base class of it, inherits with <c>[Inherits&lt;T&gt;]</c>, bases of bases
    /// included. The generator adds the attribute for the bases in a base list too, and lists those that mention a type
    /// parameter, which C# doesn't accept there, as the parameters of a method in a nested interface.
    /// </summary>
    private static List<Node> EmbeddedBases(Node type)
    {
        var bases = new List<Node>();
        var pending = new Queue<Node>([type]);
        while (pending.TryDequeue(out Node next))
        {
            for (IDeclaredType? declaring = next.Type; declaring?.GetTypeElement() is { } current;)
            {
                ISubstitution substitution = declaring.GetSubstitution();
                foreach (IType declaredType in DeclaredBases(current))
                {
                    if (AsClassStructOrInterface(substitution[declaredType]) is { } declared && !bases.Any(b => TypeEqualityComparer.Default.Equals(b.Type, declared.Type)))
                    {
                        bases.Add(declared);
                        pending.Enqueue(declared);
                    }
                }

                declaring = (current as IClass)?.GetBaseClassType() is { } superclass ? substitution[superclass] as IDeclaredType : null;
            }
        }

        return bases;
    }

    private static IEnumerable<IType> DeclaredBases(ITypeElement type)
    {
        foreach (IAttributeInstance attribute in type.GetAttributeInstances(Package.InheritsAttribute, AttributesSource.Self))
        {
            IDeclaredType attributeType = attribute.GetAttributeType();
            if (attributeType.GetTypeElement() is { TypeParameters: [var parameter] })
            {
                yield return attributeType.GetSubstitution()[parameter];
            }
        }

        foreach (IParameter parameter in type.NestedTypes.Where(t => t is IInterface && t.ShortName == SharedNames.GenericBasesInterface)
            .SelectMany(t => t.GetMembers()).OfType<IMethod>().SelectMany(m => m.Parameters))
        {
            yield return parameter.Type;
        }
    }

    /// <summary>
    /// The types with several bases that the project can see, and their subclasses. Each implements IMultipleInheritance,
    /// and Rider's index finds the types that name a type in their base list.
    /// </summary>
    /// <remarks>
    /// The compiler extension has an index of its own, because the compiler asks about every type test. The plugin mostly asks
    /// about what Rider already reports as an error or warning, or finds no conversion for, so it can look at all of them.
    /// </remarks>
    private static IEnumerable<Node> Inheritors(IPsiModule module)
    {
        ISymbolScope scope = module.GetPsiServices().Symbols.GetSymbolScope(module, withReferences: true, caseSensitive: true);
        var found = new HashSet<ITypeElement>(scope.GetPossibleInheritors("IMultipleInheritance").Where(t => t is IClass or IStruct));
        var pending = new Queue<ITypeElement>(found);
        while (pending.TryDequeue(out ITypeElement? next))
        {
            yield return new Node(next, TypeFactory.CreateType(next));
            foreach (ITypeElement derived in scope.GetPossibleInheritors(next.ShortName))
            {
                if (next is IClass && derived is IClass && derived.IsDescendantOf(next) && found.Add(derived))
                {
                    pending.Enqueue(derived);
                }
            }
        }
    }
}
