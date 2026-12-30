using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>How a type and its bases are created.</summary>
public sealed class ConstructionTests : ProgramTests
{
    [Fact]
    public Task LongConstructorWithBranches() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "";

            public X(int a)
            {
                for (int i = 0; i < a; i++)
                {
                    if (i == 3)
                    {
                        if (a > 100)
                            return;
                        Seats += i * 7 + a;
                        if (Seats == 77)
                        {
                            Seats--;
                            return;
                        }
                    }

                    Seats += i;
                    Draft += Seats * 0.5;
                    if (Draft > 1000)
                    {
                        Draft = 1;
                        return;
                    }

                    try
                    {
                        Seats += a / (i - 2);
                    }
                    catch (DivideByZeroException)
                    {
                        Seats = 0;
                        if (a == 200)
                            return;
                    }
                    finally
                    {
                        Draft++;
                    }
                }
            }
        }

        static class P
        {
            static void Main()
            {
                Boat b = new X(10);
                Chk.Ok(b is X);
                Boat c = new X(200);
                Chk.Ok(c is X);
            }
        }
        """);

    [Fact]
    public Task Constructor_SeesTheObjectBehindItsBases() => Runs("""
        public class Radio
        {
            public event Action<Radio>? Received;
            public void Receive() => Received?.Invoke(this);
            public object Self => this;
        }
        public partial class Ship : Car, Boat, Radio
        {
            public string Log = "";
            public Ship()
            {
                Boat boat = this;
                Log += boat is Ship ? "1" : "-";
                Log += ReferenceEquals((Ship)boat, this) ? "2" : "-";
                Log += (Car)boat == this ? "3" : "-";
                Received += radio => Log += radio is Ship and Boat ? "4" : "-";
                Receive();
                Log += Self is Car ? "5" : "-";
            }
            public Ship(int seats) : this() { Log += Self is Ship ? "6" : "-"; Seats = seats; }
            public Ship(Boat boat, string log) : this(boat, new Radio()) { Log += log + (boat is Ship ? "7" : "-"); }
        }
        public class Ferry : Ship { public Ferry() { Log += Self is Ferry ? "8" : "-"; } }
        static class P
        {
            static void Main()
            {
                Chk.Eq("12345", new Ship().Log);
                Chk.Eq("123456", new Ship(3).Log);
                Chk.Eq("x7", new Ship(new Boat(), "x").Log);
                Chk.Eq("123458", new Ferry().Log);
            }
        }
        """);

    [Fact]
    public Task ConstructorWithOverriddenAndOtherBases() => Runs("""
        public class Radio
        {
            public string Log = "";
            public Radio() => Log += Greet();
            public virtual string Greet() => "radio";
            public object Self => this;
        }
        public partial class Ship : Car, Radio, Boat
        {
            public readonly bool Linked;
            public override string Greet() => "ship";
            public Ship()
            {
                Linked = Self is Ship && (Boat)this is Radio && (Radio)this is Boat;
            }
        }
        static class P
        {
            static void Main()
            {
                var ship = new Ship();
                Chk.Ok(ship.Linked);
                Chk.Eq("ship", ship.Log);
            }
        }
        """);

    [Fact]
    public Task GenericClassWithPrimaryConstructor() => Runs("""
        public partial class Pair<T>(T value) : Car, Boat
        {
            public T Value => value;
            public bool Linked() => (Boat)this is Pair<T>;
        }
        static class P
        {
            static void Main()
            {
                Chk.Ok(new Pair<int>(3).Linked());
                Chk.Eq(3, new Pair<int>(3).Value);
            }
        }
        """);

    [Fact]
    public Task Constructors_RunInTheSameOrderAsBefore() => Runs("""
        public class Part
        {
            public static string Order = "";
            public string Log = "";
            public Part() { Order += "part;"; Log += Label(); }
            public virtual string Label() => "part";
        }
        public class Frame { public Frame() => Part.Order += "frame;"; }
        public partial class Door : Frame, Part { public Door() { Part.Order += "door;"; } public Door(int x) : this() { } }
        public class BigDoor : Door
        {
            private readonly string _color = "red";
            public BigDoor() : base(1) { }
            public override string Label() => _color + base.Label() + ((Part)this is BigDoor);
        }

        static class P
        {
            static void Main()
            {
                _ = new Door();
                Chk.Eq("part;frame;door;", Part.Order);
                Part.Order = "";
                Chk.Eq("redpartTrue", new BigDoor().Log);
                Chk.Eq("part;frame;door;", Part.Order);
            }
        }
        """);

    [Fact]
    public Task SameBasePassedToTwoObjects() => Runs("""
        [Inherits<Boat>, Inherits<Engine>]
        public partial class R
        {
        }

        static class P
        {
            static void Main()
            {
                var b = new Boat();
                var r = new R(b, new Engine { Power = 1 });
                var s = new R(b, new Engine { Power = 2 });
                object o = r;
                Chk.Ok(o is Boat and Engine { Power: 1 });
                Chk.Ok(o is Boat and R z && z == r);
            }
        }
        """);

    [Fact]
    public Task PrimaryConstructor() => Runs("""
        public partial class X(int a, string b = "q") : Car, Boat, Engine
        {
            public new string Name => b + a;
        }

        static class P
        {
            static void Main()
            {
                var x = new X(3);
                Chk.Eq("q3", x.Name);
                Chk.Eq(4, x.Seats);
                Boat b = x;
                Chk.Ok(b is X);
                Chk.Ok(b is Car);
            }
        }
        """);

    [Fact]
    public Task PrimaryConstructor_PassesArgumentsToTheRealBase() => Runs("""
        public class V(int n)
        {
            public int N = n;
        }

        public partial class X(int a) : V(a), Boat
        {
        }

        static class P
        {
            static void Main()
            {
                var x = new X(3);
                Chk.Eq(3, x.N);
                Chk.Ok((object)(Boat)x is V { N: 3 });
            }
        }
        """);

    [Fact]
    public Task BasesThatNeedOneOfTheirOwnBases() => Runs("""
        public class Radio(string station)
        {
            public string Station => station;
        }

        public class Wing { }
        public partial class First : Car, Radio { }

        public partial class Second : First, Wing
        {
            public Second(string station) : base(new Radio(station)) { }
        }

        public partial class Third : Wing, First
        {
            public Third(string station) : this(new First(new Radio(station))) { }
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("FM", new Second("FM").Station);
                Chk.Ok(new Second("FM") is Wing and Radio);
                Chk.Eq("AM", new Third("AM").Station);
            }
        }
        """);

    [Fact]
    public Task TypeCreatedByAFramework_HasOnePublicConstructor() => Runs("""
        namespace Microsoft.AspNetCore.Mvc { public abstract class ControllerBase { } }
        namespace Microsoft.AspNetCore.Components { public interface IComponent { } }
        namespace Xunit { public class FactAttribute : Attribute { } public class TheoryAttribute : FactAttribute { } }
        public partial class HomeController : Microsoft.AspNetCore.Mvc.ControllerBase, Boat
        {
            public HomeController(Plane plane) => Wings = plane.Wings; public int Wings;
        }
        public partial class Page : Car, Boat, Microsoft.AspNetCore.Components.IComponent { }
        public partial class CarTests : Car, Boat { [Xunit.Theory] public void Test() { } }
        public class SharedTests { [Xunit.Fact] public void Test() { } }
        public partial class MoreTests : Car, SharedTests { }
        public partial class Ordinary : Car, Boat { public void Test() { } }
        static class P
        {
            static void Main()
            {
                Chk.Eq(typeof(Plane), typeof(HomeController).GetConstructors().Single().GetParameters().Single().ParameterType);
                Chk.Eq(1, typeof(Page).GetConstructors().Length);
                Chk.Eq(1, typeof(CarTests).GetConstructors().Length);
                Chk.Eq(1, typeof(MoreTests).GetConstructors().Length);
                Chk.Eq(2, typeof(Ordinary).GetConstructors().Length);
                Chk.Eq(3.0, new CarTests(new Boat { Draft = 3 }).Draft);
            }
        }
        """);

    [Fact]
    public Task ConstructorsWithTuplesThatOnlyDifferInNames() => Compiles("""
        public class Van((int X, int Y) size) { public int Width => size.X; }

        public partial class Camper : Van, Boat
        {
            public Camper(string s) : base((1, 2)) { }
            public Camper(Boat boat, (int A, int B) size) : base(size) { }
        }
        """);
}
