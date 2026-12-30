using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Protected, static and other members of the bases.</summary>
public sealed class MemberTests : ProgramTests
{
    [Fact]
    public Task AmbiguousMembers_AreResolvedByDeclaringThem() => Reports("CS0067 CS0067", """
        public class W1
        {
            public int Size;
            public void Go(int a)
            {
            }

            public event Action? E;
        }

        public class W2
        {
            public int Size;
            public void Go(int a)
            {
            }

            public event Action? E;
        }

        public partial class X : Car, W1, W2
        {
            public int Size => AsW1.Size;

            public void Go(int a) => AsW2.Go(a);
            public event Action? E { add => AsW1.E += value; remove => AsW1.E -= value; }
        }

        static class P
        {
            static void Main() => Chk.Eq(0, new X().Size);
        }
        """);

    [Fact]
    public Task ObsoleteErrorMember() => Compiles("""
        public class Ob
        {
            [Obsolete("no", true)]
            public int Bad() => 1;
            [Obsolete("w")]
            public int Old { get; set; }
            public int G { get; [Obsolete("s", true)]
                set; }
        }

        public partial class X : Car, Ob
        {
        }
        """);

    [Fact]
    public Task StaticMembersConstantsAndNestedTypesOfBases() => Runs("""
        public class St
        {
            public const int C = 1;
            public static int S() => 2;
            public class In
            {
            }

            public int I;
        }

        public partial class X : Car, St
        {
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq(0, new X().I);
                Chk.Eq(3, St.C + St.S());
            }
        }
        """);

    [Fact]
    public Task ProtectedMembersOfAnEmbeddedBase() => Runs("""
        class Hull
        {
            protected int Depth = 4;
            protected readonly string Name = "hull";
            protected string? Note { get; set; }
            protected virtual string Dive(int by = 1) { Depth += by; return "dive " + Depth; }
            protected void Swap(ref int a, out int b, in int c) { b = a; a = c; }
            protected T Same<T>(T value) where T : notnull => value;
            protected ref int DepthRef() => ref Depth;
            protected event Action? Dived;
            public void Raise() => Dived?.Invoke();
            protected static int Built = 7;
            protected static string Make(string s) => "made " + s;
            protected const int Max = 11;
            protected internal int Both() => 5;
            private protected int Narrow() => 6;
            internal int Inside { get; set; } = 8;
            protected int this[int i] => Depth * i;
            public int Speed { get; protected set; } = 3;
        }
        partial class Ship : object, Hull
        {
            public void Test()
            {
                Chk.Eq("dive 5", Dive());
                Chk.Eq("dive 7", Dive(2));
                Depth = 9;
                Chk.Eq(9, Depth);
                Chk.Eq("hull", Name);
                Note = "n";
                Chk.Eq("n", Note);
                int a = 1;
                Swap(ref a, out int b, 5);
                Chk.Eq("5 1", $"{a} {b}");
                Chk.Eq("x", Same("x"));
                DepthRef() = 20;
                Chk.Eq(20, Depth);
                int raised = 0;
                Action handler = () => raised++;
                Dived += handler;
                Raise();
                Dived -= handler;
                Raise();
                Chk.Eq(1, raised);
                Built++;
                Chk.Eq(8, Built);
                Chk.Eq("made s", Make("s"));
                const int twice = Max * 2;
                Chk.Eq(22, twice);
                Chk.Eq(5, Both());
                Chk.Eq(6, Narrow());
                Inside++;
                Chk.Eq(9, Inside);
                Chk.Eq(40, this[2]);
                Speed = 30;
                Chk.Eq(30, Speed);
            }
        }
        class Tug : Ship { public void Test2() { Depth = 1; Speed = 2; Chk.Eq("dive 2", Dive()); Chk.Eq(2, Speed); } }
        sealed partial class Yacht : object, Hull
        {
            public void Test3() { Depth = 1; Speed = 6; Chk.Eq("dive 2", Dive()); Chk.Eq(6, Speed); }
        }
        partial struct Raft : Hull { public Raft() { } public void Test4() { Depth = 1; Chk.Eq("dive 2", Dive()); } }
        class P { static void Main() { new Ship().Test(); new Tug().Test2(); new Yacht().Test3(); new Raft().Test4(); } }
        """);

    [Fact]
    public Task ProtectedMembers_AreNotPublicInTheDerivedType() => Reports("CS0122", """
        class Hull { protected void Dive() { } }
        partial class Ship : object, Hull { }
        class P { void M(Ship s) => s.Dive(); }
        """);

    [Fact]
    public Task ProtectedMembersOfGenericAndNestedBases() => Runs("""
        class Outer<T>
        {
            public class Hull<U> where U : new()
            {
                protected U Make(T t) => new U();
                protected V Map<V>(T t, V v) => v;
                protected T? Held = default;
                protected static List<T> All = new();
            }
        }
        partial class Ship<T> : object, Outer<T>.Hull<List<T>>
        {
            public int Test(T t) { Held = t; All.Add(Held!); return Make(t).Count + Map(t, 3) + All.Count; }
        }
        partial class Fixed : object, Outer<int>.Hull<object> { public int Test() { Held = 4; return Held + (Make(1) is null ? 1 : 0); } }
        class P { static void Main() { Chk.Eq(4, new Ship<string>().Test("a")); Chk.Eq(4, new Fixed().Test()); } }
        """);

    [Fact]
    public Task ProtectedMembersThroughABaseOfABase() => Runs("""
        class Inner
        {
            protected int X = 1;
            protected virtual string Hi() => "inner";
            protected static int S = 5;
            public int Y { get; protected set; }
        }
        partial class Mid : object, Inner { public string Call() => Hi(); }
        partial class Rec : object, Mid { public string Test() { X = 3; Y = 4; S++; return X + Hi() + S + Y + Call(); } }
        class P { static void Main() => Chk.Eq("3inner64inner", new Rec().Test()); }
        """);

    [Fact]
    public Task ProtectedVirtualMembers_ReachTheMostDerivedOverride() => Runs("""
        class Hull { protected virtual string Who() => "hull"; public string Ask() => Who(); }
        class Steel : Hull { protected override string Who() => "steel"; }
        partial class Ship : object, Hull { public string Me() => Who(); }
        partial class Own : object, Steel { protected override string Who() => "own " + base.Who(); public string Me() => Who(); }
        class P
        {
            static void Main()
            {
                Chk.Eq("hull", new Ship().Me()); var o = new Own(); Chk.Eq("own steel own steel", o.Me() + " " + o.Ask());
            }
        }
        """);

    [Fact]
    public Task ProtectedMembersOfDotNetClasses() => Runs("""
        partial class Log : object, StringWriter
        {
            public bool Test() { Dispose(true); try { Write("x"); return false; } catch (ObjectDisposedException) { return true; } }
        }
        partial class Coll : object, System.Collections.ObjectModel.Collection<int>
        {
            public int Test() { InsertItem(0, 5); return Items.Count + this[0]; }
        }
        class P { static void Main() { Chk.Ok(new Log().Test(), "disposed"); Chk.Eq(6, new Coll().Test()); } }
        """);

    [Fact]
    public Task ProtectedOrStaticMemberOfTwoBases_IsSilentlyLeftOut() => Runs("""
        class A { protected virtual void Dispose(bool d) { } public static int Empty = 1; public static int Mine = 2; }
        class B { protected virtual void Dispose(bool d) { } public static string Empty = ""; public static int Yours = 3; }
        partial class C : object, A, B { }
        class P { static void Main() => Chk.Eq(5, C.Mine + C.Yours); }
        """);

    [Fact]
    public Task StaticMembersAndConstants() => Runs("""
        class Hull
        {
            public const int Max = 3;
            public const string Kind = "hull";
            public static readonly Hull Default = new();
            public static int Count;
            public static int Next => ++Count;
            public static string Name { get; set; } = "n";
            public static Hull Create() => new();
            public static T Echo<T>(T t) => t;
            public static event Action? Built;
            public static void Fire() => Built?.Invoke();
            public static ref int Ref() => ref Count;
            public enum Color { Red }
            public const Color Best = Color.Red;
        }

        struct Motor
        {
            public static int Made = 4;
            public const double Pi = 3.5;
            public static Motor operator +(Motor a, Motor b) => a;
        }

        partial class Ship : object, Hull, Motor { public static int Own => Max + Made; }
        partial struct Raft : Motor { }
        class Dory : Ship { }
        class P
        {
            static string Of(int i) => i switch { Ship.Max => "max", _ => "other" };
            static void Main()
            {
                Chk.Eq("max", Of(3));
                Chk.Eq("hull", Ship.Kind);
                Chk.Ok(ReferenceEquals(Ship.Default, Hull.Default), "readonly");
                Ship.Count = 5;
                Chk.Eq(5, Hull.Count);
                Chk.Eq(6, Dory.Next);
                Ship.Name = "m";
                Chk.Eq("m", Hull.Name);
                Chk.Ok(Ship.Create() is Hull, "create");
                Chk.Eq(2, Ship.Echo(2));
                int fired = 0;
                Ship.Built += () => fired++;
                Ship.Fire();
                Chk.Eq(1, fired);
                Ship.Ref() = 9;
                Chk.Eq(9, Hull.Count);
                Chk.Eq(7, Ship.Own);
                Chk.Eq(4, Raft.Made);
                Chk.Eq(3.5, Ship.Pi);
                Chk.Eq(Hull.Color.Red, Ship.Best);
            }
        }
        """);

    [Fact]
    public Task StaticMembersOfGenericBasesAndDotNetTypes() => Runs("""
        class Pool<T> { public static int Count; public static Pool<T> Shared { get; } = new(); }
        partial class Ints : object, Pool<int>, Stack<int> { }
        partial struct Id : int { }
        partial class Any<T> : object, Pool<T> { public static int C => Count; }
        class P
        {
            static void Main()
            {
                Ints.Shared.ToString();
                Chk.Ok(Ints.Shared == Pool<int>.Shared, "ints");
                Chk.Eq(int.MaxValue, Id.MaxValue);
                Chk.Eq(5, Id.Parse("5"));
                Chk.Eq(0, Any<string>.C);
                Chk.Ok(Any<string>.Shared == Pool<string>.Shared, "shared");
            }
        }
        """);

    [Fact]
    public Task OwnMembers_HideStaticOnes() => Runs("""
        class Root { public static int R = 1; public static int Both() => 1; }
        class A : Root { } class B : Root { }
        class Real { public static int Taken = 1; }
        partial class C : Real, A, B { public static int Both() => 2; }
        class T { public static int Taken = 5; }
        partial class D : Real, T { }
        class P { static void Main() { Chk.Eq(3, C.R + C.Both()); Chk.Eq(1, D.Taken); } }
        """);

    [Fact]
    public Task BaseWithItsOwnMain() => Runs("""
        class Tool { public static void Main() { Chk.Eq(1, new Kit().X); } }
        partial class Kit : object, Tool { public int X = 1; }
        class P { /* static void Main() */ }
        """);

    [Fact]
    public Task InaccessibleTypesInProtectedMembers() => Runs("""
        class Hull
        {
            protected enum Mode { A }
            protected Mode M = Mode.A;
            protected Mode Get(Mode m) => m;
            private class Pr { }
            private protected int N = 2;
        }
        partial class Ship : object, Hull { public int T() => N; }
        class P { static void Main() => Chk.Eq(2, new Ship().T()); }
        """);

    [Fact]
    public Task LessAccessibleTypesInProtectedMembers() => Runs("""
        internal class Secret { public int V = 3; }
        public class Hull
        {
            private protected Secret S = new(); internal Secret Get() => S; internal Secret P2 { get; private set; } = new();
        }
        public partial class Ship : object, Hull { public int T() => S.V + Get().V + P2.V; }
        class P { static void Main() => Chk.Eq(9, new Ship().T()); }
        """);

    [Fact]
    public Task OverriddenRefPropertiesAndIndexers() => Runs("""
        class Hull
        {
            int _a = 1, _b = 2; readonly int[] _c = [1, 2, 3];
            public virtual ref int Depth => ref _a;
            public virtual ref readonly int Width => ref _b;
            public virtual ref int this[int i] => ref _c[i];
            public void Bump() { Depth++; this[1]++; }
            public string Show => $"{Depth} {Width} {this[1]}";
        }
        partial class Ship : object, Hull
        {
            int _own = 10;
            public int Asked;
            public override ref int Depth { get { Asked++; return ref _own; } }
            public override ref readonly int Width => ref base.Width;
            public override ref int this[int i] => ref base[i];
            public int BaseDepth => base.Depth;
        }
        class P
        {
            static void Main()
            {
                var s = new Ship(); s.Bump(); Chk.Eq("11 2 3", s.Show); Chk.Eq(1, s.BaseDepth); s.Depth = 50; Chk.Eq("50 2 3", s.Show);
            }
        }
        """);

    [Fact]
    public Task RefPropertyOverriddenWithoutRef_IsAnError() => Reports("CS0115 MI0012", """
        class Hull { int _a; public virtual ref int Depth => ref _a; }
        partial class Ship : object, Hull { public override int Depth => 1; }
        """);

    [Fact]
    public Task CallThatChangesACopyOfAField_IsReported() => Reports("MI0014 MI0014 MI0014 MI0014 MI0014", """
        public struct Counter
        {
            public int Count;
            public void Add() => Count++;
            public int Next() { this.Count += 1; return Count; }
            public int Twice() => Count * 2;
            public readonly void Print() { }
            public void Nothing() { }
        }
        public class Meter
        {
            public Counter Total;
            public readonly Counter Limit;
            public Counter Property { get; set; }
            public ref Counter Reference => ref Total;
            protected Counter Hidden;
            public static Counter Shared;
            public List<int>.Enumerator Numbers;
        }
        public partial class Dashboard : Car, Meter
        {
            public Counter Own;
            public Counter Reset() { Hidden.Add(); return Hidden; }
        }
        static class P
        {
            static void M(Dashboard d)
            {
                d.Total.Add();
                d.Total.Next();
                Dashboard.Shared.Add();
                d.Numbers.MoveNext();
            }
        }
        """);

    [Fact]
    public Task CallsThatChangeNoCopyOfAField() => Runs("""
        public struct Counter
        {
            public int Count;
            public void Add() => Count++;
            public int Twice() => Count * 2;
            public readonly void Print() { }
        }
        public class Meter
        {
            public Counter Total;
            public Counter Property { get; set; }
            public ref Counter Reference => ref Total;
            public int[] Array = [1];
            public DateTime Start;
        }
        public partial class Dashboard : Car, Meter { public Counter Own; }
        static class P
        {
            static void Main()
            {
                var d = new Dashboard();
                d.AsMeter.Total.Add();
                d.Reference.Add();
                d.Own.Add();
                d.Total.Print();
                d.Array[0]++;
                Chk.Eq(4, d.Total.Twice());
                Chk.Eq(d.Start, d.Start.Date);
                Counter total = d.Total;
                total.Add();
                d.Total = total;
                Chk.Eq(3, d.Total.Count);
                Chk.Eq(2, d.Array[0]);
            }
        }
        """);

    [Fact]
    public Task AssigningToPartOfAStructField_IsAnError() => Reports("CS1612 CS0206", """
        public struct Size { public int Width; }
        public class Box { public Size Outer; }
        public partial class Van : Car, Box { }
        static class P
        {
            static void Grow(ref Size size) => size.Width++;
            static void M(Van van) { van.Outer.Width = 3; Grow(ref van.Outer); van.AsBox.Outer.Width = 4; Grow(ref van.AsBox.Outer); }
        }
        """);

    [Fact]
    public Task PointersOfABase() => Runs("""
        public unsafe class Memory
        {
            public int Value = 3;
            public int* Pointer;
            public int Read(int* from) => *from;
            public void* Raw() => null;
            public delegate*<int, int> Function;
            public int Call(delegate*<int, int> function, int value) => function(value);
            protected int Peek(int* from) => *from + 1;
        }
        public unsafe partial class Van : Car, Memory { public int Both(int* p) => Read(p) + Peek(p); }
        static unsafe class P
        {
            static int Double(int x) => x * 2;
            static void Main()
            {
                int number = 5;
                var van = new Van { Pointer = &number };
                Chk.Eq(5, *van.Pointer);
                Chk.Eq(5, van.Read(&number));
                Chk.Eq(11, van.Both(&number));
                Chk.Ok(van.Raw() == null);
                Chk.Eq(8, van.Call(&Double, 4));
                van.Function = &Double;
                Chk.Eq(6, van.Function(3));
            }
        }
        """);

    [Fact]
    public Task AttributesThatLibrariesRead() => Runs("""
        [AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Parameter)]
        public sealed class RouteAttribute(string path) : Attribute
        {
            public string Path => path;
            public Type? Handler { get; set; }
        }

        [AttributeUsage(AttributeTargets.Field)] public sealed class OnFieldAttribute : Attribute { }
        public class Handlers
        {
            [Route("open", Handler = typeof(List<int>))] public string Open([Route("id")] int id) => "open" + id;
            [Route("name")] public string? Title { get; set; }
            [Route("size")] protected int Size { get; set; }
            [OnField] public int Number;
        }
        public partial class Site : Car, Handlers { }
        static class P
        {
            static string? Path(System.Reflection.ICustomAttributeProvider? on) =>
                (on!.GetCustomAttributes(typeof(RouteAttribute), true).SingleOrDefault() as RouteAttribute)?.Path;
            static void Main()
            {
                Chk.Eq("open", Path(typeof(Site).GetMethod("Open")));
                Chk.Eq("id", Path(typeof(Site).GetMethod("Open")!.GetParameters()[0]));
                Chk.Eq("name", Path(typeof(Site).GetProperty("Title")));
                Chk.Eq("size", Path(typeof(Site).GetProperty(
                    "Size", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)));
                Chk.Eq("open3", new Site().Open(3));
            }
        }
        """);

    [Fact]
    public Task DefaultValuesOfParameters() => Runs("""
        public enum Mode : byte { A = 1, B = 200 }

        public class Numbers
        {
            public virtual string Doubles(double a = double.NaN, double b = double.PositiveInfinity, double c = double.Epsilon, double d = -0.0) =>
                $"{a} {b} {c} {1 / d}";
            public string Floats(float a = float.NaN, float b = float.NegativeInfinity, float c = float.MaxValue) => $"{a} {b} {c}";
            public string Texts(decimal a = 1.50m, decimal b = decimal.MinValue, char c = '\'', char d = '\0', string e = "a\"\n\u2028{") =>
                $"{a} {b} {c} {(int)d} {e}";
            public string Enums(Mode a = Mode.B, Mode? b = Mode.A, Mode c = (Mode)77, DayOfWeek? d = null) => $"{a} {b} {c} {d}";
            public string Others(long a = long.MinValue, int b = int.MinValue, nint c = -5, ulong d = ulong.MaxValue, (int, string)? e = null, Engine f = default) =>
                $"{a} {b} {c} {d} {e} {f.Power}";
        }

        public partial class Calculator : Car, Numbers { }

        public partial class Own : Car, Numbers
        {
            public override string Doubles(double a = 1, double b = 2, double c = 3, double d = 4) => "own" + a;
        }

        static class P
        {
            static void Main()
            {
                var calculator = new Calculator();
                var numbers = new Numbers();
                Chk.Eq(numbers.Doubles(), calculator.Doubles());
                Chk.Eq(numbers.Floats(), calculator.Floats());
                Chk.Eq(numbers.Texts(), calculator.Texts());
                Chk.Eq(numbers.Enums(), calculator.Enums());
                Chk.Eq(numbers.Others(), calculator.Others());
                Chk.Eq("own1", new Own().Doubles());
                Chk.Eq("ownNaN", ((Numbers)new Own()).Doubles());
            }
        }
        """);
}
