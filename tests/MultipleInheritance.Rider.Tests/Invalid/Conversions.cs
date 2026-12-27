using System;

namespace Tests;

public struct Counter { public int Count; public void Add() => Count++; public readonly int Twice() => Count * 2; }
public class Meter { public Counter Total; }
public partial class Dashboard : Horse, Meter { }

public class Knob { public virtual int Value() => 1; }
public partial class Panel : Horse, Knob { }
public class WidePanel : Panel
{
    public WidePanel() { }
    public WidePanel(Knob knob) : base(knob) { } //! MI0015
    public override int Value() => base.Value() + 1;
}

public class Liters { public static int operator +(Liters a, Liters b) => 1; public static implicit operator string(Liters a) => ""; }
public class Meters { public static int operator +(Meters a, Meters b) => 2; }
public partial class Hose : Liters, Meters { }
public partial class Pipe : Horse, Liters, Meters { }

public class Part { public virtual int Number { get; init; } }
public partial class Renumbered : Horse, Part
{
    public override int Number { get => base.Number; init => base.Number = value; }
    public void Later() => base.Number = 2; //! error
}

/// <summary>What stays an error, as with a real base class.</summary>
public static class Conversions
{
    public static Seahorse Down1(Bird bird) => bird; //! error
    public static Seahorse Down2(Bird bird) { Seahorse s = bird; return s; } //! error
    public static void Down3(Bird bird) => OnlySeahorse(bird); //! error
    public static Seahorse Down4(Seahorse s, Bird bird, bool flag) => flag ? s : bird; //! error
    public static Seahorse Down5(Bird bird) => (Seahorse)bird;
    private static void OnlySeahorse(Seahorse s) { }

    public static int OneBase(Hose a, Hose b) => a + b;
    public static int TwoBases(Pipe a, Pipe b) => a + b; //! error
    public static int Unrelated(Horse a, Horse b) => a + b; //! error
    public static string Text(Pipe a) => a; //! error

    public static void Copy(Dashboard d) => d.Total.Add(); //! MI0014
    public static int NoCopy(Dashboard d) => d.Total.Twice();
    public static void Field(Dashboard d) => d.AsMeter.Total.Add();
    public static void PartOfACopy(Dashboard d) => d.Total.Count = 3; //! error
}

/// <summary>An interface that two bases have, and one that would change the text of the type.</summary>
public static class Interfaces
{
    public static IDisposable Ambiguous(Airlock airlock) => airlock; //! error
    public static IFormattable Text(Birthday day) => day; //! error
}

public partial class Birthday : Horse, DateTime { }

public class InnerDoor : IDisposable { void IDisposable.Dispose() { } }
public class OuterDoor : IDisposable { void IDisposable.Dispose() { } }
public partial class Airlock : Horse, InnerDoor, OuterDoor { } //! MI0017
public partial class LeftOpen : InnerDoor, OuterDoor { } //! MI0016

/// <summary>An override has the constraints of the method in the embedded base, and no others.</summary>
public class Dock { public virtual void Moor<T>(T boat) where T : class, IDisposable { } }
public partial class Marina : Horse, Dock
{
    public override void Moor<T>(T boat)
    {
        boat.Dispose();
        boat.Sail(); //! error
        base.Moor(boat);
    }
}
public class Harbor : Marina
{
    public override void Moor<T>(T boat)
    {
        boat.Dispose();
        boat.Sail(); //! error
        base.Moor(boat);
        base.Moor(1); //! error
    }
}
