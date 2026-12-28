using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MultipleInheritance;

/// <summary>
/// An event of an embedded base, as the object that embeds it offers it: handlers get that object as the <c>sender</c>, not
/// the base. WPF, for example, looks up the bindings of a <c>PropertyChanged</c> by its sender. The base only has one
/// handler, which passes the event on. Used by generated code; not meant to be written by hand.
/// </summary>
/// <param name="create">Creates the handler that the base gets.</param>
/// <param name="add">Adds a handler to the event of the object's base.</param>
/// <param name="remove">Removes a handler from it.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class EventRelay<TDelegate>(
    Func<EventRelay<TDelegate>.Subscription, TDelegate> create, Action<object, TDelegate?> add, Action<object, TDelegate?> remove)
    where TDelegate : Delegate
{
    // Not a field of the object, which a record would compare.
    private readonly ConditionalWeakTable<object, Subscription> _subscriptions = [];

    /// <summary>Adds a handler to the event of <paramref name="owner"/>.</summary>
    public void Add(object owner, TDelegate? handler)
    {
        if (handler is null)
        {
            return;
        }

        Subscription subscription = _subscriptions.GetValue(owner, value => new Subscription(value, create));
        lock (subscription)
        {
            bool isFirst = subscription.Handlers is null;
            subscription.Handlers = (TDelegate)Delegate.Combine(subscription.Handlers, handler);
            if (isFirst)
            {
                add(owner, subscription.Relay);
            }
        }
    }

    /// <summary>Removes a handler from the event of <paramref name="owner"/>.</summary>
    public void Remove(object owner, TDelegate? handler)
    {
        if (_subscriptions.TryGetValue(owner, out Subscription? subscription))
        {
            lock (subscription)
            {
                TDelegate? before = subscription.Handlers;
                subscription.Handlers = (TDelegate?)Delegate.Remove(before, handler);
                if (!ReferenceEquals(before, subscription.Handlers))
                {
                    if (subscription.Handlers is null)
                    {
                        remove(owner, subscription.Relay);
                    }

                    return;
                }
            }
        }

        // One that was added to the base itself.
        remove(owner, handler);
    }

    /// <summary>
    /// The base of <paramref name="copy"/> is a copy of the one of <paramref name="original"/>, with its handler: from now
    /// on the copy has the same handlers, but a list of its own.
    /// </summary>
    public void Copy(object original, object copy)
    {
        if (!_subscriptions.TryGetValue(original, out Subscription? subscription) || subscription.Handlers is not { } handlers)
        {
            return;
        }

        remove(copy, subscription.Relay);
        Add(copy, handlers);
    }

    /// <summary>The handlers of one object.</summary>
    public sealed class Subscription
    {
        private readonly object _owner;

        internal Subscription(object owner, Func<Subscription, TDelegate> create)
        {
            _owner = owner;
            Relay = create(this);
        }

        internal TDelegate Relay { get; }

        /// <summary>What the relay calls.</summary>
        public TDelegate? Handlers { get; internal set; }

        /// <summary>The sender that the handlers get.</summary>
        public object? Sender(object? sender) => InheritanceRuntime.IsOwner(_owner, sender) ? _owner : sender;
    }
}
