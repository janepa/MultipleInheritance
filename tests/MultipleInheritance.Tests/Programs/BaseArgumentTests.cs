using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Bases that are passed to the constructor, or that need arguments.</summary>
public sealed class BaseArgumentTests : ProgramTests
{
    [Fact]
    public Task PassedBase_DoesNotCallOverridesOfADerivedClass() => Reports("MI0015 MI0015", """
        public class Part
        {
            public int Size = 1;
            public virtual string Label() => "part" + Size;
            public virtual void Grow() => Size++;
            public string Show() => Label();
        }
        public partial class Door : Car, Part { }
        public class BigDoor : Door
        {
            public BigDoor() { }
            public BigDoor(Part part) : base(part) { }
            public override string Label() => "big " + base.Label();
        }
        public class PlainDoor(Part part) : Door(part) { }
        public class WideDoor(Part part) : Door(part) { public override string Label() => "wide " + base.Label(); }

        static class P
        {
            static void Main()
            {
                Chk.Eq("big part1", new BigDoor().Show());
                var part = new Part { Size = 7 };
                var door = new BigDoor(part);
                Chk.Eq("big part7", door.Label());   // a call on the door
                Chk.Eq("part7", door.Show());        // Part's own code
                Chk.Eq("part7", ((Part)door).Label());
                door.Grow();
                Chk.Eq(8, part.Size);

                // Passing on the base of another object: that one's overrides stay.
                var other = new BigDoor();
                Chk.Eq("big big part1", new BigDoor(other).Label());
            }
        }
        """);

    [Fact]
    public Task PassedBase_WithoutAWarning() => Runs("""
        public class Part { public virtual string Label() => "part"; public virtual void Grow() { } }
        public partial class Door : Car, Part { }
        public class PlainDoor(Part part) : Door(part) { public string Color => "red"; }
        public class OwnDoor : Door { public OwnDoor() { } public override string Label() => "own"; }
        public partial class Lid : Car, Part
        {
            public Lid() { } public Lid(Part example) => Size = example.Label().Length; public int Size;
        }
        public class BigLid(Part example) : Lid(example) { public override string Label() => "big"; }

        static class P
        {
            static void Main()
            {
                Chk.Eq("part", new PlainDoor(new Part()).Label());
                Chk.Eq("own", ((Part)new OwnDoor()).Label());
                var lid = new BigLid(new Part());
                Chk.Eq("4big", lid.Size + ((Part)lid).Label()); // the constructor of Lid creates the base
            }
        }
        """);

    [Fact]
    public Task OverriddenInTheType() => Runs("""
        public class Part(string name)
        {
            public string Name = name;
            public int Size;
            public Part(int size) : this("size") { Size = size; }
            public Part(ref int counter, in int x, params int[] rest) : this("ref") { Size = ++counter + x + rest.Length; }
            public virtual string Label() => Name + Size;
            protected virtual string Hidden() => "h";
            public string Show() => Label() + Hidden();
        }
        public partial class Door : Car, Part
        {
            private static int s_count = 5;
            public Door() : this(new Part("door")) { }
            public Door(int size) : this(new Part(size)) { }
            public Door(string name, int size) : this(new Part(name) { Size = size }) { }
            public Door(bool first) : this(first ? new Part("a") : new Part("b" + (first ? 1 : 2)) { Size = 9 }) { }
            public Door(long x) : this(new Part(ref s_count, (int)x, 1, 2)) { }
            public Door(string? maybe) : this((Part)new(maybe ?? throw new ArgumentNullException())) { }
            public override string Label() => "<" + base.Label() + ">";
            protected override string Hidden() => base.Hidden() + "!";
        }

        public class BigDoor : Door
        {
            public BigDoor() : base("big") { }
            public override string Label() => "big " + base.Label();
        }

        static class P
        {
            static string Show(Part part) => part.Show();
            static void Main()
            {
                Chk.Eq("<door0>h!", Show(new Door()));
                Chk.Eq("<size7>h!", Show(new Door(7)));
                Chk.Eq("<x8>h!", Show(new Door("x", 8)));
                Chk.Eq("<a0>h!", Show(new Door(true)));
                Chk.Eq("<b29>h!", Show(new Door(false)));
                Chk.Eq("<ref11>h!", Show(new Door(3L)));
                Chk.Eq("<n0>h!", Show(new Door("n")));
                Chk.Eq("big <big0>h!", Show(new BigDoor()));
                Part part = new Door();
                Chk.Eq(true, part is Door);
            }
        }
        """);

    [Fact]
    public Task OverriddenOnlyInADerivedClass() => Runs("""
        public class Part(string name)
        {
            public string Log = "", Name = name;
            public virtual string Label() => Name;
            public virtual int Size { get; set; } = 1;
            public string Show() => Label() + Size;
        }
        public partial class Door : Car, Part { public Door() : this(new Part("door")) { } }
        public class PlainDoor : Door { public PlainDoor() : base(new Part("plain")) { } }
        public class BigDoor : Door
        {
            public BigDoor() { }
            public BigDoor(string name) : base(new Part(name)) { }
            public override string Label() => "big " + base.Label();
        }
        public class Bigger(string name) : BigDoor(name) { public override int Size { get => base.Size + 1; set => base.Size = value; } }
        public class Primary(string name) : Door(new Part(name)) { public override string Label() => name + base.Label(); }

        static class P
        {
            static void Main()
            {
                Chk.Eq("Part", new Door().AsPart.GetType().Name);
                Chk.Eq("Part", new PlainDoor().AsPart.GetType().Name);
                Chk.Eq("plain1", new PlainDoor().Show());
                Chk.Eq("big door1", new BigDoor().Show());
                Chk.Eq("big x1", new BigDoor("x").Show());
                Chk.Eq("big y2", new Bigger("y").Show());
                Chk.Eq("zz1", new Primary("z").Show());
                Chk.Eq("Part", new Door(new Part("z")).AsPart.GetType().Name);
            }
        }
        """);

    [Fact]
    public Task BaseCreatedInTheInitializer_WithoutNeedingArguments() => Runs("""
        public class Part
        {
            public string Log = "";
            public Part() : this("none") { }
            public Part(string name) { Log += Label() + name; }
            public virtual string Label() => "part ";
        }
        public partial class Door : Car, Part { }
        public class BigDoor : Door
        {
            public BigDoor() : base(new Part()) { }
            public BigDoor(string name) : base(new Part(name)) { }
            public override string Label() => "big " + base.Label();
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("big part none", new BigDoor().Log); // also while the constructor of the base runs
                Chk.Eq("big part x", new BigDoor("x").Log);
                Chk.Eq(true, new BigDoor("x").AsPart is BigDoor);
            }
        }
        """);

    [Fact]
    public Task PassedBaseThatNeedsArguments() => Reports("MI0015 MI0015", """
        public class Part(string name)
        {
            public virtual string Label() => name;
            public virtual int Size { get; set; } = 1;
            protected virtual string Hidden() => "h";
            public virtual event Action? Grown;
            public void Grow() => Grown?.Invoke();
            public string Show() => Label() + Size + Hidden();
        }
        public class SubPart() : Part("sub");
        public partial class Door : Car, Part
        {
            public Door(string name) : this(Create(name)) { }
            public Door() : this(new SubPart()) { }
            private static Part Create(string name) => new(name);
            public override string Label() => "<" + base.Label() + ">";
            public override int Size { get => base.Size * 2; set => base.Size = value; }
            protected override string Hidden() => base.Hidden() + "!";
            public string Own() => Hidden();
            public override event Action? Grown { add => base.Grown += value; remove => base.Grown -= value; }
        }

        static class P
        {
            static void Main()
            {
                var door = new Door("x");
                Chk.Eq("<x>", door.Label()); // on the door, base.Label() finds the part
                Chk.Eq("h!", door.Own());
                door.Size = 4;
                Chk.Eq(8, door.Size);
                Chk.Eq("x4h", door.Show()); // the part itself knows no door
                int grown = 0;
                door.Grown += () => grown++;
                door.Grow();
                Chk.Eq(1, grown);
                Chk.Eq("sub1h", new Door().Show());
            }
        }
        """);

    [Fact]
    public Task NextToARealBaseClassThatNeedsArguments() => Runs("""
        public class Van(string model) { public string Model = model; }
        public class Part(string name) { public virtual string Label() => name; }
        public partial class Camper : Van, Part
        {
            public Camper(string a) : this(new Part(a), "van" + a) { } public override string Label() => "c" + base.Label();
        }
        public class BigCamper() : Camper("z") { public override string Label() => "b" + base.Label(); }

        static class P
        {
            static void Main()
            {
                var camper = new Camper("y");
                Chk.Eq("cy vany", ((Part)camper).Label() + " " + camper.Model);
                Chk.Eq("bcz", ((Part)new BigCamper()).Label());
            }
        }
        """);

    [Fact]
    public Task ConstructorParameterOfTheBasesType() => Runs("""
        public class Part(string name) { public string Name = name; public virtual string Label() => Name; }
        public partial class Door : Car, Part
        {
            public string Seen = "";
            public Door(Part example, int x) : this(new Part(example.Name + x)) { Seen = example.GetType().Name; }
        }
        public class BigDoor() : Door(new Part("p"), 1) { public override string Label() => "big " + base.Label(); }

        static class P
        {
            static void Main()
            {
                var door = new BigDoor();
                Chk.Eq("Part", door.Seen);
                Chk.Eq("big p1", door.AsPart.Label());
            }
        }
        """);

    [Fact]
    public Task RequiredMembersOrMissingConstructors_RuleOutASubclass() => Reports("CS0115 CS0115 CS0115 MI0012 MI0012 MI0012", """
        public class Part { public required string Name { get; set; } public virtual string Label() => Name; }
        public partial class Door : Car, Part { public override string Label() => ""; }

        public class Locked
        {
            private Locked(int x) { }
            public static Locked Create() => new(1);
            public virtual string Label() => "";
        }

        public partial class Gate : Car, Locked { public override string Label() => ""; }
        public abstract class Shape(string name) { public abstract string Label(); public string Name = name; }
        public partial class Tile : Car, Shape { public override string Label() => ""; }
        """);

    [Fact]
    public Task ArgumentsForABaseThatAlsoWorksWithout() => Runs("""
        public partial class Log : Car, StringWriter
        {
            public Log() { }
            public Log(System.Text.StringBuilder text) : this(new StringWriter(text)) { }
            public Log(System.Text.StringBuilder a, System.Text.StringBuilder b, bool first)
                : this(first ? new StringWriter(a) : new StringWriter(b)) { }
            public override void Write(char value) => base.Write(char.ToUpper(value));
        }
        public class Loud(System.Text.StringBuilder text) : Log(text)
        {
            public override void Write(char value) { base.Write(value); base.Write('!'); }
        }
        public partial class NullLog : Car, StreamWriter
        {
            public NullLog(Stream stream) : this(new StreamWriter(stream)) { }
            public override void Write(char value) => base.Write('x');
        }
        public class Part
        {
            public string Text = "none";
            public Part() { }
            public Part(string? text) { Text = text ?? "null"; }
            public virtual string Label() => Text;
        }
        public partial class Tagged : Car, Part
        {
            public Tagged(object? tag) : this(new Part(tag?.ToString())) { }
            public Tagged(string a, string b) : this(new Part(a + b)) { }
            public override string Label() => "tag " + base.Label();
        }
        public partial class Own : Car, Part
        {
            public Own(object example) { }
            public Own() : this(new Part("a")) { }
            public override string Label() => "own " + base.Label();
        }

        static class P
        {
            static void Main()
            {
                ((TextWriter)new Log()).Write('a');
                System.Text.StringBuilder a = new(), b = new();
                ((TextWriter)new Log(a)).Write('a');
                ((TextWriter)new Log(a, b, false)).Write('b');
                ((TextWriter)new Loud(b)).Write('c');
                Chk.Eq("A BC!", a + " " + b);
                var stream = new MemoryStream();
                using (TextWriter writer = new NullLog(stream)) { writer.Write('a'); }
                Chk.Eq(1L, (long)stream.ToArray().Length);
                Chk.Eq("tag 5tag xy", ((Part)new Tagged(5)).Label() + ((Part)new Tagged("x", "y")).Label());
                Chk.Eq("own none", ((Part)new Own()).Label()); // the type has a constructor of its own for that 'new'
            }
        }
        """);

    [Fact]
    public Task ExamplesOfTheReadme() => Reports("MI0015", """
        public class Van(string model) { public string Model => model; }
        public class Radio(string station)
        {
            public virtual string Announce() => $"This is {station}";
        }

        public partial class TourBus : Van, Radio
        {
            public TourBus(string model) : this(new Radio("Tour FM"), model) { }

            public override string Announce() => base.Announce() + ", on the bus";
        }

        public class Sailboat { public virtual string Sail() => "sail"; public virtual string Anchor() => "anchor"; }
        public partial class SailingCar : Car, Sailboat { }
        public class RacingCar : SailingCar
        {
            public RacingCar() : base(new Sailboat()) { }                // fine
            public RacingCar(Sailboat sailboat) : base(sailboat) { }     // warning MI0015
            public override string Anchor() => "override";
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("This is Tour FM, on the bus", ((Radio)new TourBus("m")).Announce());
                Chk.Eq("override", ((Sailboat)new RacingCar()).Anchor());
                var racer = new RacingCar(new Sailboat());
                Chk.Eq("override", racer.Anchor());
                Chk.Eq("anchor", ((Sailboat)racer).Anchor());
            }
        }
        """);

    /// <summary>The override is of the Truck's member, so the Ship passed in misses nothing.</summary>
    [Fact]
    public Task PassedBase_NextToAnOverrideOfTheRealBaseClass() => Compiles("""
        public class Truck { public virtual int Speed => 1; public virtual int Weight() => 1; }
        public class Ship { public virtual int Speed => 2; public virtual int Weight() => 2; public virtual void Moor() { } }

        public partial class Amphibian : Truck, Ship
        {
            public Amphibian(Ship ship, int x) : this(ship) { }
            public override int Speed => 3;
            public override int Weight() => 3;
        }
        """);

    [Fact]
    public Task PassedBase_WithAnOverrideOfOneOverload() => Reports("MI0015", """
        public class Ship(string name) { public string Name => name; public void Load(string s) { } public virtual void Load(int n) { } }

        public partial class Amphibian : Car, Ship
        {
            public Amphibian(Ship ship, int x) : this(ship) { }
            public override void Load(int n) { }
        }
        """);

    [Fact]
    public Task VirtualBaseThatNeedsItsOwnBase() => Runs("""
        public class Radio(string station) { public virtual string Station => station; }
        public partial class Van : Car, Radio { }
        public partial class Camper : Boat, Van
        {
            public Camper(string station) : this(new Van(new Radio(station))) { }
        }

        static class P
        {
            static void Main() => Chk.Eq("AM", new Camper("AM").Station);
        }
        """);
}
