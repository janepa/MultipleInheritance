using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Comparisons of an object and its base.</summary>
public sealed class EqualityTests : LikeInheritanceTests
{
    [Fact]
    public Task OfAnObjectAndItsBase() => Runs("""
        public class B
        {
            public B Me() => this;
        }

        public partial class X : object, B { }

        public class XX : X { }

        static class P
        {
            static bool Equal(B a, X b) => a == b;
            static bool NotEqual(X a, B b) => a != b;

            static void Main()
            {
                var x = new XX();
                B b = x;
                Console.WriteLine($"{x == b} {b == x} {x != b} {b != x} {x == x.Me()} {b == x.Me()}");
                Console.WriteLine($"{Equal(x, x)} {Equal(b, x)} {NotEqual(x, b)} {Equal(new B(), x)} {Equal(b, new X())}");
                if (x == b)
                    Console.WriteLine("same");
                if (x /* the whole */ !=
                    // and its part
                    b)
                    Console.WriteLine("not the same");
                Func<X, B, bool> equal = (p, q) => p == q;
                Console.WriteLine(equal(x, b) && !(x != b) == true ? 1 : 2);
                Console.WriteLine(x == (b == x ? b : null));
            }
        }
        """);

    [Fact]
    public Task WithAnAncestorOfTheBase() => Runs("""
        public class A { }

        public class B : A { }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                A a = x;
                B b = x;
                Console.WriteLine($"{x == a} {a == x} {b == a} {x != a}");
            }
        }
        """);

    [Fact]
    public Task WithAnInterfaceOfTheBase() => Runs("""
        public interface II { }

        public class B : II { }

        public partial class X : object, B, II { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                B b = x;
                II i = b;
                Console.WriteLine($"{x == i} {i == x} {b == i} {x != i} {new X() == i}");
            }
        }
        """);

    [Fact]
    public Task WithNull() => Runs("""
        public class B
        {
            public int M = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static int NullBefore(X? x, B b) => x == b ? x.M : 0;
            static int NullAfter(X x, B? b)
            {
                if (b != x)
                    return -1;
                return b.M;
            }

            static void Main()
            {
                var x = new X { M = 4 };
                X? noX = null;
                B? noB = null;
                Console.WriteLine($"{NullBefore(x, x)} {NullBefore(null, x)} {NullAfter(x, x)} {NullAfter(x, null)}");
                Console.WriteLine($"{noX == noB} {x == noB} {noX == (B)x} {noX != noB} {x == null}");
            }
        }
        """);

    [Fact]
    public Task OfPossiblyNullObjects() => Reports("CS8602", """
        public class B
        {
            public int M = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static int Both(X? x, B? b) => x == b ? x.M : 0;
        }
        """);

    [Fact]
    public Task DefinedByTheBase() => Reports("CS0660 CS0661", """
        public class B
        {
            public int M;
            public static bool operator ==(B? a, B? b) => a?.M == b?.M;
            public static bool operator !=(B? a, B? b) => !(a == b);
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X { M = 3 };
                Console.WriteLine($"{x == new B { M = 3 }} {new B { M = 3 } == x} {x != new B()}");
            }
        }
        """);

    [Fact]
    public Task OfUnrelatedClasses_IsAnError() => Reports("CS0019", """
        public class B { }

        public class C { }

        public partial class X : object, B { }

        static class P
        {
            static bool M(X x, C c) => x == c;
            static bool N(B b, C c) => b == c;
        }
        """);

    [Fact]
    public Task EqualsAndComparers() => Runs("""
        public class B : IEquatable<B>, IComparable<B>
        {
            public int N;
            public bool Equals(B? o) => o?.N == N;
            public override bool Equals(object? o) => o is B b && Equals(b);
            public override int GetHashCode() => N;
            public int CompareTo(B? o) => N.CompareTo(o?.N);
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                B a = new X { N = 1 }, b = new X { N = 1 };
                Console.WriteLine(a.Equals(b));
                Console.WriteLine(EqualityComparer<B>.Default.Equals(a, b));
                Console.WriteLine(new HashSet<B> { a, b }.Count);
                Console.WriteLine(new[] { new X { N = 3 }, new X { N = 2 } }.OrderBy(x => (B)x).First().N);
                var l = new List<B>
                {
                    new X { N = 5 },
                    new X { N = 1 }
                };
                l.Sort();
                Console.WriteLine(l[0].N);
                Console.WriteLine(new X { N = 1 }.Equals(new X { N = 1 }));
                Console.WriteLine(new X { N = 1 }.CompareTo(new X { N = 2 }));
            }
        }
        """);

    [Fact]
    public Task ReferenceEqualityOfTheSameObject() => Reports("CS1718 CS8600", """
        public class B
        {
            public int N = 1;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x == x);
                X y = x;
                Console.WriteLine(x == y);
                Console.WriteLine(x == null);
                Console.WriteLine(null != x);
                X? z = null;
                Console.WriteLine(z == null);
                Console.WriteLine(x == new X());
                object o = x;
                Console.WriteLine(o == (object)x);
                Console.WriteLine(Equals(x, y));
            }
        }
        """);

    [Fact]
    public Task OperatorsAndEqualsOfTheBase() => Runs("""
        public class B
        {
            public int N;
            public static bool operator ==(B? a, B? b) => a?.N == b?.N;
            public static bool operator !=(B? a, B? b) => !(a == b);
            public override bool Equals(object? o) => o is B b && this == b;
            public override int GetHashCode() => N;
        }

        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                B a = new X { N = 1 }, b = new X { N = 1 };
                Console.WriteLine(a == b);
                Console.WriteLine(a.Equals(b));
                X c = new X { N = 1 };
                Console.WriteLine(c == b);
                Console.WriteLine(b != c);
            }
        }
        """);
}
