using System;
using System.Collections.Generic;
using System.Linq;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Fleet
{
    public static void TestTypes(Report report)
    {
        object[] all = [NewFlagship(), new Boat("b"), new MotorBoat { Name = "m" }, new Tug<Boat>(), new Barge(), new Notice(), "text", 5];
        foreach (object item in all)
        {
            string kinds = string.Concat(
                item is Asset ? "A" : "-", item is Vessel ? "V" : "-", item is Boat ? "B" : "-", item is MotorBoat ? "M" : "-",
                item is WorkBoat ? "W" : "-", item is Tug<Barge> ? "T" : "-", item is SalvageTug ? "S" : "-", item is INamed ? "N" : "-",
                item is IEnumerable<Boat> ? "E" : "-", item is Letter ? "L" : "-", item is IDisposable ? "D" : "-");
            report.Add($"{kinds} {(item as MotorBoat)?.HorsePower ?? -1} {(item as Vessel)?.Draft:0.0}");
        }

        report.Add(all.OfType<Vessel>().Count());
        report.Add(all.OfType<WorkBoat>().Cast<Vessel>().Sum(v => v.Crew));
        report.Add(typeof(Vessel).IsInstanceOfType(new object()));

        Vessel boat = new Boat("x");
        try
        {
            _ = (Barge)boat;
        }
        catch (InvalidCastException e)
        {
            report.Add($"{e is not null}");
        }

        Vessel? none = null;
        report.Add($"{none is Boat} {none as Boat is null} {(Boat?)none is null} {none?.Name ?? "no name"}");

        object twice = NewFlagship();
        report.Add($"{twice is IceBreaker { Ice: 0 } and Boat { Name: ['A', ..] } and not Barge} {twice is WorkBoat or string}");
        report.Add($"{(Vessel)twice == (Boat)twice} {(Asset)twice == (SalvageTug)twice} {(Vessel)twice != (Vessel)twice}");
        report.Add($"{twice.Equals(twice)} {Equals(twice, (Vessel)twice as RoyalFlagship)} {((Boat)twice).GetHashCode() == ((Boat)twice).GetHashCode()}");
    }
}
