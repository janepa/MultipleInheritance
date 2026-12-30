using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace MultipleInheritance;

/// <summary>
/// An object used as a generic interface or delegate of an embedded base: a <c>List&lt;AmphibiousCar&gt;</c> as an
/// <c>IEnumerable&lt;Boat&gt;</c>, an <c>Action&lt;Boat&gt;</c> as an <c>Action&lt;AmphibiousCar&gt;</c>. .NET allows this between
/// real base classes, because the same reference is both. Here each item is converted when it's read.
/// </summary>
/// <remarks>The interfaces are the ones in src/Shared/GenericViews.cs.</remarks>
internal abstract class GenericView(object source)
{
    /// <summary>What the view was made of. A cast back finds it.</summary>
    public object Source { get; } = source;

    public override bool Equals(object? obj) => ReferenceEquals(Source, obj is GenericView view ? view.Source : obj);

    public override int GetHashCode() => RuntimeHelpers.GetHashCode(Source);

    public override string? ToString() => Source.ToString();

    // The class of the view for each interface. The comparers also need the type that the original compares.
    private static readonly Dictionary<Type, Type> Views = new()
    {
        [typeof(IEnumerable<>)] = typeof(Sequence<>),
        [typeof(IReadOnlyCollection<>)] = typeof(Collection<>),
        [typeof(IReadOnlyList<>)] = typeof(List<>),
        [typeof(IAsyncEnumerable<>)] = typeof(AsyncSequence<>),
        [typeof(IComparer<>)] = typeof(Comparer<,>),
        [typeof(IEqualityComparer<>)] = typeof(EqualityComparer<,>),
    };

    // By the type of the object and the one that is asked for; null where there is no view. Weak: a type can be unloaded.
    private static readonly ConditionalWeakTable<Type, ConcurrentDictionary<Type, Func<object, object>?>> Factories = [];

    // Equal delegates have to give the same object, so that '-=' finds what '+=' added. By the object that the method belongs
    // to, as long as that lives. And back, for a cast to the original type.
    private static readonly ConditionalWeakTable<object, ConcurrentDictionary<(object Original, Type Type), object>> Delegates = [];
    private static readonly ConditionalWeakTable<object, object> Originals = [];

    /// <summary>The <paramref name="value"/> as a <paramref name="type"/>, or null if it can't be one.</summary>
    public static object? Create(object value, Type type)
    {
        if (value is GenericView view)
        {
            return type.IsInstanceOfType(view.Source) ? view.Source : Create(view.Source, type);
        }

        if (value is Delegate && Originals.TryGetValue(value, out object? original))
        {
            return type.IsInstanceOfType(original) ? original : Create(original, type);
        }

        return Factory(value.GetType(), type)?.Invoke(value);
    }

    private static Func<object, object>? Factory(Type from, Type to) =>
        !to.IsGenericType || !IsSupported(to) ? null : Factories.GetValue(from, static _ => new()).GetOrAdd(to, static (to, from) => FindFactory(from, to), from);

    private static bool IsSupported(Type type) =>
        type.IsInterface ? Views.ContainsKey(type.GetGenericTypeDefinition()) : type.IsSubclassOf(typeof(MulticastDelegate));

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "An interface is only trimmed from a type if nothing uses it.")]
    private static Func<object, object>? FindFactory(Type from, Type to)
    {
        Type definition = to.GetGenericTypeDefinition();

        // The items of a 'List<IEnumerable<AmphibiousCar>>' are of an interface, which isn't one of its own interfaces.
        foreach (Type candidate in from.IsSubclassOf(typeof(Delegate)) ? [from] : from.IsInterface ? [from, .. from.GetInterfaces()] : from.GetInterfaces())
        {
            if (candidate.IsGenericType && IsSame(candidate.GetGenericTypeDefinition(), definition) && Converts(definition, candidate, to))
            {
                return Views.TryGetValue(definition, out Type? view)
                    ? Make(view, candidate, to)
                    : value => Delegates.GetValue(((Delegate)value).Target ?? candidate, static _ => new())
                        .GetOrAdd((value, to), static (key, from) => Wrap(key.Original, from, key.Type), candidate);
            }
        }

        return null;
    }

    /// <summary>
    /// Of a delegate <c>Task&lt;in T&gt; where T : Boat</c>, the weaver makes a copy for a <c>T</c> that only embeds a <c>Boat</c>.
    /// </summary>
    private static bool IsSame(Type definition, Type other) =>
        definition == other || !other.IsInterface && definition.Assembly == other.Assembly && Original(definition) == Original(other);

    private static string Original(Type type) => type.FullName!.Replace(SharedNames.CopySuffix, "");

    private static bool Converts(Type definition, Type from, Type to)
    {
        Type[] parameters = definition.GetGenericArguments(), source = from.GetGenericArguments(), target = to.GetGenericArguments();
        for (int i = 0; i < parameters.Length; i++)
        {
            bool converts = source[i] == target[i] || (parameters[i].GenericParameterAttributes & GenericParameterAttributes.VarianceMask) switch
            {
                GenericParameterAttributes.Covariant => IsA(source[i], target[i]),
                GenericParameterAttributes.Contravariant => IsA(target[i], source[i]),
                _ => false,
            };
            if (!converts)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether every <paramref name="type"/> is, embeds or can be viewed as a <paramref name="target"/>. Only for reference types, as in .NET.</summary>
    private static bool IsA(Type type, Type target) =>
        !type.IsValueType && !target.IsValueType
        && (target.IsAssignableFrom(type) || Bases(type).Any(b => IsA(b, target)) || Factory(type, target) is not null);

    /// <summary>What the type and its base classes embed.</summary>
    private static IEnumerable<Type> Bases(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            foreach (Type embedded in EmbeddedBases(current))
            {
                yield return embedded;
            }
        }
    }

    /// <summary>What the type itself embeds. The same as <c>DeclaredBases.Of</c> in src/Shared, which reads it from source code.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Without the interface that lists the generic bases, they are not found: the cast fails, as it does without a view.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "The same.")]
    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "The type arguments are the type's own.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The interface is only read, never called.")]
    internal static IEnumerable<Type> EmbeddedBases(Type type)
    {
        foreach (CustomAttributeData attribute in type.GetCustomAttributesData())
        {
            if (attribute.AttributeType is { IsGenericType: true } inherits && inherits.GetGenericTypeDefinition() == typeof(InheritsAttribute<>))
            {
                yield return inherits.GetGenericArguments()[0];
            }
        }

        // The bases that mention a type parameter.
        if (type.GetNestedType(SharedNames.GenericBasesInterface, BindingFlags.Public | BindingFlags.NonPublic) is { } listed)
        {
            Type closed = type.IsGenericType ? listed.MakeGenericType(type.GetGenericArguments()) : listed;
            foreach (ParameterInfo parameter in closed.GetMethods().SelectMany(m => m.GetParameters()))
            {
                yield return parameter.ParameterType;
            }
        }
    }

    /// <summary>The view class for the type arguments of the interfaces, all of them reference types.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "The view classes have no requirements on their type arguments.")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "The constructors are kept by the attributes below.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "The same.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The type arguments are reference types, which share their code.")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(Sequence<>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(Collection<>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(List<>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(AsyncSequence<>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(Comparer<,>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(EqualityComparer<,>))]
    private static Func<object, object> Make(Type view, Type from, Type to)
    {
        Type source = from.GetGenericArguments()[0], target = to.GetGenericArguments()[0];
        ConstructorInfo constructor = view.MakeGenericType(view.GetGenericArguments().Length == 2 ? [source, target] : [target]).GetConstructors()[0];
        return value => constructor.Invoke([value]);
    }

    // A list of a reference type is a list of objects for .NET, whatever its items are.

    private class Sequence<T>(object source) : GenericView(source), IEnumerable<T>
    {
        public IEnumerator<T> GetEnumerator()
        {
            foreach (object? item in (IEnumerable<object?>)Source)
            {
                yield return InheritanceRuntime.UnboxAny<T>(item);
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private class Collection<T>(object source) : Sequence<T>(source), IReadOnlyCollection<T>
    {
        public int Count => ((IReadOnlyCollection<object?>)Source).Count;
    }

    private sealed class List<T>(object source) : Collection<T>(source), IReadOnlyList<T>
    {
        public T this[int index] => InheritanceRuntime.UnboxAny<T>(((IReadOnlyList<object?>)Source)[index]);
    }

    private sealed class AsyncSequence<T>(object source) : GenericView(source), IAsyncEnumerable<T>
    {
        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            await foreach (object? item in TaskAsyncEnumerableExtensions.WithCancellation((IAsyncEnumerable<object?>)Source, cancellationToken).ConfigureAwait(false))
            {
                yield return InheritanceRuntime.UnboxAny<T>(item);
            }
        }
    }

    private sealed class Comparer<TSource, T>(object source) : GenericView(source), IComparer<T>
    {
        public int Compare(T? x, T? y) =>
            ((IComparer<TSource>)Source).Compare(InheritanceRuntime.UnboxAny<TSource>(x), InheritanceRuntime.UnboxAny<TSource>(y));
    }

    private sealed class EqualityComparer<TSource, T>(object source) : GenericView(source), IEqualityComparer<T>
    {
        public bool Equals(T? x, T? y) =>
            ((IEqualityComparer<TSource>)Source).Equals(InheritanceRuntime.UnboxAny<TSource>(x), InheritanceRuntime.UnboxAny<TSource>(y));

        public int GetHashCode([DisallowNull] T obj) =>
            ((IEqualityComparer<TSource>)Source).GetHashCode(InheritanceRuntime.UnboxAny<TSource>(obj)!);
    }

    /// <summary><c>(a, b) =&gt; (TResult)original((T1)a, (T2)b)</c>.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "'Invoke' of a delegate is never trimmed.")]
    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "UnboxAny has no requirements on its type argument.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Native AOT interprets the expression, and the conversions are between reference types.")]
    private static object Wrap(object original, Type from, Type to)
    {
        MethodInfo wrapped = from.GetMethod("Invoke")!, wrapper = to.GetMethod("Invoke")!;
        ParameterExpression[] parameters = [.. wrapper.GetParameters().Select(p => Expression.Parameter(p.ParameterType))];
        Expression call = Expression.Invoke(
            Expression.Constant(original, from),
            parameters.Zip(wrapped.GetParameters(), (p, w) => Convert(p, w.ParameterType)));
        object view = Expression.Lambda(to, wrapper.ReturnType == typeof(void) ? call : Convert(call, wrapper.ReturnType), parameters).Compile();
        Originals.AddOrUpdate(view, original);
        return view;

        // A 'ref' parameter has the same type in both.
        static Expression Convert(Expression value, Type type) => value.Type == type || type.IsByRef
            ? value
            : Expression.Call(UnboxAny.MakeGenericMethod(type), Expression.Convert(value, typeof(object)));
    }

    private static readonly MethodInfo UnboxAny = typeof(InheritanceRuntime).GetMethod(nameof(InheritanceRuntime.UnboxAny))!;
}
