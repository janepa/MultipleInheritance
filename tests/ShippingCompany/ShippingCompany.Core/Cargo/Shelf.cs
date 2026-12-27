using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ShippingCompany.Core;

[CollectionBuilder(typeof(Shelf), nameof(Shelf.Create))]
public sealed class Shelf<T>(int size, T[] items) : IEnumerable<T>
{
    public int Size => size;

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class Shelf
{
    public static Shelf<T> Create<T>(ReadOnlySpan<T> items) => new(items.Length, items.ToArray());

    public static Shelf<T> Create<T>(int size, ReadOnlySpan<T> items) => new(size, items.ToArray());
}
