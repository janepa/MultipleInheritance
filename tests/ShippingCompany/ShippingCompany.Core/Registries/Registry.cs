using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace ShippingCompany.Core;

public abstract class Registry<TKey, TItem> : IReadOnlyCollection<TItem>, IObservable<TItem>, IAsyncDisposable
    where TKey : notnull
    where TItem : class
{
    private readonly Dictionary<TKey, TItem> _items = [];
    private readonly List<IObserver<TItem>> _observers = [];
    private readonly Lock _lock = new();

    protected abstract TKey KeyOf(TItem item);

    public int Count => _items.Count;

    public TItem this[TKey key] => _items.TryGetValue(key, out TItem? item) ? item : throw new RegistryException($"no '{key}'", Count);

    /// <summary>Raised before an item is added: a handler can refuse it.</summary>
    public event Func<TItem, bool>? Adding;

    public virtual bool Add(TItem item)
    {
        lock (_lock)
        {
            if (Adding?.GetInvocationList().Cast<Func<TItem, bool>>().All(accepts => accepts(item)) == false)
            {
                return false;
            }

            _items.Add(KeyOf(item), item);
        }

        _observers.ForEach(o => o.OnNext(item));
        return true;
    }

    public bool TryGet(TKey key, [MaybeNullWhen(false)] out TItem item) => _items.TryGetValue(key, out item);

    public virtual async IAsyncEnumerable<TItem> LoadAsync([EnumeratorCancellation] CancellationToken token = default)
    {
        foreach (TItem item in _items.Values.ToList())
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            yield return item;
        }
    }

    public virtual async Task<int> SaveAsync(Func<TItem, Task> save)
    {
        int saved = 0;
        foreach (TItem item in this)
        {
            await save(item).ConfigureAwait(false);
            saved++;
        }

        return saved;
    }

    public IDisposable Subscribe(IObserver<TItem> observer)
    {
        _observers.Add(observer);
        return new Subscription(this, observer);
    }

    public IEnumerator<TItem> GetEnumerator() => _items.Values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public async ValueTask DisposeAsync()
    {
        await Task.Yield();
        _observers.ForEach(o => o.OnCompleted());
        _observers.Clear();
        GC.SuppressFinalize(this);
    }

    private sealed class Subscription(Registry<TKey, TItem> registry, IObserver<TItem> observer) : IDisposable
    {
        public void Dispose() => registry._observers.Remove(observer);
    }
}
