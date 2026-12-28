using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Type tests in expression trees, which .NET compiles when the program runs.</summary>
public sealed class ExpressionTreeTests : ProgramTests
{
    [Fact]
    public Task CompiledTrees() => Runs("""
        using System.Linq.Expressions;

        public partial class X : Car, Boat, Engine { }

        static class P
        {
            static void Main()
            {
                object x = new X { Draft = 3, Power = 7 };
                Expression<Func<object, bool>> isBoat = o => o is Boat;
                Chk.Ok(isBoat.Compile()(x));
                Chk.Ok(isBoat.Compile(preferInterpretation: true)(x));
                Chk.Ok(!isBoat.Compile()("x"));
                Chk.Ok(((Func<object, bool>)((LambdaExpression)isBoat).Compile())(x));
                Func<Func<object, bool>> compile = isBoat.Compile;
                Chk.Ok(compile()(x));

                // Others can still translate the tree.
                Chk.Eq("o => (o Is Boat)", isBoat.ToString());

                Expression<Func<Boat, bool>> isX = b => ((object)b) is X;
                Chk.Ok(isX.Compile()((Boat)(X)x));
                Expression<Func<object, Boat?>> asBoat = o => o as Boat;
                Chk.Eq(3, asBoat.Compile()(x)?.Draft);
                Chk.Ok(asBoat.Compile()("x") is null);
                Expression<Func<object, Engine?>> asEngine = o => o as Engine?;
                Chk.Eq(7, asEngine.Compile()(x)?.Power);
                Expression<Func<object, double>> casts = o => ((Boat)o).Draft + ((Engine)o).Power;
                Chk.Eq(10, casts.Compile()(x));
                Chk.Throws<InvalidCastException>(() => casts.Compile()("x"));
                Chk.Throws<NullReferenceException>(() => casts.Compile()(null!));
                Expression<Func<object, Func<object, bool>>> nested = a => b => a is Boat && b is Car;
                Chk.Ok(nested.Compile()(x)(x));

                Expression<Func<object, int>> unbox = o => (int)o;
                Chk.Eq(5, unbox.Compile()(5));
                Expression<Func<int, long>> widen = n => n;
                Chk.Eq(5L, widen.Compile()(5));
            }
        }
        """);

    [Fact]
    public Task QueriesOfLists() => Runs("""
        public partial class X : Car, Boat, Engine { }

        static class P
        {
            static void Main()
            {
                var x = new X { Draft = 3, Power = 7 };
                IQueryable<object> query = new object[] { x, new Boat { Draft = 8 }, "x", new Car() }.AsQueryable();
                Chk.Eq(2, query.Where(o => o is Boat).Count());
                Chk.Eq(2, query.Where(o => o is Boat).ToList().Count);
                Chk.Eq(3, query.Where(o => ((Boat)o).Draft == 3).Select(o => ((Boat)o).Draft).First());
                Chk.Eq("8,3", string.Join(",", query.OfType<Boat>().OrderByDescending(b => b.Draft).ThenBy(b => b.Name).Select(b => b.Draft)));
                Chk.Eq(7, query.OfType<Engine>().Single().Power);
                Chk.Eq(11, query.Take(2).Cast<Boat>().Sum(b => b.Draft));
                Chk.Throws<InvalidCastException>(() => query.Cast<Boat>().Count());
                Chk.Eq(2, query.Where(o => o is Car && query.OfType<Boat>().Any(b => b.Draft == 3)).Count());
                Chk.Eq(1, new List<Car> { x, new() }.AsQueryable().OfType<Boat>().Count());

                Chk.Eq(5, new[] { 3, 1, 2 }.AsQueryable().Where(n => n > 1).OrderBy(n => n).Sum());
                Chk.Eq(4, query.ToList().Count);
                Chk.Eq(2, query.Provider.CreateQuery(query.Where(o => o is Boat).Expression).Cast<object>().Count());
                Chk.Ok(ReferenceEquals(query, query.AsQueryable()));
                Chk.Ok(query is EnumerableQuery<object> && query.Provider is EnumerableQuery);
            }
        }
        """);
}
