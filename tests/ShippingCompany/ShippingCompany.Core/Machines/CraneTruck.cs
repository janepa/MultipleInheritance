namespace ShippingCompany.Core;

// The types in this folder have several bases, or an embedded struct, or a base that needs arguments. Plain C# has no way to
// write those, but the order of the bases mustn't matter where they have no members in common. The app has such a folder too.

/// <summary>Three bases, and an interface that they implement together.</summary>
public partial class CraneTruck : Truck, Crane, Engine, ICargoCarrier
{
    public override double Reach => 12;

    public override string Drive(int km)
    {
        Run(km / 50);
        return base.Drive(km) + $", {Lifts} lifts, {Wear} wear";
    }
}
