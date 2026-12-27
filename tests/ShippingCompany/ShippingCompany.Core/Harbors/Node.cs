using System.Collections;
using System.Collections.Generic;

namespace ShippingCompany.Core;

/// <summary>A node knows the type of its neighbours: 'class Berth : Node&lt;Berth&gt;'.</summary>
public abstract class Node<TSelf> : IEnumerable<TSelf> where TSelf : Node<TSelf>
{
    public TSelf? Following { get; private set; }

    public abstract int Weight { get; }

    protected abstract TSelf Self { get; }

    public TSelf Then(TSelf next)
    {
        Following = next;
        return next;
    }

    public IEnumerator<TSelf> GetEnumerator()
    {
        for (TSelf? node = Self; node is not null; node = node.Following)
        {
            yield return node;
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
