using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using ShippingCompany.Core;

namespace ShippingCompany.App;

file static class VesselExtensions
{
    public static void Add(this Tug<Barge> tug, string name) => tug.Tow(new Barge { Name = name });
}

public static partial class Harbor
{
    public static void UseExpressions(Report report)
    {
        RoyalFlagship ship = Fleet.NewFlagship();
        Vessel? absent = null;
        Boat chosen = ship.Crew > 100 ? new Boat("no") : ship;
        Vessel either = absent ?? ship;
        absent ??= new Barge { Name = "assigned" };
        report.Add($"{chosen.Name} {either == ship} {absent.Name} {(ship.Crew > 1 ? ship : absent).Kind.Length}");
        report.Add($"{nameof(Tug<>)} {nameof(RoyalFlagship.Signals)} {nameof(ship.First.Name)} {typeof(Tug<>).Name} {default(Vessel)?.Name ?? "default"} {sizeof(Flags)}");

        Expression<Func<Vessel, bool>> isDeep = v => v.Draft > 2 && v.Name.StartsWith("A");
        Expression<Func<Boat, string>> describe = b => b.Describe() + b.Crew;
        report.Add($"{isDeep.Compile()(ship)} {describe.Compile()(ship)} {isDeep}");
        report.Add($"{new Vessel[] { ship, absent }.AsQueryable().Where(isDeep).Select(v => v.Name).Single()}");

        dynamic late = ship;
        late.Crew = 9;
        string name = late.Name;
        int crew = late.Crew + 1;
        string overload = Dispatch(late);
        report.Add($"{name} {crew} {(string)late.Rescued} {overload}");
        report.Add($"{Overload(ship)} {Overload((Vessel)ship)} {Overload(new Boat())} {Overload(new Barge())} {Optional(ship)} {Optional(by: 3, vessel: absent)}");

        var anonymous = new { Ship = (Vessel)ship, ship.Crew, Nested = new { Boat = (Boat)ship } };
        var changed = anonymous with { Crew = 3 };
        report.Add($"{anonymous.Ship.Name} {changed.Crew} {changed.Nested.Boat == ship} {anonymous.Equals(changed with { Crew = 9 })}");

        (Vessel Ship, int Count) pair = (ship, 2);
        (Boat, long) wider = (ship, 3);
        var ((_, again), rest) = (pair, wider);
        report.Add($"{pair.Ship.Name} {wider.Item1.Kind == ship.Kind} {again} {rest.Item2} {pair == ((Vessel)ship, 2)}");

        var tug = new SalvageTug { "added", new Barge { Name = "inline" }.Name };
        report.Add($"{tug.Count()} {tug.First?.Name}");
        ship.Tow().Tow([new Barge()]).Tow(new List<Barge>()).Move(1, "tow");
        report.Add($"{ship.History[^1]} {ship.Rescued} {(ship as Vessel)!.Copy().Copy().Name} {ship?.First?.Name?.Length ?? 0}");

        static string Dispatch(object item) => item switch { Vessel v => Overload(v), _ => "object" };
    }

    private static string Overload(Vessel vessel) => "vessel";

    private static string Overload(WorkBoat boat) => "work boat";

    private static string Optional(in Vessel vessel, int by = 2, params string[] more) => $"{vessel.Name.Length * by}{more.Length}";
}
