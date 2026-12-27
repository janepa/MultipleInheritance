using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Members of the base.</summary>
public sealed class MemberTests : LikeInheritanceTests
{
    [Fact]
    public Task ParamsCollectionsAndNamedArguments() => Runs("""
        public class B
        {
            public string A(params ReadOnlySpan<int> s) => "span" + s.Length;
            public string L(params List<string> s) => "list" + s.Count;
            public string E(params IEnumerable<int> s) => "enum" + s.Count();
            public string O(int a = 1, string b = "x", params int[] c) => a + b + c.Length;
            public string Ov(int x) => "int";
            public string Ov(long x) => "long";
            public string Ov(object x) => "object";
            public string Ov<T>(T x, int y) => typeof(T).Name;
            public string Ov(ReadOnlySpan<char> s) => "ros";
            public string Ov(string s) => "str";
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.A(1, 2, 3) + x.A() + x.L("a", "b") + x.E(1) + x.O(b: "q") + x.O(1, "c", 1, 2, 3) + x.O(c: [1]) + x.A([1, 2]));
                Console.WriteLine(x.Ov(1) + x.Ov(1L) + x.Ov(1.0) + x.Ov("s") + x.Ov("s".AsSpan()) + x.Ov('c', 1) + x.Ov((byte)1) + x.Ov(null!));
            }
        }
        """);

    [Fact]
    public Task CollectionsOfBases() => Runs("""
        public class B
        {
            public int N = 2;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                B[] a = [new X(), new B()];
                List<B> l = [new X(), ..a];
                var d = new Dictionary<string, B> { ["a"] = new X() };
                Console.WriteLine(a.Length + l.Count + d["a"].N);
                B? b = l.Find(q => q is X);
                Console.WriteLine(b is X);
                l.Add(new X());
                Console.WriteLine(l.Count(q => q is X));
                var t = (new X(), 1);
                (B, int) t2 = t;
                Console.WriteLine(t2.Item1.N);
                B c = true ? new X() : new B();
                Console.WriteLine(c is X);
                var s = new HashSet<B> { new X() };
                Console.WriteLine(s.Count);
                var q2 = new B[] { new X() }.OfType<X>().Count();
                Console.WriteLine(q2);
            }
        }
        """);

    [Fact]
    public Task StaticMembers() => Runs("""
        public class B
        {
            public static int C;
            public static string P { get; set; } = "p";

            public static event Action? E;
            public static void Fire() => E?.Invoke();
            public static T Mk<T>(T x) => x;
            public const int K = 5;
            public static readonly DateTime Dt = new(2020, 1, 1);
            public static implicit operator string (B b) => "conv";
            public static int Over(int a) => 1;
            public static int Over(string a) => 2;
            public static ref int Rf => ref C;
        }

        public partial class X : object, B { }

        public class Y : X { }

        static class P
        {
            static void Main()
            {
                X.C = 4;
                X.C++;
                Console.WriteLine(B.C + X.C + Y.C);
                X.P += "q";
                Console.WriteLine(B.P);
                X.E += () => Console.WriteLine("fired");
                X.Fire();
                Y.Fire();
                Console.WriteLine(X.Mk("m") + X.K + Y.K + X.Dt.Year + X.Over("a") + X.Over(1));
                X.Rf = 9;
                Console.WriteLine(B.C);
                const int q = X.K * 2;
                Console.WriteLine(q);
                switch (5)
                {
                    case X.K:
                        Console.WriteLine("const case");
                        break;
                }

                Func<int, int> f = X.Over;
                Console.WriteLine(f(1));
                Console.WriteLine(nameof(X.K) + nameof(X.Fire));
            }
        }
        """);

    [Fact]
    public Task TupleNamesAndDynamic() => Runs("""
        public class B
        {
            public (int First, (string Second, int Third) In) T() => (1, ("s", 3));
            public dynamic D(dynamic x) => x + 1;
            public List<(int A, dynamic B)> L = [(1, 2)];
            public nint Ni(nuint u) => (nint)u;
            public string? this[string? s, int k = 3] => s + k;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.T().In.Second + x.T().First);
                Console.WriteLine(x.D(4));
                Console.WriteLine(x.L[0].A + x.L[0].B);
                Console.WriteLine(x.Ni(4) + x["a"]);
                dynamic d = x;
                Console.WriteLine(d.T().Item1);
                Console.WriteLine(d["q", 1]);
            }
        }
        """);

    [Fact]
    public Task InterpolationAndFormatting() => Runs("""
        public class B : IFormattable
        {
            public string ToString(string? f, IFormatProvider? p) => "F" + f;
            public override string ToString() => "BS";
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                B b = new X();
                Console.WriteLine($"{b:x}");
                Console.WriteLine(string.Format("{0:q}", b));
                Console.WriteLine(b.ToString());
                Console.WriteLine(new X().ToString("z", null));
            }
        }
        """);

    [Fact]
    public Task FluentBuilderThatReturnsTheBase() => Runs("""
        public class B
        {
            public int N;
            public B With(int n)
            {
                N = n;
                return this;
            }

            public virtual B V() => this;
        }

        public partial class X : object, B
        {
            public int Own = 2;
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(((X)x.With(3).With(4)).Own + x.N);
                Console.WriteLine(x.With(1)is X { Own: 2 });
                Console.WriteLine(x.V() as X == x);
            }
        }
        """);

    [Fact]
    public Task StringBuilderLikeBases() => Runs("""
        public class SB
        {
            readonly StringBuilder _b = new();
            public SB Append(string s)
            {
                _b.Append(s);
                return this;
            }

            public SB Append(int s)
            {
                _b.Append(s);
                return this;
            }

            public int Length { get => _b.Length; set => _b.Length = value; }

            public override string ToString() => _b.ToString();
            public char this[int i] { get => _b[i]; set => _b[i] = value; }
        }

        public partial class X : object, SB { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.Append("abc").Append(4);
                x[0] = 'z';
                x.Length--;
                Console.WriteLine(x.Length);
                Console.WriteLine(((SB)x).ToString());
                x.Length = 0;
            }
        }
        """);

    [Fact]
    public Task AttributesAndInheritance() => Runs("""
        [AttributeUsage(AttributeTargets.All)]

        public class A1 : Attribute
        {
            public A1(params object[] o) { }

            public Type? T { get; set; }
        }

        public enum En
        {
            A,
            B = 5
        }

        public class B
        {
            [A1(1, "s", typeof(int), En.B, new[] { 1, 2 }, null!, 'c', 1.5f, long.MaxValue, T = typeof(List<>))]
            public int N;
            [return: A1]
            [A1]
            public int M([A1] int x, [System.Runtime.CompilerServices.CallerMemberName] string s = "") => s.Length;
            public void D(
                DateTime d = default, En e = En.B, decimal m = 1.5m, string s = "a\"\\\n", char c = '\'',
                double q = double.NaN, float f = float.PositiveInfinity, object? o = null, int? ni = 5, long l = long.MinValue,
                En? ne = En.A, nint np = 4, ConsoleColor cc = (ConsoleColor)99) =>
                Console.WriteLine($"{e}{m}{s}{c}{q}{f}{ni}{l}{ne}{np}{cc}");
            public string Cul([System.Runtime.CompilerServices.CallerLineNumber] int l = 0, [System.Runtime.CompilerServices.CallerFilePath] string f = "") =>
                l + System.IO.Path.GetFileName(f);
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.D();
                Console.WriteLine(x.M(1));
                Console.WriteLine(x.Cul());
            }
        }
        """);

    [Fact]
    public Task VariableArguments() => Runs("""
        public class B
        {
            public virtual int Va(__arglist) => 1;
            public int Ok() => 2;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().Ok());
            }
        }
        """);

    /// <summary>The base inherits the other accessor, so its property still has both.</summary>
    [Fact]
    public Task ABaseThatOverridesOnlyOneAccessor() => Runs("""
        public class A
        {
            public virtual int Size { get; set; } = 1;
            public virtual int Width { get; set; } = 2;
            protected virtual int Depth { get; set; } = 3;
            public virtual int Fixed { get; init; } = 4;
            public virtual int this[int i] { get => Size + i; set => Size = value - i; }
        }

        public class B : A
        {
            public override int Size { get => base.Size * 10; }
            public sealed override int Width { set => base.Width = value + 1; }
            protected override int Depth => base.Depth + 100;
            public override int Fixed => base.Fixed * 2;
            public override int this[int i] { get => base[i] + 1000; }
        }

        public partial class X : object, B
        {
            public int Deeper() { Depth += 5; return Depth; }
        }

        public partial class Y : object, B
        {
            public override int Size { get => base.Size + 1; set => base.Size = value; }
            protected override int Depth { get => base.Depth + 7; set => base.Depth = value * 2; }
            public override int this[int i] { get => base[i]; set => base[i] = value + 1; }
            public int Deeper() { Depth = 5; return Depth; }
        }

        // The base overrides what its own generated part has.
        public class Z : Y
        {
            public override int Size => base.Size + 1;
            protected override int Depth => base.Depth + 1;
            public override int Fixed => base.Fixed + 1;
        }

        public partial class W : object, Z
        {
            public int Deepest() { Depth = 6; return Depth; }
        }

        public partial class V : object, Z
        {
            public override int Fixed { get => base.Fixed; init => base.Fixed = value * 3; }
        }

        static class P
        {
            static void Main()
            {
                var x = new X { Size = 5, Width = 6, Fixed = 7 };
                x.Size++;
                x[2] = 9;
                Console.WriteLine($"{x.Size} {x.Width} {x.Fixed} {x[1]} {x.Deeper()}");
                var y = new Y { Size = 5, Width = 6 };
                y[2] = 9;
                A a = y;
                a.Size += 2;
                Console.WriteLine($"{y.Size} {a.Width} {y[1]} {y.Deeper()}");
                var w = new W { Size = 5, Fixed = 8 };
                w.Size += 1;
                Console.WriteLine($"{w.Size} {((A)w).Size} {w.Width} {w.Fixed} {w.Deepest()} {new V { Fixed = 9 }.Fixed}");
            }
        }
        """);
}
