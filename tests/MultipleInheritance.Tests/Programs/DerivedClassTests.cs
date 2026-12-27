using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Classes derived from a type with several bases, which override members of those bases.</summary>
public sealed class DerivedClassTests : ProgramTests
{
    [Fact]
    public Task OverridesMembersOfSeveralEmbeddedBases() => Runs("""
        public class Radio
        {
            public virtual string Tune() => "tune";
            public virtual string Play() => "play";
            public string Both() => Tune() + Play();
        }
        public class Lamp
        {
            public virtual string Light() => "light";
            public virtual string Play() => "glow";
            public virtual string Off() => "off";
            public string All() => Light() + Play() + Off();
        }
        public partial class Cabin : Car, Radio, Lamp
        {
            public override string Tune() => "cabin " + base.Tune();
            public override string Play() => "cabin plays";
        }
        public class Suite : Cabin
        {
            public override string Play() => "suite " + base.Play();
        }

        // Lamp's own members stay overridable, because Cabin overrides Play of both.
        public class Loft : Suite { public override string Light() => "loft " + base.Light(); }

        static class P
        {
            static void Main()
            {
                var suite = new Loft();
                Chk.Eq("cabin tunesuite cabin plays", suite.Both());
                Chk.Eq("loft lightsuite cabin playsoff", suite.All());
                Chk.Eq("loft lightcabin tune", ((Lamp)suite).Light() + ((Radio)suite).Tune());
            }
        }
        """);

    [Fact]
    public Task WithItsOwnEmbeddedBase_RealBaseClassWins() => Runs("""
        public class Radio
        {
            public virtual string Tune() => "tune";
            public virtual string Play() => "play";
            public string Both() => Tune() + Play();
        }
        public class Lamp
        {
            public virtual string Play() => "glow"; public virtual string Off() => "off"; public string All() => Play() + Off();
        }
        public partial class Cabin : Car, Radio { public override string Tune() => "cabin"; }
        public partial class Suite : Cabin, Lamp
        {
            public override string Play() => "suite " + base.Play(); public override string Off() => "suite off";
        }
        public partial class Attic : Cabin, Lamp { }

        static class P
        {
            static void Main()
            {
                var suite = new Suite();
                Chk.Eq("cabinsuite play", suite.Both());
                Chk.Eq("glowsuite off", suite.All());
                Chk.Eq("playglowoff", new Attic().Play() + new Attic().All());
            }
        }
        """);

    [Fact]
    public Task OverridesMembersAndCopiesItself() => Runs("""
        public class Part : ICloneable
        {
            public int Size = 1;
            public virtual string Label() => "part" + Size;
            public virtual void Grow() => Size++;
            public virtual object Clone() => MemberwiseClone();
            public string Show() => Label();
        }
        public partial record Wheel : object, Part { public override void Grow() => base.Grow(); }
        public record BigWheel : Wheel { public string Color = "red"; public override string Label() => Color + base.Label(); }
        public partial class Door : Car, Part
        {
            public override void Grow() => base.Grow(); public Door Copy() => (Door)MemberwiseClone();
        }
        public class BigDoor : Door { public string Color = "red"; public override string Label() => Color + base.Label(); }

        static class P
        {
            static void Main()
            {
                var one = new BigWheel();
                one.Grow();
                var two = one with { Color = "blue" };
                two.Grow();
                Chk.Eq("redpart2bluepart3bluepart3", one.Show() + two.Show() + two.Label());
                var door = new BigDoor();
                door.Grow();
                var copy = (BigDoor)door.Copy();
                copy.Color = "blue";
                copy.Grow();
                Chk.Eq("redpart2bluepart3", door.Show() + copy.Show());
            }
        }
        """);

    [Fact]
    public Task SealedTypesAndStructs_GetNoSubclass() => Runs("""
        public sealed partial class Glider : Car, Plane { public override string Fly() => "glide"; }
        public partial class Jet : Car, Plane { }

        static class P
        {
            static void Main()
            {
                Chk.Eq(2, new Glider().CallSecret(1));
                Chk.Eq(false, typeof(Glider).GetProperty("Alt")!.GetMethod!.IsVirtual);
                Chk.Eq(typeof(Plane), new Jet().AsPlane.GetType()); // nothing overrides it
            }
        }
        """);

    [Fact]
    public Task VirtualMembersThatNobodyCanOverride_AreForwarded() => Runs("""
        public class First
        {
            public virtual string Name() => "first name";
            [Obsolete("old", true)] public virtual string Old() => "old";
            [Obsolete("aging")] public virtual string Aging() => "aging";
            public virtual string Go() => "go";
        }
        public class Second : First
        {
            public new string Name = "second";
            public sealed override string Go() => "second go";
            public virtual string Do() => "do";
            public virtual string Do(int i) => "do" + i;
            internal virtual string Inner() => "inner";
            protected internal virtual string Middle() => "middle";
            private protected virtual string Narrow() => "narrow";
            public string All() => Do() + Inner() + Middle() + Narrow();
        }
        public partial class Third : Car, Second { public override string Do(int i) => base.Do(i) + base.Do(); }
        public class Fourth : Third
        {
            public override string Do() => "4" + base.Do();
            internal override string Inner() => "4" + base.Inner();
            protected internal override string Middle() => "4" + base.Middle();
            private protected override string Narrow() => "4" + base.Narrow();
        }

        static class P
        {
            static void Main()
            {
                var x = new Fourth();
                Chk.Eq("4do4inner4middle4narrow", x.All());
                Chk.Eq("second go", x.Go());
                Chk.Eq("second", ((Second)x).Name); // x.Name is the one of Vehicle
                Chk.Eq("do1do", x.Do(1));
            }
        }
        """);

    [Fact]
    public Task OfATypeThatEmbedsAType() => Reports("MI0023", """
        public partial class Glider : Car, Plane { public override string Fly() => "glide"; }
        public partial class Drone : Car, Glider { public override int Alt { get => base.Alt + 1; set => base.Alt = value; } }
        public partial class Hobby : Drone
        {
            protected override int Secret(int x) => base.Secret(x) * 10; public override string Fly() => "hobby " + base.Fly();
        }

        static class P
        {
            static void Main()
            {
                var x = new Hobby { Alt = 4 };
                Plane plane = x;
                Chk.Eq(20, plane.CallSecret(1));
                Chk.Eq("hobby glide5hobby glide5", plane.Fly() + plane.Alt + ((Glider)x).Fly() + ((Drone)plane).Alt);
            }
        }
        """);

    [Fact]
    public Task CopyMadeByTheBase_KeepsItsValues() => Runs("""
        public class Part
        {
            public int Size = 1;
            protected event Action? Grown;
            public virtual int Twice { get => Size * 2; set => Size = value / 2; }
            public virtual ref int Ref => ref Size;
            public virtual int this[int i] { get => Size + i; set => Size = value - i; }
            public virtual string Label() => "part" + Size;
            public virtual void Grow() { Size++; Grown?.Invoke(); }
            public virtual event Action OnGrown { add => Grown += value; remove => Grown -= value; }
            public virtual string Color => "gray";
            public Part Bigger() { var copy = (Part)MemberwiseClone(); copy.Grown = null; copy.Grow(); return copy; }
        }
        public partial class Door : Car, Part { public override string Color => "red"; }
        public class BigDoor : Door { public override string Label() => "big " + base.Label(); }

        static class P
        {
            static void Main()
            {
                foreach (Door door in new[] { new Door(), new BigDoor() })
                {
                    int grown = 0;
                    door.OnGrown += () => grown++;
                    Part copy = door.Bigger();
                    copy.OnGrown += () => grown += 10;
                    copy.Grow();
                    Chk.Eq("part3", copy.Label());
                    Chk.Eq(6, copy.Twice);
                    copy.Twice = 10;
                    copy.Ref++;
                    copy[1] += 2;
                    Chk.Eq("part8", copy.Label());
                    door.Grow();
                    Chk.Eq(11, grown);
                    Chk.Eq("part2", door.Label().Replace("big ", ""));
                }
            }
        }
        """);

    [Fact]
    public Task OverridesClone() => Runs("""
        public class Part : ICloneable
        {
            public int Size = 1;
            public virtual object Clone() { var copy = (Part)MemberwiseClone(); copy.Size += 100; return copy; }
            public virtual string Label() => "part" + Size;
            public virtual void Grow() => Size++;
        }
        public partial class Door : Car, Part, ICloneable
        {
            public string Color = "red";
            public override void Grow() => base.Grow();
            public Door Copy() => (Door)MemberwiseClone();
        }
        public class BigDoor : Door
        {
            public override object Clone() { Door copy = Copy(); copy.Color = "blue"; return copy; }
            public override string Label() => Color + base.Label();
        }
        public partial class Latin : Car, System.Text.UTF8Encoding
        {
            public override int GetMaxByteCount(int count) => base.GetMaxByteCount(count) + 1;
        }
        public class Latin2 : Latin { public override object Clone() => "own"; }

        static class P
        {
            static void Main()
            {
                var door = new BigDoor();
                var copy = (BigDoor)((ICloneable)door).Clone();
                copy.Grow();
                Chk.Eq("redpart1", door.Label());
                Chk.Eq("bluepart102", copy.Label());
                Chk.Eq("own", (string)((ICloneable)(System.Text.Encoding)new Latin2()).Clone());
                Chk.Eq(1, new Latin2().GetByteCount("a"));
            }
        }
        """);

    [Fact]
    public Task IndexerAndMethodWithDifferentArguments() => Runs("""
        public class Nodes
        {
            public virtual string Item(int i) => "item" + i;
            [System.Runtime.CompilerServices.IndexerName("ItemOf")] public virtual string this[int i] => Item(i);
            public virtual int Count => 3;
        }
        public partial class Tree : Car, Nodes { public override string Item(int i) => "tree " + base.Item(i); }

        public class Forest : Tree
        {
            public override int Count => 4;
            public override string Item(int i) => "forest " + base.Item(i);
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("forest tree item1", new Forest()[1]);
                Chk.Eq(4, ((Nodes)new Forest()).Count);
            }
        }
        """);

    [Fact]
    public Task BaseConstructor_CallsOverrideThatCallsTheBase() => Runs("""
        public class Part { public int Size; public Part() => Grow(); public virtual void Grow() => Size++; public object? Seen; }
        public partial class Door : Car, Part
        {
            public override void Grow() { base.Grow(); Size += 10; ((Part)this).Seen = (Part)this is Door; }
        }

        static class P
        {
            static void Main()
            {
                var door = new Door();
                Chk.Eq(11, door.Size);
                Chk.Eq(true, door.Seen);
            }
        }
        """);

    [Fact]
    public Task OverridesMembers_WithoutOverridesInTheType() => Runs("""
        public class Part
        {
            public string Log = "";
            public int Size = 1;
            public virtual string Title { get; set; } = "part";
            public virtual int this[int i] { get => Size + i; set => Size = value; }
            public virtual ref int Ref => ref Size;
            public virtual event Action? Grown;
            protected virtual void Grow(int by) { Size += by; Grown?.Invoke(); }
            public virtual T Echo<T>(T value) => value;
            public void Work() { Grow(2); Log += Title + this[1] + Echo("e") + Ref; }
            public override string ToString() => GetType().Name;
        }
        public partial class Door : Car, Part
        {
            public string Own() => Echo("o") + base.Echo("b");
            public string Echo(int x) => "door" + base.Echo("x");
        }
        public class BigDoor : Door
        {
            public override string Title { get => "big " + base.Title; set => base.Title = value; }
            public override int this[int i] { get => base[i] * 10; set => base[i] = value; }
            public override ref int Ref => ref base.Ref;
            public override event Action? Grown { add { Log += "+"; base.Grown += value; } remove => base.Grown -= value; }
            protected override void Grow(int by) => base.Grow(by * 2);
            public override T Echo<T>(T value) { Log += "echo;"; return base.Echo(value); }
        }

        static class P
        {
            static void Main()
            {
                var door = new Door();
                door.Grown += () => door.Log += "grown;";
                door.Work();
                Chk.Eq("grown;part4e3", door.Log);
                Chk.Eq("obdoorx", door.Own() + door.Echo(1));
                Chk.Eq("Part", ((Part)door).ToString()); // an ordinary Part, as before

                var big = new BigDoor();
                big.Grown += () => big.Log += "grown;";
                Part part = big;
                part.Work();
                Chk.Eq("+grown;big part60e5", big.Log);
                big.Log = "";
                Chk.Eq("ob", big.Own());
                Chk.Eq("echo;", big.Log);
                part.Title = "p";
                Chk.Eq("big p", part.Title);
                Chk.Eq(true, part is BigDoor && (BigDoor)part == big);
            }
        }
        """);

    [Fact]
    public Task BaseWithoutSubclass_KeepsTheCompilerError() => Reports("CS0506", """
        public record Point { public virtual int X() => 1; }

        public class Shared
        {
            private Shared(int x) { }
            public static readonly Shared Default = new(1);
            public virtual int X() => 1;
        }

        public class Named(string name) { public virtual string X() => name; }
        public partial class One : Car, Point { }
        public partial class Two : Car, Shared { }
        public partial class Three : Car, Named { public Three() : this(new Named("n")) { } }
        public class OneMore : One { public override int X() => 2; }
        public class TwoMore : Two { public override int X() => 2; }
        public class ThreeMore : Three { public override string X() => ""; }
        """);

    [Fact]
    public Task OnlyAnOverride_GivesTheBaseASubclass() => Runs("""
        public class Part
        {
            public int Size = 1;
            public virtual string Label() => "part";
            public virtual int this[int i] => i;
            public virtual event Action? Grown;
            public void Grow() => Grown?.Invoke();
            public virtual Part Self() => this;
            public override bool Equals(object? o) => o is Part p && p.GetType() == GetType() && p.Size == Size;
            public override int GetHashCode() => Size;
        }
        public partial class Door : Car, Part { }
        public class PlainDoor : Door { public new string Label() => "new"; public virtual int Other() => 1; }
        public class LoudDoor : PlainDoor { public override int Other() => 2; }
        public class IndexDoor : Door { public override int this[int i] => 2 * i; }
        public class IndexDoor2 : IndexDoor { }
        public class EventDoor : Door { public override event Action? Grown { add { } remove { } } }
        public class SubPart : Part { }
        public class SelfDoor : Door { public override SubPart Self() => new(); }
        public partial class Two : Car, Part, Tag2 { }
        public class Tag2 { public virtual int Id() => 1; }
        public class TwoMore : Two { public override int Id() => 2; }
        public partial class Box<T> : Car, Part { }
        public class IntBox : Box<int> { }
        public class LoudBox : Box<int> { public override string Label() => "box"; }

        static class P
        {
            static string Kind(object part) => part.GetType().Name;
            static void Main()
            {
                foreach (Door plain in new Door[] { new Door(), new PlainDoor(), new LoudDoor() })
                {
                    Chk.Eq("Part", Kind(plain.AsPart));
                    Chk.Eq(true, plain.AsPart.Equals(new Part()));
                }

                foreach (Door loud in new Door[] { new IndexDoor(), new IndexDoor2(), new EventDoor(), new SelfDoor() })
                {
                    Chk.Eq("__OverridesOfPart", Kind(loud.AsPart));
                }

                Chk.Eq(8, new IndexDoor2().AsPart[4]);
                Chk.Eq("SubPart", Kind(new SelfDoor().AsPart.Self()));
                var two = new TwoMore();
                Chk.Eq("Part", Kind(two.AsPart)); // each base on its own
                Chk.Eq("__OverridesOfTag2", Kind(two.AsTag2));
                Chk.Eq("Part", Kind(new IntBox().AsPart));
                Chk.Eq("box", new LoudBox().AsPart.Label());
            }
        }
        """);

    [Fact]
    public Task MethodWithConstraintsOverriddenAgain() => Runs("""
        public class Dock
        {
            public virtual string Moor<T>(T boat) where T : class, IDisposable => "dock";
            protected virtual int Berths { get; init; } = 4;
            public string Text => Berths + " berths";
        }

        public partial class Marina : Car, Dock
        {
            public override string Moor<T>(T boat) { boat.Dispose(); return "marina " + base.Moor(boat); }
        }

        public class Harbor : Marina
        {
            public override string Moor<T>(T boat) { boat.Dispose(); return "harbor " + base.Moor(boat); }
            protected override int Berths { get => base.Berths * 10; init => base.Berths = value; }
            public Harbor() { Berths = 7; }
        }

        static class P
        {
            static void Main()
            {
                Dock dock = new Harbor();
                Chk.Eq("harbor marina dock", dock.Moor(new System.IO.MemoryStream()));
                Chk.Eq("70 berths", dock.Text);
                Chk.Eq("4 berths", new Marina().Text);
            }
        }
        """);

    [Fact]
    public Task OverloadsOfABaseAndItsBaseClass() => Runs("""
        public class Crane
        {
            public virtual string Lift(int tons) => "crane " + tons;
            public int[] Log() => [1];
        }

        public class DockCrane : Crane
        {
            public string Lift(object cargo) => "dock crane " + cargo;
            public string Log(string title = "log") => title;
            public virtual void Turn() { }
        }

        public partial class Barge : Car, DockCrane { }

        public class CraneBarge : Barge
        {
            public override void Turn() { }
            public override string Lift(int tons) => "barge " + tons;
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("dock crane 1", new Barge().Lift(1));
                Chk.Eq("log", new Barge().Log());
                Crane crane = (DockCrane)new CraneBarge();
                Chk.Eq("barge 2", crane.Lift(2));
                crane = (DockCrane)new Barge();
                Chk.Eq("crane 3", crane.Lift(3));
            }
        }
        """);
}
