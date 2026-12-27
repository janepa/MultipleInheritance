using System.Linq;
using ShippingCompany.Core;
using Boats = System.Collections.Generic.List<ShippingCompany.Core.Boat>;

namespace ShippingCompany.App;

public static partial class Warehouse
{
    public static void Show(Report report)
    {
        var crate = new Crate<Boat>();
        crate.Put(new MotorBoat { Name = "in a crate" });
        report.Add($"{crate.Seal} {crate.Next()?.Name} {crate.Open().Content?.Kind}");
        ISource<Boat?> source = crate;
        ISource<object?> anything = crate;
        report.Add($"{source.Next()?.Name} {anything.Next() is MotorBoat}");

        Pallet<Barge> pallet = [new Barge { Name = "p1" }, Barge.Build("p2")];
        var more = new Pallet<int> { { 5, 3 }, 6 };
        more.At(0) = 9;
        more[^1]++;
        report.Add($"{pallet.Seal} {pallet.Count} {string.Join(",", more)} {more[1..3].Count} {pallet[^1].Draft}");

        var first = new Berth { Length = 10 };
        first.Then(new Berth { Length = 20 }).Then(new() { Length = 30 });
        report.Add($"{first.Sum(b => b.Weight)} {first.Following!.Following!.Length} {Heaviest(first).Length}");

        var dock = new Dock<Barge, SalvageTug, Crate<Barge>, string>(b => b.Name[..2]);
        dock.Docked += (barge, key) => report.Add($"docked {barge.Kind} as {key}");
        dock.Put(new Barge { Name = "zeta", Draft = 9 });
        dock.Put(new Barge { Name = "eta" });
        ISink<Barge> sink = dock;
        sink.Put(Barge.Build("theta"));
        report.Add($"{dock.Show()} {dock.Heaviest()?.Name} {dock.Tug.Rescued}");
        var inspector = new Dock<Barge, SalvageTug, Crate<Barge>, string>.Inspector<Barge>(dock);
        report.Add($"{string.Join(";", inspector.Find(b => b.Draft > 2))}");

        var generalDock = new Dock<Boat, Tug<Boat>, Crate<Boat>, (int, char)>(b => (b.Crew, b.Name[0]));
        Boats boats = [Fleet.NewFlagship(), new WorkBoat { Name = "worker" }, new("small")];
        foreach (Boat boat in boats)
        {
            generalDock.Put(boat);
        }

        report.Add($"{generalDock.Show()}");
        report.Add($"{string.Join(";", new Dock<Boat, Tug<Boat>, Crate<Boat>, (int, char)>.Inspector<WorkBoat>(generalDock).Find(static w => w.HorsePower > 0))}");

        Convoy<RoyalFlagship, Boat> convoy = new Convoy<RoyalFlagship, Boat>().With(new Barge { Name = "c", Draft = 8 }).With(new Boat("a"));
        report.Add($"{convoy.Seal}: {string.Join(" ", convoy.Everyone().Select(v => v.Name))} {convoy.Fold(0.0, (sum, v) => sum + v.Draft)}");

        static T Heaviest<T>(T start) where T : Node<T> => start.MaxBy(n => n.Weight)!;
    }
}
