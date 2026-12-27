using System;
using System.Collections.Generic;
using System.Linq;
using ShippingCompany.Core;

namespace ShippingCompany.App;

/// <summary>A constraint that is a class of level ten, an interface, and a constructor, on a type that closes two levels at once.</summary>
public partial class Convoy<TLead, TShip> : object, Crate<TLead>, IComparer<TShip>
    where TLead : IceBreaker, INamed, new()
    where TShip : Vessel
{
    private readonly List<TShip> _ships = [];

    public Convoy() => Content = new TLead { Name = "lead" };

    public override string Seal => $"convoy of {typeof(TLead).Name}, {base.Seal}";

    public Convoy<TLead, TShip> With<TAny>(TAny ship) where TAny : TShip
    {
        _ships.Add(ship);
        return this;
    }

    public IEnumerable<Vessel> Everyone()
    {
        if (Content is { } lead)
        {
            yield return lead;
        }

        foreach (TShip ship in _ships.Order(this))
        {
            yield return ship;
        }
    }

    public int Compare(TShip? a, TShip? b) => a?.CompareTo(b) ?? 0;

    public TResult Fold<TResult>(TResult start, Func<TResult, Vessel, TResult> add) where TResult : IComparable<TResult>
    {
        TResult largest = start;
        foreach (Vessel vessel in Everyone())
        {
            start = add(start, vessel);
            largest = start.CompareTo(largest) > 0 ? start : largest;
        }

        return largest;
    }
}
