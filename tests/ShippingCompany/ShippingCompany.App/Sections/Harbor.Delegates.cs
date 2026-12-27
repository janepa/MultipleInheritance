using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using ShippingCompany.Core;

namespace ShippingCompany.App;

file static class VesselExtensions
{
    public static string Shout(this Vessel vessel) => vessel.Name.ToUpperInvariant() + "!";

    public static void Rename(this Boat boat, string name) => boat.Name = name;
}

public static partial class Harbor
{
    private static string Greeting(Vessel vessel) => "hello " + vessel.Name;

    private static Barge BuildBarge(string name) => Barge.Build(name);

    public static void UseDelegates(Report report)
    {
        RoyalFlagship ship = Fleet.NewFlagship();
        Builder build = BuildBarge;
        build += name => new Boat(name);
        report.Add($"{string.Join(" ", build.GetInvocationList().Cast<Builder>().Select(b => b("n").Kind))} {build("last").Kind}");

        Func<Barge> make = () => new Barge { Name = "made" };
        Func<Vessel> makeAny = make;
        Func<object> makeObject = makeAny;
        report.Add($"{makeAny().Name} {makeObject() is Barge} {(Func<Barge>)(object)makeAny == make}");

        Action<Vessel> deepen = v => v.Draft++;
        Action<RoyalFlagship> deepenThis = deepen;
        deepenThis(ship);
        Action<Boat> both = new(deepen);
        both += b => b.Crew = 1;
        both(ship);
        report.Add($"{ship.Draft} {ship.Crew}");

        Func<string> shout = ship.Shout;
        Action<string> rename = ship.Rename;
        rename("renamed");
        report.Add($"{shout()} {((Func<Vessel, string>)Greeting)(ship)} {new[] { ship }.Select(Greeting).Single()}");

        var crew = new Crew(ship);
        Func<Barge, string> greet = crew.Greet;
        Func<RoyalFlagship, Vessel> swap = crew.Swap;
        report.Add($"{greet(new Barge { Name = "b" })} {swap(ship) == ship} {ReferenceEquals(greet.Target, crew)}");

        Loader load = (Barge barge, params Span<int> tons) => barge.Crew = tons.Length;
        var loaded = new Barge();
        load(loaded, 1, 2, 3);
        var repeat = (Vessel vessel, int times = 2) => string.Concat(Enumerable.Repeat(vessel.Name[..1], times));
        report.Add($"{loaded.Crew} {repeat(ship)} {repeat(loaded, 4)}");

        Change<int> change = (scoped ref item, in by) => item += by;
        int level = 1;
        change(ref level, 5);
        Predicate<Vessel> isDeep = static v => v is { Draft: > 5 };
        Converter<Boat, Vessel> toVessel = [return: NotNull] (Boat b) => b;
        report.Add($"{level} {isDeep(ship)} {toVessel(ship).Kind == ship.Kind}");

        Handler<RoyalFlagship, string> handler = Handle;
        report.Add($"{handler(ship)} {handler(ship, 5)} {handler.Invoke(count: 3, item: ship)}");

        int counter = 0;
        EventHandler<LogEventArgs>? onLogged = null;
        onLogged = (sender, e) =>
        {
            counter += e.Text.Length;
            ((Asset)sender!).Logged -= onLogged;
        };
        ship.Logged += onLogged;
        ship.Log("once");
        ship.Log("twice");
        report.Add(counter);

        Func<Func<Vessel, int>, Func<Boat, int>, int> compose = (f, g) => f(ship) * g(ship);
        report.Add($"{compose(v => v.Crew + 1, b => b.Name.Length)} {Curry<Boat>(ship)(2)(3)}");

        static string Handle(Vessel vessel, int count) => $"{vessel.Name.Length}*{count}";

        static Func<int, Func<int, double>> Curry<T>(T boat) where T : Vessel => a => b => boat.Draft * a + b;
    }
}
