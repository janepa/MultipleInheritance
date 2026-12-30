using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Calls with <c>base.</c>, casts and extension methods.</summary>
public sealed class CallTests : ProgramTests
{
    /// <summary>What an assertion says when it fails: the code as it was written, not as the rewriter changed it.</summary>
    [Fact]
    public Task CallerArgumentExpression_IsTheOriginalCode() => Runs("""
        using System.Runtime.CompilerServices;

        partial class Amphibian : Car, Boat { }
        static class Say
        {
            public static string It(bool ok, [CallerArgumentExpression(nameof(ok))] string? text = null) => text!;
            public static string It(bool ok, int number, string prefix = ">", [CallerArgumentExpression("ok")] string? text = null) => prefix + text;
            public static string Number([CallerArgumentExpression("ok")] string text = "", bool ok = false) => text;
            public static string Me(this bool ok, [CallerArgumentExpression(nameof(ok))] string? text = null) => text!;
            public static string Lazy(Func<bool> test, [CallerArgumentExpression(nameof(test))] string? text = null) => text!;
            public static T Pass<T>(T value, out string said, [CallerArgumentExpression(nameof(value))] string? text = null) { said = text!; return value; }

            // Another one is better as soon as the text is an argument like any other.
            public static string Pick(bool ok, [CallerArgumentExpression(nameof(ok))] object? text = null) => "object";
            public static string Pick(bool ok, string text) => "string";
        }
        class Rule(bool ok, [CallerArgumentExpression(nameof(ok))] string? text = null) { public bool Holds = ok; public string Text = text!; }
        class Strict(object o) : Rule(o is Car or Boat);
        class Old : Rule { public Old(object o) : base(o is Car or Boat) { } }
        class Rules
        {
            public Rules? Next;
            public string this[bool ok, [CallerArgumentExpression(nameof(ok))] string? text = null] => text!;
            public string this[string key] => key;
            public string At(bool ok, [CallerArgumentExpression(nameof(ok))] string? text = null) => text!;
            public string Check(bool ok, [CallerArgumentExpression(nameof(ok))] string? text = null) => text!;
            public string Check(string text) => text;
        }
        struct Level
        {
            public string Text;
            public Level(int number) => Text = "" + number;
            public Level(bool ok, [CallerArgumentExpression(nameof(ok))] string? text = null) => Text = text!;
            public string Check(bool ok, [CallerArgumentExpression(nameof(ok))] string? text = null) => text!;
            public string Check(int number) => "" + number;
        }
        class P
        {
            static void Main()
            {
                object o = new Amphibian();
                Boat boat = (Amphibian)o;
                Car car = (Amphibian)o;
                Rules? rules = new Rules { Next = new Rules() };
                Chk.Eq("o is Car or Boat", Say.It(o is Car or Boat));
                Chk.Eq(">o is Car or Boat", Say.It(o is Car or Boat, 1));
                Chk.Eq("-o is Car or Boat", Say.It(o is Car or Boat, 1, "-"));
                Chk.Eq("o is Car or Boat", Say.Number(ok: o is Car or Boat));
                Chk.Eq("car == boat", Say.It(car == boat));
                Chk.Eq("boat is Amphibian", Say.It(boat is Amphibian));
                Chk.Eq("o is Car or Boat", (o is Car or Boat).Me());
                Chk.Eq("() => o is Car or Boat", Say.Lazy(() => o is Car or Boat));
                Chk.Eq("o switch { Car { Seats: 9 } => \"a\", Boat => \"b\\n\", _ => \"\" } == \"\"", Say.It(o switch { Car { Seats: 9 } => "a", Boat => "b\n", _ => "" } == ""));
                Chk.Eq(true, Say.Pass(o is Car and Boat b && b.Draft > 0, out string said));
                Chk.Eq("o is Car and Boat b && b.Draft > 0", said);
                Chk.Eq("Say.It(o is Car or Boat) == \"\"", Say.It(Say.It(o is Car or Boat) == ""));
                Chk.Eq("[o is Car or Boat]", $"[{Say.It(o is Car or Boat)}]");
                Chk.Eq("mine", Say.It(o is Car or Boat, "mine"));
                Chk.Eq("object", Say.Pick(o is Car or Boat));
                Chk.Eq("o is Car or Boat", new Rule(o is Car or Boat).Text);
                Rule rule = new(o is Car or Boat);
                Chk.Eq("o is Car or Boat", rule.Text);
                Chk.Eq("o is Car or Boat", new Strict(o).Text);
                Chk.Eq("o is Car or Boat", new Old(o).Text);
                Chk.Eq("o is Car or Boat", rules[o is Car or Boat]);
                Chk.Eq("o is Car or Boat", rules?.At(o is Car or Boat));
                Chk.Eq("o is Car or Boat", rules?.Check(o is Car or Boat));
                Chk.Eq("o is Car or Boat", rules?[o is Car or Boat]);
                Chk.Eq("o is Car or Boat", rules?.Next!.Check(o is Car or Boat));
                Chk.Eq("o is Car or Boat", rules?.Next?.At(o is Car or Boat));
                Chk.Eq("o is Car or Boat", rules?.Next?.Check(o is Car or Boat));
                Level? level = new Level(1);
                Chk.Eq("o is Car or Boat", level?.Check(o is Car or Boat));
                Level created = new(o is Car or Boat);
                Chk.Eq("o is Car or Boat", created.Text);
                string lines = Say.It(o is Car
                    or Boat);
                Chk.Eq("o is Car|or Boat", string.Join("|", lines.Split('\n', StringSplitOptions.TrimEntries)));
            }
        }
        """);

    [Fact]
    public Task BaseCall_ReachesMembersThatAreNotOverridden() => Runs("""
        class Hull
        {
            public int Draft = 1;
            public int Speed { get; set; } = 2;
            public event Action? Sunk;
            public void Sink() => Sunk?.Invoke();
            public string Dive() => "dive";
            public string Dive(int d) => "dive " + d;
            protected string Hum() => "hum";
            public T Echo<T>(T t) => t;
            public int this[int i] => i * 2;
            public virtual string Virt(char c) => "v" + c;
            public string Virt(string s) => "s" + s;
        }
        partial class Ship : object, Hull
        {
            public string Test()
            {
                base.Draft = 5; base.Speed += 3; int sunk = 0; base.Sunk += () => sunk++; base.Sink();
                return $"{base.Draft} {base.Speed} {base.Dive()} {base.Dive(3)} {base.Hum()} {base.Echo("e")} {base[4]} {sunk} {base.Virt("x")} {base.Virt('c')}";
            }
        }
        class P { static void Main() => Chk.Eq("5 5 dive dive 3 hum e 8 1 sx vc", new Ship().Test()); }
        """);

    [Fact]
    public Task BaseCall_ReachesMembersThatTheTypeHides() => Runs("""
        class Hull
        {
            public int Draft = 1;
            public int Speed { get; protected set; } = 2;
            public string Dive() => "dive";
            public string Dive(int d) => "dive " + d;
            protected string? Hum() => "hum";
            public int this[int i] => i * 2;
            public virtual string Virt(char c) => "v" + c;
            public string Virt(string s) => "s" + s;
            public T Echo<T>(T t) where T : struct => t; public event Action? Sunk; public void Sink() => Sunk?.Invoke();
        }
        partial class Ship : object, Hull
        {
            public string Dive() => "my " + base.Dive() + base.Dive(2);
            public string Draft { get { base.Draft++; return "d" + base.Draft; } }
            public int Speed { get => base.Speed * 10; set => base.Speed = value; }
            public string Hum() => "h" + base.Hum();
            public int this[int i] => base[i] + 1;
            public override string Virt(char c) => "o" + base.Virt(c) + base.Virt("s");
            public T Echo<T>(T t) where T : struct => base.Echo(t);
            public event Action? Sunk { add => base.Sunk += value; remove => base.Sunk -= value; }
        }
        class P
        {
            static void Main()
            {
                var s = new Ship { Speed = 4 };
                int sunk = 0; s.Sunk += () => sunk++; s.Sink();
                Chk.Eq("my divedive 2 d2 40 hhum 9 ovcss 7 1", $"{s.Dive()} {s.Draft} {s.Speed} {s.Hum()} {s[4]} {s.Virt('c')} {s.Echo(7)} {sunk}");
                Hull h = s;
                Chk.Eq("dive", h.Dive());
            }
        }
        """);

    [Fact]
    public Task BaseCallInLambdaIteratorAndAsyncMethod() => Runs("""
        class Hull { public int Draft = 1; public int Deep() => 7; }
        partial class Ship : object, Hull
        {
            public int Deep() => -1;
            public Func<int> F() => () => base.Draft + base.Deep();
            public IEnumerable<int> It() { yield return base.Draft; yield return base.Deep(); }
            public async Task<int> A() { await Task.Yield(); return base.Draft + base.Deep(); }
        }
        class P { static async Task Main() { var s = new Ship(); Chk.Eq(8, s.F()()); Chk.Eq(8, s.It().Sum()); Chk.Eq(8, await s.A()); } }
        """);

    [Fact]
    public Task BaseCall_DoesNotReachTheTypesOwnMembers() => Reports("CS0117", """
        class Hull { public int Draft; }
        partial class Ship : object, Hull { public int Own = 1; int M() => base.Own; }
        """);

    [Fact]
    public Task BaseCall_PrefersTheRealBaseClass() => Runs("""
        class Real { public string Dive() => "real"; }
        class Hull { public string Dive() => "hull"; public string Dive(int i) => "hull" + i; }
        partial class Ship : Real, Hull { public string T() => base.Dive() + base.Dive(1); }
        class P { static void Main() => Chk.Eq("realhull1", new Ship().T()); }
        """);

    [Fact]
    public Task CastsToADerivedClassAndAcross() => Runs("""
        class Van2 { public int W = 1; } class Hull { public int D = 2; } class Steel : Hull { } interface ISwim { int S(); }
        partial class Amph : Van2, Hull { }
        class Truck : Amph, ISwim { public int L = 3; public int S() => 4; }
        class P
        {
            static void Main()
            {
                Truck t = new();
                Hull h = t;
                Chk.Ok(ReferenceEquals((Truck)h, t), "two steps");
                Chk.Ok(ReferenceEquals((Van2)h, t), "across");
                Chk.Eq(4, ((ISwim)h).S());
                Van2 v = t;
                Chk.Eq(2, ((Hull)v).D);
                Chk.Ok(ReferenceEquals((Truck)(Amph)h, t), "explicit");
                Chk.Ok(h is Truck { L: 3 }, "is");
                try { _ = (Truck)new Hull(); Chk.Ok(false, "no exception"); } catch (InvalidCastException) { }
                Hull? none = null;
                Chk.Ok((Truck?)none is null, "null");
            }
        }
        """);

    [Fact]
    public Task ImpossibleCasts_StayErrors() => Reports("CS0030 CS0030", """
        class Hull { } class Other { } partial class Amph : object, Hull { }
        class P { object M(Hull h, Other o) => (Other)h; object N(string s) => (Hull)s; }
        """);

    [Fact]
    public Task ExtensionMethodsOfAnEmbeddedBase() => Runs("""
        class Craft { public string N = "n"; } class Hull : Craft { public int D = 2; } struct Motor { public int P; }
        static class Ext
        {
            public static int Moor(this Hull h, int by = 1) => h.D += by;
            public static string Tag(this Craft c) => c.N;
            public static int Rev(this Motor m) => m.P;
            public static int RevIn(this in Motor m) => m.P + 1;
            public static T With<T>(this Hull h, T t) => t;
            public static string Pick(this object o) => "object"; public static string Pick(this Hull o) => "hull";
            public static void Deconstruct(this Hull h, out int a, out string b) { a = h.D; b = h.N; }
            extension(Hull h) { public int Double => h.D * 2; public int Triple() => h.D * 3; }
        }
        partial class Ship : object, Hull, Motor { public int M() => this.Moor(); }
        partial struct Raft : Motor { }
        class Tug : Ship { }
        class P
        {
            static void Main()
            {
                var s = new Tug { P = 6 };
                Chk.Eq(3, s.Moor());
                Chk.Eq(4, s.M());
                Chk.Eq("n", s.Tag());
                Chk.Eq(6, s.Rev());
                Chk.Eq(7, s.RevIn());
                Chk.Eq(0, new Raft().Rev());
                Chk.Eq("t", s.With("t"));
                Chk.Eq("hull", s.Pick());
                Tug? m = s;
                Chk.Eq(14, (m?.Moor() ?? 0) + (m?.Moor(3) ?? 0) + 1);
                Chk.Eq(16, s.Double);
                Chk.Eq(24, s.Triple());
            }
        }
        """);

    [Fact]
    public Task ExtensionMethodsOfOtherTypes_StayUnavailable() => Reports("CS1929", """
        class Hull { } class Other { } static class Ext { public static void Moor(this Other o) { } }
        partial class Ship : object, Hull { }
        class P { void M(Ship s) => s.Moor(); }
        """);
}
