using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Operators and conversions of the bases.</summary>
public sealed class OperatorTests : ProgramTests
{
    [Fact]
    public Task OperatorsOfAnEmbeddedBase() => Runs("""
        public class Money
        {
            public int V;
            public static Money operator +(Money a, Money b) => new()
            {
                V = a.V + b.V
            };
            public static bool operator>(Money a, Money b) => a.V > b.V;
            public static bool operator <(Money a, Money b) => a.V < b.V;
            public static implicit operator int (Money m) => m.V;
            public static explicit operator Money(int i) => new()
            {
                V = i
            };
        }

        public partial class X : Car, Money
        {
        }

        static class P
        {
            static void Main()
            {
                var a = new X
                {
                    V = 2
                };
                var b = new Money
                {
                    V = 3
                };
                Chk.Eq(5, (a + b).V);
                Chk.Ok(b > a);
            }
        }
        """);

    [Fact]
    public Task OperatorsWithTheTypeAsOperand() => Runs("""
        public partial struct V : System.Numerics.Vector3, Tag
        {
        }

        static class P
        {
            static void Main()
            {
                var a = new V
                {
                    X = 1
                };
                var b = new V
                {
                    X = 2
                };
                var c = a + System.Numerics.Vector3.One;
                Chk.Eq(2f, c.X);
                var d = a.AsVector3 + b;
                Chk.Eq(3f, d.X);
            }
        }
        """);

    [Fact]
    public Task OperatorOfTwoBases_IsLeftOut() => Reports("CS0019", """
        public class Liters
        {
            public double Amount;
            public static double operator +(Liters a, Liters b) => a.Amount + b.Amount;
            public static double operator *(Liters a, int n) => a.Amount * n;
        }
        public class Meters
        {
            public double Length;
            public static double operator +(Meters a, Meters b) => a.Length + b.Length;
            public static double operator -(Meters a, Meters b) => a.Length - b.Length;
        }
        public partial class Hose : Car, Liters, Meters { }
        static class P
        {
            static double M(Hose a, Hose b) => a + b;
            static double N(Hose a, Hose b) => (Liters)a + b;
            static double O(Hose a, Hose b) => a - b + a * 2;
        }
        """);

    [Fact]
    public Task OperatorOfTheRealBaseClass_ComesFirst() => Runs("""
        public class Liters { public static string operator +(Liters a, Liters b) => "liters"; }
        public class Meters
        {
            public static string operator +(Meters a, Meters b) => "meters";
            public static string operator -(Meters a, Meters b) => "minus";
        }
        public partial class Hose : Liters, Meters { }
        static class P
        {
            static void Main()
            {
                var hose = new Hose();
                Chk.Eq("liters", hose + hose);
                Chk.Eq("minus", hose - hose);
                Chk.Eq("meters", (Meters)hose + new Meters());
            }
        }
        """);

    [Fact]
    public Task OperatorsAndConversionsOfAStruct() => Runs("""
        public struct Meters(double value)
        {
            public double Value = value;
            public static Meters operator +(Meters a, Meters b) => new(a.Value + b.Value);
            public static Meters operator *(double n, Meters a) => new(n * a.Value);
            public static bool operator <(Meters a, Meters b) => a.Value < b.Value;
            public static bool operator >(Meters a, Meters b) => a.Value > b.Value;
            public void operator +=(double more) => Value += more;
            public static implicit operator double(Meters a) => a.Value;
            public static explicit operator int(Meters a) => (int)a.Value;
        }
        public partial class Rope : Car, Meters { }
        public partial struct Cable : Meters { }
        static class P
        {
            static void Main()
            {
                var rope = new Rope { Value = 2.5 };
                Chk.Eq(5.0, (rope + rope).Value);
                Chk.Eq(5.0, (2 * rope).Value);
                Chk.Ok(rope < new Meters(3));
                rope += 1.5;
                Chk.Eq(4.0, rope.Value);
                double value = rope;
                Chk.Eq(4.0, value);
                Chk.Eq(4, (int)rope);
                Chk.Eq(2.0, Math.Sqrt(rope));

                var cable = new Cable { Value = 1.5 };
                cable += 1;
                Chk.Eq(5.0, (cable + cable).Value);
                Chk.Eq(2, (int)cable);
                Chk.Ok(cable > new Meters(1));
            }
        }
        """);

    [Fact]
    public Task OperatorsOfDotNetTypes() => Runs("""
        public partial class Voyage : Car, DateTime { }
        public partial class Stay : Boat, TimeSpan { }
        static class P
        {
            static void Main()
            {
                var voyage = new Voyage(new DateTime(2026, 1, 2));
                Chk.Eq(new DateTime(2026, 1, 3), voyage + TimeSpan.FromDays(1));
                Chk.Eq(TimeSpan.FromDays(1), voyage - new DateTime(2026, 1, 1));
                Chk.Ok(voyage > new DateTime(2026, 1, 1));
                Chk.Eq(TimeSpan.FromHours(4), new Stay(TimeSpan.FromHours(2)) * 2);
                Chk.Eq(TimeSpan.FromHours(-2), -new Stay(TimeSpan.FromHours(2)));
            }
        }
        """);

    [Fact]
    public Task ConversionOfTwoBases_IsLeftOut() => Reports("CS0029", """
        public class Liters { public static implicit operator double(Liters a) => 1; }
        public class Meters
        {
            public static implicit operator double(Meters a) => 2; public static implicit operator Guid(Meters a) => Guid.Empty;
        }
        public partial class Hose : Car, Liters, Meters { }
        static class P
        {
            static double M(Hose hose) => hose;
            static double N(Hose hose) => (Meters)hose;
            static Guid O(Hose hose) => hose;
        }
        """);

    [Fact]
    public Task SwitchOnAnObjectThatConvertsToANumber() => Runs("""
        public class Meters
        {
            public static implicit operator int(Meters a) => 7; public static implicit operator bool(Meters a) => true;
        }
        public partial class Rope : Car, Meters { }
        static class P
        {
            static string Name(Rope rope)
            {
                switch (rope)
                {
                    case Meters: return "meters";
                    default: return "other";
                }
            }
            static void Main()
            {
                Chk.Eq("meters", Name(new Rope()));
                int length = new Rope();
                Chk.Eq(7, length);
                Chk.Ok(new Rope() ? true : false);
            }
        }
        """);

    [Fact]
    public Task ImplicitConversionToString_NeedsTheBase() => Reports("CS0029", """
        public class Label
        {
            public static implicit operator string(Label a) => "l"; public static explicit operator char(Label a) => 'c';
        }
        public partial class Sign : Car, Label { }
        static class P
        {
            static string M(Sign sign) => sign;
            static string N(Sign sign) => (Label)sign;
            static char O(Sign sign) => (char)sign;
        }
        """);

    [Fact]
    public Task Equality_ComparesWholeObjects() => Runs("""
        public class Structure { }
        public class Hull : Structure { }
        public class SteelHull : Hull { }
        public class Wheels : Structure { }
        public partial class Amphibian : Car, Hull, Wheels
        {
            public Amphibian() { }
            public Amphibian(Hull hull) : this(hull, new Wheels()) { }
        }
        public partial class Convoy : object, Amphibian { }
        static class P
        {
            static void Main()
            {
                var amphibian = new Amphibian();
                Car car = amphibian;
                Hull hull = amphibian;
                Wheels wheels = amphibian;
                Chk.Eq(true, hull == wheels);
                Chk.Eq(true, car == hull && wheels == car && amphibian == wheels);
                Chk.Eq(false, new Hull() == wheels || new Amphibian() == hull);

                Structure first = hull, second = wheels;
                Chk.Eq(false, first == second);
                Chk.Eq(false, (object)hull == (object)amphibian);
                Chk.Eq(false, ReferenceEquals(hull, amphibian));

                var steel = new SteelHull();
                Chk.Eq(true, new Amphibian(steel) == steel);

                var convoy = new Convoy();
                Hull inner = convoy.AsAmphibian;
                Chk.Eq(true, convoy == convoy.AsAmphibian && convoy == inner);
            }
        }
        """);

    /// <summary>For C#, the names in a tuple don't make another type. So neither conversion is generated.</summary>
    [Fact]
    public Task ConversionsToTuplesThatOnlyDifferInNames_AreLeftOut() => Compiles("""
        public struct Point { public static implicit operator (int X, int Y)(Point p) => (1, 2); }
        public struct Size { public static implicit operator (int W, int H)(Size s) => (3, 4); }
        public partial struct Rect : Point, Size { }
        """);
}
