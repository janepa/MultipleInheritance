using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Interfaces, listed or inherited from the embedded bases.</summary>
public sealed class InterfaceTests : ProgramTests
{
    [Fact]
    public Task DefaultAndStaticAbstractMembers() => Runs("""
        public interface IArea
        {
            static abstract string Unit { get; }

            double Area();
            string Show() => Area() + "m";
        }

        public class Sq
        {
            public double Area() => 4;
            public static string Unit => "m";
        }

        public partial class X : Car, Sq, IArea
        {
            public static string Unit => Sq.Unit;
        }

        static class P
        {
            static string U<Q>()
                where Q : IArea => Q.Unit;
            static void Main()
            {
                Chk.Eq("m", U<X>());
                Chk.Eq("4m", ((IArea)new X()).Show());
                object o = new X().AsSq;
                Chk.Ok(o is IArea);
            }
        }
        """);

    [Fact]
    public Task ForwardedMembers_ImplementInterface() => Runs("""
        public interface IVeh
        {
            string Sail(double d);
            int Power { get; set; }
        }

        public partial class X : Car, Boat, Engine, IVeh
        {
            public new string Name => "";
        }

        static class P
        {
            static void Main()
            {
                IVeh v = new X();
                v.Power = 3;
                Chk.Eq(3, v.Power);
                Chk.Ok(v is Boat and Engine { Power: 3 } and IVeh);
                Chk.Ok(v is Car { Seats: 9 } or Boat);
            }
        }
        """);

    [Fact]
    public Task Listed_ExplicitImplementationsOfAList() => Runs("""
        public partial class Fleet : Car, List<Boat>, IEnumerable<Boat> { public string? Owner { get; set; } }
        static class P
        {
            static int Count(IEnumerable<Vehicle> vehicles) => vehicles.Count();
            static void Main()
            {
                var fleet = new Fleet { new Boat { Draft = 1 }, new Speedboat { Draft = 2 } };
                Chk.Eq(2, fleet.Count);
                Chk.Eq(3.0, fleet.Sum(b => b.Draft));
                Chk.Eq(1, fleet.OfType<Speedboat>().Count());
                Chk.Eq(2, Count(fleet));
                Chk.Eq(2, (from boat in fleet where boat.Draft > 0 select boat).ToList().Count);
                double sum = 0;
                foreach (Boat boat in fleet) sum += boat.Draft;
                Chk.Eq(3.0, sum);
            }
        }
        """);

    [Fact]
    public Task Listed_DictionaryAndList() => Runs("""
        public partial class Prices : Car, Dictionary<string, int>, IDictionary<string, int>, IReadOnlyDictionary<string, int> { }
        public partial class Names : Car, List<string>, IList<string>, System.Collections.IList { }
        static class P
        {
            static void Main()
            {
                var prices = new Prices { { "a", 1 }, { "b", 2 } };
                IDictionary<string, int> dictionary = prices;
                dictionary.Add(new KeyValuePair<string, int>("c", 3));
                dictionary["a"] = 5;
                Chk.Eq(3, prices.Count);
                Chk.Eq(5, prices["a"]);
                Chk.Eq(false, dictionary.IsReadOnly);
                Chk.Eq(3, ((IReadOnlyDictionary<string, int>)prices).Keys.Count());
                IList<string> names = new Names { "q" };
                names.Insert(0, "p");
                names[1] = "r";
                Chk.Eq("p,r", string.Join(",", names));
                Chk.Eq(2, ((System.Collections.IList)names).Add("s"));
            }
        }
        """);

    [Fact]
    public Task Listed_ImplementedByTwoBases_IsUpToTheType() => Reports("CS0535", """
        public class Open : IDisposable { void IDisposable.Dispose() { } }
        public class Shut : IDisposable { void IDisposable.Dispose() { } }
        public partial class Both : Car, Open, Shut, IDisposable { }
        public partial class Chosen : Car, Open, Shut, IDisposable { public void Dispose() => ((IDisposable)AsShut).Dispose(); }
        """);

    [Fact]
    public Task Listed_ImplementedByTheTypeItself() => Runs("""
        public class Door : IDisposable, ICloneable
        {
            public string Log = ""; void IDisposable.Dispose() => Log += "door"; object ICloneable.Clone() => "door";
        }
        public partial class Garage : Car, Door, IDisposable, ICloneable { public void Dispose() => Log += "garage"; }
        static class P
        {
            static void Main()
            {
                var garage = new Garage();
                using (garage) { }
                Chk.Eq("garage", garage.Log);
                Chk.Eq("door", ((ICloneable)garage).Clone());
            }
        }
        """);

    [Fact]
    public Task Listed_ExplicitImplementationsOfStructs() => Reports("CS0535", """
        public readonly struct Fixed : IDisposable { void IDisposable.Dispose() { } }
        public struct Counter : IDisposable { public int Count; void IDisposable.Dispose() => Count++; }
        public partial class A : Car, Fixed, IDisposable { }
        public partial class B : Car, Counter, IDisposable { }
        """);

    [Fact]
    public Task Listed_StaticAbstractAndDefaultMembers() => Runs("""
        public interface IShape
        {
            static abstract int Sides { get; }
            int Area();
            string Describe() => "shape";
            string Color() => "none";
        }

        public class Square : IShape
        {
            public static int Sides => 4;
            int IShape.Area() => 9;
            string IShape.Describe() => "square";
        }

        public partial class Tile : Car, Square, IShape { static int IShape.Sides => 4; }
        static class P
        {
            static int Sides<T>(T shape) where T : IShape => T.Sides;
            static void Main()
            {
                IShape tile = new Tile();
                Chk.Eq(9, tile.Area());
                Chk.Eq("square", tile.Describe());
                Chk.Eq("none", tile.Color());
                Chk.Eq(4, Sides(new Tile()));
            }
        }
        """);

    [Fact]
    public Task BaseOfABase_BringsItsInterfaces() => Runs("""
        public interface ISail { string Sail(); }
        public class Sails : ISail { string ISail.Sail() => "sails"; }
        public class Lights : IDisposable { public string Log = ""; public void Dispose() => Log += "off"; }
        public partial class Yacht : Car, Sails, Lights { }
        public partial class Convoy : Plane, Yacht { }
        public class Fast : Yacht { }
        public partial class Trailer : Plane, Fast { }
        static class P
        {
            static string Go<T>(T t) where T : ISail, IDisposable { t.Dispose(); return t.Sail(); }
            static void Main()
            {
                var convoy = new Convoy();
                Chk.Eq("sails", Go(convoy));
                Chk.Eq("off", convoy.Log);
                Chk.Eq("sails", Go(new Fast()));
                Chk.Eq("sails", Go(new Trailer()));
                Chk.Ok(typeof(ISail).IsAssignableFrom(typeof(Trailer)));
                ISail sail = convoy;
                Chk.Ok(sail is Convoy and Yacht and Sails);
                Chk.Ok(sail is Yacht { Seats: 4 });
            }
        }
        """);

    [Fact]
    public Task RealBaseClass_KeepsItsInterface() => Runs("""
        public interface ISail { string Sail(); }
        public class Ship : ISail { public string Sail() => "ship"; }
        public class Raft : ISail { public string Sail() => "raft"; }
        public partial class Tug : Ship, Raft { }
        public partial class Own : Ship, Raft { public new string Sail() => "own"; }
        public partial class Closed : Ship, Raft { string ISail.Sail() => "closed"; }
        static class P
        {
            static string Go(ISail sail) => sail.Sail();
            static void Main()
            {
                Chk.Eq("ship", Go(new Tug()));
                Chk.Eq("raft", Go((Raft)new Tug()));
                Chk.Eq("own", Go(new Own()));
                Chk.Eq("closed", Go(new Closed()));
                Chk.Eq("ship", new Closed().Sail());
            }
        }
        """);

    [Fact]
    public Task MemberOfTheRealBaseClass_DoesNotReplaceTheImplementation() => Runs("""
        public class Door { public string Log = ""; public void Dispose() => Log += "door"; }
        public class Lamp : IDisposable { public string Light = ""; public void Dispose() => Light += "lamp"; }
        public class Bell { public string Ring = ""; public void Dispose() => Ring += "bell"; }
        public class Lock : IDisposable { public string Key = ""; void IDisposable.Dispose() => Key += "lock"; }
        public partial class Room : Door, Lamp { }
        public partial class Hall : Car, Bell, Lock { }
        static class P
        {
            static void Main()
            {
                var room = new Room();
                using (room) { }
                Chk.Eq("lamp", room.Light);
                room.Dispose();
                Chk.Eq("door", room.Log);
                var hall = new Hall();
                using (hall) { }
                Chk.Eq("lock", hall.Key);
                Chk.Eq("", hall.Ring);
            }
        }
        """);

    [Fact]
    public Task OfTwoBases_IsReported() => Reports("MI0017", """
        public interface ISail { string Sail(); }
        public interface IMark { }
        public interface IMotor : ISail { }
        public class Ship : IMotor, IMark { string ISail.Sail() => "ship"; }
        public class Raft : IMotor, IMark { string ISail.Sail() => "raft"; }
        public partial class Both : Car, Ship, Raft { }
        public partial class Chosen : Car, Ship, Raft { public string Sail() => ((ISail)AsRaft).Sail(); }
        static class P
        {
            static void Main()
            {
                Chk.Eq("raft", ((IMotor)new Chosen()).Sail());
                Chk.Ok(typeof(IMark).IsAssignableFrom(typeof(Both)));
                Chk.Ok(!typeof(ISail).IsAssignableFrom(typeof(Both)));
            }
        }
        """);

    [Fact]
    public Task OfTwoBasesWithAnAmbiguousMember_IsReportedOnce() => Reports("MI0002", """
        public class Ship : IDisposable { public void Dispose() { } }
        public class Raft : IDisposable { public void Dispose() { } }
        public partial class Both : Car, Ship, Raft { }
        public partial class Chosen : Car, Ship, Raft
        {
            public int Count; public void Dispose() { AsShip.Dispose(); AsRaft.Dispose(); Count++; }
        }
        static class P
        {
            static void Main()
            {
                var chosen = new Chosen();
                using (chosen) { }
                Chk.Eq(1, chosen.Count);
                Chk.Ok(!typeof(IDisposable).IsAssignableFrom(typeof(Both)));
            }
        }
        """);

    [Fact]
    public Task BaseThatNobodyDisposes_IsReported() => Reports("MI0016 MI0016", """
        public class Door : IDisposable { public string Log = ""; public virtual void Dispose() => Log += "door"; }
        public class Lamp : IDisposable { public string Light = ""; void IDisposable.Dispose() => Light += "lamp"; }
        public partial class Dark : Door, Lamp { }
        public partial class Listed : Door, Lamp, IDisposable { }
        public partial class Lit : Door, Lamp { public override void Dispose() { base.Dispose(); ((IDisposable)AsLamp).Dispose(); } }
        public partial class New : Door, Lamp { public new void Dispose() { base.Dispose(); ((IDisposable)AsLamp).Dispose(); } }
        static class P
        {
            static void Main()
            {
                var dark = new Dark();
                using (dark) { }
                Chk.Eq("door", dark.Log + dark.Light);
                var lit = new Lit();
                using (lit) { }
                Chk.Eq("doorlamp", lit.Log + lit.Light);
                var fresh = new New();
                using (fresh) { }
                Chk.Eq("doorlamp", fresh.Log + fresh.Light);
            }
        }
        """);

    [Fact]
    public Task StreamAsRealBaseClassAndAsEmbeddedBase() => Runs("""
        public class Log : Stream
        {
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
            public override long Length => 0; public override long Position { get; set; }
            public override void Flush() { } public override int Read(byte[] buffer, int offset, int count) => 0;
            public override long Seek(long offset, SeekOrigin origin) => 0; public override void SetLength(long value) { }
            public override void Write(byte[] buffer, int offset, int count) { }
        }
        public partial class Tee : Log, StringWriter
        {
            protected override void Dispose(bool disposing) { AsStringWriter.Dispose(); base.Dispose(disposing); }
        }
        static class P
        {
            static async Task Main()
            {
                var tee = new Tee();
                await using (tee) { }
                Chk.Throws<ObjectDisposedException>(() => ((TextWriter)tee).Write('x'));
            }
        }
        """);

    [Fact]
    public Task TextInterfaces_DoNotChangeTheTextOfTheType() => Runs("""
        public class Label : IFormattable, IComparable
        {
            public override string ToString() => "label";
            public string ToString(string? f, IFormatProvider? p) => "label " + f;
            public int CompareTo(object? o) => 0;
        }
        public class Plainer : IFormattable { string IFormattable.ToString(string? f, IFormatProvider? p) => "plainer " + f; }
        public partial class Sign : object, Label { }
        public partial class Own : object, Label { public override string ToString() => "own"; }
        public partial class Real : Car, Label { }
        public partial class Listed : object, Label, IFormattable { public override string ToString() => "own"; }
        public partial class Writes : object, Label
        {
            public override string ToString() => "own"; public string ToString(string? f, IFormatProvider? p) => "writes " + f;
        }
        static class P
        {
            static void Main()
            {
                Chk.Eq("Sign", $"{new Sign()}");
                Chk.Eq("own", $"{new Own()}");
                Chk.Eq("own", string.Format("{0}", new Own()));
                Chk.Ok(new Own() is IComparable);
                Chk.Eq("Real", $"{new Real()}");
                Chk.Eq("label x", $"{new Listed():x}");
                Chk.Eq("writes x", $"{new Writes():x}");
            }
        }
        """);

    [Fact]
    public Task InterfacesOfStructs() => Runs("""
        public struct Counter : IDisposable, IComparable
        {
            public int Count; void IDisposable.Dispose() => Count++; public int CompareTo(object? o) => ++Count;
        }
        public readonly struct Fixed : IDisposable, IEquatable<int>
        {
            public static int Calls; void IDisposable.Dispose() => Calls++; public bool Equals(int other) => other == 3;
        }
        public partial class A : Car, Counter { }
        public partial struct B : Fixed { public int Own; }
        public partial class C : Car, int { }
        public partial class D : Car, DateTime { }
        public partial class Trip : Car, DateTime, IFormattable { }
        static class P
        {
            static void Main()
            {
                var a = new A();
                Chk.Ok(!typeof(IDisposable).IsAssignableFrom(typeof(A)));
                Chk.Eq(1, ((IComparable)a).CompareTo(null));
                Chk.Eq(1, a.Count);
                IDisposable b = new B();
                b.Dispose();
                Chk.Eq(1, Fixed.Calls);
                Chk.Ok(((IEquatable<int>)b).Equals(3));
                Chk.Eq(1, ((IComparable<int>)new C()).CompareTo(-1));
                Chk.Ok(!typeof(IParsable<DateTime>).IsAssignableFrom(typeof(D)));
                Chk.Ok(typeof(IComparable<DateTime>).IsAssignableFrom(typeof(D)));
                Chk.Eq("0001", $"{new Trip():yyyy}");
            }
        }
        """);

    [Fact]
    public Task InterfacesThatCanBeTheSame() => Runs("""
        public interface IBox<T> { T? Get() => default; string Name(); }
        public class IntBox : IBox<int> { string IBox<int>.Name() => "int"; }
        public class TextBox : IBox<string> { string IBox<string>.Name() => "text"; }
        public partial class Crate<T> : Car, IntBox, IBox<T> { string IBox<T>.Name() => "T"; }
        public partial class Two : Car, IntBox, TextBox { }
        static class P
        {
            static void Main()
            {
                Chk.Eq("T", ((IBox<string>)new Crate<string>()).Name());
                Chk.Eq("int", ((IBox<int>)new Two()).Name());
                Chk.Eq("text", ((IBox<string>)new Two()).Name());
            }
        }
        """);

    [Fact]
    public Task DynamicAndTupleNamesInInterfacesOfABase() => Runs("""
        public partial class Loose : Car, List<dynamic> { }
        public partial class Pairs : Car, List<(int A, int B)>, IEnumerable<(int, int)> { }
        public partial class Named : Car, List<(int A, int B)> { }
        public partial class Single<T> : Car, ValueTuple<T> { }
        public partial class User : Plane, Single<int> { }
        static class P
        {
            static void Main()
            {
                IEnumerable<object> loose = new Loose { 1, "b" };
                Chk.Eq(2, loose.Count());
                IEnumerable<(int, int)> pairs = new Pairs { (1, 2) };
                Chk.Eq(3, pairs.Sum(p => p.Item1 + p.Item2));
                Chk.Eq(3, new Named { (1, 2) }.Sum(p => p.A + p.B));
                Chk.Ok(new User { Item1 = 4 } is ValueTuple<int> { Item1: 4 });
            }
        }
        """);

    [Fact]
    public Task InterfacesThatOtherCodeCannotSee() => Runs("""
        public class Outer
        {
            private interface IHidden { void Hide(); }
            internal interface IInside { Secret Get(); }
            internal class Secret { public int V = 3; }
            public class Base : IHidden, IInside { void IHidden.Hide() { } Secret IInside.Get() => new(); }
        }
        public partial class User : Car, Outer.Base { }
        static class P { static void Main() => Chk.Eq(3, ((Outer.IInside)new User()).Get().V); }
        """);

    [Fact]
    public Task StaticMembersAndInterfacesAboutTheBaseItself() => Runs("""
        public interface IShape { static abstract int Sides { get; } static virtual string Kind => "shape"; int Area(); }
        public interface IMade<T> where T : IMade<T> { static abstract T Make(); }
        public class Square : IShape, IMade<Square>
        {
            public static int Sides => 4; public int Area() => 9; public static Square Make() => new();
        }
        public class Odd : IShape { static int IShape.Sides => 5; public int Area() => 1; }
        public partial class Tile : Car, Square { }
        public partial class Rock : Car, Odd { }
        static class P
        {
            static int Sides<T>(T shape) where T : IShape => T.Sides * shape.Area();
            static void Main()
            {
                Chk.Eq(36, Sides(new Tile()));
                Chk.Ok(!typeof(IMade<Square>).IsAssignableFrom(typeof(Tile)));
                Chk.Ok(!typeof(IShape).IsAssignableFrom(typeof(Rock)));
            }
        }
        """);

    [Fact]
    public Task InitAccessorsThroughAnInterface() => Runs("""
        public interface ITitled { string Title { get; init; } }
        public class Book : ITitled { public string Title { get; init; } = "book"; }
        public class Page : ITitled { string ITitled.Title { get; init; } = "page"; }
        public partial class Novel : Car, Book { }
        public partial class Leaf : Car, Page { }
        static class P
        {
            static T Make<T>() where T : ITitled, new() => new T { Title = "made" };
            static void Main()
            {
                Chk.Eq("made", Make<Novel>().Title);
                Chk.Eq("page", ((ITitled)new Leaf()).Title);
            }
        }
        """);

    [Fact]
    public Task List_IsAJsonArray() => Runs("""
        using System.Text.Json;
        public partial class Fleet : Car, List<int> { public string Owner { get; set; } = ""; }
        static class P
        {
            static void Main()
            {
                string json = JsonSerializer.Serialize(new Fleet { 1, 2 });
                Chk.Eq("[1,2]", json);
                Chk.Eq(2, JsonSerializer.Deserialize<Fleet>(json)!.Count);
            }
        }
        """);

    [Fact]
    public Task ExamplesOfTheReadme() => Reports("MI0014", """
        public partial class Fleet : Car, List<Boat>, IEnumerable<Boat> { }
        public partial class Convoy : Car, List<Boat> { }
        public class Distance
        {
            public double Km { get; set; }
            public static Distance operator +(Distance a, Distance b) => new() { Km = a.Km + b.Km };
        }
        public partial class Detour : Car, Distance { }
        public class Label { public static implicit operator string(Label a) => "label"; }
        public partial class Sign : Car, Label { }
        public class Crate<T> { public T? Content; }
        public partial class Parcel : Car, Crate<int> { }
        public class Pass { public required string Owner { get; init; } }
        public partial class Visitor : Car, Pass { public Visitor() : this(new Pass { Owner = "me" }) { } }
        public struct Position { public int X; public void Move(int by) => X += by; }
        public class Marker { public Position Position; }
        public partial class Buoy : Car, Marker { }
        static class P
        {
            static string Launch<T>(Crate<T> crate) => typeof(T).Name;
            static int Count(IEnumerable<Boat> boats) => boats.Count();
            static void Main()
            {
                var fleet = new Fleet { new Boat { Draft = 1 }, new Boat { Draft = 2 } };
                double total = fleet.Sum(boat => boat.Draft);
                Chk.Eq(3.0, total);
                var convoy = new Convoy { AsList = { new Boat { Draft = 4 } } };
                Chk.Eq(4.0, convoy.AsList.Sum(boat => boat.Draft));
                Chk.Eq(1, Count(convoy.AsList));
                Distance sum = new Detour { Km = 2 } + new Detour { Km = 3 };
                Chk.Eq(5.0, sum.Km);
                Chk.Eq("label", (Label)new Sign());
                Chk.Eq("Int32", Launch<int>(new Parcel()));
                Chk.Eq("me", new Visitor().Owner);
                var buoy = new Buoy();
                buoy.Position.Move(1);
                buoy.AsMarker.Position.Move(2);
                Chk.Eq(2, buoy.Position.X);
            }
        }
        """);

    [Fact]
    public Task InterfaceMembersWithUnusualSignatures() => Runs("""
        public interface IOdd<T>
        {
            event Action<T>? Hit;
            int this[string a, int b = 2, params int[] more] { get; set; }
            T? Maybe<U>(U? other, T? value = default) where U : class;
            ref int Slot(ref readonly int i, in long l);
            string Say(params ReadOnlySpan<T> all);
            void Out(out T value, out dynamic d);
            static virtual int Stat(int x = 3) => x;
            string Default() => "default" + Say();
        }

        public class Odd<T> : IOdd<T>
        {
            int _n;
            public string Log = "";
            event Action<T>? IOdd<T>.Hit { add => Log += "+"; remove => Log += "-"; }
            int IOdd<T>.this[string a, int b, params int[] more] { get => b + more.Length; set => Log += a + b + more.Length + value; }
            T? IOdd<T>.Maybe<U>(U? other, T? value) where U : class => value;
            ref int IOdd<T>.Slot(ref readonly int i, in long l)
            {
                _n += i;
                return ref _n;
            }

            string IOdd<T>.Say(params ReadOnlySpan<T> all) => "say" + all.Length;
            void IOdd<T>.Out(out T value, out dynamic d)
            {
                value = default!;
                d = "d";
            }
        }

        public partial class Numbers : Car, Odd<int> { }
        public partial class Lists<T> : Car, Odd<T[]> { }

        static class P
        {
            static void Use<T>(IOdd<T> odd, T one)
            {
                int i = 2;
                odd.Slot(in i, 5L) += 3;
                Chk.Eq(7, odd.Slot(in i, 1));
                odd["k"] = 7;
                odd["k", 1, 2, 3] = 8;
                Chk.Eq(6, odd["k", 5, 1]);
                odd.Hit += _ => { };
                odd.Hit -= _ => { };
                odd.Out(out T _, out var d);
                Chk.Eq("d", (string)d);
                Chk.Eq("say2", odd.Say(one, one));
                Chk.Eq("defaultsay0", odd.Default());
                Chk.Eq(one, odd.Maybe("u", one));
            }

            static int Stat<X, T>() where X : IOdd<T> => X.Stat();

            static void Main()
            {
                var numbers = new Numbers();
                Use(numbers, 1);
                Chk.Eq("k207k128+-", numbers.Log);
                var lists = new Lists<int>();
                Use(lists, [1]);
                Chk.Eq("k207k128+-", lists.Log);
                Chk.Eq(3, Stat<Numbers, int>());
            }
        }
        """);
}
