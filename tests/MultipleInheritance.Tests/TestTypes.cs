using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace MultipleInheritance.Tests;

public class Animal
{
    public string Name { get; set; } = "animal";
}

public class Horse : Animal, IComparable<Horse>
{
    public int Speed { get; set; } = 10;

    public int CompareTo(Horse? other) => Speed.CompareTo(other?.Speed ?? 0);
}

public class Bird : Animal
{
    public int Wings { get; set; } = 2;

    public string Sing(string tune = "la", params int[] repeats) => $"{tune} x{repeats.Length}";
}

public struct Point
{
    public int X;
    public int Y;

    public void Offset(int dx, int dy)
    {
        X += dx;
        Y += dy;
    }
}

public struct Tag
{
    public string Label { get; set; }
}

[Inherits<Horse>]
[Inherits<Bird>]
[Inherits<Point>]
public partial class Showjumper
{
    // Name comes from Animal via both Horse and Bird: resolve the ambiguity explicitly.
    public string Name
    {
        get => AsHorse.Name;
        set => AsHorse.Name = AsBird.Name = value;
    }
}

/// <summary>Inherits from a type that itself uses multiple inheritance.</summary>
[Inherits<Showjumper>]
[Inherits<Tag>]
public partial class ArmoredShowjumper
{
}

[Inherits<Point>]
[Inherits<Tag>]
public partial struct TaggedPoint
{
}

[Inherits<int>]
[Inherits<Tag>]
public partial class Score
{
    public Score(int value, string label)
        : this(value, new Tag { Label = label })
    {
    }
}

/// <summary>A hand-written constructor that does not chain to a generated one.</summary>
[Inherits<Bird>]
[Inherits<Tag>]
public partial class Falcon
{
    public Falcon(int wings)
    {
        Wings = wings;
    }
}

public class Unrelated
{
}

public sealed record Stable(Showjumper Resident, object Boxed);

#pragma warning disable MI0023 // Horse and Bird are both an Animal on purpose
/// <summary>The base-list syntax: Horse is the real base class; Bird and Point are embedded.</summary>
public partial class Seahorse : Horse, Bird, Point, ISwimmer
{
}

/// <summary>An interface that a type using multiple inheritance implements; none of its bases does.</summary>
public interface ISwimmer
{
}

/// <summary>The base-list syntax on a struct, next to an attribute.</summary>
[Inherits<Tag>]
public partial struct Mooring : Point, Bird
{
}

/// <summary>A real base class (Horse) next to embedded ones: type tests on Horse are plain C#.</summary>
[Inherits<Bird>]
[Inherits<Point>]
public partial class Stallion : Horse
{
}
#pragma warning restore MI0023

/// <summary>Bases with no parameterless constructor: a shared default (Encoding.Default, TimeProvider.System).</summary>
[Inherits<Bird>]
[Inherits<Encoding>]
[Inherits<TimeProvider>]
public partial class ClockBird
{
}

/// <summary>A base with no default at all (Uri): a generated constructor takes just that one.</summary>
[Inherits<Bird>]
[Inherits<Uri>]
public partial class HomingPigeon
{
}

/// <summary>A class and two struct bases, to chain tests across them with 'and'.</summary>
[Inherits<Bird>]
[Inherits<DateTime>]
[Inherits<Point>]
public partial class Lyrebird
{
}

/// <summary>A struct base that inherits a struct itself, in the base list.</summary>
public partial struct Depth : int
{
}

/// <summary>Struct bases of struct bases: the int inside Depth, the Point and Tag inside TaggedPoint.</summary>
public partial class Diver : Bird, Depth, TaggedPoint
{
}

public class Saddle
{
    public int Size { get; set; } = 1;
}

/// <summary>A real base class that uses multiple inheritance itself (Seahorse: Horse, Bird, Point), plus an embedded Saddle.</summary>
public partial class SaddledSeahorse : Seahorse, Saddle
{
}

/// <summary>A generic class: List&lt;T&gt; is the real base class, a struct is embedded.</summary>
public partial class Flock<T> : List<T>, Tag
{
}

public class Journal
{
    public List<string> Entries { get; } = new();

    public virtual void Record(string entry) => Entries.Add(entry);
}

/// <summary>Overrides a member of an embedded base (Journal), and calls the base's own implementation.</summary>
public partial class Courier : Bird, Journal
{
    public override void Record(string entry) => base.Record(entry.ToUpperInvariant());
}

/// <summary>A collection base: foreach, Add and Count come from List&lt;string&gt;.</summary>
[Inherits<Bird>]
[Inherits<List<string>>]
public partial class Songbird
{
}

public class Boat
{
    public const double MaxDraft = 2.5;

    public double Draft { get; set; } = 0.5;

    public static Boat Create() => new() { Draft = 1.5 };

    public string Sail() => "sailing";

    protected bool IsAfloat() => Draft <= MaxDraft;
}

public static class BoatExtensions
{
    public static string Moor(this Boat boat) => $"moored in {boat.Draft:0} m";
}

/// <summary>Uses a protected member of an embedded base (Boat), and hides a member that isn't virtual.</summary>
public partial class Amphibian : Horse, Boat
{
    public bool CanSwim => IsAfloat();

    public string Sail() => "wheels up, " + base.Sail();
}

public class RescueAmphibian : Amphibian
{
}

/// <summary>A record: <c>with</c> copies the embedded Boat too.</summary>
[Inherits<Boat>]
public partial record Voyage(string Destination);

public class Row
{
    private readonly int[] _cells = new int[3];

    public virtual ref int this[int index] => ref _cells[index];
}

/// <summary>Overrides an indexer that returns by reference.</summary>
public partial class CountingRow : Bird, Row
{
    public int Uses { get; private set; }

    public override ref int this[int index]
    {
        get
        {
            Uses++;
            return ref base[index];
        }
    }
}

[JsonDerivedType(typeof(Ferry), "ferry")]
public class Vessel
{
    public int Seats { get; set; }
}

public partial class Ferry : Vessel, Boat
{
}

public class Distance
{
    public double Km { get; set; }

    public static Distance operator +(Distance a, Distance b) => new() { Km = a.Km + b.Km };

    public static Distance operator *(Distance a, double factor) => new() { Km = a.Km * factor };

    public static bool operator <(Distance a, Distance b) => a.Km < b.Km;

    public static bool operator >(Distance a, Distance b) => a.Km > b.Km;

    public static implicit operator double(Distance a) => a.Km;
}

public class Log
{
    public event Action<Log>? Written;

    public object Self => this;

    public void Write() => Written?.Invoke(this);
}

/// <summary>Has the operators of a base, implements an interface with an embedded list, and uses its bases in its constructor.</summary>
public partial class Expedition : Distance, List<Horse>, Log, IEnumerable<Horse>
{
    public Expedition()
    {
        Written += log => SawItself = log is Expedition && Self is Distance;
        Write();
    }

    public bool SawItself { get; private set; }
}

public partial class Detour : Animal, Distance
{
}
