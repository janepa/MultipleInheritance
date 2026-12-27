using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>
/// The name of a method where a delegate is expected: <c>cars.ForEach(Moor)</c>. The method may take a base of what the
/// delegate gives it, and return more than the delegate has to.
/// </summary>
public sealed class MethodNameTests : LikeInheritanceTests
{
    [Fact]
    public Task AMethodThatTakesABase() => Runs("""
        public class B
        {
            public double Size { get; set; } = 0.5;
            public void Join(B other) => Size += other.Size;
        }

        public partial class X : object, B { }

        public class Scale
        {
            public double Sum;
            public void Weigh(B b) => Sum += b.Size;
            public virtual string Describe(B b) => "scale " + b.Size;
        }

        public class LoudScale : Scale
        {
            public override string Describe(B b) => "LOUD " + b.Size;
            public Func<X, string> Quiet => base.Describe;
        }

        public struct Counter
        {
            public int Seen;
            public string Count(B b) => $"{++Seen} {b.Size}";
        }

        static class P
        {
            static double _sum;
            static void Grow(B b) => b.Size *= 2;
            static void Weigh(B b, int times) => _sum += b.Size * times;
            static bool IsLarge(B? b) => b?.Size > 1;
            static double Size(B b) => b.Size;
            static string Show<T>(T b) where T : B => typeof(T).Name.Length + " " + b.Size;
            static int Compare(B? a, B? b) => a!.Size.CompareTo(b!.Size);

            static void Main()
            {
                List<X> all = [new X(), new X { Size = 2 }, new X { Size = 1 }];
                all.ForEach(Grow);
                Console.WriteLine(string.Join(" ", all.Select(Size)));
                Console.WriteLine(all.Count(IsLarge) + " " + all.Where(IsLarge).First().Size + " " + all.Find(IsLarge)!.Size);
                all.Sort(Compare);
                Console.WriteLine(string.Join(" ", all.Select(Show)));

                Action<X, int> weigh = Weigh;
                weigh(all[0], 3);
                Console.WriteLine(_sum);

                Scale scale = new LoudScale();
                all.ForEach(scale.Weigh);
                Func<X, string> describe = scale.Describe;
                Console.WriteLine($"{scale.Sum} {describe(all[0])} {ReferenceEquals(describe.Target, scale)}");
                Console.WriteLine(new LoudScale().Quiet(all[1]));

                Func<X, string> count = new Counter { Seen = 5 }.Count;
                Console.WriteLine(count(all[0]) + ", " + count(all[1]));

                var action = new Action<X>(all[0].Join);
                action(all[1]);
                Console.WriteLine(all[0].Size);

                Predicate<X> none = IsLarge;
                Console.WriteLine(none(null!));
                void Local(B b) => _sum += b.Size;
                all.ForEach(Local);
                Console.WriteLine(_sum);
            }
        }
        """);

    [Fact]
    public Task AMethodThatReturnsMore() => Runs("""
        public class B { public double Size { get; set; } = 0.5; }

        public partial class X : object, B { }

        static class P
        {
            static X Make() => new() { Size = 3 };
            static X? None() => null;
            static X Copy(B b) => new() { Size = b.Size + 1 };
            static T Same<T>(T value) => value;
            static X Twice(this X x) => new() { Size = x.Size * 2 };
            static List<X> Several(int count) => [.. Enumerable.Range(1, count).Select(i => new X { Size = i })];

            static void Main()
            {
                Func<B> make = Make;
                Console.WriteLine($"{make().Size} {make() is X}");
                Func<B?> none = None;
                Console.WriteLine(none() is null);
                Func<X, B> copy = Copy;
                Console.WriteLine(copy(new X()).Size);
                Func<X, B> same = Same<X>;
                Console.WriteLine(same(new X { Size = 8 }).Size);
                Func<B> twice = new X { Size = 4 }.Twice;
                Console.WriteLine(twice().Size);
                Func<X, B> inferred = Same;
                Console.WriteLine(inferred(new X { Size = 9 }).Size);
                Func<int, IEnumerable<B>> several = Several;
                Console.WriteLine(several(3).Sum(b => b.Size));
                var lazy = new Lazy<B>(Make);
                Console.WriteLine(lazy.Value.Size);
            }
        }
        """);

    [Fact]
    public Task AnEventFindsTheMethodAgain() => Runs("""
        public class B { public double Size { get; set; } = 0.5; }

        public partial class X : object, B { }

        public delegate void Handler(object sender, X made);

        public class Factory
        {
            public event Action<X>? Made;
            public event Handler? Finished;
            public event EventHandler<X>? Sold;
            public void Make()
            {
                var x = new X();
                Made?.Invoke(x);
                Finished?.Invoke(this, x);
                Sold?.Invoke(this, x);
                Console.WriteLine($"{x.Size} {Made is null} {Finished is null} {Sold is null}");
            }
        }

        public class Listener
        {
            public void Grow(B b) => b.Size += 1;
            public static void Finish(object sender, B b) => b.Size *= 10;
            public void Sell(object? sender, B b) => b.Size -= 1;
            public void Listen(Factory factory)
            {
                factory.Made += Grow;
                factory.Finished += Finish;
                factory.Sold += Sell;
            }

            public void Stop(Factory factory)
            {
                factory.Made -= Grow;
                factory.Sold -= Sell;
            }
        }

        static class P
        {
            static void Main()
            {
                var factory = new Factory();
                var one = new Listener();
                var other = new Listener();
                one.Listen(factory);
                factory.Make();
                other.Stop(factory);
                factory.Make();
                one.Stop(factory);
                factory.Make();
                factory.Finished -= Listener.Finish;
                factory.Make();

                // The same for a variable, whose delegate is another object each time.
                Action<B> grow = one.Grow;
                factory.Made += grow;
                factory.Make();
                Action<B> again = one.Grow;
                factory.Made -= again;
                factory.Make();
            }
        }
        """);

    [Fact]
    public Task InGenericCode() => Runs("""
        public class B
        {
            public double Size { get; set; } = 0.5;
            public string Name() => "b" + Size;
        }

        public partial class X : object, B { }

        public class Yard<T> where T : B
        {
            private readonly List<T> _all = [];
            private double _sum;
            public event Action<T>? Added;
            private void Weigh(B b) => _sum += b.Size;
            private void Keep(T t) => _all.Add(t);
            public T Last() => _all[^1];
            public double Sum(params T[] more)
            {
                Added += Keep;
                Added += Weigh;
                foreach (T one in more)
                {
                    Added?.Invoke(one);
                }

                Added -= Weigh;
                Added?.Invoke(more[0]);
                Func<B> last = Last;
                return _sum + _all.Count * 100 + last().Size;
            }
        }

        static class P
        {
            static double _last;
            static void Moor(B b) => _last = b.Size;
            static double Size(B b) => b.Size;
            static string Pair<T, U>(T a, U b) where T : B => a.Size + " " + b;

            static string All<T>(List<T> all) where T : B
            {
                all.ForEach(Moor);
                Action<T> moor = Moor;
                moor(all[0]);
                Func<string> name = all[0].Name;
                Func<T, int, string> pair = Pair;
                return $"{_last} {all.Sum(Size)} {name()} {pair(all[1], 7)}";
            }

            static IEnumerable<double> Sizes<T>(IEnumerable<T> all) where T : B
            {
                foreach (double size in all.Select(Size))
                {
                    yield return size;
                }
            }

            static void Main()
            {
                List<X> all = [new X { Size = 9 }, new X { Size = 1 }];
                Console.WriteLine(All(all));
                Console.WriteLine(string.Join(" ", Sizes(all)));
                Console.WriteLine(new Yard<X>().Sum(new X(), new X { Size = 4 }));
            }
        }
        """);

    [Fact]
    public Task DelegatesOfEveryKind() => Runs("""
        public class B { public double Size { get; set; } = 0.5; }

        public partial class X : object, B { }

        public delegate bool Try(X x, ref int count, out string text, in double by);
        public delegate TResult Turn<in T, in TOther, out TResult>(T value, TOther other) where T : class;
        public delegate void Several(X a, params X[] more);
        public delegate int Long(X a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, int q, X r);

        public static class Extensions
        {
            public static string With(this string text, B b) => text + b.Size;
        }

        public class Shelf<T>
        {
            public static string Put(T item, B b) => $"{item} {b.Size}";
            public string Take(B b, T item) => $"{b.Size} {item}";
            private static string Hidden(B b) => "hidden " + b.Size;
            public static Func<X, string> Private => Hidden;
        }

        static class P
        {
            private class Secret : IComparable<Secret> { public int CompareTo(Secret? other) => 1; }

            static bool TryGrow(B b, ref int count, out string text, in double by)
            {
                b.Size += by;
                count++;
                text = "grown to " + b.Size;
                return true;
            }

            static X Bigger(B a, B b) => new() { Size = a.Size + b.Size };
            static void Many(B a, B[] more) => Console.WriteLine(a.Size + " " + more.Length);
            static int Far(B a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, int q, B r) => (int)(a.Size + q + r.Size);
            static string Compare<T>(B b, T other) where T : class, IComparable<T> => $"{b.Size} {other.CompareTo(null)}";
            static unsafe string Point(B b, int* place) => b.Size + " " + *place;
            unsafe delegate string Pointer(X x, int* place);

            static void Main() => Run();

            static unsafe void Run()
            {
                Try grow = TryGrow;
                int count = 1;
                Console.WriteLine($"{grow(new X(), ref count, out string text, 2.5)} {count} {text}");
                Turn<X, X, B> bigger = Bigger;
                Console.WriteLine(bigger(new X(), new X()).Size);
                Long far = Far;
                Console.WriteLine(far(new X(), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 7, new X()));
                Func<X, string> with = "size ".With;
                Console.WriteLine(with(new X()));
                Func<string, X, string> put = Shelf<string>.Put;
                Console.WriteLine(put("cup", new X()));
                Func<X, int, string> take = new Shelf<int>().Take;
                Console.WriteLine(take(new X(), 4));
                Console.WriteLine(Shelf<X>.Private(new X()));
                Func<X, Secret, string> compare = Compare;
                Console.WriteLine(compare(new X(), new Secret()));
                Pointer point = Point;
                Console.WriteLine(point(new X(), &count));
            }
        }
        """);

    [Fact]
    public Task TheRightOverload() => Runs("""
        public class B { public double Size { get; set; } = 0.5; }

        public partial class X : object, B { }

        static class P
        {
            static string Which(object o) => "object";
            static string Which(B b) => "base";
            static string Only(string s) => "string";
            static string Only(B b) => "base";
            static B Make() => new() { Size = 1 };
            static X Make(int size) => new() { Size = size };
            static string Run(Func<X, string> run) => run(new X());
            static string Run(Func<string, string> run) => run("");
            static string Text(string s) => "text";
            static X Grown() => new() { Size = 5 };
            static string Name() => "name";
            static string Get(Func<B> get) => "gets " + get().Size;
            static string Get(Func<string> get) => "gets " + get();
            static string Any<T>(Func<T> get) => typeof(T).Name;

            static void Main()
            {
                Func<X, string> only = Only;
                Console.WriteLine(only(new X()));
                Func<B> make = Make;
                Func<int, B> sized = Make;
                Console.WriteLine($"{make().Size} {sized(4).Size}");
                Console.WriteLine(Run(Text));
                Console.WriteLine(Get(Grown) + ", " + Get(Name) + ", " + Any(Name));
                Func<X, string> which = Which;
                Console.WriteLine(which(new X()));
            }
        }
        """);

    [Fact]
    public Task AsyncMethodsAndInterfaces() => Runs("""
        public class B { public double Size { get; set; } = 0.5; }

        public partial class X : object, B { }

        public interface IVisitor
        {
            string Visit(B b);
            string Twice(B b) => Visit(b) + Visit(b);
            static abstract double Weigh(B b);
        }

        public class Visitor : IVisitor
        {
            public string Visit(B b) => b.Size + ";";
            static double IVisitor.Weigh(B b) => b.Size * 100;
        }

        static class P
        {
            static async Task<double> Later(B b)
            {
                await Task.Yield();
                return b.Size;
            }

            static string Use<T>(T visitor, X x) where T : IVisitor
            {
                Func<X, string> visit = visitor.Visit;
                Func<X, string> twice = visitor.Twice;
                Func<X, double> weigh = T.Weigh;
                return visit(x) + twice(x) + weigh(x);
            }

            static async Task Main()
            {
                X[] all = [new X(), new X { Size = 2 }];
                Console.WriteLine((await Task.WhenAll(all.Select(Later))).Sum());
                Console.WriteLine(Use(new Visitor(), all[1]));
                Visitor? none = null;
                try
                {
                    Func<X, string> visit = ((IVisitor)none!).Visit;
                    Console.WriteLine("no error");
                }
                catch (NullReferenceException)
                {
                    Console.WriteLine("null");
                }
            }
        }
        """);

    [Fact]
    public Task ExtensionMethods() => Runs("""
        public class B
        {
            public int Size = 3;
            public event Action? Moved;
            public void Move() => Moved?.Invoke();
        }

        public partial class X : object, B { }

        static class Extensions
        {
            public static string Show(this B b) => "size " + b.Size;
            public static void Grow(this B b, int by) => b.Size += by;
            public static int Total(this IEnumerable<B> all) => all.Sum(b => b.Size);
            extension(B b) { public int Twice() => b.Size * 2; }
        }

        static class P
        {
            static string F<T>(T b) where T : B
            {
                Func<string> show = b.Show;
                Func<int> twice = b.Twice;
                return show() + twice();
            }

            static void Shrink(this B b) => b.Size--;

            static void Main()
            {
                var x = new X();
                Func<string> show = x.Show;
                Action<int> grow = x.Grow;
                Func<int> twice = x.Twice;
                grow(4);
                Console.WriteLine(show() + ", " + twice() + ", " + F(x));

                List<X> all = [x, new X()];
                Func<int> total = all.Total;
                Console.WriteLine(total());

                x.Moved += x.Shrink;
                x.Move();
                x.Moved -= x.Shrink;
                x.Move();
                Console.WriteLine(x.Size);
            }
        }
        """);
}
