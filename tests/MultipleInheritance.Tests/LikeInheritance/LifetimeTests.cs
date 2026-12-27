using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Memory, threads and the lifetime of objects.</summary>
public sealed class LifetimeTests : LikeInheritanceTests
{
    [Fact]
    public Task UnsafeCodeAndFixedBuffers() => Runs("""
        public unsafe class B
        {
            public int* Pt;
            public void Set(int* p) => *p = 5;
            public delegate*<int, int> Fp;
            public int Call(delegate*<int, int> f, int x) => f(x);
            public nint H = 3;
            public void*[] V = new void*[1];
        }

        public unsafe struct Fx
        {
            public fixed int Buf[4];
        }

        public partial class X : object, B { }

        static unsafe class P
        {
            static int Dbl(int x) => x * 2;
            static void Main()
            {
                var x = new X();
                int k = 0;
                x.Set(&k);
                x.Pt = &k;
                Console.WriteLine(*x.Pt);
                x.Fp = &Dbl;
                Console.WriteLine(x.Fp(4) + x.Call(&Dbl, 5));
                Console.WriteLine(x.H + 1);
            }
        }
        """);

    [Fact]
    public Task PinnableTypesAndLocks() => Runs("""
        public class B
        {
            int[] _a = [7];
            public ref int GetPinnableReference() => ref _a[0];
        }

        public partial class X : object, B { }

        static unsafe class P
        {
            static void Main()
            {
                var x = new X();
                fixed (int* p = x)
                    Console.WriteLine(*p);
                lock (x)
                    Console.WriteLine("l");
            }
        }
        """);

    [Fact]
    public Task ThreadStaticVolatileAndReadonlyFields() => Runs("""
        public class B
        {
            public readonly int Ro = 4;
            public volatile bool V;
            [ThreadStatic]
            public static int Ts;
            public const string? Nc = null;
            public const double Pi = 3.14;
            public static readonly int[] Ra = [1];
            public const ConsoleColor Cc = ConsoleColor.Red;
            public const decimal De = 1.5m;
        }

        public partial class X : object, B
        {
            public B Me() => this;
        }

        static class P
        {
            static void F(string? s = X.Nc, double d = X.Pi, ConsoleColor c = X.Cc, decimal e = X.De) => Console.WriteLine($"{s}{d}{c}{e}");
            [Obsolete("x" + nameof(X.Pi))]
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.Ro);
                x.V = true;
                Console.WriteLine(x.V);
                X.Ts = 4;
                Console.WriteLine(X.Ts + X.Ra[0]);
                F();
                Console.WriteLine(x.Me().Ro);
            }
        }
        """);

    [Fact]
    public Task Concurrency() => Runs("""
        public class B
        {
            public int N;
        }

        public partial class X : object, B
        {
            public int Id;
        }

        static class P
        {
            static void Main()
            {
                int bad = 0;
                Parallel.For(0, 20000, i =>
                {
                    var x = new X { Id = i, N = i };
                    B b = x;
                    if (b is not X { Id: var q } || q != i || ((X)b).N != i)
                        Interlocked.Increment(ref bad);
                });
                Console.WriteLine(bad);
            }
        }
        """);

    [Fact]
    public Task Base_KeepsTheObjectAlive() => Runs("""
        public class B
        {
            public int N;
        }

        public partial class X : object, B
        {
            public string S = "alive";
        }

        static class P
        {
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            static B Mk() => new X();
            static void Main()
            {
                B b = Mk();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Console.WriteLine((b as X)?.S ?? "lost");
            }
        }
        """);

    [Fact]
    public Task FinalizerAndDispose() => Runs("""
        public class B
        {
            public static int Fin;
            ~B() => Interlocked.Increment(ref Fin);
        }

        public partial class X : object, B { }

        static class P
        {
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            static void Mk()
            {
                for (int i = 0; i < 3; i++)
                    new X();
            }

            static void Main()
            {
                Mk();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Console.WriteLine(B.Fin);
            }
        }
        """);

    [Fact]
    public Task WeakReferencesAndHandles() => Runs("""
        public class B
        {
            public int N = 2;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                var w = new WeakReference<B>(x);
                w.TryGetTarget(out var b);
                Console.WriteLine(b is X);
                var cwt = new System.Runtime.CompilerServices.ConditionalWeakTable<B, string>();
                cwt.Add(x, "v");
                Console.WriteLine(cwt.TryGetValue(x, out var v) + v);
                GC.KeepAlive(x);
            }
        }
        """);
}
