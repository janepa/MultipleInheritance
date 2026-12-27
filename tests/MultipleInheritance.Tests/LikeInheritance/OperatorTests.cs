using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Operators and conversions of the base. See also <see cref="EqualityTests"/>.</summary>
public sealed class OperatorTests : LikeInheritanceTests
{
    [Fact]
    public Task CompoundAssignment() => Runs("""
        public class V
        {
            public int N;
            public void operator +=(int k)
            {
                N += k;
            }

            public void operator ++()
            {
                N += 100;
            }

            public static V operator +(V a, V b) => new V { N = a.N + b.N };
            public static bool operator true (V v) => v.N > 0;
            public static bool operator false (V v) => v.N <= 0;
            public static V operator &(V a, V b) => a.N > 0 ? b : a;
        }

        public partial class X : object, V { }

        static class P
        {
            static void Main()
            {
                var x = new X { N = 1 };
                x += 5;
                Console.WriteLine(x.N);
                x++;
                Console.WriteLine(x.N);
                V v = x + x;
                Console.WriteLine(v.N);
                if (x)
                    Console.WriteLine("true");
                Console.WriteLine((x && v) ? "and" : "no");
            }
        }
        """);

    [Fact]
    public Task StaticExtensionsAndOperators() => Runs("""
        public class B
        {
            public int N = 2;
        }

        public static class Ext
        {
            extension(B b)
            {
                public static string Static() => "st";
                public static int Sp => 4;

                public static B operator +(B a, int k) => new B { N = a.N + k };
            }
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine((x + 3).N);
                Console.WriteLine(X.Static() + X.Sp);
            }
        }
        """);

    [Fact]
    public Task CheckedUncheckedAndEnums() => Runs("""
        public enum E
        {
            A,
            B
        }

        public class B
        {
            public E K = E.B;
            public int N = int.MaxValue;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                object o = new X();
                try
                {
                    checked
                    {
                        if (o is B b)
                            b.N++;
                    }
                }
                catch (OverflowException)
                {
                    Console.WriteLine("ov");
                }

                object e = E.B;
                Console.WriteLine(e is E.B);
                Console.WriteLine(o is B { K: E.B });
                Console.WriteLine((E)e == E.B);
                Console.WriteLine((int)(E)e);
                long l = (long)(int)(object)5;
                Console.WriteLine(l);
                try
                {
                    Console.WriteLine((long)(object)5);
                }
                catch (InvalidCastException)
                {
                    Console.WriteLine("ice");
                }

                Console.WriteLine((int? )(object? )null == null);
            }
        }
        """);

    [Fact]
    public Task AllOperators() => Runs("""
        public class B
        {
            public int V = 3;
            public static B operator +(B a, B b) => new B { V = a.V + b.V };
            public static B operator +(B a, int b) => new B { V = a.V + b };
            public static B operator *(int a, B b) => new B { V = a * b.V };
            public static B operator -(B a) => new B { V = -a.V };
            public static bool operator !(B a) => a.V == 0;
            public static int operator ~(B a) => ~a.V;
            public static bool operator <(B a, B b) => a.V < b.V;
            public static bool operator>(B a, B b) => a.V > b.V;
            public static bool operator <=(B a, B b) => a.V <= b.V;
            public static bool operator >=(B a, B b) => a.V >= b.V;
            public static bool operator true (B a) => a.V != 0;
            public static bool operator false (B a) => a.V == 0;
            public static B operator <<(B a, int n) => new B { V = a.V << n };
            public static B operator >>>(B a, int n) => new B { V = a.V >>> n };
            public static string operator %(B a, string s) => s + a.V;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X { V = 4 };
                var y = new X { V = 5 };
                var b = new B { V = 6 };
                Console.WriteLine((x + y).V);
                Console.WriteLine((x + b).V);
                Console.WriteLine((b + x).V);
                Console.WriteLine((x + 1).V);
                Console.WriteLine((2 * x).V);
                Console.WriteLine((-x).V);
                Console.WriteLine(!x);
                Console.WriteLine(~x);
                Console.WriteLine(x < y);
                Console.WriteLine(x >= y);
                Console.WriteLine(x < b);
                Console.WriteLine(b <= x);
                if (x)
                    Console.WriteLine("t");
                Console.WriteLine(x ? 1 : 2);
                Console.WriteLine((x << 2).V);
                Console.WriteLine((x >>> 1).V);
                Console.WriteLine(x % "s");
                while (x)
                {
                    x.V--;
                }

                Console.WriteLine(x.V);
                Console.WriteLine(x == y);
                Console.WriteLine(new[] { x, y }.Aggregate(new B { V = 0 }, (a, c) => a + c).V);
            }
        }
        """);

    [Fact]
    public Task InstanceCompoundAssignment() => Runs("""
        public class B
        {
            public int V = 3;
            public void operator +=(int n) => V += n;
            public void operator ++() => V++;
            public void operator *=(B n) => V *= n.V;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                var same = x;
                x += 5;
                Console.WriteLine(x.V);
                x++;
                ++x;
                Console.WriteLine(x.V);
                x *= new B { V = 2 };
                x *= x;
                Console.WriteLine(x.V);
                Console.WriteLine(ReferenceEquals(x, same));
            }
        }
        """);

    [Fact]
    public Task CheckedOperators() => Runs("""
        public class B
        {
            public int V = int.MaxValue;
            public static int operator +(B a, int b) => unchecked(a.V + b);
            public static int operator checked +(B a, int b) => checked(a.V + b);
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(unchecked(x + 1));
                try
                {
                    Console.WriteLine(checked(x + 1));
                }
                catch (OverflowException)
                {
                    Console.WriteLine("ovf");
                }
            }
        }
        """);

    [Fact]
    public Task InheritedOperatorsAndNull() => Runs("""
        public class A
        {
            public int V = 1;
            public static string operator +(A? a, A? b) => (a?.V.ToString() ?? "null") + (b?.V.ToString() ?? "null");
        }

        public class B : A { }

        public partial class X : object, B { }

        public class D : X { }

        static class P
        {
            static void Main()
            {
                X? n = null;
                var x = new X();
                var d = new D();
                Console.WriteLine(x + n);
                Console.WriteLine(n + x);
                Console.WriteLine(d + x);
                Console.WriteLine(d + d);
                Console.WriteLine(x + new B());
                Console.WriteLine(new A() + x);
            }
        }
        """);

    [Fact]
    public Task OwnOperators_ComeFirst() => Runs("""
        public class B
        {
            public int V = 1;
            public static int operator +(B a, B b) => a.V + b.V;
            public static int operator -(B a, B b) => a.V - b.V;
        }

        public partial class X : object, B
        {
            public static string operator +(X a, X b) => "own";
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x + x);
                Console.WriteLine(x - x);
            }
        }
        """);

    [Fact]
    public Task NestedBases() => Runs("""
        public class A
        {
            public int V = 2;
            public static int operator *(A a, int n) => a.V * n;
            public static int operator +(A a, A b) => a.V + b.V;
        }

        public partial class M : object, A { }

        public partial class X : object, M { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                var m = new M();
                Console.WriteLine(x * 4);
                Console.WriteLine(m * 5);
                Console.WriteLine(x + x);
                Console.WriteLine(x + m);
                Console.WriteLine(m + x);
                Console.WriteLine(x + new A());
            }
        }
        """);

    [Fact]
    public Task GenericBase() => Runs("""
        public class V2<T>
            where T : System.Numerics.INumber<T>
        {
            public T N = T.One;
            public static V2<T> operator +(V2<T> a, V2<T> b) => new() { N = a.N + b.N };
            public static V2<T> operator *(V2<T> a, T k) => new() { N = a.N * k };
            public static explicit operator T(V2<T> a) => a.N;
        }

        public partial class X : object, V2<int> { }

        public partial class G<T> : object, V2<T> where T : System.Numerics.INumber<T> { }

        static class P
        {
            static void Main()
            {
                var x = new X { N = 3 };
                Console.WriteLine((x + x).N);
                Console.WriteLine((x * 7).N);
                Console.WriteLine((int)x);
                var g = new G<double> { N = 1.5 };
                Console.WriteLine((g + g).N + (g * 2.0).N + (double)g);
            }
        }
        """);

    [Fact]
    public Task ImplicitConversionsToBoolAndString() => Runs("""
        public class B
        {
            public bool Ok = true;
            public static implicit operator bool (B b) => b.Ok;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                if (x)
                    Console.WriteLine("yes");
                Console.WriteLine(x && true);
                Console.WriteLine(!x);
                Console.WriteLine(x ? 1 : 0);
            }
        }
        """);

    [Fact]
    public Task OperandsOfADerivedClass() => Runs("""
        public class B
        {
            public int V = 1;
            public static int operator +(B a, B b) => a.V * 10 + b.V;
        }

        public class B2 : B
        {
            public B2()
            {
                V = 2;
            }
        }

        public partial class X : object, B
        {
            public X()
            {
                V = 3;
            }
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                var b = new B();
                var b2 = new B2();
                Console.WriteLine(x + b2);
                Console.WriteLine(b2 + x);
                Console.WriteLine(b + x);
                Console.WriteLine(x + b);
                Console.WriteLine(x + x);
                Console.WriteLine(b2 + b);
            }
        }
        """);

    /// <summary>'x && x' needs an operator that returns an X, so at least one operand has to be a B.</summary>
    [Fact]
    public Task AndOrOfABaseWithATruthValue() => Runs("""
        public class B
        {
            public int Size = 3;
            public static B operator &(B a, B b) => new() { Size = a.Size & b.Size };
            public static B operator |(B a, B b) => new() { Size = a.Size | b.Size };
            public static bool operator true(B b) => b.Size != 0;
            public static bool operator false(B b) => b.Size == 0;
        }

        public partial class Y : object, B { }

        public partial class X : object, Y { }

        static class P
        {
            static void Main()
            {
                X x = new() { Size = 6 }, zero = new() { Size = 0 };
                B b = new();
                Console.WriteLine($"{(x & x).Size} {(x | zero).Size} {(x & b).Size} {(b | x).Size}");
                Console.WriteLine($"{(x && b).Size} {(b || x).Size} {((B)zero && x).Size} {(x ? 1 : 2)}");
            }
        }
        """);

    [Fact]
    public Task ConversionsOfNestedBases() => Runs("""
        public class B
        {
            public int Size = 3;
            public static explicit operator int(B b) => b.Size;
            public static implicit operator double(B b) => b.Size / 2.0;
        }

        public partial class Y : object, B { }

        public class Z : Y { }

        public partial class X : object, Z { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                double half = x;
                Console.WriteLine($"{(int)x} {half} {x + 1.0} {(int)new Z()}");
            }
        }
        """);
}
