using System;
using MultipleInheritance;

namespace Tests;

public class Animal { }
public class Horse : Animal { public int Speed; public virtual void Run() { } }
public class Bird { public int Wings; }
public class Unrelated { }
public struct Point { public int X; }
public struct Dial { public int Value; }
public struct Needle { public int Angle; }
public interface IThing { }
public sealed class Locked { }
public static class Util { }
public ref struct Window { }
public enum Paint { Red }

[Inherits<Bird>, Inherits<DateTime>] public partial class Parrot { }
[Inherits<Horse>, Inherits<Point>] public partial class Rider { }
public partial class Seahorse : Horse, Bird, Point, IThing { }
public partial struct Buoy : Point, Bird { }
public partial struct Gauge : Dial, Needle { }

public partial class Racehorse : Horse, Glider
{
    private int _own;
    public int Own() => _own + base._own; //! error
    public void NotInherited() => base.NoSuchMember(); //! error
}
public static class RacehorseUser { public static void Use(Racehorse r) => r.Glide(); } //! error
public class Glider { protected void Glide() { } }
