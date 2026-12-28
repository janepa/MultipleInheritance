using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace MultipleInheritance;

/// <summary>
/// Type-test helpers that the MultipleInheritance IL weaver substitutes for the
/// <c>isinst</c>, <c>castclass</c>, <c>unbox.any</c> and <c>unbox</c> instructions.
/// Each one first performs the ordinary CLR check (so the fast path is unchanged) and only
/// falls back to the embedded bases of an <see cref="IMultipleInheritance"/> object when it fails.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class InheritanceRuntime
{
    /// <summary>Replacement for <c>isinst T</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object? IsInst<T>(object? value) => value is T ? value : FindBase(value, typeof(T));

    /// <summary>Replacement for <c>castclass T</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object? CastClass<T>(object? value)
    {
        if (value is null || value is T)
        {
            return value;
        }

        return FindBase(value, typeof(T)) ?? ThrowInvalidCast<T>(value);
    }

    /// <summary>Replacement for <c>unbox.any T</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T UnboxAny<T>(object? value)
    {
        if (value is T result)
        {
            return result;
        }

        object? found = FindBase(value, typeof(T));
        // Fall back to the real conversion so null/mismatch throw the usual exceptions.
        return (T)(found ?? value)!;
    }

    /// <summary>Replacement for <c>unbox T</c>. Struct bases are unboxed from a copy.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T Unbox<T>(object? value) where T : struct
    {
        if (value is T)
        {
            return ref Unsafe.Unbox<T>(value);
        }

        return ref Unsafe.Unbox<T>(FindBase(value, typeof(T)) ?? value!);
    }

    /// <summary>Finds a base of type <typeparamref name="T"/>, also inside bases that use multiple inheritance themselves.</summary>
    public static bool TryGetBase<T>(IMultipleInheritance value, [MaybeNullWhen(false)] out T result)
    {
        if (value.TryGetBase(typeof(T), out object? found) && found is T typed)
        {
            result = typed;
            return true;
        }

        result = default;
        return false;
    }

    /// <summary>Returns the base of type <typeparamref name="T"/>, or throws <see cref="InvalidCastException"/>.</summary>
    public static T GetBase<T>(IMultipleInheritance value) =>
        TryGetBase(value, out T? result)
            ? result!
            : throw new InvalidCastException($"'{value.GetType()}' has no base of type '{typeof(T)}'.");

    /// <summary>
    /// Records that <paramref name="embedded"/> is a base embedded in <paramref name="owner"/>.
    /// Called from the constructors of multiple-inheritance classes (inserted by the IL weaver).
    /// </summary>
    public static void SetOwner(object? embedded, object owner)
    {
        if (embedded is not null)
        {
            Owners.AddOrUpdate(embedded, owner);
        }
    }

    /// <summary>
    /// Whether the class of <paramref name="value"/> overrides one of the members that <paramref name="type"/>, a class it
    /// derives from, has from an embedded base. Generated code asks before it creates that base: only then does the base have
    /// to be a subclass that calls the overrides.
    /// </summary>
    /// <param name="value">The object that is being created.</param>
    /// <param name="type">The type that embeds the base.</param>
    /// <param name="index">Which of the type's embedded bases it is.</param>
    /// <param name="methods">The names of the methods and accessors, separated by commas.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool OverridesBase(object value, Type type, int index, string methods)
    {
        Type actual = value.GetType();
        return actual != type
            && Overriding.GetValue(actual, static _ => new()).GetOrAdd((type, index), static (key, x) => OverridesBase(x.actual, key.Type, x.methods), (actual, methods));
    }

    private static readonly ConditionalWeakTable<Type, ConcurrentDictionary<(Type Type, int Index), bool>> Overriding = [];

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "An override that is trimmed is never called.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "An override that is trimmed is never called.")]
    private static bool OverridesBase(Type actual, Type type, string methods)
    {
        // Native AOT leaves out the names of methods. The subclass is right for any derived class, only not needed for each.
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return true;
        }

        string[] names = methods.Split(',');
        for (Type? current = actual; current is not null && current != type; current = current.BaseType)
        {
            if (current.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Any(m => m.IsVirtual && names.Contains(m.Name)
                    // An override with a more derived return type has a slot of its own.
                    && (!m.Attributes.HasFlag(MethodAttributes.NewSlot) || m.IsDefined(typeof(PreserveBaseOverridesAttribute), inherit: false))))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The explicit downcast from a base to a type that inherits it, e.g. <c>(AmphibiousCar)car</c>:
    /// the object that embeds <paramref name="embedded"/>. <see langword="null"/> stays null; a base that
    /// is not part of a <typeparamref name="T"/> throws <see cref="InvalidCastException"/>, like a failed
    /// reference downcast.
    /// </summary>
    public static T GetOwner<T>(object? embedded)
    {
        if (embedded is null)
        {
            return default!;
        }

        return FindBase(embedded, typeof(T)) is T owner
            ? owner
            : throw new InvalidCastException($"Unable to cast object of type '{embedded.GetType()}' to type '{typeof(T)}'.");
    }

    /// <summary>
    /// <c>amphibian == boat</c>: whether both are the same object, or parts of the same one. The source rewriter calls it
    /// for two operands that only multiple inheritance relates.
    /// </summary>
    public static bool IsSameObject(object? left, object? right) =>
        ReferenceEquals(left, right) || (left is not null && right is not null && ReferenceEquals(WholeObject(left), WholeObject(right)));

    /// <summary><see cref="IsSameObject"/> where one operand is known not to be null, so that the other isn't either if they are the same.</summary>
    public static bool IsSameObjectNotNull([NotNullWhen(true)] object? left, [NotNullWhen(true)] object? right) => IsSameObject(left, right);

    /// <summary>Whether <paramref name="value"/> is a base embedded in <paramref name="owner"/>.</summary>
    internal static bool IsOwner(object owner, object? value) => value is not null && Owners.TryGetValue(value, out object? found) && ReferenceEquals(found, owner);

    private static object WholeObject(object value)
    {
        // The depth guard only protects against misuse, as in FindBase.
        for (int depth = 0; depth < 64 && Owners.TryGetValue(value, out object? owner); depth++)
        {
            value = owner;
        }

        return value;
    }

    /// <summary>Replacement for <c>Enumerable.OfType&lt;T&gt;()</c>, which tests the elements inside .NET's own code.</summary>
    public static IEnumerable<T> OfType<T>(IEnumerable source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Iterate(source);

        static IEnumerable<T> Iterate(IEnumerable source)
        {
            foreach (object? item in source)
            {
                if (item is T value)
                {
                    yield return value;
                }
                else if (FindBase(item, typeof(T)) is T found)
                {
                    yield return found;
                }
            }
        }
    }

    /// <summary>Replacement for <c>Enumerable.Cast&lt;T&gt;()</c>, which casts the elements inside .NET's own code.</summary>
    public static IEnumerable<T> Cast<T>(IEnumerable source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source as IEnumerable<T> ?? Iterate(source);

        static IEnumerable<T> Iterate(IEnumerable source)
        {
            foreach (object? item in source)
            {
                yield return UnboxAny<T>(item);
            }
        }
    }

    /// <summary>
    /// Replacement for <c>object.MemberwiseClone()</c>: the copy of an object with several bases gets bases of its own.
    /// </summary>
    public static object MemberwiseClone(object original)
    {
        object copy = ShallowCopy(original);
        if (copy is IMultipleInheritance multiple)
        {
            multiple.CopyBases(original);
        }

        return copy;
    }

    /// <summary>
    /// The embedded base that a copy of an object gets, for <c>with</c> and <see cref="MemberwiseClone"/>. A base that
    /// can't be copied safely stays shared, like an object in any other field: .NET's own classes, unless they are
    /// <see cref="ICloneable"/> (a list copied field by field would share its array with the original, but not its
    /// count), and classes with a finalizer (which would release what both use).
    /// </summary>
    /// <param name="original">The base of the original.</param>
    /// <param name="useClone">Whether to ask a base that is <see cref="ICloneable"/> for the copy.</param>
    [return: NotNullIfNotNull(nameof(original))]
    public static T? CopyBase<T>(T? original, bool useClone = true)
        where T : class
    {
        if (original is null)
        {
            return null;
        }

        if (useClone && original is ICloneable cloneable && cloneable.Clone() is T clone && clone.GetType() == original.GetType())
        {
            return clone;
        }

        return CanCopy.GetValue(original.GetType(), static type => IsSafeToCopy(type)) is true ? (T)MemberwiseClone(original) : original;
    }

    /// <summary>
    /// The struct that <c>value with { … }</c> changes: with class bases of its own, which a plain copy of a struct shares
    /// with the original. The source rewriter calls it.
    /// </summary>
    public static T CopyStruct<T>(T value)
        where T : struct
    {
        if (!typeof(IMultipleInheritance).IsAssignableFrom(typeof(T)))
        {
            return value;
        }

        object copy = value;
        ((IMultipleInheritance)copy).CopyBases(value);
        return (T)copy;
    }

    private static readonly ConditionalWeakTable<Type, object> CanCopy = [];

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "A finalizer is never trimmed from a type that is created.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "A finalizer is never trimmed from a type that is created.")]
    private static object IsSafeToCopy(Type type)
    {
        for (Type? current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            if (IsPartOfDotNet(current.Assembly)
                || current.GetMethod("Finalize", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, Type.EmptyTypes) is not null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether .NET's own keys sign the assembly.</summary>
    private static bool IsPartOfDotNet(Assembly assembly) =>
        Convert.ToHexString(assembly.GetName().GetPublicKeyToken() ?? []) is
            "7CEC85D7BEA7798E" or "B77A5C561934E089" or "B03F5F7F11D50A3A" or "CC7B13FFCD2DDD51" or "31BF3856AD364E35" or "ADB9793829DDAE60";

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(MemberwiseClone))]
    private static extern object ShallowCopy(object original);

    // Embedded base -> the multiple-inheritance object that contains it. Weak keys: an entry lives
    // exactly as long as the base it describes.
    private static readonly ConditionalWeakTable<object, object> Owners = [];

    /// <summary>
    /// Finds what <paramref name="value"/> also is: one of its own bases (upcast), or, when it is a base
    /// embedded in another object, that object or one of that object's other bases (downcast and
    /// cross-cast, like C++ <c>dynamic_cast</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static object? FindBase(object? value, Type type)
    {
        object? found = FindRelated(value, type);
        if (found is null && value is not null && (type.IsGenericType || value is GenericView))
        {
            return GenericView.Create(value, type);
        }

        if (found is Exception part && value is Exception thrown && !ReferenceEquals(part, thrown))
        {
            ShareStackTrace(part, thrown);
        }

        return found;
    }

    /// <summary>
    /// .NET only writes the stack trace into the exception that was thrown. Whoever catches it as one of its bases and
    /// logs that needs it too.
    /// </summary>
    private static void ShareStackTrace(Exception part, Exception thrown)
    {
        lock (part)
        {
            if (part.StackTrace is null && thrown.StackTrace is { } trace)
            {
                ExceptionDispatchInfo.SetRemoteStackTrace(part, trace);
            }
        }
    }

    private static object? FindRelated(object? value, Type type)
    {
        if (value is null)
        {
            return null;
        }

        type = Nullable.GetUnderlyingType(type) ?? type;
        if (value is IMultipleInheritance derived && derived.TryGetBase(type, out object? found))
        {
            return found;
        }

        // Most objects are not a base of another one.
        if (!Owners.TryGetValue(value, out _))
        {
            return null;
        }

        // The plumbing interfaces describe the object itself, never the object that embeds it
        // (generated code relies on 'base is IMultipleInheritance' being false for plain bases).
        if (type == typeof(IMultipleInheritance) || type.Namespace == "System.Runtime.CompilerServices")
        {
            return null;
        }

        // Owners form a chain (a base of a base of …); the depth guard only protects against misuse.
        object current = value;
        for (int depth = 0; depth < 64 && Owners.TryGetValue(current, out object? owner); depth++)
        {
            if (type.IsInstanceOfType(owner))
            {
                return owner;
            }

            if (owner is IMultipleInheritance container && container.TryGetBase(type, out found) && !ReferenceEquals(found, value))
            {
                return found;
            }

            current = owner;
        }

        return null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object ThrowInvalidCast<T>(object value) => (T)value!;
}
