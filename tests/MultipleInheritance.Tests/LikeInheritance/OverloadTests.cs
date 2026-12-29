using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>
/// Overloads that a base and its own base class share. C# looks in the most derived class first, and only goes on to its
/// base class if no overload there takes the arguments. An override counts for the class that first declared the member.
/// </summary>
public sealed class OverloadTests : LikeInheritanceTests
{
    [Fact]
    public Task TheMoreDerivedClassComesFirst() => Runs("""
        public class R
        {
            public string F(int a) => "R.F(int)";
            public string H() => "R.H()";
            public string J(string s) => "R.J(string)";
            public string M(int a, int b) => "R.M(int, int)";
            public string O(in int a) => "R.O(in)";
            public string Q<T>(T t) => "R.Q<T>";
            public static string K(int a) => "R.K(int)";
            protected string P(int a) => "R.P(int)";
            internal string I(int a) => "R.I(int)";
        }

        public class B : R
        {
            public string F(object a) => "B.F(object)";
            public string H(int a = 1) => "B.H(optional)";
            public string J(object s) => "B.J(object)";
            public string M(params int[] a) => "B.M(params)";
            public string O(int a) => "B.O(value)";
            public string Q(object t) => "B.Q(object)";
            public static string K(object a) => "B.K(object)";
            protected string P(object a) => "B.P(object)";
            internal string I(long a) => "B.I(long)";
        }

        public partial class X : object, B
        {
            public string Protected() => P(1) + base.P(1) + this.P("s");
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                B b = x;
                R r = b;
                int i = 1;
                Console.WriteLine(x.F(1) + x.F("s") + x.H() + x.H(2) + x.J("s") + x.J(1) + x.M(1, 2) + x.M(1));
                Console.WriteLine(x.O(1) + x.O(in i) + x.Q(1) + x.Q("s") + x.Q<int>(1) + X.K(1) + X.K("s") + x.Protected() + x.I(1));
                Console.WriteLine(b.F(1) + r.F(1) + r.H() + r.J("s") + r.Q(1));
                Func<string, string> f = x.J;
                Console.WriteLine(f("s"));
            }
        }
        """);

    [Fact]
    public Task OverloadsWithOtherReturnTypes() => Runs("""
        public class R
        {
            public int[] Get() => [4, 5];
            public virtual int Count(int a) => a;
            public virtual void Add(string s) => Console.WriteLine("R.Add " + s);
            protected virtual int Size(int a) => a;
        }

        public class B : R
        {
            public Task<int> Get(List<int>? a = null, int b = 0) => Task.FromResult(b);
            public string Count(object a) => "count " + a;
            public bool Add(object s) => s is null;
            protected string Size(object a) => "size " + a;
            public int Sizes() => base.Size(3) + ((R)this).Count(4);
        }

        public partial class X : object, B
        {
            public string Protected() => Size(5) + base.Size(6);
        }

        public class Y : X
        {
            public override int Count(int a) => a + 100;
            public override void Add(string s) => Console.WriteLine("Y.Add " + s);
        }

        static class P
        {
            static void Main()
            {
                foreach (X x in new[] { new X(), new Y() })
                {
                    Console.WriteLine(x.Get().Result + x.Get(null, 3).Result + x.Count(1) + x.Add("s") + x.Protected() + x.Sizes());
                    R r = (B)x;
                    Console.WriteLine(r.Get().Length + r.Count(1));
                    r.Add("t");
                }
            }
        }
        """);

    [Fact]
    public Task HiddenVirtualMembers() => Runs("""
        public class R0
        {
            public virtual string F(int a) => "R0.F" + a;
            public virtual string G(int a) => "R0.G" + a;
            public virtual string H(int a) => "R0.H" + a;
            public virtual string this[int i] { get => "R0[" + i; set => Console.WriteLine("R0 set " + i + value); }
        }

        public class R : R0
        {
            public override string G(int a) => "R.G>" + base.G(a);
        }

        public class B : R
        {
            public string F(object a) => "B.F(object)";
            public string G(object a) => "B.G(object)";
            public string H(object a) => "B.H(object)";
            public override string H(int a) => "B.H>" + a;
            public string this[object i] { get => "B[object"; set => Console.WriteLine("B set " + i + value); }
            public virtual void Other() => Console.WriteLine("B.Other");
            public string Run() => ((R0)this).F(1) + ((R0)this).G(1) + ((R0)this).H(1) + ((R0)this)[1];
        }

        public partial class X : object, B { }

        public class Y : X
        {
            public override void Other() => Console.WriteLine("Y.Other");
        }

        public class Z : Y
        {
            public override string F(int a) => "Z.F>" + base.F("s");
            public override string G(int a) => "Z.G>" + base.G(a);
            public override string H(int a) => "Z.H>" + base.H(a);
            public override string this[int i] { get => "Z[" + base[i]; set => base[i] = value + "z"; }
        }

        static class P
        {
            static void Main()
            {
                foreach (X x in new X[] { new X(), new Y(), new Z() })
                {
                    B b = x;
                    R0 r = b;
                    Console.WriteLine(x.F(1) + x.G(1) + x.H(1) + x[1] + x["s"] + x.Run());
                    Console.WriteLine(r.F(1) + r.G(1) + r.H(1) + r[1]);
                    r[2] = "v";
                    x[2] = "w";
                    b.Other();
                }
            }
        }
        """);

    [Fact]
    public Task OverridesInTheClassItself() => Runs("""
        public class R
        {
            public virtual string F(int a) => "R.F" + a;
            public virtual string G(int a) => "R.G" + a;
            public virtual int N(int a) => a;
        }

        public class B : R
        {
            public string F(object a) => "B.F(object)";
            public virtual string G(long a) => "B.G(long)";
            public string N(object a) => "B.N(object)";
            public string Run() => ((R)this).F(1) + ((R)this).G(1) + G(1) + ((R)this).N(5);
        }

        public partial class X : object, B
        {
            public override string F(int a) => "X.F>" + base.F(a) + base.F("s");
            public override string G(int a) => "X.G>" + base.G(a);
            public override string G(long a) => "X.G(long)>" + base.G(a);
            public override int N(int a) => a + 1;
        }

        public class Y : X
        {
            public override string F(int a) => "Y.F>" + base.F(a);
        }

        static class P
        {
            static void Main()
            {
                foreach (X x in new[] { new X(), new Y() })
                {
                    B b = x;
                    R r = b;
                    Console.WriteLine(x.F(1) + x.F("s") + x.G(1L) + x.N(1) + x.Run());
                    Console.WriteLine(b.F(1) + b.G(1) + r.F(1) + r.G(1) + r.N(1));
                }
            }
        }
        """);

    [Fact]
    public Task OverloadsOfTheClassItselfComeBeforeThoseOfItsBase() => Runs("""
        public class B
        {
            public string F(int a) => "B.F(int)";
            public string F(string a) => "B.F(string)";
            public virtual string G(int a) => "B.G(int)";
            public virtual int N(int a) => a;
            public string this[int i] => "B[int]";
            public string Run() => G(1) + N(1);
        }

        public partial class X : object, B
        {
            public string F(object a) => "X.F(object)" + base.F(1);
            public string F(long a) => "X.F(long)";
            public string G(object a) => "X.G(object)" + base.G(2);
            public string N(object a) => "X.N(object)" + base.N(3);
            public string this[object i] => "X[object]" + base[1];
        }

        public class Y : X
        {
            public override string G(int a) => "Y.G>" + base.G(a);
            public override int N(int a) => a + 10;
        }

        static class P
        {
            static void Main()
            {
                foreach (X x in new[] { new X(), new Y() })
                {
                    B b = x;
                    Console.WriteLine(x.F(1) + x.F("s") + x.F('c') + x.F(2.5) + x.G(1) + x.N(1) + x[1] + x["s"] + x.Run());
                    Console.WriteLine(b.F(1) + b.G(1) + b.N(1) + b[1]);
                }
            }
        }
        """);

    [Fact]
    public Task OverloadsInGenericClasses() => Runs("""
        public class R<T>
        {
            public virtual string F(T a) => "R.F(T)";
            public virtual string F(T a, List<T> b) => "R.F(T, List<T>)";
            public virtual string G<U>(U a, T b) where U : struct => typeof(U).Name + typeof(T).Name;
            protected virtual int P(T a) => 1;
        }

        public class B<T, V> : R<V>
        {
            public string F(object? a) => "B.F(object)";
            public string F(object? a, object? b) => "B.F(object, object)";
            public string G(object? a, object? b) => "B.G(object, object)";
            protected string P(object? a) => "B.P(object)";
            public virtual string Other(T a) => "B.Other";
            public string Run(V v) => ((R<V>)this).F(v) + ((R<V>)this).F(v, []) + ((R<V>)this).G(1, v) + base.P(v);
        }

        public partial class X<T> : object, B<int, T>
        {
            public string Protected(T t) => P(t);
        }

        public class Y : X<string>
        {
            public override string Other(int a) => "Y.Other";
            public override string F(string a, List<string> b) => "Y.F" + a;
        }

        static class P
        {
            static void Main()
            {
                foreach (X<string> x in new[] { new X<string>(), new Y() })
                {
                    Console.WriteLine(x.F("s") + x.F("s", []) + x.G(1, "s") + x.G<int>(1, "s") + x.Protected("s") + x.Run("v") + x.Other(1));
                    R<string> r = (B<int, string>)x;
                    Console.WriteLine(r.F("s") + r.F("s", []) + r.G(2.5, "s"));
                }
            }
        }
        """);

    [Fact]
    public Task PriorityOfTheBase() => Runs("""
        public class R
        {
            [System.Runtime.CompilerServices.OverloadResolutionPriority(1)] public string F(object a) => "R.F(object)";
            public string F(int a) => "R.F(int)";
            [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)] public virtual string G(int a) => "R.G(int)";
            public virtual string G(object a) => "R.G(object)";
        }

        public class B : R
        {
            public string F(long a) => "B.F(long)";
        }

        public partial class X : object, B { }
        public partial class Z : object, R { public override string G(int a) => "Z.G(int)"; }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().F(1) + new X().F("s") + new X().G(1) + new Z().F(1) + new Z().G("s"));
            }
        }
        """);

    [Fact]
    public Task ReturnTypesThatOverridesNarrow() => Runs("""
        public class R
        {
            public virtual object Copy(int a) => "R";
        }

        public class B : R
        {
            public override string Copy(int a) => "B";
            public List<int> Copy(object a) => [1, 2];
        }

        public partial class X : object, B { }
        public class Y : X { public override string Copy(int a) => "Y"; }

        static class P
        {
            static void Main()
            {
                var y = new Y();
                R r = (B)y;
                Console.WriteLine($"{new X().Copy(1).Count} {y.Copy(1).Count} {y.Copy("s").Count} {r.Copy(1)} {((R)(B)new X()).Copy(1)}");
            }
        }
        """);

    [Fact]
    public Task BaseThatHasSeveralBasesItself() => Runs("""
        public class R
        {
            public virtual string F(int a) => "R.F(int)";
            public virtual int N(int a) => a;
        }

        public class C : R
        {
            public string F(object a) => "C.F(object)";
            public string N(object a) => "C.N(object)";
            public virtual string Other() => "C.Other";
            public string Run() => ((R)this).F(1) + ((R)this).N(2);
        }

        public partial class B : object, C
        {
            public string F(long a) => "B.F(long)";
        }

        public partial class X : object, B { }

        public class Y : X
        {
            public override string Other() => "Y.Other";
            public override int N(int a) => a + 10;
        }

        static class P
        {
            static void Main()
            {
                foreach (X x in new[] { new X(), new Y() })
                {
                    B b = x;
                    C c = b;
                    R r = c;
                    Console.WriteLine(x.F(1) + x.F("s") + x.N(1) + x.N("s") + x.Run() + x.Other());
                    Console.WriteLine(b.F(1) + b.N(1) + c.F(1) + r.F(1) + r.N(1));
                }
            }
        }
        """);

    [Fact]
    public Task OverrideInAnEmbeddedClass_BeforeAMethodOfItsBase() => Runs("""
        public class A
        {
            public int M() => 1;
        }

        public class B : A
        {
            public virtual string M(params string[] a) => "B";
        }

        public partial class X : object, B
        {
            public override string M(params string[] a) => "X";
        }

        public partial class Z : object, X { }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().M());
                Console.WriteLine(new Z().M());
                Console.WriteLine(new Z().M("a"));
            }
        }
        """);
}
