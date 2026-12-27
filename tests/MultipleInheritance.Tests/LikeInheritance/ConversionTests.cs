using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Conversions, common types, overloads and null.</summary>
public sealed class ConversionTests : LikeInheritanceTests
{
    [Fact]
    public Task NullConditionalAssignment() => Runs("""
        public class B
        {
            public int N { get; set; }

            public int F;
            public event Action? E;
            public B? Next;
            public void Fire() => E?.Invoke();
            public int this[int i] { get => N; set => N = value + i; }
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                X? x = new X();
                X? n = null;
                x?.N = 3;
                n?.N = 4;
                x?.F += 2;
                x?.E += () => Console.WriteLine("e");
                x?.Fire();
                x?[2] = 5;
                x?.Next = new B { N = 9 };
                Console.WriteLine($"{x?.N} {x?.F} {n?.N} {x?.Next?.N}");
                x!.Next!.N++;
                (x.N, x.F) = (x.F, x.N);
                Console.WriteLine($"{x.N} {x.F} {x.Next.N}");
            }
        }
        """);

    [Fact]
    public Task NullCoalescingAssignment() => Runs("""
        public class B
        {
            public string? S { get; set; }

            public int? I;
            public List<int> L { get; } = new();
            public Dictionary<string, int> M { get; } = new();
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X
                {
                    L =
                    {
                        1,
                        2
                    },
                    M =
                    {
                        ["a"] = 1,
                        ["b"] = 2
                    }
                };
                x.S ??= "s";
                x.I ??= 7;
                x.S += "t";
                x.M["a"] += 4;
                Console.WriteLine($"{x.S}{x.I}{x.L.Count}{x.M["a"]}");
                Console.WriteLine(x.S.Length);
            }
        }
        """);

    [Fact]
    public Task OverloadResolutionPriority() => Runs("""
        public class B
        {
            [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
            public string M(long x) => "long";
            public string M(int x) => "int";
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.M(1));
            }
        }
        """);

    [Fact]
    public Task NullableAttributes() => Reports("CS8602 CS8625", """
        public class B
        {
            public string? S { get; set; }

            [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(S))]
            public void Init() => S = "s";
            [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(S))]
            public bool Has => S != null;

            public bool Try([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? s)
            {
                s = S;
                return s != null;
            }

            [System.Diagnostics.CodeAnalysis.DoesNotReturn]
            public void Fail() => throw new Exception();
            [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(x))]
            public string? Id(string? x) => x;
            [System.Diagnostics.CodeAnalysis.AllowNull]
            public string W { get => field ?? "w"; set; }

            [System.Diagnostics.CodeAnalysis.DisallowNull]
            public string? Z { get; set; }

            [System.Diagnostics.CodeAnalysis.MaybeNull]
            public string Mb => "mb";
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                if (x.Has)
                    Console.WriteLine(x.S.Length);
                x.Init();
                Console.WriteLine(x.S.Length);
                if (x.Try(out var s))
                    Console.WriteLine(s.Length);
                Console.WriteLine(x.Id("a").Length);
                x.W = null;
                Console.WriteLine(x.W.Length);
                x.Z = null;
                x.Init();
                Console.WriteLine(x.Mb.Length == 0);
            }

            static int Q(X x, bool b)
            {
                if (b)
                    return 1;
                x.Fail();
                return x.S.Length;
            }
        }
        """);

    [Fact]
    public Task NullableGenerics() => Reports("CS8602 CS8625", """
        public class B<T>
        {
            public T? D => default;
            public T V { get; set; } = default!;

            public List<T?> L = new();
            public U? G<U>(U? u)
                where U : class => u;
            public U? H<U>(U? u)
                where U : struct => u;
            public T Req(T t) => t;
        }

        public partial class X : object, B<string> { }

        public partial class Y<T> : object, B<T> where T : notnull { }

        public partial class Z : object, B<string?> { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.D?.Length);
                x.V = null;
                x.L.Add(null);
                Console.WriteLine(x.L.Count);
                Console.WriteLine(x.G("q")!.Length);
                Console.WriteLine(x.H<int>(3));
                x.Req(null);
                var y = new Y<int>();
                Console.WriteLine(y.D + y.Req(4));
                Z z = Make();
                Console.WriteLine(z.V.Length == 0);
            }

            static Z Make() => new Z { V = "" };
        }
        """);

    [Fact]
    public Task NullTests() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                X? n = null;
                B? b = n;
                Console.WriteLine(b == null);
                Console.WriteLine(n is B);
                Console.WriteLine((X? )b == null);
                Console.WriteLine(((object? )n)is null);
                Console.WriteLine(n as B == null);
                B? c = (B? )n;
                Console.WriteLine(c?.N.ToString() ?? "nil");
                X x = new();
                B d = x;
                Console.WriteLine(d != null);
                Console.WriteLine(d is not null and X);
                Console.WriteLine(n?.N == null);
                try
                {
                    Console.WriteLine(n!.N);
                }
                catch (NullReferenceException)
                {
                    Console.WriteLine("nre");
                }

                B[] arr = [x, null!];
                Console.WriteLine(arr[1] is X);
                Console.WriteLine(arr[0] is X { N: 1 });
                var q = n ?? x;
                Console.WriteLine(q.N);
                B r = n ?? new B { N = 4 };
                Console.WriteLine(r.N);
            }
        }
        """);

    [Fact]
    public Task OverloadsForBaseAndDerived() => Runs("""
        public class B { }

        public class C : B { }

        public partial class X : object, C { }

        static class P
        {
            static string F(object o) => "obj";
            static string F(B b) => "b";
            static string F(C c) => "c";
            static string G(object o) => "obj";
            static string G(X x) => "x";
            static string H(B b) => "b";
            static string I(params object[] o) => "p" + o.Length;
            static string J<T>(T t) => typeof(T).Name;
            static string J(B b) => "b";
            static string K(in B b) => "in";
            static void Main()
            {
                var x = new X();
                Console.WriteLine(F(x) + G(x) + H(x) + I(x, x) + I(x) + J(x) + J((B)x) + K(x));
                Console.WriteLine(F(null!));
            }
        }
        """);

    [Fact]
    public Task CommonTypes() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static T Pick<T>(T a, T b) => a;
            static void Main()
            {
                bool k = DateTime.Now.Year > 1;
                X x = new();
                B b = new();
                X? n = null;
                var c1 = k ? x : b;
                Console.WriteLine(c1.N);
                var c2 = k ? b : x;
                Console.WriteLine(c2.N);
                var c3 = 1 switch
                {
                    1 => x,
                    _ => b
                };
                Console.WriteLine(c3.N);
                var c4 = new[]
                {
                    x,
                    b
                };
                Console.WriteLine(c4.GetType().Name);
                var c5 = n ?? b;
                Console.WriteLine(c5.N);
                var c6 = Pick(x, b);
                Console.WriteLine(c6 is X);
                Func<int, B> f = i =>
                {
                    if (i == 1)
                        return x;
                    return b;
                };
                Console.WriteLine(f(1) is X);
                var f2 = (int i) =>
                {
                    if (i == 1)
                        return x;
                    return b;
                };
                Console.WriteLine(f2(1) is X);
                var l = new List<B> { x, b };
                Console.WriteLine(l.Count);
                b = x;
                Console.WriteLine(b is X);
                foreach (var q in new[]
                {
                    b,
                    x
                }

                )
                    Console.WriteLine(q.N);
            }
        }
        """);

    [Fact]
    public Task CommonTypeOfConditional() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                bool k = DateTime.Now.Year > 1;
                X x = new();
                B b = new();
                var c1 = k ? x : b;
                Console.WriteLine(c1.N);
            }
        }
        """);

    [Fact]
    public Task CommonTypeOfArray() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                X x = new();
                B b = new();
                var c4 = new[]
                {
                    x,
                    b
                };
                Console.WriteLine(c4.GetType().Name);
            }
        }
        """);

    [Fact]
    public Task CommonTypeOfInferredTypeArgument() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static T Pick<T>(T a, T b) => a;
            static void Main()
            {
                X x = new();
                B b = new();
                var c6 = Pick(x, b);
                Console.WriteLine(c6.N);
            }
        }
        """);

    [Fact]
    public Task CommonTypeOfSwitchExpression() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                X x = new();
                B b = new();
                var c3 = 1 switch
                {
                    1 => x,
                    _ => b
                };
                Console.WriteLine(c3.N);
            }
        }
        """);

    [Fact]
    public Task CommonTypeOfLambda() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                X x = new();
                B b = new();
                var f2 = (int i) =>
                {
                    if (i == 1)
                        return x;
                    return b;
                };
                Console.WriteLine(f2(1).N);
            }
        }
        """);

    [Fact]
    public Task ExplicitDowncastsAndOverloads() => Reports("CS1718", """
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static string F(X x) => "x";
            static string F(object o) => "o";
            static string G(X x) => "x";
            static string G(B o) => "b";
            static string H(IEnumerable<X> x) => "xs";
            static string H(object b) => "o";
            static void Main()
            {
                B b = new();
                Console.WriteLine(F(b));
                Console.WriteLine(G(b));
                Console.WriteLine(H(new[] { b }));
                Console.WriteLine(b == (object)b);
                var x = new X();
                Console.WriteLine(x == b);
                Console.WriteLine(b != x);
                Console.WriteLine(x.Equals(b));
            }
        }
        """);

    [Fact]
    public Task MemberNotNull() => Runs("""
        public class B
        {
            public string? N;
            public string? M { get; set; }

            [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(N))]
            public void Init() => N = "n";
            [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(M))]
            public bool Has()
            {
                M = "m";
                return true;
            }
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.Init();
                Console.WriteLine(x.N.Length);
                if (x.Has())
                    Console.WriteLine(x.M.Length);
            }
        }
        """);

    [Fact]
    public Task ImplicitDowncast_IsAnError() => Reports("CS0266 CS1503", """
        public class B
        {
            public int V = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static X R(B b) => b;
            static void T(X x) { }

            static void Main()
            {
                B b = new X();
                X x = b;
                T(b);
                x = b;
            }
        }
        """);
}
