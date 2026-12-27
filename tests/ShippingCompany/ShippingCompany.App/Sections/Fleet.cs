using System;
using System.Linq;
using ShippingCompany.Core;
using Bag = (string Name, int Count);

namespace ShippingCompany.App;

public static partial class Fleet
{
    public static RoyalFlagship NewFlagship(string name = "Aurora")
    {
        var ship = new RoyalFlagship { Name = name, Crew = 40, [1] = "bridge", [2] = "engine room", Flags = Flags.Loaded };
        ship.Tow(Barge.Build("beta"), new Barge { Name = "alfa", Draft = 2.5, Crew = 1 });
        return ship;
    }

    /// <summary>Everything that calls down and up the twelve levels.</summary>
    public static void Show(Report report)
    {
        RoyalFlagship ship = NewFlagship();
        report.Add(ship.Kind);
        report.Add(ship.Describe());
        report.Add(ship.Value);
        report.Add(ship.Capacity);
        report.Add($"{string.Join("|", ship.History)}");

        Vessel vessel = ship;
        Boat boat = ship;
        WorkBoat work = ship;
        Tug<Barge> tug = ship;
        Asset asset = vessel;
        report.Add($"{asset.Describe()}; {vessel.Kind == boat.Kind}; {work.HorsePower}; {tug.First!.Name}; {((INamed)asset).Label}");

        ship.Moved += (sender, _) => report.Add($"moving {((RoyalFlagship)sender!).Name}");
        vessel.Moved += OnMoved;
        vessel.Move();
        boat.Moved -= OnMoved;
        ((IceBreaker)vessel).Move();
        ship.Move(by: "air", miles: 8);
        report.Add($"{string.Join("|", ship.History.Skip(4))}");
        report.Add(ship.Signals);
        report.Add($"{ship.Rescued}; {((SalvageTug)vessel).Rescued}; {((PolarTug)boat).Rescued}");
        report.Add($"{ship.SpeedTwice()} {ship.Speeds()} {vessel.Speeds()}");

        Vessel copy = vessel.Copy();
        report.Add($"{copy.Name} {copy.Describe()} {copy is HarborTug and not IceBreaker} {ship.Copy().Kind}");
        report.Add($"{vessel["x", 1, 2, 3]} {ship["y"]} {ship[1]} {vessel[9] ?? "none"} {boat[true]}{boat[false]}");

        foreach (Vessel each in (ReadOnlySpan<Vessel>)[ship, tug.First, new Boat("skiff")])
        {
            report.Add($"{each.Accept<string>(new Describer())}; {each.Accept<Bag>(new Describer())}");
        }

        foreach ((string part, decimal value) in vessel.Inspect(1.5m, v => v * 2, 2))
        {
            report.Add($"{part} = {value}");
        }

        using (boat)
        {
            asset.Logged += (_, e) => report.Add($"logged {e.Text}");
        }

        report.Add(ship.IsDisposed);
        report.Add($"{ship.Reveal()}; {((MotorBoat)vessel).Reveal()}; {((Boat)vessel).Reveal()}; {new Vessel.Cabin(vessel, 7).Door}");
        return;

        void OnMoved(object? sender, EventArgs e) => report.Add($"moved {sender is RoyalFlagship} {e == EventArgs.Empty}");
    }
}
