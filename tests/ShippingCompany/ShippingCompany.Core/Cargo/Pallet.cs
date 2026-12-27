using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace ShippingCompany.Core;

/// <summary>The base's type argument contains the type's own.</summary>
public partial class Pallet<T> : object, Crate<List<T>>, IEnumerable<T>
{
    public Pallet() => Content = [];

    public override string Seal => "pallet, " + base.Seal;

    public int Count => Content!.Count;

    public void Add(T item) => Content!.Add(item);

    public void Add(T item, int times) => Content!.AddRange(Enumerable.Repeat(item, times));

    public ref T At(int index) => ref System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Content!)[index];

    public T this[Index index] { get => Content![index]; set => Content![index] = value; }

    public List<T> this[Range range] => Content![range];

    public IEnumerator<T> GetEnumerator() => Content!.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
