using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Real base classes without a parameterless constructor.</summary>
public sealed class RealBaseConstructorTests : ProgramTests
{
    [Fact]
    public Task NoParameterlessConstructor() => Runs("""
        public class Van(string model)
        {
            public string Model => model;
        }

        public class Radio(string station)
        {
            public string Station => station;
        }

        public partial class Own : Van, Boat, Engine
        {
            public Own(string model) : base(model)
            {
                Draft = 3;
            }
        }

        public partial class Chained : Van, Radio
        {
            public Chained(string model, string station) : this(new Radio(station), model)
            {
            }
        }

        public partial class Same : Van, Boat
        {
            public Same(Boat boat, string model) : base(model)
            {
                AsBoat.Draft = boat.Draft;
            }
        }

        public abstract partial class Shape : Van, Boat
        {
            protected Shape() : base("shape")
            {
            }
        }

        public class Round : Shape
        {
        }

        static class P
        {
            static void Main()
            {
                var own = new Own("T1");
                Chk.Eq("T1", own.Model);
                Chk.Eq(3.0, own.Draft);
                Chk.Ok((object)(Boat)own is Van { Model: "T1" } and Own);
                Chk.Eq("T2", new Own(new Boat { Draft = 7 }, new Engine(), "T2") { }.Model);
                Chk.Eq(7.0, new Own(new Boat { Draft = 7 }, new Engine(), "T2").Draft);
                var chained = new Chained("T3", "FM4");
                Chk.Eq("T3FM4", chained.Model + chained.Station);
                Chk.Ok((object)(Radio)chained is Chained);
                Chk.Eq(5.0, new Same(new Boat { Draft = 5 }, "x").Draft);
                Chk.Ok(new Round() is Boat);
                Chk.Eq("shape", new Round().Model);
            }
        }
        """);

    [Fact]
    public Task SeveralConstructorsNoneParameterless() => Runs("""
        public class Tank
        {
            public string Log;
            public Tank(int size) => Log = "size " + size;
            protected Tank(string name, int size = 2) => Log = name + size;
            public Tank(Boat boat, params int[] sizes) => Log = "boat " + sizes.Length;
            private Tank() => Log = "private";
            private protected Tank(out int size, ref int other) { size = 1; Log = "out " + other; }
            [Obsolete("no", true)] public Tank(double size) => Log = "obsolete";
        }

        public partial class T : Tank, Boat
        {
            public T(string name) : base(name) { }
            public T(Boat given, bool more) : this(given, new Boat(), 1, 2, 3) { }
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("a2", new T("a").Log);
                Chk.Eq("size 4", new T(new Boat(), 4).Log);
                Chk.Eq("boat 3", new T(new Boat(), true).Log);
            }
        }
        """);

    [Fact]
    public Task NoConstructorInTheType_IsAnError() => Reports("CS7036 CS7036", """
        public class Van(string model)
        {
            public string Model => model;
        }

        public partial class None : Van, Boat { }
        public partial class NoneEither : Van, Uri { }
        """);

    [Fact]
    public Task BaseLeftNull_IsReported() => Reports("MI0005", """
        public class Van(string model)
        {
            public string Model => model;
        }

        public partial class Left : Van, Version2 { public Left() : base("x") { } }
        public class Version2(int n) { public int N => n; }
        """);

    [Fact]
    public Task RecordWithoutAParameterlessConstructor() => Runs("""
        public record Van(string Model);

        public partial record Camper : Van, Boat
        {
            public Camper(string model) : base(model) { }
        }

        static class P
        {
            static void Main()
            {
                var c = new Camper("T1") with { Draft = 9 };
                Chk.Eq("T1", c.Model);
                Chk.Eq("T2", new Camper(new Boat(), "T2").Model);
            }
        }
        """);

    [Fact]
    public Task ParameterlessConstructorIsAnError() => Runs("""
        public class Old
        {
            public string How;
            [Obsolete("no", true)] public Old() => How = "obsolete";
            public Old(int n) => How = "n" + n;
        }

        public partial class Younger : Old, Boat { public Younger() : base(5) { } }

        static class P
        {
            static void Main() => Chk.Eq("n5", new Younger().How);
        }
        """);

    [Fact]
    public Task GenericWithoutAParameterlessConstructor() => Runs("""
        public class Box<T>(T value)
        {
            public T Value => value;
        }

        public partial class Crate<T> : Box<List<T>>, Boat
        {
            public Crate(params T[] values) : base(new List<T>(values)) { }
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq(2, new Crate<int>(1, 2).Value.Count);
                Chk.Eq(1, new Crate<int>(new Boat(), new List<int> { 1 }).Value.Count);
            }
        }
        """);
}
