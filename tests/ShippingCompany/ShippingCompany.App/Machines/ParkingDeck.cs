using System;
using ShippingCompany.Core;

namespace ShippingCompany.App;

/// <summary>Several bases, two of them generic, with the type itself as a type argument.</summary>
public partial class ParkingDeck<T> : Truck, Node<ParkingDeck<T>>, Crate<T>, IComparable<ParkingDeck<T>> where T : Vessel
{
    public override int Weight => (int)Load + (Content?.Crew ?? 0);

    protected override ParkingDeck<T> Self => this;

    public int CompareTo(ParkingDeck<T>? other) => Weight.CompareTo(other?.Weight);
}
