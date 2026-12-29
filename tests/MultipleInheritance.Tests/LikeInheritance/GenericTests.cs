using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>
/// Generic code that takes a type for a base: constraints, type arguments that C# finds itself, lists and delegates.
/// .NET knows none of this for an embedded base, so the weaver makes it work.
/// </summary>
public sealed class GenericTests : LikeInheritanceTests
{
    [Fact]
    public Task Operators() => Runs("""
        public class B : IComparable<B>
        {
            public double Size { get; set; } = 0.5;
            public static double operator +(B a, B b) => a.Size + b.Size;
            public static bool operator >(B a, B b) => a.Size > b.Size;
            public static bool operator <(B a, B b) => a.Size < b.Size;
            public static implicit operator double(B b) => b.Size;
            public int CompareTo(B? other) => Size.CompareTo(other!.Size);
        }

        public partial class X : object, B { }

        static class P
        {
            static string F<T>(T a, T b) where T : B, new()
            {
                double d = a;
                double e = b + 1.0;
                return $"{a + b} {d} {e} {a.CompareTo(b)} {a > b} {a < b} {a == b} {a == new T()}";
            }

            static void Main() => Console.WriteLine(F(new X(), new X { Size = 2 }));
        }
        """);

    [Fact]
    public Task EventsIndexersAndCompoundAssignment() => Runs("""
        public class B
        {
            private readonly int[] _log = new int[3];
            public double Size { get; set; } = 0.5;
            public string? Label { get; set; }
            public int Count;
            public event Action? Hit;
            public void Bump() => Hit?.Invoke();
            public int this[int i] { get => _log[i]; set => _log[i] = value; }
            public ref int Slot(int i) => ref _log[i];
        }

        public partial class X : object, B { }

        static class P
        {
            static string F<T>(T b) where T : B
            {
                int hits = 0;
                b.Hit += () => hits++;
                b.Bump();
                b.Bump();
                b[1] = 5;
                b[1] += 2;
                b[2]++;
                b.Slot(0) = 9;
                b.Size *= 3;
                b.Label ??= "new";
                b.Label += "!";
                b.Count += b[1];
                ref int count = ref b.Count;
                count++;
                return $"{hits} {b[0]} {b[1]} {b[2]} {b.Size} {b.Label} {b.Count} {b?.Label?.Length}";
            }

            static void Main() => Console.WriteLine(F(new X()));
        }
        """);

    [Fact]
    public Task ArraysSpansAndTuples() => Runs("""
        public class B { public double Size { get; set; } = 0.5; }

        public partial class X : object, B { }

        public record Pair<T>(T First, T Second) where T : B
        {
            public double Sum => First.Size + Second.Size;
        }

        static class P
        {
            static string F<T>(T[] all, params ReadOnlySpan<T> more) where T : B
            {
                double sum = 0;
                foreach (T one in all)
                {
                    sum += one.Size;
                }

                for (int i = 0; i < more.Length; i++)
                {
                    sum += more[i].Size;
                }

                (T first, double size) = (all[0], all[^1].Size);
                first.Size = 7;
                T[] part = all[..1];
                var pair = new Pair<T>(first, all[1]);
                Pair<T> other = pair with { Second = first };
                return $"{sum} {size} {part[0].Size} {pair.Sum} {other.Sum} {pair == other} {all.Max(b => b.Size)}";
            }

            static void Main() => Console.WriteLine(F([new X(), new X { Size = 2 }], new X { Size = 10 }));
        }
        """);

    [Fact]
    public Task PatternsAndConversions() => Runs("""
        public interface IThing { }

        public class B
        {
            public double Size { get; set; } = 0.5;
            public string? Label;
            public void Deconstruct(out double size, out string? label) => (size, label) = (Size, Label);
        }

        public partial class X : object, B, IThing { }

        static class P
        {
            static double Size(B b) => b.Size;

            static string F<T>(T t) where T : B
            {
                B asBase = t;
                object asObject = t;
                T back = (T)asBase;
                string kind = t switch
                {
                    { Size: > 100 } => "big",
                    { Label: "x" } => "x",
                    (> 0.4, null) => "small",
                    _ => "other",
                };
                return $"{Size(t)} {asBase.Size} {ReferenceEquals(back, t)} {asObject is B { Size: 0.5 }} {asObject is T} {t is IThing} {(t as B).Size} {kind} {t is B b && b.Size > 1}";
            }

            static void Main() => Console.WriteLine(F(new X()));
        }
        """);

    [Fact]
    public Task AsyncIteratorsAndClosures() => Runs("""
        public class B
        {
            public double Size { get; set; } = 0.5;
            public virtual string Name() => "B";
        }

        public partial class X : object, B
        {
            public override string Name() => "X";
        }

        static class P
        {
            static IEnumerable<T> Grow<T>(IEnumerable<T> all) where T : B
            {
                foreach (T one in all)
                {
                    one.Size++;
                    yield return one;
                }
            }

            static async IAsyncEnumerable<string> Names<T>(T[] all) where T : B
            {
                foreach (T one in all)
                {
                    await Task.Yield();
                    yield return one.Name() + one.Size;
                }
            }

            static async Task<double> Later<T>(T one) where T : B
            {
                double before = one.Size;
                await Task.Yield();
                one.Size += 2;
                try
                {
                    await Task.Delay(1);
                    return one.Size + before;
                }
                finally
                {
                    one.Size = 0;
                }
            }

            static Func<double> Counter<T>(T one) where T : B
            {
                double Next(double by) => one.Size += by;
                return () => Next(1) + Next(2);
            }

            static async Task Main()
            {
                X[] all = [new X(), new X { Size = 2 }];
                Console.WriteLine(Grow(all).Sum(b => b.Size));
                await foreach (string name in Names(all))
                {
                    Console.WriteLine(name);
                }

                Console.WriteLine(await Later(all[0]));
                Console.WriteLine(Counter(all[0])());
                Func<string> bound = Bind(all[1]);
                Console.WriteLine(bound());
            }

            static Func<string> Bind<T>(T one) where T : B => one.Name;
        }
        """);

    [Fact]
    public Task GenericClassesInheritAndImplement() => Runs("""
        public class B { public double Size { get; set; } = 0.5; public override string ToString() => "b" + Size; }

        public partial class X : object, B { public override string ToString() => "x" + Size; }

        public interface IStore<T> where T : B
        {
            void Add(T item);
            double Total { get; }
            double Twice() => Total * 2;
        }

        public class Store<T> : IStore<T>, IEnumerable<T> where T : B
        {
            protected readonly List<T> Items = [];
            public static int Created;
            public Store() => Created++;
            public event Action<T>? Added;
            public T? Last { get; private set; }
            public double Total => Items.Sum(i => i.Size);
            public virtual void Add(T item)
            {
                Items.Add(item);
                Last = item;
                Added?.Invoke(item);
            }

            public IEnumerator<T> GetEnumerator() => Items.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

            public class Shelf { public T? Item; public double Size => Item is null ? 0 : Item.Size; }
        }

        public class DoubleStore<T> : Store<T> where T : B, new()
        {
            public override void Add(T item)
            {
                base.Add(item);
                base.Add(new T { Size = item.Size });
            }
        }

        public class XStore : DoubleStore<X>
        {
            public double First => Items[0].Size;
        }

        static class P
        {
            static double Fill<T>(IStore<T> store, T item) where T : B
            {
                store.Add(item);
                return store.Twice();
            }

            static void Main()
            {
                var store = new DoubleStore<X>();
                store.Added += x => Console.WriteLine("added " + x);
                Console.WriteLine(Fill(store, new X()));
                Console.WriteLine($"{store.Last} {store.Count()} {Store<X>.Created} {Store<B>.Created}");
                Console.WriteLine(new Store<X>.Shelf { Item = store.Last }.Size);
                var own = new XStore { new X { Size = 3 } };
                Console.WriteLine(own.First + own.Total);
                object o = own;
                Console.WriteLine($"{o is Store<X>} {o is Store<B>} {o is IStore<X>} {o is IEnumerable<B>}");
            }
        }
        """);

    [Fact]
    public Task VirtualGenericMethods() => Runs("""
        public class B { public double Size { get; set; } = 0.5; }

        public partial class X : object, B { }

        public interface IVisitor { string Visit<T>(T item) where T : B; }

        public abstract class Visitor : IVisitor
        {
            public abstract string Visit<T>(T item) where T : B;
            public virtual string Twice<TItem>(TItem item) where TItem : B => Visit(item) + Visit(item);
        }

        public class Sizes : Visitor
        {
            public override string Visit<TAny>(TAny item) => item.Size + ";";
        }

        public class Loud : Sizes
        {
            public override string Twice<T>(T item) => "loud " + base.Twice(item);
        }

        public class Hidden : IVisitor
        {
            string IVisitor.Visit<T>(T item) => "hidden " + item.Size;
        }

        public class Plain { public string Visit<T>(T item) where T : B => "plain " + item.Size; }

        public class Inherited : Plain, IVisitor { }

        static class P
        {
            static void Main()
            {
                IVisitor[] all = [new Sizes(), new Loud(), new Hidden(), new Inherited()];
                foreach (IVisitor visitor in all)
                {
                    Console.WriteLine(visitor.Visit(new X()));
                }

                Console.WriteLine(new Loud().Twice(new X()));
                Console.WriteLine(new Sizes().Twice(new B()));
            }
        }
        """);

    [Fact]
    public Task TypesThatAreTheirOwnArgument() => Runs("""
        public class B<TSelf> where TSelf : B<TSelf>
        {
            public TSelf? Next;
            public int Value = 1;
            public TSelf With(int value)
            {
                Value = value;
                return (TSelf)this;
            }

            public int Total => Value + (Next is null ? 0 : Next.Total);
        }

        public partial class X : object, B<X> { }

        static class P
        {
            static int Sum<T>(T node) where T : B<T> => node.Total;

            static void Main()
            {
                X first = new X { Next = new X().With(5) }.With(2);
                Console.WriteLine($"{first.Total} {Sum(first)} {first.Next!.Value}");
            }
        }
        """);

    [Fact]
    public Task CollectionsAreCovariant() => Runs("""
        public class B { public double Size = 0.5; }

        public partial class X : object, B { }

        public class Fleet : List<X> { }

        static class P
        {
            static double Sum(IEnumerable<B> all) => all.Sum(b => b.Size);
            static double At(IReadOnlyList<B> all, int i) => all[i].Size;
            static int Count(IReadOnlyCollection<B> all) => all.Count;
            static IEnumerable<B> Return(X[] all) => all;
            static IEnumerable<B> Large(List<X> all) => all.Where(x => x.Size > 1);
            static IEnumerable<B> Either(bool first, List<X> a, X[] b) => first ? a : b;

            static async IAsyncEnumerable<X> Later(List<X> all)
            {
                foreach (X x in all)
                {
                    await Task.Yield();
                    yield return x;
                }
            }

            static async Task Main()
            {
                List<X> list = [new X(), new X { Size = 3 }];
                X[] array = [.. list, new X { Size = 5 }];
                Console.WriteLine($"{Sum(list)} {Sum(array)} {At(list, 1)} {Count(list)} {Count(array)}");
                Console.WriteLine($"{Return(array).Count()} {Large(list).Count()} {Sum(Either(true, list, array))} {Sum(Either(false, list, array))}");
                Console.WriteLine(Sum(new Fleet { new X { Size = 9 } }));

                var all = new List<B> { new B() };
                all.AddRange(list);
                all.InsertRange(0, array);
                Console.WriteLine($"{all.Count} {all.Concat(list).Count()} {all.Union(list).Count()} {all.Except(list).Count()} {all.SequenceEqual(list)}");

                IEnumerable<B> live = list;
                list.Add(new X { Size = 7 });
                Console.WriteLine($"{Sum(live)} {((List<X>)live).Count} {live is List<X>} {live is IReadOnlyList<B>}");

                IEnumerable<B> ofArray = array;
        Console.WriteLine($"{((X[])ofArray).Length} {(ofArray as X[])!.Length} {ofArray is X[]} {ofArray is List<X>} {ofArray as List<X> is null}");

        B[] copy = [.. list];
                List<B> grown = [new B(), .. array, .. list];
                HashSet<B> set = [.. list];
                Console.WriteLine($"{copy.Length} {copy[1].Size} {grown.Count} {grown[^1].Size} {set.Contains(list[0])}");

                IAsyncEnumerable<B> later = Later(list);
                double sum = 0;
                await foreach (B b in later)
                {
                    sum += b.Size;
                }

                Console.WriteLine(sum);
                IEnumerable<IEnumerable<B>> nested = new List<List<X>> { list };
                Console.WriteLine(nested.Sum(Sum));
                ILookup<bool, X> lookup = list.ToLookup(x => x.Size > 1);
                Console.WriteLine(Sum(lookup[true]));
                Dictionary<string, X> named = list.ToDictionary(x => x.Size.ToString());
                Console.WriteLine(Sum(named.Values));
            }
        }
        """);

    [Fact]
    public Task DelegatesAndComparersAreVariant() => Runs("""
        public class B { public double Size = 0.5; }

        public partial class X : object, B { }

        public class BySize : IComparer<B>, IEqualityComparer<B>
        {
            public int Compare(B? a, B? b) => a!.Size.CompareTo(b!.Size);
            public bool Equals(B? a, B? b) => a?.Size == b?.Size;
            public int GetHashCode(B b) => b.Size.GetHashCode();
        }

        public class Source
        {
            public event Action<X>? Made;
            public void Make(X x) => Made?.Invoke(x);
        }

        static class P
        {
            static void Main()
            {
                Func<X> make = () => new X { Size = 2 };
                Func<B> makeBase = make;
                Action<B> grow = b => b.Size *= 2;
                Action<X> growOne = grow;
                Func<B, X> both = b => new X { Size = b.Size + 1 };
                Func<X, B> swapped = both;
                var x = new X();
                growOne(x);
                Console.WriteLine($"{makeBase().Size} {x.Size} {swapped(x).Size} {((Func<X>)makeBase)().Size} {(Func<X>)makeBase == make}");

                var source = new Source();
                source.Made += grow;
                source.Made += grow;
                source.Make(x);
                source.Made -= grow;
                source.Make(x);
                Console.WriteLine(x.Size);

                List<X> list = [new X { Size = 3 }, new X(), new X()];
                list.Sort(new BySize());
                Console.WriteLine($"{list[^1].Size} {list.Distinct(new BySize()).Count()} {list.OrderDescending(new BySize()).First().Size}");
                Console.WriteLine(new HashSet<X>(list, new BySize()).Count);
                Predicate<B> isLarge = b => b.Size > 1;
                Console.WriteLine(list.FindIndex(isLarge));
            }
        }
        """);

    [Fact]
    public Task TypeArgumentsComeFromTheBase() => Runs("""
        public class B<T>
        {
            public T? Content;
            public Dictionary<string, T> Named = [];
        }

        public partial class X : object, B<int> { }

        public partial class Y<T> : object, B<List<T>> { }

        public static class Extensions
        {
            public static string Describe<T>(this B<T> box) => typeof(T).Name + box.Content;
        }

        static class P
        {
            static T? Open<T>(B<T> box) => box.Content;
            static string Two<T, U>(B<T> first, B<U> second) => typeof(T).Name + typeof(U).Name;
            static string Item<T>(B<List<T>> box) => typeof(T).Name;

            static void Main()
            {
                int content = Open(new X { Content = 5 });
                Console.WriteLine(content);
                Console.WriteLine(new X { Content = 6 }.Describe());
                Console.WriteLine(Two(new X(), new Y<string>()));
                Console.WriteLine(Item(new Y<char>()));
            }
        }
        """);

    /// <summary>C# doesn't allow 'where TOnly : class, C' in the generated code.</summary>
    [Fact]
    public Task ConstraintsOnTheTypeParametersOfTheBase() => Runs("""
        public class C { public int Size = 1; }

        public class D : C { }

        public class B<T, TOther> where T : class
        {
            public List<T> All { get; } = [];
            public virtual IEnumerable<TOnly> Only<TOnly>() where TOnly : class, T => All.OfType<TOnly>();
            public TOnly Add<TOnly>(TOnly item) where TOnly : class, T, TOther { All.Add(item); return item; }
        }

        public partial class X : object, B<C, C> { }

        public partial class Y : object, B<C, C>
        {
            public override IEnumerable<TOnly> Only<TOnly>() => base.Only<TOnly>().Reverse();
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.Add(new D { Size = 2 });
                x.Add(new C());
                Console.WriteLine($"{x.Only<D>().Single().Size} {x.Only<C>().Count()}");
                var y = new Y();
                y.Add(new C());
                y.Add(new D { Size = 3 });
                Console.WriteLine(((B<C, C>)y).Only<C>().First().Size);
            }
        }
        """);

    [Fact]
    public Task WhatDoesNotFitIsAnError() => Reports("CS0029 CS0266 CS0311 CS0411 CS1503", """
        public class B { public double Size = 0.5; }

        public class Box<T> { }

        public class Other { }

        public partial class X : object, B { }

        static class P
        {
            static void Take<T>(T b) where T : Other { }
            static void Open<T>(Box<T> box) { }
            static void All(IEnumerable<Other> all) { }

            static void M(X x, List<X> list, List<B> bases, IEnumerable<B> all, Func<B> make)
            {
                Take(x);
                Open(x);
                All(list);
                List<B> same = list;
                IEnumerable<X> down = bases;
                X[] array = all;
                Func<X> makeDown = make;
                IList<B> writable = list;
            }
        }
        """);

    [Fact]
    public Task OverrideOfAConstrainedMethod_EmbeddedAgain() => Runs("""
        public class B<T>
        {
            public virtual string OfClass<Q>(Q q)
                where Q : class => "B";
            public virtual string New<Q>()
                where Q : new() => "B" + new Q();
            public virtual string Related<Q, R>(Q q, R r)
                where Q : class
                where R : List<Q> => "B" + r.Count;
            public virtual Q? OfStruct<Q>(Q? q)
                where Q : struct => q;
        }

        public partial class X : object, B<int>
        {
            public override string OfClass<Q>(Q q) => "X" + base.OfClass(q);
            public override string New<Q>() => "X" + base.New<Q>();
            public override string Related<U, V>(U q, V r) => "X" + base.Related(q, r);
            public override U? OfStruct<U>(U? q) => null;
        }

        public partial class Z : object, X
        {
            public override string New<Q>() => "Z" + base.New<Q>();
        }

        static class P
        {
            static void Main()
            {
                var z = new Z();
                X x = z;
                B<int> b = x;
                Console.WriteLine(z.OfClass("a") + x.OfClass("a") + b.OfClass("a"));
                Console.WriteLine(z.New<int>() + x.New<int>() + b.New<int>());
                Console.WriteLine(z.Related("a", new List<string>()) + b.Related("a", new List<string>()));
                Console.WriteLine(z.OfStruct<int>(1) is null && b.OfStruct<int>(1) is null);
            }
        }
        """);

    [Fact]
    public Task ExplicitInterfaceOfAConstrainedType() => Runs("""
        public interface ICheck<in T>
        {
            string Check(T item);
        }

        public class B { }

        public partial class X : object, B { }

        public class Box<T>
            where T : B
        {
            public string Name => typeof(T).Name;
        }

        public class Checker : ICheck<Box<X>>
        {
            string ICheck<Box<X>>.Check(Box<X> item) => "checked " + item.Name;
        }

        static class P
        {
            static void Main()
            {
                ICheck<Box<X>> check = new Checker();
                Console.WriteLine(check.Check(new Box<X>()));
            }
        }
        """);
}
