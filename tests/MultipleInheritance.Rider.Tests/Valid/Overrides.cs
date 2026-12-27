using System;
using System.IO;
using System.Threading.Tasks;

namespace Tests;

public class Store
{
    public virtual string Read(int id) => "";
    public virtual string Read(string name) => name;
    public virtual T Convert<T>(T value) => value;
    protected virtual void OnSaved(ref int count, out bool ok) => ok = count > 0;
    public virtual int this[string key] { get => key.Length; set { } }
    public virtual string Title { get; set; } = "";
    public virtual event EventHandler? Changed { add { } remove { } }
}

public class Gate { public int Width = 2; }
public abstract class Shape { public abstract double Area(); public virtual string Label() => "shape"; }

/// <summary>Overrides every kind of member of an embedded base, and calls the base's own.</summary>
public partial class Archive : Horse, Store, Shape
{
    public override string Read(int id) => base.Read(id).Trim();
    public override string Read(string name) => base.Read(name) + base.Read(1);
    public override T Convert<T>(T value) => base.Convert(value);
    protected override void OnSaved(ref int count, out bool ok) => base.OnSaved(ref count, out ok);
    public override int this[string key] { get => base[key] + 1; set => base[key] = value; }
    public override string Title { get => base.Title.Trim(); set => base.Title = value; }
    public override event EventHandler? Changed { add => base.Changed += value; remove => base.Changed -= value; }
    public override double Area() => base.Speed;
    public override string Label() => base.Legs.ToString();
}

/// <summary>The real base class wins where both have the member.</summary>
public partial class Journal : Machine, StringWriter
{
    public Journal() : base("journal") { }
    public override string Describe() => base.Describe();
    public override void Write(char value) => base.Write(char.ToUpper(value));
    public override Task WriteLineAsync(string? value) => base.WriteLineAsync(value);
    public override string ToString() => base.ToString() ?? "";
}

/// <summary>Members of an embedded base that are hidden on purpose.</summary>
public partial class Attic : Machine, Store, Gate
{
    public Attic() : base("attic") { }
    public new string Read(int id) => "attic " + base.Read(id);
    public new string Title { get; set; } = "attic";
    public new int Width = 3;
}

/// <summary>An abstract base with nothing to override, and one whose members are left to a derived class.</summary>
public abstract class Observable { public event Action? Changed; protected void OnChanged() => Changed?.Invoke(); }
public partial class Account : Gate, Observable { public void Add() => OnChanged(); }
public abstract partial class Tile : Gate, Shape { public string Text() => Label() + Area(); }
public class SquareTile : Tile { public override double Area() => 4; public override string Label() => "square " + base.Label(); }
public static class Accounts { public static (Account, Tile) Create() => (new Account(), new SquareTile()); }

/// <summary>Init accessors, and return types that are more specific.</summary>
public class Part { public virtual int Number { get; init; } = 1; public virtual object Tag() => ""; public virtual Gate? Owner => null; }
public partial class Wheel : Gate, Part
{
    public override int Number { get => base.Number; init => base.Number = value + 1; }
    public Wheel() { base.Number = 2; }
    public override string Tag() => "wheel" + base.Tag();
    public override Account Owner => new();
}

public class DerivedArchive : Archive { public override string Read(int id) => base.Read(id); }

/// <summary>Overrides what its base class doesn't: the generated members there are virtual.</summary>
public class LoudWriter : LoudBase
{
    public override void WriteLine(string? value) => base.WriteLine(value?.Trim());
    public override Task WriteAsync(char value) => base.WriteAsync(value);
    protected override void Dispose(bool disposing) => base.Dispose(disposing);
}

/// <summary>The same when that class overrides nothing of the embedded base.</summary>
public class LockedGate : GateWithStore { public override string Read(int id) => "locked " + base.Read(id); }
public partial class GateWithStore : Gate, Store { }

public record Spot(int X, int Y) { public virtual string Text() => X + "," + Y; }
public partial class Marker : Gate, Spot { public Marker() : this(new Spot(1, 2)) { } public override string Text() => base.Text(); }
public class LoudMarker() : Marker(new Spot(3, 4)) { public override string Text() => base.Text() + "!"; }

public class Sign(string text) { public virtual string Text() => text; }
public partial class Banner : Gate, Sign { public Banner(string text) : this(new Sign(text)) { } public override string Text() => base.Text().ToUpper(); }

public partial class LoudBase : Gate, System.IO.StringWriter
{
    public override void Write(char value) => base.Write(char.ToUpper(value));
}
