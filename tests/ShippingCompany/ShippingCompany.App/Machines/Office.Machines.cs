using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ShippingCompany.Core;

namespace ShippingCompany.App;

// Several bases at once: the library's and more. The rest of the app compares embedded bases with real ones. Here, the
// report must stay the same when the bases of AmphibiousCrane, CraneTruck and Label change places.

public static partial class Office
{
    static partial void AddSeveralBases(Report report, ref ValueTask done) => done = new ValueTask(RunSeveralBasesAsync(report));

    private static async Task RunSeveralBasesAsync(Report report)
    {
        report.Section("Several bases", UseSeveralBases);
        report.Section("Generic code with several bases", UseGenericCode);
        report.Section("Structs, records and exceptions", UseOtherTypes);
        await report.SectionAsync("Async code with several bases", UseAsync);
    }

    private static void UseSeveralBases(Report report)
    {
        var crane = new AmphibiousCrane { Name = "Otter", Plate = "O-1", Load = 2, Draft = 0.5, Power = 200 };
        crane.Lifted += count => report.Add($"lift number {count}");
        report.Add($"{crane.Lift(2)} {((Crane)crane).Lift(1)} {((ICargoCarrier)crane).Lift(3)}");
        report.Add(crane.Drive(100));
        report.Add($"{crane.Kind} {crane.Describe()} {crane.History[^1]} {((ICargoCarrier)crane).Report()}");
        report.Add($"{crane.HorsePower} {crane.Wear} {crane.Reach}");

        object item = crane;
        Vessel vessel = crane;
        Vehicle vehicle = crane;
        Crane onlyCrane = crane;
        report.Add($"{item is Truck and Boat and Crane and Engine { Power: 200 }} {vessel is Vehicle} {vehicle as Vessel == vessel} {onlyCrane is WorkBoat { Draft: < 1 }}");
        report.Add($"{(vessel as Truck)!.Plate} {((MotorBoat)vehicle).Name} {((AmphibiousCrane)onlyCrane).Plate} {vessel is Radio} {(item is Tug<Barge>)}");
        report.Add($"{string.Join(" ", new object[] { crane, new Truck(), new Barge(), new CraneTruck(), new Engine() }.Select(Route))}");

        var port = new PortCrane { Name = "big", Load = 5 };
        report.Add($"{port.Lift(4)} {port.Call("Ana")} {port.Reach} {((Radio)port).Call("Ben")}");
        port.Add(3);
        ((List<int>)port).Add(4);
        report.Add($"{port.Sum()} {port.Content} {((Crate<string>)port).Seal} {port.Channel} {port is ICargoCarrier and IEnumerable<int> and Vessel}");

        var ship = new RadioShip("fm", "#5") { Name = "voice" };
        report.Add($"{ship.Call("Eva")} {((Radio)ship).Call("Eva")} {((Pager)ship).Call("Eva")} {ship.Draft}");
        return;

        static string Route(object item) => item switch
        {
            Truck and Vessel => "both",
            Truck and Crane => "crane",
            Vehicle => "road",
            Vessel => "water",
            _ => "none",
        };
    }
}
