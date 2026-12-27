using System;
using System.Collections.Generic;
using System.Linq;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Office
{
    private static void UseGenericCode(Report report)
    {
        var first = new ParkingDeck<Vessel> { Load = 3 };
        first.Then(new ParkingDeck<Vessel> { Load = 9, Content = Fleet.NewFlagship() }).Then(new() { Load = 1 });
        report.Add($"{first.Sum(d => d.Weight)} {first.Max()!.Content!.Name} {first.Following!.Seal} {string.Join(" ", first.Order().Select(d => d.Load))}");

        List<AmphibiousCrane> cranes = [new() { Load = 1, Draft = 3, Name = "c1" }, new PortCrane { Load = 8, Name = "c2" }];
        IEnumerable<Vessel> vessels = cranes;
        IEnumerable<Vehicle> vehicles = cranes;
        report.Add($"{vessels.Sum(v => v.Draft)} {vehicles.Sum(v => v.Wheels)} {vessels.Zip(vehicles).All(p => p.First is Truck t && t == p.Second)}");
        cranes.ForEach(Sink);
        cranes.ForEach(Park);
        cranes.Sort(Comparer<Truck>.Create((a, b) => b.Load.CompareTo(a.Load)));
        report.Add($"{string.Join(" ", cranes.Select(NameOf))} {cranes.Sum(LoadOf)} {cranes[0].Draft}");
        report.Add($"{Both(cranes[0])} {Load(cranes[1], cranes[0])} {cranes[1].Deepen(2).Load} {Loading.Deepest(cranes[0], cranes[1])}");

        var dock = new Dock<AmphibiousCrane, Tug<AmphibiousCrane>, Crate<AmphibiousCrane>, double>(c => c.Load);
        cranes.ForEach(dock.Put);
        report.Add($"{dock.Show()} {dock.Tug.First!.Plate}");
        report.Add($"{Open(new Station<char>("x", 'y'))} {Open<string>(new PortCrane())}");
        return;

        static void Sink(Boat boat) => boat.Draft += 0.25;
        static void Park(Vehicle vehicle) => vehicle.Plate = "P" + vehicle.Plate;
        static string NameOf(Vessel vessel) => vessel.Name;
        static double LoadOf(Truck truck) => truck.Load;
        static string Both<T>(T item) where T : WorkBoat, ICargoCarrier => $"{item.Name}{item.Load}{(item is Vehicle { Plate: var plate } ? plate : "")}";
        static double Load<T, TOther>(T item, TOther other) where T : TOther where TOther : Truck => item.Load + other.Load;
        static string? Open<T>(Crate<T> crate) => $"{crate.Content}{typeof(T).Name}";
    }
}
