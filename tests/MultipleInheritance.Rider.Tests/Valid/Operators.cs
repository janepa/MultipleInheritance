using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Tests;

public class Distance
{
    public double Km { get; set; }
    public static Distance operator +(Distance a, Distance b) => new() { Km = a.Km + b.Km };
    public static Distance operator *(Distance a, double factor) => new() { Km = a.Km * factor };
    public static bool operator <(Distance a, Distance b) => a.Km < b.Km;
    public static bool operator >(Distance a, Distance b) => a.Km > b.Km;
    public void operator +=(double km) => Km += km;
    public static implicit operator double(Distance a) => a.Km;
}

public partial class Detour : Horse, Distance { }
public class LongDetour : Detour { }

/// <summary>The list implements some of the interface explicitly.</summary>
public partial class Herd : Bird, List<Horse>, IEnumerable<Horse> { }
public partial class Stock : Bird, Dictionary<string, int>, IDictionary<string, int>, ICollection { }

/// <summary>The same interfaces, and more, without listing them.</summary>
public partial class Flock : Horse, List<Bird> { }
public partial class FlockOnTour : Bird, Flock { }
public class Hatch : IDisposable, IComparable<Hatch> { void IDisposable.Dispose() { } public int CompareTo(Hatch? other) => 0; }
public partial class Nest : Bird, Hatch { }
public partial class Roost : Hatch, Horse { }
public partial class OpenNest : Hatch, Coop { public void Dispose() => ((IDisposable)AsCoop).Dispose(); }
public class Coop : IDisposable { void IDisposable.Dispose() { } }

/// <summary>What embedded bases can do like real ones.</summary>
public static class LikeRealBases
{
    public static double Operators(Detour detour, Distance distance, LongDetour far)
    {
        detour += 1.5;
        Distance sum = detour + detour + distance + far;
        double km = detour * 2;
        return detour < distance && distance > detour ? Math.Sqrt(detour) : sum.Km + km;
    }

    public static int Interfaces(Herd herd, Stock stock)
    {
        herd.Add(new Horse());
        var created = new Herd { new Horse { Speed = 1 }, new Pony() };
        int speed = created.Concat(herd).Where(h => h.Speed > 0).Sum(h => h.Speed);
        IDictionary<string, int> dictionary = stock;
        return speed + dictionary.Count + (from horse in herd select horse.Legs).Count();
    }

    public static int Inherited(Flock flock, FlockOnTour tour, Nest nest, Roost roost, OpenNest open)
    {
        IEnumerable<Bird> birds = flock;
        IList<Bird> list = tour;
        list.Add(new Bird());
        using (nest) { }
        using IDisposable first = roost, second = open;
        foreach (Bird bird in list) { Overload(bird); }
        return Wings(flock) + Wings(tour) + birds.Count() + flock.Sum(b => b.Wings) + Compare(nest) + (first is Roost ? 1 : 0)
            + new Flock { new Bird(), new Seahorse() }.OfType<Seahorse>().Count();

        static int Wings(IEnumerable<Bird> birds) => birds.Sum(b => b.Wings);
        static int Compare<T>(T item) where T : IComparable<Hatch>, IDisposable => item.CompareTo(null);
    }

    /// <summary>The common type of a type and its embedded base is the base.</summary>
    public static int CommonTypes(Seahorse seahorse, Bird bird, bool flag, Seahorse? none)
    {
        var a = flag ? seahorse : bird;
        var b = flag switch { true => bird, false => seahorse };
        var c = new[] { seahorse, bird };
        Func<Bird> d = () => flag ? bird : seahorse;
        foreach (Seahorse e in c) { Overload(e); }
        Overload(bird);
        return a.Wings + b.Wings + c[0].Wings + d().Wings + (none ?? bird).Wings + (seahorse == bird ? 1 : 0);
    }

    /// <summary>Objects of related types can be the same object.</summary>
    public static bool SameObject(Seahorse seahorse, Horse horse, Bird bird) =>
        bird == seahorse || seahorse != bird || horse == bird || horse == seahorse;

    private static void Overload(object o) { }
    private static void Overload(Seahorse s) => s.Speed++;
}
