using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Other features of the language.</summary>
public sealed class LanguageTests : LikeInheritanceTests
{
    [Fact]
    public Task RefMembers() => Runs("""
        public class B
        {
            int _n = 1;
            int[] _a = [1, 2, 3];
            public ref int R => ref _n;
            public ref readonly int RR => ref _n;

            public ref int M(int i) => ref _a[i];
            public ref int this[int i] => ref _a[i];
            public Span<int> S() => _a;
            public void Scoped(scoped ref int x, scoped Span<int> y) => x += y.Length;
            public void In(in int x, ref readonly int y, out int z) => z = x + y;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.R = 5;
                ref int r = ref x.R;
                r++;
                x.M(0) = 9;
                x[1] = 8;
                ref readonly int q = ref x.RR;
                Console.WriteLine($"{q} {x.M(0)} {x[1]} {x.S()[2]}");
                int k = 1;
                x.Scoped(ref k, x.S());
                x.In(k, in k, out var z);
                Console.WriteLine(z);
                Span<int> s = stackalloc int[2];
                x.Scoped(ref k, s);
                Console.WriteLine(k);
                foreach (ref int e in x.S())
                    e = 0;
                Console.WriteLine(x[2]);
            }
        }
        """);

    [Fact]
    public Task EventsWithAccessorsAndCustomDelegates() => Runs("""
        public delegate void H<in T>(object s, T e);

        public class B
        {
            public event EventHandler<int>? A;
            public event H<string>? C;
            public virtual event EventHandler? V;
            EventHandler? _x;
            public event EventHandler X1 { add => _x += value; remove => _x -= value; }

            public void Go()
            {
                A?.Invoke(this, 1);
                C?.Invoke(this, "c");
                V?.Invoke(this, EventArgs.Empty);
                _x?.Invoke(null, EventArgs.Empty);
            }
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.A += On;
                x.C += (s, e) => Console.WriteLine(e + (s is X));
                x.V += (s, e) => Console.WriteLine("v");
                x.X1 += (s, e) => Console.WriteLine("x");
                x.Go();
                x.A -= On;
                x.Go();
            }

            static void On(object? s, int e) => Console.WriteLine("on" + e + (s is B));
        }
        """);

    [Fact]
    public Task ExpressionTreesAndLinq() => Runs("""
        public class B
        {
            public int N { get; set; } = 3;

            public string S = "s";
            public int M(int x) => x + N;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var l = new[]
                {
                    new X { N = 1 },
                    new X { N = 2 }
                };
                Console.WriteLine((
                    from x in l
                    where x.N > 1
                    orderby x.S
                    select new { x.N, x.S }).Single());
                var q = l.AsQueryable().Where(x => x.N == 2 && x.S == "s").Select(x => x.M(1));
                Console.WriteLine(q.Single());
                System.Linq.Expressions.Expression<Func<X, int>> e = x => x.N;
                Console.WriteLine(e.Compile()(l[0]));
                System.Linq.Expressions.Expression<Func<X>> n = () => new X { N = 5, S = "z" };
                Console.WriteLine(n.Compile()().S);
                Console.WriteLine(l.GroupBy(x => x.S).Count() + l.MaxBy(x => x.N)!.N);
            }
        }
        """);

    [Fact]
    public Task AwaitableMethodsThatTakeTheBase() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static async Task<B> F(B b)
            {
                await Task.Yield();
                return b;
            }

            static async IAsyncEnumerable<B> G()
            {
                yield return new X();
                await Task.Yield();
                yield return new B();
            }

            static async Task Main()
            {
                var x = new X();
                var r = await F(x);
                Console.WriteLine(r is X);
                int c = 0;
                await foreach (var i in G())
                    if (i is X)
                        c++;
                Console.WriteLine(c);
                Task<B> t = Task.Run<B>(() => new X());
                Console.WriteLine((await t)is X { N: 1 });
                B lz = new Lazy<B>(() => new X()).Value;
                Console.WriteLine(lz is X);
            }
        }
        """);

    [Fact]
    public Task SenderOfAnEvent() => Runs("""
        public class B
        {
            public event EventHandler? Ch;
            public void Go() => Ch?.Invoke(this, EventArgs.Empty);
        }

        public partial class X : object, B
        {
            public string Nm = "nm";
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.Ch += (s, e) => Console.WriteLine(((X)s!).Nm + (s as X)?.Nm + (s is X { Nm: "nm" }));
                x.Go();
            }
        }
        """);

    [Fact]
    public Task CollectionExpressionArguments() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                List<B> l = [with (capacity: 10), new X(), new B()];
                Console.WriteLine(l.Count(q => q is X));
            }
        }
        """);

    [Fact]
    public Task GotoAndLoops() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static int F(object o, int k)
            {
                int r = 0;
                top:
                    switch (o)
                    {
                        case X { N: 1 } x when k > 5:
                            k--;
                            x.N = 2;
                            goto top;
                        case B { N: var n }when n > 1:
                            r += n;
                            break;
                        case B:
                            r = -1;
                            break;
                        default:
                            goto case null;
                        case null:
                            r = 99;
                            break;
                    }

                do
                {
                    if (o is not B b)
                        break;
                    r += b.N;
                    if (r > 20)
                        return r;
                    k--;
                }
                while (k > 0);
                for (B? z = o as B; z is { N: < 3 }; z = null)
                    r += 100;
                return r;
            }

            static void Main()
            {
                Console.WriteLine(F(new X(), 7) + " " + F(new X(), 1) + " " + F("s", 1) + " " + F(new B(), 3));
            }
        }
        """);

    [Fact]
    public Task MultidimensionalArraysAndCasts() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                object a = new B[] { new X() };
                Console.WriteLine(a is B[]);
                Console.WriteLine(((B[])a)[0] is X);
                Console.WriteLine(a is object[]);
                Console.WriteLine(a is IEnumerable<B>);
                object m = new int[2, 2];
                Console.WriteLine(m is int[, ]);
                Console.WriteLine(((int[, ])m).Length);
                X[] xs = [new X()];
                object oo = xs;
                Console.WriteLine(oo is X[]);
                Console.WriteLine(oo is Array);
                Array.Sort(xs, (p, q) => 0);
                var gr = new B[1][];
                Console.WriteLine(gr.GetType().Name);
            }
        }
        """);

    [Fact]
    public Task DeconstructionIndexesAndRanges() => Runs("""
        public class D
        {
            public void Deconstruct(out int a, out string b)
            {
                a = 1;
                b = "b";
            }

            public int Length => 5;

            public int this[int i] => i * 2;
            public string Slice(int s, int l) => $"{s}+{l}";
        }

        public class D2
        {
            public int Count => 4;

            public string this[Index i] => "idx" + i;
            public string this[Range r] => "rng" + r;
        }

        public partial class X : object, D { }

        public partial class Y : object, D2 { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                var(a, b) = x;
                Console.WriteLine(a + b + x[^1] + x[1..3]);
                Console.WriteLine(x is (1, "b"));
                Console.WriteLine(x is [0, .., 8]);
                Console.WriteLine(x is [_, ..var s, _ ] ? s : "no");
                var y = new Y();
                Console.WriteLine(y[^2] + y[1..^1]);
            }
        }
        """);

    [Fact]
    public Task PartialMembersAndFieldKeyword() => Runs("""
        public class B
        {
            public virtual int P { get; set; } = 2;

            public virtual string M(string s) => s;
        }

        public partial class X : object, B
        {
            public override int P { get => field + 1; set; }
            public partial int Q { get; }
            public partial int Q => 4;

            public override string M(string s)
            {
                return field2 + base.M(s);
            }

            string field2 = "f";
        }

        static class P
        {
            static void Main()
            {
                B b = new X();
                b.P = 5;
                Console.WriteLine(b.P + b.M("m") + ((X)b).Q);
            }
        }
        """);
}
