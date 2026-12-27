using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>How a type and its base are created.</summary>
public sealed class ConstructionTests : LikeInheritanceTests
{
    [Fact]
    public Task ThisInConstructor() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public static class H
        {
            public static bool IsX(B b) => b is X;
            public static int Own(B b) => ((X)b).Own;
        }

        public partial class X : object, B
        {
            public int Own = 7;
            public X()
            {
                B b = this;
                Console.WriteLine(H.IsX(b));
                Console.WriteLine(b is X);
                Console.WriteLine(H.Own(this));
                object o = this;
                Console.WriteLine(o is B { N: 1 });
            }
        }

        public partial class Y : object, B
        {
            public int Own = 7;
            public Y(int k)
            {
                if (k > 0)
                {
                    B b = this;
                    Console.WriteLine(b is Y);
                    return;
                }

                Console.WriteLine(((Y)(B)this).Own);
            }
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(H.IsX(x));
                new Y(1);
                new Y(0);
            }
        }
        """);

    [Fact]
    public Task Constructor_PassesThisToRegistryAndEvent() => Runs("""
        public class B
        {
            public event Action<B>? E;
            public void Fire() => E?.Invoke(this);
            public virtual void Init() { }

            public B Self => this;
        }

        public partial class X : object, B
        {
            public string S = "s";
            public X()
            {
                E += b => Console.WriteLine((b as X)?.S ?? "lost");
                Fire();
                Self.Init();
            }

            public override void Init()
            {
                Console.WriteLine(Self is X);
            }
        }

        public class D : X
        {
            public D()
            {
                Console.WriteLine(Self is D);
                Fire();
            }
        }

        static class P
        {
            static void Main()
            {
                new X();
                new D();
            }
        }
        """);

    [Fact]
    public Task ThrowingConstructorAndFactory() => Runs("""
        public class B
        {
            public static B? Last;
            public B() => Last = this;
            public int N = 3;
        }

        public partial class X : object, B
        {
            public X(bool t)
            {
                if (t)
                    throw new Exception("no");
            }
        }

        static class P
        {
            static void Main()
            {
                try
                {
                    new X(true);
                }
                catch (Exception e)
                {
                    Console.WriteLine(e.Message);
                }

                var x = new X(false);
                Console.WriteLine((B.Last as X) == x);
            }
        }
        """);

    [Fact]
    public Task ChainedAndStaticConstructors() => Runs("""
        public class B
        {
            public int N;
        }

        public partial class X : object, B
        {
            static X() => Console.WriteLine("static");
            public string L = "";
            public X() : this(5)
            {
                L += "a";
                Console.WriteLine(((B)this) is X);
            }

            public X(int n)
            {
                N = n;
                L += "b";
            }
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.L + x.N);
            }
        }
        """);

    [Fact]
    public Task PrimaryConstructorCapture() => Reports("CS9124", """
        public class B
        {
            public int N = 1;
        }

        public partial class X(int k, string s) : object, B
        {
            public int K = k;
            public string S() => s + k + N;
            public int Z { get; } = k * 2;
        }

        static class P
        {
            static void Main()
            {
                var x = new X(3, "q");
                Console.WriteLine(x.K + x.S() + x.Z);
                B b = x;
                Console.WriteLine(b is X { K: 3 });
            }
        }
        """);

    [Fact]
    public Task LazyStaticsAndSingletons() => Runs("""
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B
        {
            public static readonly X I = new();
            public static B AsB = I;
            static readonly Lazy<X> L = new(() => new X());
            public static X Lz => L.Value;
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(X.AsB is X);
                Console.WriteLine((X)X.AsB == X.I);
                Console.WriteLine(X.Lz.N);
            }
        }
        """);

    [Fact]
    public Task BaseKnowsTheObjectDuringConstruction() => Runs("""
        public class B
        {
            public int V = 1;
            public event Action<B>? Ev;
            public void Raise() => Ev?.Invoke(this);
            public object Self => this;
        }

        public partial class X : object, B
        {
            public string Log = "";
            public X()
            {
                B b = this;
                Log += b is X;
                Log += ReferenceEquals((X)b, this);
                Ev += s => Log += s is X;
                Raise();
                Log += Self is X;
            }

            public X(int n) : this()
            {
                Log += Self is X x && x.V == 1;
            }
        }

        public partial class Pc(int n) : object, B
        {
            public bool Is = n > 0;
            public bool Check() => Self is Pc;
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().Log);
                Console.WriteLine(new X(3).Log);
                Console.WriteLine(new Pc(3).Check());
            }
        }
        """);
}
