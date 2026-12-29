using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Type tests, generic types, records and ref structs.</summary>
public sealed class TypeTests : LikeInheritanceTests
{
    [Fact]
    public Task SwitchOverAHierarchy() => Runs("""
        public abstract class Sh
        {
            public abstract double Area { get; }
        }

        public class Ci : Sh
        {
            public double R = 1;
            public override double Area => R * 3;
        }

        public class Sq : Sh
        {
            public double A = 2;
            public override double Area => A * A;
        }

        public partial class X : object, Ci
        {
            public string Nm = "x";
        }

        static class P
        {
            static string F(Sh s) => s switch
            {
                X { Nm: "x", R: > 0 } => "X",
                Ci { R: var r }when r > 5 => "big",
                Ci => "ci",
                Sq => "sq",
                _ => "?"
            };
            static void Main()
            {
                Console.WriteLine(F(new X()) + F(new Ci()) + F(new Sq()));
                Sh s = new X();
                Console.WriteLine(s.Area);
                object o = s;
                Console.WriteLine(o is Sh and not Sq);
                Console.WriteLine(o switch
                {
                    Sq => 1,
                    Sh and X => 2,
                    _ => 3
                });
            }
        }
        """);

    [Fact]
    public Task GenericStaticMembers() => Runs("""
        public class B<T>
        {
            public static int C;
            public static T? D;
            public static B<T> Mk() => new();
            public const int K = 3;
        }

        public partial class X<T> : object, B<T> { }

        public partial class Y : object, B<int> { }

        static class P
        {
            static void Main()
            {
                X<int>.C = 5;
                Console.WriteLine(B<int>.C + X<string>.C + Y.C);
                Y.D = 4;
                Console.WriteLine(B<int>.D + X<long>.K);
            }
        }
        """);

    [Fact]
    public Task RecordWithAnEmbeddedRecord() => Runs("""
        public record B
        {
            public int N { get; set; } = 1;
            public string? S { get; init; }
        }

        public partial record X : object, B
        {
            public int Own { get; set; }
        }

        static class P
        {
            static void Main()
            {
                var a = new X { N = 2, S = "s", Own = 3 };
                var b = a with
                {
                    N = 5
                };
                Console.WriteLine($"{a.N}{b.N}{b.S}{b.Own}");
                Console.WriteLine(a == b);
                Console.WriteLine(a == (a with { }));
                Console.WriteLine(a.GetHashCode() == (a with { }).GetHashCode());
                B q = b;
                Console.WriteLine(q.N);
            }
        }
        """);

    [Fact]
    public Task TypeTestsInUnusualPlaces() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static object Mk() => new X();
            static int Fld = Mk()is B { N: 1 } ? 1 : 0;
            static bool Pr => Mk()is X and { N: 1 };

            static string Ex(object o) => o switch
            {
                X => "x",
                _ => "o"
            };
            static int Def(object o, bool q = true) => o is B b && q ? b.N : -1;
            [System.Diagnostics.Conditional("ZZ")]
            static void Cond(object o) { }

            static void Main()
            {
                Console.WriteLine(Fld + Ex(Mk()) + Pr + Def(Mk()));
                Func<object, bool> f = o => o is B;
                Func<object, int> g = o => ((B)o).N;
                Console.WriteLine(f(Mk()));
                Console.WriteLine(g(Mk()));
                var arr = new object[] { 1, new X(), "s", new B() };
                Console.WriteLine(arr.Count(o => o is B));
                foreach (B b in arr.Where(o => o is B))
                    Console.WriteLine(b.N);
                if (Mk()is not B z)
                    return;
                Console.WriteLine(z.N);
                while (Mk()is B { N: var n } && n < 5)
                {
                    Console.WriteLine(n);
                    break;
                }

                var t = (Mk(), 5);
                if (t is (B { N: 1 }, > 4))
                    Console.WriteLine("tup");
                object? [] l = [new X(), null ];
                if (l is [B, null ])
                    Console.WriteLine("list");
                try
                {
                    throw new InvalidOperationException
                    {
                        Data =
                        {
                            ["x"] = Mk()
                        }
                    };
                }
                catch (Exception e)when (e.Data["x"] is B { N: 1 })
                {
                    Console.WriteLine("filter");
                }

                Console.WriteLine($"{(Mk() is B ? "yes" : "no")}");
                using (Mk() is B ? new StringReader("a") : null) { }
            }
        }
        """);

    [Fact]
    public Task GenericTypeTests() => Runs("""
        public class B<T>
        {
            public T? V;
        }

        public interface IT<out T>
        {
            T Get();
        }

        public class C : IT<string>
        {
            public string Get() => "g";
        }

        public partial class X : object, B<int> { }

        public partial class Y : object, C { }

        static class P
        {
            static bool Is<T>(object o) => o is T;
            static T? As<T>(object o)
                where T : class => o as T;
            static T To<T>(object o) => (T)o;
            static string Sw<T>(object o) => o switch
            {
                B<T> => "bt",
                IT<T> => "it",
                T => "t",
                _ => "?"
            };
            static void Main()
            {
                object x = new X(), y = new Y();
                Console.WriteLine($"{Is<B<int>>(x)}{Is<B<long>>(x)}{Is<IT<object>>(y)}{Is<IT<string>>(y)}{As<C>(y)?.Get()}{As<IT<object>>(y)?.Get()}{To<B<int>>(x).V}");
                Console.WriteLine(Sw<int>(x) + Sw<string>(x) + Sw<object>(y) + Sw<X>(x));
                try
                {
                    To<B<long>>(x);
                }
                catch (InvalidCastException)
                {
                    Console.WriteLine("ice");
                }

                Console.WriteLine(typeof(B<int>).Name);
            }
        }
        """);

    [Fact]
    public Task KeywordsAndUnicodeAsNames() => Runs("""
        public class @class
        {
            public int @int;
            public void @void(int @ref, string @in = "é") => Console.WriteLine(@ref + @in);
            public int Größe { get; set; }

            public int 数 = 4;
            public T @new<@T>(T @default) => @default;
            public int @event => 1;

            public int value = 3;
            public int @value2 { get; set; }

            public int @field = 2;
            public int @this = 1;
            public int _type, type, result;
        }

        public partial class X : object, @class { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.@int = 2;
                x.@void(@ref: 4);
                x.Größe = 3;
                Console.WriteLine(x.数 + x.Größe + x.@new(5) + x.@event + x.value + x.field + x.@this + x.type);
            }
        }
        """);

    [Fact]
    public Task ClosedHierarchies() => Runs("""
        public abstract class Sh { }

        public class Ci : Sh
        {
            public int R = 1;
        }

        public partial class X : object, Ci
        {
            public int O = 2;
        }

        static class P
        {
            static void Main()
            {
                Sh s = new X();
                Console.WriteLine(s is Ci { R: 1 });
                if (s is X { O: 2, R: var r } x)
                    Console.WriteLine(x.O + r);
                Console.WriteLine((s as Ci)!.R);
                Ci c = (Ci)s;
                Console.WriteLine(c.R);
            }
        }
        """);

    [Fact]
    public Task NestedFunctionsWithTypeTestsAndRefs() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                object o = new X();
                int c = 0;
                void L(object q)
                {
                    if (q is B { N: 1 } b)
                    {
                        c += b.N;
                        if (q is X x)
                        {
                            x.N = 2;
                            L(x);
                        }
                    }
                    else if (q is B)
                        c += 10;
                }

                L(o);
                Console.WriteLine(c);
                var f = (object q) => q is X x ? (Func<int>)(() => x.N) : () => 0;
                Console.WriteLine(f(o)());
                static bool St(object z) => z is B and X;
                Console.WriteLine(St(o));
                Span<int> s = stackalloc int[1];
                if (o is B bb)
                    s[0] = bb.N;
                Console.WriteLine(s[0]);
            }
        }
        """);

    [Fact]
    public Task RefStructsAndScopedInTypeTests() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        public ref struct R
        {
            public B Bb;
            public Span<int> S;
            public bool T => Bb is X;
        }

        static class P
        {
            static void Main()
            {
                var r = new R { Bb = new X(), S = [1] };
                Console.WriteLine(r.T);
                Console.WriteLine(r is { Bb: X { N: 1 } });
                static bool G<T>(T t)
                    where T : allows ref struct => typeof(T).IsValueType;
                Console.WriteLine(G(r));
            }
        }
        """);

    [Fact]
    public Task AllowsRefStruct() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        public interface II
        {
            int V();
        }

        public ref struct R : II
        {
            public int V() => 3;
        }

        static class P
        {
            static int F<T>(T t)
                where T : II, allows ref struct => t.V();
            static void Main()
            {
                Console.WriteLine(F(new R()));
                object o = new X();
                Console.WriteLine(o is B);
            }
        }
        """);

    [Fact]
    public Task ParenthesizedAndPattern() => Runs("""
        public class B { }

        public partial class X : object, B { }

        public class Y : X { }

        public partial class Z : object, X { }

        static class P
        {
            static void Main()
            {
                foreach (object o in new object[] { new Z(), new X(), new Y(), new B() })
                {
                    switch (o)
                    {
                        case (X and Z) and { }:
                            Console.WriteLine("X and Z");
                            break;
                        case B and (X and not Y):
                            Console.WriteLine("X");
                            break;
                        default:
                            Console.WriteLine("other");
                            break;
                    }

                    Console.WriteLine(o is ((X and Z) and { }) and not null);
                    Console.WriteLine(o switch { (X and Y) and { } => 1, not ((X and Z) and { }) => 2, _ => 3 });
                }
            }
        }
        """);

    [Fact]
    public Task ImpossibleTypeTest() => Reports("CS0184", """
        public class B { }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x is string);
            }
        }
        """);
}
