using System.Collections.Generic;
using MultipleInheritance;

namespace Tests;

public partial class InterfaceFirst : IThing, Horse, Bird { }
public partial class StructFirst : Point, Horse, Bird { public int Total() => X + Speed + Wings + Legs; }
public partial class OnlyStructs : Point, Dial { public int Total() => X + Value; }
public partial struct StructOfStructs : Point, Dial { public int Total() => X + Value; }
public partial record RecordOfTwo : RecordBase, Bird { public int Total() => Number + Wings; }
public record RecordBase { public int Number { get; init; } }
[Inherits<Point>] public partial class BothForms : Horse, Bird { public int Total() => X + Speed + Wings; }
public partial class TwoParts : Horse, Bird { }
public partial class TwoParts : IThing { public int Total() => Speed + Wings; }
public partial class Generic<T> : List<T>, Bird where T : class { public T First() => this[0]; }
public class Derived : Seahorse { public int Total() => Speed + Wings + X + base.Speed; }

public partial class Outer<T>
{
    public partial class Nested : Horse, Bird { public int Total() => Speed + Wings; }
}

/// <summary>The real base class: constructor arguments, protected members, base calls and overrides.</summary>
public class Machine(string model)
{
    public string Model { get; } = model;
    protected int Hours { get; set; }
    public virtual string Describe() => Model;
}

public partial class Tractor(string model) : Machine(model), Bird
{
    public override string Describe() => $"{base.Describe()} {base.Model} {Hours} {base.Hours} {Wings}";
}

public static class Conversions
{
    public static Machine ToRealBase(Tractor tractor) => tractor;
    public static Bird ToEmbedded(Tractor tractor) => tractor;
    public static Tractor Back(Bird bird) => (Tractor)bird;
    public static int Members(Generic<string> list) => list.Count + list.Wings + list.First().Length;
}
