using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Generic types and generic bases.</summary>
public sealed class GenericTests : ProgramTests
{
    [Fact]
    public Task ListOfItselfAsBase() => Runs("""
        public partial class N<T> : Car, List<N<T>>
        {
        }

        static class P
        {
            static void Main()
            {
                var n = new N<int>();
                n.Add(new N<int>());
                Chk.Eq(1, n.Count);
                Chk.Ok((object)n is List<N<int>>);
                Chk.Ok((object)n is not List<N<string>>);
            }
        }
        """);

    [Fact]
    public Task BaseWithGrowingTypeArguments() => Runs("""
        public partial class N<T> : Car, Box<N<N<T>>>
        {
        }

        public class Box<T>
        {
            public T? V;
        }

        static class P
        {
            static void Main()
            {
                Chk.Ok(new N<int>().V == null);
            }
        }
        """);

    [Fact]
    public Task OverridesInGenericTypes() => Runs("""
        public class Repo<T>
        {
            public virtual T? Get(int id) => default;
            public virtual void Put<K>(K key, T value)
            {
            }

            public virtual T this[int i]
            {
                get => default!;
                set
                {
                }
            }

            public virtual event Action<T>? Ev;
            public void Fire(T t) => Ev?.Invoke(t);
            public string Test(T t)
            {
                Put("k", t);
                return "" + Get(1) + this[2];
            }
        }

        public partial class X<T> : Car, Repo<T>
        {
            public string Log = "";
            T? last;
            public override T? Get(int id) => last;
            public override void Put<K>(K key, T value)
            {
                Log += key;
                last = value;
                base.Put(key, value);
            }

            public override T this[int i] { get => base[i] is null ? last! : last!; set => base[i] = value; }
        }

        static class P
        {
            static void Main()
            {
                var x = new X<string>();
                Repo<string> r = x;
                Chk.Eq("vv", r.Test("v"));
                Chk.Eq("k", x.Log);
                Chk.Ok(r is X<string> and Car);
            }
        }
        """);

    [Fact]
    public Task OverridesWithClashingTypeParameterNames() => Runs("""
        public class Rp<T>
        {
            public virtual string M<U>(U a, T b)
                where U : notnull => "b" + a + b;
            public string Call(T t) => M(1, t);
        }

        public partial class X<U> : Car, Rp<U>
        {
            public override string M<V>(V a, U b) => "x" + base.M(a, b);
        }

        static class P
        {
            static void Main() => Chk.Eq("xb1q", new X<string>().AsRp.Call("q"));
        }
        """);

    [Fact]
    public Task LinkedGenericsAndVariance() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "";
        }

        static class P
        {
            static void Main()
            {
                IEnumerable<object> e = new List<X>
                {
                    new()
                };
                Chk.Ok(e.First() is Boat);
                Func<Boat> f = () => new X();
                Chk.Ok(f() is X);
                Func<Boat, bool> g = b => b is Car;
                Chk.Ok(g(new X()));
                Task<Boat> t = Task.FromResult<Boat>(new X());
                Chk.Ok(t.Result is Car);
            }
        }
        """);

    [Fact]
    public Task GenericMethodsAndConstraints() => Runs("""
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "x";
        }

        static class P
        {
            static bool Is<Q>(object o) => o is Q;
            static Q? As<Q>(object o)
                where Q : class => o as Q;
            static Q Cast<Q>(object o) => (Q)o;
            static int Sw<Q>(object o) => o switch
            {
                Q and Boat => 2,
                Q => 1,
                _ => 0
            };
            static int D<Q>(Q q)
                where Q : Car => q is Boat ? 1 : 0;
            static void Main()
            {
                var x = new X();
                Chk.Ok(Is<Boat>(x));
                Chk.Ok(Is<Engine>(x));
                Chk.Ok(Is<Engine?>(x));
                Chk.Ok(As<Boat>(x) != null);
                Chk.Eq(0, Cast<Engine>(x).Power);
                Chk.Throws<InvalidCastException>(() => Cast<string>(x));
                Chk.Eq(2, Sw<Car>(x));
                Chk.Eq(1, D(x));
                Chk.Eq(0, D(new Car()));
                Chk.Eq(2, Sw<Engine>(x));
            }
        }
        """);

    [Fact]
    public Task GenericTypeWithAGenericBase() => Runs("""
        public partial class Crate<T> : Car, Stack<T>
        {
        }

        static class P
        {
            static void Main()
            {
                var c = new Crate<int>();
                c.Push(3);
                Chk.Eq(1, c.Count);
                object o = c;
                Chk.Ok(o is Stack<int> and Car);
                Chk.Ok(o is not Stack<string>);
                Stack<int> s = c;
                Chk.Ok(s is Crate<int>);
                Chk.Ok(((Car)c) is Stack<int>);
            }
        }
        """);

    [Fact]
    public Task GenericStruct() => Runs("""
        public partial struct Pair<T> : Engine, List<T>
        {
        }

        static class P
        {
            static void Main()
            {
                var c = new Pair<int>();
                c.Add(3);
                Chk.Eq(1, c.Count);
            }
        }
        """);

    [Fact]
    public Task BaseThatIsAConstructedGenericType() => Runs("""
        public partial class Flock<T> : List<T>, Tag
        {
        }

        public partial class Ints : Car, Flock<int>
        {
        }

        static class P
        {
            static void Main()
            {
                var c = new Ints();
                c.Add(3);
                c.Label = "x";
                Chk.Eq("x", c.Label);
                Chk.Ok((object)c is Tag { Label: "x" } and List<int>);
                Tag t = c;
                Chk.Eq("x", t.Label);
            }
        }
        """);

    [Fact]
    public Task NestedInAGenericType() => Runs("""
        public partial class Outer<T>
        {
            public partial class Inner : Car, Engine
            {
                public T? V;
            }

            public partial struct S<U> : Engine, Tag
            {
            }
        }

        static class P
        {
            static void Main()
            {
                var i = new Outer<int>.Inner();
                i.Start();
                Chk.Ok(i.On);
                Car c = i;
                Chk.Ok(c is Outer<int>.Inner);
                Chk.Ok(c is not Outer<string>.Inner);
            }
        }
        """);

    [Fact]
    public Task CastToADerivedClass() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "x";
        }

        public class Y : X
        {
        }

        static class P
        {
            static void Main()
            {
                var y = new Y();
                Boat b = y;
                var z = (Y)(X)b;
                Chk.Ok(z == y);
                Chk.Ok((b as Y) == y);
                Chk.Ok(b is Y);
                Chk.Ok((new X().AsBoat as Y)is null);
            }
        }
        """);

    [Fact]
    public Task DerivedFromAConstructedGenericType() => Runs("""
        public partial class X<T> : Car, Boat
        {
            public new string Name => "x";
        }

        public class Y : X<int>
        {
        }

        static class P
        {
            static void Main()
            {
                var y = new Y();
                Boat b = y;
                Chk.Ok(b is Y);
                Chk.Ok(b is X<int>);
                Chk.Ok(b is not X<string>);
                Chk.Ok((X<int>)b == y);
            }
        }
        """);

    [Fact]
    public Task WhatGenericCodeCantTake_IsAnError() => Reports("CS0411 CS0029 CS0029 CS0266 CS0266 CS0123 CS0121", """
        public class Crate<T> { public T? Content; }

        public partial class Parcel : Car, Boat, Engine, Crate<int>, Crate<string> { public new int Content; }

        public interface IDock<out T> { T Next { get; } }

        static class P
        {
            static void Open<T>(Crate<T> crate) { }
            static void Start(Engine engine) { }
            static void Moor(IEnumerable<Car> cars) { }
            static void Moor(IEnumerable<Boat> boats) { }

            static void M(Parcel parcel, List<Parcel> parcels, Parcel[] array, IDock<Parcel> dock)
            {
                Open(parcel); // int or string?
                Boat[] boats = array;
                List<Boat> list = parcels;
                IList<Boat> writable = parcels;
                IDock<Boat> own = dock;
                Action<Parcel> start = Start; // a struct
                Moor(parcels); // cars or boats?
            }
        }
        """);

    /// <summary>The compiler checks the constraint in the attribute while it checks the one of <c>Needs</c>.</summary>
    [Fact]
    public Task ConstraintErrorInAnAttribute() => Reports("CS0315", """
        public class UsesAttribute(Type type) : Attribute { public Type Type => type; }
        public class Box<T> where T : IDisposable { }
        [Uses(typeof(Box<int>))] public class Marked { }
        public class Needs<T> where T : Marked { }
        public class Test { public Needs<Marked> Needs => new(); }
        """);
}
