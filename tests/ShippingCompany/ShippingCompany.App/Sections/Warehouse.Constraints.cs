using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ShippingCompany.Core;
using Boats = System.Collections.Generic.List<ShippingCompany.Core.Boat>;
using unsafe Weigh = delegate*<ShippingCompany.Core.Vessel, double>;

namespace ShippingCompany.App;

public static partial class Warehouse
{
    public static void UseConstraints(Report report)
    {
        RoyalFlagship ship = Fleet.NewFlagship("Deep");
        report.Add($"{ship.Deepen().Signals > 0} {ship.Draft} {Loading.Build<Barge>("built").Draft} {Loading.Origin<Barge>()}");
        report.Add($"{Loading.LabelOf(ship)} {Loading.LabelOf<Boat>(ship)}");
        report.Add($"{Loading.Deepest(ship, ship)} {Loading.Deepest<Vessel>(ship, new Boat { Draft = 50 })}");
        report.Add($"{Loading.Handle(ship, (Vessel v, int count) => v.Name + count)} {Loading.Handle<Vessel, string>(ship, NameOf)}");
        report.Add($"{string.Join(",", Loading.Both(new Boats { ship }, new List<Barge> { new() { Name = "q" } }).Select(v => v.Name))}");
        report.Add($"{ship.Tag} {ship.Crewed(7).Signals > 0} {ship.Crew}");

        IInspector[] inspectors = [new Inspector(), new StrictInspector()];
        foreach (IInspector inspector in inspectors)
        {
            report.Add($"{inspector.Inspect(ship)}, {inspector.Inspect<Boat>(ship)}, {inspector.Inspect(new Barge())}");
        }

        report.Add($"{Outer(ship, new Boat("o"))} {Outer<Boat, Boat>(new Boat("p"), ship)}");
        report.Add($"{Describe(ship)} {Describe(new Barge())} {Describe<Vessel>(null)}");
        report.Add($"{Swap(ship, new Boat("other"))} {Twice(ship, 3, Add)} {Twice<Boat, decimal>(ship, 1.5m, Add)}");
        unsafe
        {
            Weigh weigh = &Draft;
            delegate* managed<Barge, Barge> same = &Same<Barge>;
            report.Add($"{weigh(ship)} {same(new Barge { Name = "pointer" }).Name} {Through(ship, &Draft)}");
        }

        static string NameOf(Vessel vessel, int count) => $"{vessel.Name}x{count}";

        static double Draft(Vessel vessel) => vessel.Draft;

        static T Same<T>(T value) => value;

        static unsafe double Through<T>(T vessel, delegate*<Vessel, double> weigh) where T : Boat => weigh(vessel) * 2;

        static TNumber Add<TNumber>(Boat boat, TNumber number) where TNumber : INumber<TNumber> => number + TNumber.CreateChecked(boat.Crew);

        static TNumber Twice<T, TNumber>(T boat, TNumber number, Func<T, TNumber, TNumber> add) where T : Boat where TNumber : struct, INumber<TNumber> =>
            add(boat, add(boat, number));

        static string Outer<T, TOther>(T first, TOther second) where T : TOther where TOther : Vessel
        {
            TOther common = first;
            Func<TOther, bool> isDeeper = v => v.CompareTo(first) > 0;
            Lazy<T> lazy = new(() => first);
            return $"{common.Name}{second.Name}{isDeeper(second)}{lazy.Value.Kind.Length}{Inner<TOther>()}";

            string Inner<TInner>() where TInner : Vessel => first is TInner inner ? inner.Name[..1] : "?";
        }

        static string Describe<T>(T? vessel) where T : Vessel => vessel switch
        {
            null => "nothing",
            WorkBoat { HorsePower: > 100 } and { Crew: var crew } => $"strong, {crew}",
            Boat boat when boat.Draft < 2 => "flat",
            { Kind.Length: > 3 } => "long",
            _ => "other",
        };

        static string Swap<T, TOther>(T a, TOther b) where T : class, TOther where TOther : Boat
        {
            TOther kept = a;
            (kept, b) = (b, kept);
            return $"{kept.Name}/{b.Name}/{ReferenceEquals(b as T, a)}";
        }
    }
}
