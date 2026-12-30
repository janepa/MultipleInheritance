using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>
/// Generic code used with a type that only embeds what it needs: <c>where T : Boat</c>, a parameter of type
/// <c>Crate&lt;T&gt;</c>, a list of boats. More of it is in LikeInheritance/GenericTests.cs.
/// </summary>
public sealed class GenericCodeTests : ProgramTests
{
    [Fact]
    public Task TypeArgumentsAreFoundInAnEmbeddedBase() => Runs("""
        public class Crate<T>
        {
            public T Item = default!;
        }

        public partial class ToolBox : Car, Crate<int> { }

        public partial class Kit<T> : Car, Crate<T> { }

        public static class G
        {
            public static int Un<T>(this Crate<T> c) => typeof(T) == typeof(int) ? 1 : 0;
            public static string N<T>(Crate<T> c) => typeof(T).Name;
        }

        static class P
        {
            static int Launch<T>(Crate<T> c) => typeof(T) == typeof(int) ? 1 : 0;
            static void Main()
            {
                Chk.Eq(1, Launch(new ToolBox()));
                Chk.Eq(1, G.Un(new ToolBox()));
                Chk.Eq(1, new ToolBox().Un());
                Chk.Eq("String", G.N(new Kit<string>()));
            }
        }
        """);

    [Fact]
    public Task WhatAMethodNameCantBe_IsAnError() => Reports("CS1503 CS1503 CS1503 CS0123 CS0407 CS8757", """
        public partial class AmphibiousCar : Car, Boat { }

        public delegate void Replacing(ref AmphibiousCar car);

        static class P
        {
            static void Moor(Boat boat) { }
            static void Fly(Plane plane) { }
            static void Park(AmphibiousCar car) { }
            static void Replace(ref Boat boat) { }
            static Boat Make() => new();

            static unsafe void M(List<AmphibiousCar> cars, List<Boat> boats, List<Car> others)
            {
                cars.ForEach(Fly);
                boats.ForEach(Park);
                others.ForEach(Moor);
                Replacing replacing = Replace;
                Func<AmphibiousCar> make = Make;
                delegate*<AmphibiousCar, void> pointer = &Moor;
            }
        }
        """);

    [Fact]
    public Task MethodNamesOfOtherClassesAndLibraries() => Runs("""
        public partial class AmphibiousCar : Car, Boat { }

        public partial class Log : Car, StringWriter { }

        public class Harbor
        {
            protected static int Moored;
            protected virtual void Moor(Boat boat) => Moored++;
            public static int Count => Moored;
        }

        public class Marina : Harbor
        {
            protected override void Moor(Boat boat) => Moored += 10;
            public void All(List<AmphibiousCar> cars)
            {
                cars.ForEach(base.Moor);
                cars.ForEach(Moor);
                int seats = 2;
                Action later = () => cars.ForEach(car => new List<AmphibiousCar> { car }.ForEach(Park));
                later();
                void Park(Boat boat) => Moored += seats;
            }
        }

        public partial class Kiosk<T>
        {
            private partial class Secret : Car, Boat { }
            private static Secret Hidden(T value) => new() { Draft = 6 };
            private static Boat? Take(Func<T, Boat> make, T value) => make(value);
            public static double Draft(T value) => Take(Hidden, value)!.Draft;
        }

        public class Bell
        {
            public event Action<AmphibiousCar>? Rung;
            public int Listeners => Rung?.GetInvocationList().Length ?? 0;
        }

        public class Listener
        {
            public static readonly Bell Bell = new();
            public void Hear(Boat boat) { }
            public void Listen() => Bell.Rung += Hear;
        }

        static class P
        {
            static void Main()
            {
                List<AmphibiousCar> cars = [new(), new()];
                List<Boat> boats = [];
                cars.ForEach(boats.Add);
                Chk.Ok(boats[1] == cars[1] && (AmphibiousCar)boats[0] == cars[0]);
                Chk.Ok(cars.TrueForAll(boats.Contains));
                Func<AmphibiousCar, int> index = boats.IndexOf;
                Chk.Eq(1, index(cars[1]));

                var writers = new Stack<TextWriter>();
                List<Log> logs = [new()];
                logs.ForEach(writers.Push);
                writers.Peek().Write("written");
                Chk.Eq("written", logs[0].AsStringWriter.ToString());

                new Marina().All(cars);
                Chk.Eq(2 + 20 + 4, Harbor.Count);
                Chk.Eq(6.0, Kiosk<int>.Draft(1));
                Chk.Eq(6.0, Kiosk<string>.Draft("a"));

                // Added in one class, removed in another.
                var listener = new Listener();
                listener.Listen();
                Chk.Eq(1, Listener.Bell.Listeners);
                Listener.Bell.Rung -= new Listener().Hear;
                Chk.Eq(1, Listener.Bell.Listeners);
                Listener.Bell.Rung -= listener.Hear;
                Chk.Eq(0, Listener.Bell.Listeners);
            }
        }
        """);

    [Fact]
    public Task AMethodReturnsTheObjectItself() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        public class Yacht : Boat { }

        static class P
        {
            static T Repair<T>(T b)
                where T : Boat
            {
                b.Draft = 3;
                b.Draft++;
                b.Name = "r" + b.Sail(1);
                return b;
            }

            static void Main()
            {
                var a = new AmphibiousCar { Id = 5 };
                AmphibiousCar same = Repair(a);
                Chk.Ok(ReferenceEquals(a, same));
                Chk.Eq(4.0, a.Draft);
                Chk.Eq(5, Repair<AmphibiousCar>(a).Id);
                var r = new Yacht();
                Chk.Ok(ReferenceEquals(r, Repair(r)));
                Chk.Eq(4.0, r.Draft);
                Chk.Eq(4.0, Repair(new Boat()).Draft);
            }
        }
        """);

    [Fact]
    public Task TypeofAndNewAreTheActualType() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static string N<T>()
                where T : Boat, new()
            {
                T t = new T { Draft = 9 };
                return typeof(T).Name + t.GetType().Name + t.Draft;
            }

            static void Main()
            {
                Chk.Eq("AmphibiousCarAmphibiousCar9", N<AmphibiousCar>());
                Chk.Eq("BoatBoat9", N<Boat>());
            }
        }
        """);

    [Fact]
    public Task OverridesAreCalled() => Runs("""
        public partial class Seaplane : Car, Plane
        {
            public override string Fly() => "seaplane";
        }

        static class P
        {
            static string F<T>(T p)
                where T : Plane
            {
                p.Alt += 2;
                return p.Fly() + p.Alt;
            }

            static void Main()
            {
                Chk.Eq("seaplane9", F(new Seaplane()));
                Chk.Eq("fly9", F(new Plane()));
            }
        }
        """);

    [Fact]
    public Task TheValueConvertsToTheBase() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static double D(Boat b) => b.Draft;
            static double Q<T>(T b)
                where T : Boat
            {
                Boat x = b;
                Boat? y = b as Boat;
                object o = b;
                return D(b) + x.Draft + y!.Draft + (o is Boat z ? z.Draft : 100) + ((Boat)b).Draft;
            }

            static void Main()
            {
                Chk.Eq(2.5, Q(new AmphibiousCar()));
                Chk.Eq(2.5, Q(new Boat()));
            }
        }
        """);

    [Fact]
    public Task TheBaseCastsBackToT() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static T C<T>(Boat b) where T : Boat => (T)b;
            static bool I<T>(Boat b) where T : Boat => b is T;
            static void Main()
            {
                var a = new AmphibiousCar();
                Chk.Ok(ReferenceEquals(a, C<AmphibiousCar>(a)));
                Chk.Ok(I<AmphibiousCar>(a));
                Chk.Ok(!I<AmphibiousCar>(new Boat()));
            }
        }
        """);

    [Fact]
    public Task ConditionalAndNullOperators() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static double T1<T>(T a, Boat b, bool f)
                where T : Boat
            {
                Boat r = f ? a : b;
                return r.Draft;
            }

            static double T2<T>(T? a, T b) where T : Boat => (a ?? b).Draft;
            static double? T3<T>(T? a) where T : Boat => a?.Draft;
            static void Main()
            {
                var a = new AmphibiousCar { Draft = 2 };
                Chk.Eq(2.0, T1(a, new Boat(), true));
                Chk.Eq(0.5, T1(a, new Boat(), false));
                Chk.Eq(2.0, T2(null, a));
                Chk.Eq(2.0, T3(a));
                Chk.Eq(null, T3<AmphibiousCar>(null));
            }
        }
        """);

    [Fact]
    public Task LambdasIteratorsAndAsync() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static IEnumerable<double> L<T>(IEnumerable<T> s) where T : Boat => s.Where(b => b.Draft > 1).OrderBy(b => b.Draft).Select(b => b.Draft);
            static IEnumerable<string> It<T>(List<T> s)
                where T : Boat
            {
                foreach (T b in s)
                {
                    yield return b.Sail(b.Draft);
                }
            }

            static async Task<double> As<T>(T b)
                where T : Boat
            {
                await Task.Yield();
                b.Draft += 1;
                await Task.Yield();
                return b.Draft;
            }

            static void Main()
            {
                List<AmphibiousCar> f = [new() { Draft = 3 }, new() { Draft = 1 }, new() { Draft = 2 }];
                Chk.Eq("2,3", string.Join(",", L(f)));
                Chk.Eq("sails 3,sails 1,sails 2", string.Join(",", It(f)));
                Chk.Eq(4.0, As(f[0]).Result);
            }
        }
        """);

    [Fact]
    public Task Patterns() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static string S<T>(T b) where T : Boat => b is { Draft: > 1 } ? "deep" : b switch
            {
                { Name: "x" } => "x",
                _ => "other"
            };
            static void Main()
            {
                Chk.Eq("deep", S(new AmphibiousCar { Draft = 2 }));
                Chk.Eq("other", S(new AmphibiousCar()));
            }
        }
        """);

    [Fact]
    public Task GenericTypes() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            class Harbor<T>
                where T : Boat
            {
                public List<T> All = [];
                public T? Guest;
                public event Action<T>? Came;
                public void Add(T b)
                {
                    All.Add(b);
                    Guest = b;
                    Guest.Draft += 1;
                    Came?.Invoke(b);
                }

                public double Sum => All.Sum(b => b.Draft);

                public T this[int i] => All[i];
            }

            class Marina<T> : Harbor<T> where T : Boat, new()
            {
                public T Make()
                {
                    var t = new T();
                    Add(t);
                    return t;
                }
            }

            static class Stat<T>
                where T : Boat
            {
                public static int N;
            }

            record Berth<T>(T Boat)
                where T : Boat;
            static void Main()
            {
                var m = new Marina<AmphibiousCar>();
                int came = 0;
                m.Came += a => came += a.Id + 1;
                AmphibiousCar x = m.Make();
                m.Add(new AmphibiousCar());
                Chk.Eq(2, came);
                Chk.Eq(3.0, m.Sum);
                Chk.Ok(ReferenceEquals(x, m[0]));
                Stat<AmphibiousCar>.N++;
                Chk.Eq(0, Stat<Boat>.N);
                Chk.Eq(1, Stat<AmphibiousCar>.N);
                Chk.Eq(1.5, new Berth<AmphibiousCar>(x).Boat.Draft);
                object o = m;
                Chk.Ok(o is Harbor<AmphibiousCar>);
            }
        }
        """);

    [Fact]
    public Task VirtualAndInterfaceMethods() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            abstract class V
            {
                public abstract string Go<T>(T b)
                    where T : Boat;
            }

            class W : V
            {
                public override string Go<T>(T b) => b.Sail(1);
            }

            interface IGo
            {
                double Do<T>(T b)
                    where T : Boat;
            }

            class X : IGo
            {
                public double Do<T>(T b) where T : Boat => b.Draft;
            }

            class Y : IGo
            {
                double IGo.Do<T>(T b) => b.Draft;
            }

            delegate double Del<T>(T b)
                where T : Boat;
            static void Main()
            {
                Chk.Eq("sails 1", new W().Go(new AmphibiousCar()));
                IGo g = new X();
                Chk.Eq(0.5, g.Do(new AmphibiousCar()));
                g = new Y();
                Chk.Eq(0.5, g.Do(new AmphibiousCar()));
                Del<AmphibiousCar> d = b => b.Draft;
                Chk.Eq(0.5, d(new AmphibiousCar()));
            }
        }
        """);

    [Fact]
    public Task GenericCodeCallsGenericCode() => Runs("""
        public class Crate<T>
        {
            public T Item = default!;
        }

        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        public static class G
        {
            public static int Un<T>(this Crate<T> c) => typeof(T) == typeof(int) ? 1 : 0;
            public static string N<T>(Crate<T> c) => typeof(T).Name;
        }

        static class P
        {
            static double A<T>(T b) where T : Boat => B(b) + new H<T>
            {
                G = b
            }.D;
            static double B<T>(T b) where T : Boat => b.Draft;
            class H<T>
                where T : Boat
            {
                public T G = null!;
                public double D => G.Draft;
            }

            static double U<T, S>(T t) where T : S where S : Boat => t.Draft;
            static void Main()
            {
                Chk.Eq(1.0, A(new AmphibiousCar()));
                Chk.Eq(0.5, U<AmphibiousCar, AmphibiousCar>(new AmphibiousCar()));
            }
        }
        """);

    [Fact]
    public Task RefOutParamsAndFields() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        public partial class Seaplane : Car, Plane
        {
            public override string Fly() => "seaplane";
        }

        static class P
        {
            static void R<T>(ref T b, out T c)
                where T : Boat
            {
                b.Draft = 8;
                c = b;
                b = null!;
            }

            static double Arr<T>(params T[] a)
                where T : Boat
            {
                a[0].Draft = 6;
                return a[0].Draft + a.Length;
            }

            static double Fld<T>(T[] a)
                where T : Plane
            {
                a[0].Wings++;
                ref int w = ref a[0].Wings;
                w++;
                return a[0].Wings;
            }

            static void Main()
            {
                var a = new AmphibiousCar();
                R(ref a, out var c);
                Chk.Eq(8.0, c.Draft);
                Chk.Eq(7.0, Arr(c));
                Chk.Eq(4.0, Fld(new[] { new Seaplane() }));
            }
        }
        """);

    [Fact]
    public Task MethodGroupsAndObjectMembers() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static Func<double, string> M<T>(T b) where T : Boat => b.Sail;
            static string Str<T>(T b) where T : Boat => b.ToString()! + b.GetHashCode().Equals(b.GetHashCode());
            static void Main()
            {
                Chk.Eq("sails 2", M(new AmphibiousCar())(2));
                Chk.Eq("AmphibiousCarTrue", Str(new AmphibiousCar()));
            }
        }
        """);

    [Fact]
    public Task ListsOfTInsideGenericCode() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static int Cnt(IEnumerable<Boat> b) => b.Count();
            static int V<T>(List<T> l)
                where T : Boat
            {
                IEnumerable<Boat> b = l;
                Func<T> f = () => l[0];
                Func<Boat> g = f;
                g().Draft = 5;
                return Cnt(l) + b.Count(x => x.Draft == 5);
            }

            static void Main()
            {
                Chk.Eq(3, V(new List<AmphibiousCar> { new(), new() }));
                Chk.Eq(3, V(new List<Boat> { new(), new() }));
            }
        }
        """);

    [Fact]
    public Task AListIsAViewForTheBase() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static double Sum(IEnumerable<Boat> b) => b.Sum(x => x.Draft);
            static int C(IReadOnlyCollection<Boat> b) => b.Count;
            static double At(IReadOnlyList<Boat> b) => b[1].Draft;
            static void Main()
            {
                List<AmphibiousCar> f = [new() { Draft = 1 }, new() { Draft = 2 }];
                Chk.Eq(3.0, Sum(f));
                Chk.Eq(2, C(f));
                Chk.Eq(2.0, At(f));
                IEnumerable<Boat> b = f;
                f.Add(new() { Draft = 4 });
                Chk.Eq(7.0, Sum(b));
                Chk.Ok((object)b is List<AmphibiousCar>);
                Chk.Ok(b.First() is AmphibiousCar);
                Chk.Ok(ReferenceEquals((List<AmphibiousCar>)b, f));
                Chk.Eq(3.0, Sum(new[] { new AmphibiousCar { Draft = 3 } }));
                var all = new List<Boat> { new() };
                all.AddRange(f);
                Chk.Eq(4, all.Count);
                Chk.Eq(5, all.Concat(f).Skip(2).Count());
                Chk.Ok((object)f is IEnumerable<Boat>);
                Chk.Ok(!((object)f is IEnumerable<Plane>));
                f.Clear();
                Chk.Eq(0, b.Count());
            }
        }
        """);

    [Fact]
    public Task DelegatesAndComparersConvert() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static double Run(Func<Boat> f) => f().Draft;
            static void Do(Action<AmphibiousCar> a, AmphibiousCar x) => a(x);
            class ByDraft : IComparer<Boat>
            {
                public int Compare(Boat? a, Boat? b) => a!.Draft.CompareTo(b!.Draft);
            }

            class Eqd : IEqualityComparer<Boat>
            {
                public bool Equals(Boat? a, Boat? b) => a!.Draft == b!.Draft;
                public int GetHashCode(Boat b) => b.Draft.GetHashCode();
            }

            static void Main()
            {
                Func<AmphibiousCar> g = () => new AmphibiousCar { Draft = 2 };
                Chk.Eq(2.0, Run(g));
                Action<Boat> w = b => b.Draft = 7;
                var x = new AmphibiousCar();
                Do(w, x);
                Chk.Eq(7.0, x.Draft);
                List<AmphibiousCar> f = [new() { Draft = 3 }, new() { Draft = 1 }];
                f.Sort(new ByDraft());
                Chk.Eq(1.0, f[0].Draft);
                Chk.Eq(1, new HashSet<AmphibiousCar>(new Eqd()) { new(), new() }.Count);
                Predicate<Boat> p = b => b.Draft > 2;
                Predicate<AmphibiousCar> q = p;
                Chk.Eq(1, f.FindAll(q).Count);
            }
        }
        """);

    [Fact]
    public Task ListsInTuplesTasksAndLists() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static (IEnumerable<Boat>, int) R(List<AmphibiousCar> l)
            {
                (List<AmphibiousCar>, int) t = (l, 1);
                (IEnumerable<Boat>, int) u = t;
                return u;
            }

            static async Task<IEnumerable<Boat>> Q(List<AmphibiousCar> l)
            {
                await Task.Yield();
                return l;
            }

            static void Main()
            {
                List<AmphibiousCar> f = [new(), new()];
                Chk.Eq(2, R(f).Item1.Count());
                Chk.Eq(2, Q(f).Result.Count());
                IEnumerable<IEnumerable<Boat>> n = new List<List<AmphibiousCar>> { f };
                Chk.Eq(2, n.First().Count());
            }
        }
        """);

    [Fact]
    public Task ListsOfInterfaces() => Runs("""
        public partial class AmphibiousCar : Car, Boat { }

        static class P
        {
            static void Main()
            {
                List<AmphibiousCar> fleet = [new(), new()];
                var fleets = new List<IEnumerable<AmphibiousCar>> { fleet };
                IEnumerable<IEnumerable<Boat>> boats = fleets;
                Chk.Eq(2, boats.Single().Count());
                Chk.Eq(1.0, boats.SelectMany(b => b).Sum(b => b.Draft));

                object any = fleets;
                Chk.Ok(any is IEnumerable<IEnumerable<Boat>>);
                Chk.Ok(any is not IEnumerable<IReadOnlyList<Boat>>);

                Func<IEnumerable<AmphibiousCar>> find = () => fleet;
                Func<IEnumerable<Boat>> findBoats = find;
                Chk.Eq(2, findBoats().Count());
            }
        }
        """);

    [Fact]
    public Task AttributesInACopy() => Runs("""
        using System.ComponentModel;

        public partial class AmphibiousCar : Car, Boat { }

        public class Harbor<T>
            where T : Boat
        {
            [Description("opened")]
            public event Action? Opened;

            [Description("berths")]
            public int Berths { get; set; }

            [Description("open")]
            public void Open() => Opened?.Invoke();
        }

        static class P
        {
            static string Descriptions(Type type) => string.Join(" ", type.GetMembers()
                .SelectMany(m => m.GetCustomAttributes(typeof(DescriptionAttribute), false))
                .Select(a => ((DescriptionAttribute)a).Description).Order());

            static void Main()
            {
                Chk.Eq("berths open opened", Descriptions(typeof(Harbor<Boat>)));
                Chk.Eq("berths open opened", Descriptions(typeof(Harbor<AmphibiousCar>)));
            }
        }
        """);

    [Fact]
    public Task NullListsAndEquality() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static bool N(IEnumerable<Boat>? b) => b is null;
            static bool E<T>(T a, T b) where T : Boat => a == b;
            static void Main()
            {
                List<AmphibiousCar>? f = null;
                Chk.Ok(N(f));
                var a = new AmphibiousCar();
                Chk.Ok(E(a, a));
                Chk.Ok(!E(a, new AmphibiousCar()));
            }
        }
        """);

    [Fact]
    public Task ExceptionsOfTypeT() => Runs("""
        public partial class CarError : Car, Exception
        {
            public override string Message => "hm";
        }

        static class P
        {
            static T Own<T>()
                where T : Exception, new()
            {
                try
                {
                    throw new T();
                }
                catch (T e)
                {
                    return e;
                }
            }

            static string Msg<T>(T e) where T : Exception => e.Message;
            static void Main()
            {
                Chk.Ok(Own<InvalidOperationException>()is not null);
                Chk.Ok(Own<CarError>()is not null);
                Chk.Eq("hm", Msg(new CarError()));
            }
        }
        """);

    [Fact]
    public Task TypeParametersThatDependOnEachOther() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static double U<T, S>(T t, S s)
                where T : S where S : Boat
            {
                S x = t;
                Boat b = t;
                return t.Draft + x.Draft + b.Draft + s.Draft;
            }

            class K<T>
                where T : Boat
            {
                public double Go<V>(V v)
                    where V : T => v.Draft + ((T)v).Draft;
            }

            static void Main()
            {
                Chk.Eq(2.0, U<AmphibiousCar, AmphibiousCar>(new AmphibiousCar(), new AmphibiousCar()));
                Chk.Eq(2.0, U<AmphibiousCar, Boat>(new AmphibiousCar(), new Boat()));
                Chk.Eq(1.0, new K<Boat>().Go(new AmphibiousCar()));
                Chk.Eq(1.0, new K<AmphibiousCar>().Go(new AmphibiousCar()));
            }
        }
        """);

    [Fact]
    public Task TheConstraintIsAGenericBase() => Runs("""
        public class Crate<T>
        {
            public T Item = default!;
        }

        public partial class ToolBox : Car, Crate<int> { }

        static class P
        {
            static int I<T>(T t)
                where T : Crate<int>
            {
                t.Item++;
                return t.Item;
            }

            static V Get<T, V>(T t) where T : Crate<V> => t.Item;
            static int F<T>(T box) where T : ToolBox => L(box);
            static int L<T>(Crate<T> c) => typeof(T) == typeof(int) ? 1 : 0;
            static void Main()
            {
                Chk.Eq(1, I(new ToolBox()));
                Chk.Eq(1, Get<ToolBox, int>(new ToolBox { Item = 1 }));
                Chk.Eq(1, F(new ToolBox()));
            }
        }
        """);

    [Fact]
    public Task AClassAndAnInterfaceAsConstraint() => Runs("""
        static class P
        {
            public static string Nm<T>(T t) where T : Boat, INamed => ((INamed)t).Name + t.Draft;
            public static bool Fl<T>(T t) where T : Boat => t is IFloat;
        }

        public partial class Raft : Car, Boat, INamed, IFloat { }

        static class P2
        {
            static void Main()
            {
                Chk.Eq("vehicle0.5", P.Nm(new Raft()));
                Chk.Ok(P.Fl(new Raft()));
                Chk.Ok(!P.Fl(new Boat()));
            }
        }
        """);

    [Fact]
    public Task StaticMembersOfGenericTypes() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static class Repo<T>
                where T : Boat, new()
            {
                public static readonly Dictionary<string, T> All = new();
                public static T Get(string n)
                {
                    if (!All.TryGetValue(n, out T? t))
                    {
                        All[n] = t = new T { Name = n };
                    }

                    t.Draft++;
                    return t;
                }
            }

            static void Main()
            {
                Repo<AmphibiousCar>.Get("a");
                Chk.Eq(2.5, Repo<AmphibiousCar>.Get("a").Draft);
                Chk.Eq("a", Repo<AmphibiousCar>.Get("a").Name);
                Chk.Eq(1.5, Repo<Boat>.Get("b").Draft);
            }
        }
        """);

    [Fact]
    public Task LoopsExceptionsAndSwitch() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        static class P
        {
            static double X<T>(T a, T b, int n)
                where T : Boat
            {
                double r = 0;
                for (int i = 0; i < n; i++)
                {
                    T c = i % 2 == 0 ? a : b;
                    try
                    {
                        r += (i > 1 ? c : a).Draft;
                        if (r > 100)
                            throw new Exception();
                    }
                    catch (Exception)when (c.Draft > 0)
                    {
                        r = b.Draft;
                    }
                    finally
                    {
                        c.Draft += i;
                    }
                }

                switch (n)
                {
                    case 3:
                        return r + a.Draft;
                    default:
                        return r;
                }
            }

            static void Main()
            {
                Chk.Eq(4.0, X(new AmphibiousCar(), new AmphibiousCar(), 3));
                Chk.Eq(X(new Boat(), new Boat(), 5), X(new AmphibiousCar(), new AmphibiousCar(), 5));
                var z = new AmphibiousCar();
                var y = new Boat();
                Chk.Eq(X(y, y, 6), X(z, z, 6));
            }
        }
        """);

    [Fact]
    public Task LocalFunctionsAndExtensions() => Runs("""
        public partial class AmphibiousCar : Car, Boat
        {
            public int Id;
        }

        public static class G
        {
            public static string Ex<T>(this T b) where T : Boat => b.Sail(1);
            extension<T>(T b)
                where T : Boat
            {
                public string Nw() => b.Sail(1);
            }
        }

        static class P
        {
            static double O<T>(T b)
                where T : Boat
            {
                return In(b) + In2();
                double In<S>(S s)
                    where S : Boat => s.Draft;
                double In2() => b.Draft + new Func<double>(() => b.Draft)();
            }

            static void Main()
            {
                Chk.Eq(1.5, O(new AmphibiousCar()));
                Chk.Eq("sails 1", new AmphibiousCar().Ex());
                Chk.Eq("sails 1", new AmphibiousCar().Nw());
            }
        }
        """);

    [Fact]
    public Task TheConstraintIsAGenericInterfaceWithAnEmbeddingArgument() => Runs("""
        public partial class AmphibiousCar : Car, Boat { }
        public interface IHandler<T> where T : Boat { string Handle(T boat); }
        public class Handler : IHandler<AmphibiousCar> { public string Handle(AmphibiousCar amphibian) => amphibian.Sail(1); }
        public class Registry<X> where X : IHandler<AmphibiousCar>, new() { public string Run() => new X().Handle(new AmphibiousCar()); }

        static class P
        {
            static string Register<X>() where X : IHandler<AmphibiousCar>, new() => new X().Handle(new AmphibiousCar());

            static void Main()
            {
                Chk.Eq("sails 1", Register<Handler>());
                Chk.Eq("sails 1", new Registry<Handler>().Run());
            }
        }
        """);
}
