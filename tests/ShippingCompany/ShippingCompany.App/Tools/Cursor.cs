using System;
using ShippingCompany.Core;

namespace ShippingCompany.App;

/// <summary>A ref struct with a ref field and an interface.</summary>
public ref struct Cursor<T>(Span<T> items) : IDisposable where T : Vessel
{
    private readonly Span<T> _items = items;
    private int _at = -1;

    public readonly ref T Current => ref _items[_at];

    public bool MoveNext() => ++_at < _items.Length;

    public readonly Cursor<T> GetEnumerator() => this;

    public readonly void Dispose()
    {
        foreach (T item in _items)
        {
            item.Crew++;
        }
    }
}
