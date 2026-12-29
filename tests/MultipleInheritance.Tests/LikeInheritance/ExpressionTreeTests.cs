using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Casts and type tests in expression trees.</summary>
public sealed class ExpressionTreeTests : LikeInheritanceTests
{
    [Fact]
    public Task TypeTests() => Runs("""
        using System.Linq.Expressions;

        public class B { }

        public partial class X : object, B { }

        public class Y : X { }

        static class P
        {
            static void Main()
            {
                Expression<Func<X, bool>> isX = x => x is X;
                Expression<Func<X, bool>> isBase = x => x is B;
                Expression<Func<X, bool>> isDerived = x => x is Y;
                Expression<Func<B, bool>> fromBase = b => b is X && !(b is Y);
                Console.WriteLine(isX.Compile()(new X()));
                Console.WriteLine(isBase.Compile()(new X()));
                Console.WriteLine(isDerived.Compile()(new X()) + " " + isDerived.Compile()(new Y()));
                Console.WriteLine(fromBase.Compile()(new X()) + " " + fromBase.Compile()(new Y()) + " " + fromBase.Compile()(new B()));
            }
        }
        """);

    [Fact]
    public Task Casts() => Runs("""
        using System.Linq.Expressions;

        public class B { }

        public partial class X : object, B
        {
            public string Name = "x";
        }

        public class Y : X { }

        static class P
        {
            static void Main()
            {
                Expression<Func<B, string>> name = b => ((X)b).Name;
                Console.WriteLine(name.Compile()(new X()));
                Expression<Func<B, Y>> derived = b => (Y)b;
                Console.WriteLine(derived.Compile()(new Y()).Name);
                try
                {
                    derived.Compile()(new X());
                }
                catch (InvalidCastException)
                {
                    Console.WriteLine("not a Y");
                }

                Expression<Func<B, X>> isChecked = b => checked((X)b);
                Console.WriteLine(isChecked.Compile()(new Y()) is Y);
            }
        }
        """);

    [Fact]
    public Task Queryable() => Runs("""
        public class B { }

        public partial class X : object, B
        {
            public int N = 4;
        }

        static class P
        {
            static void Main()
            {
                var list = new List<B> { new X(), new B(), new X() };
                Console.WriteLine(list.AsQueryable().Where(b => b is X).Select(b => ((X)b).N).Sum());
                Console.WriteLine(list.AsQueryable().Where(b => b is X).Select(b => (X)b).Count());
            }
        }
        """);
}
