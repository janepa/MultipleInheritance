using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Generic code that takes a type for a base, together with other features. Each works on its own in <see cref="GenericTests"/>.</summary>
public sealed class GenericCombinationTests : LikeInheritanceTests
{
    [Fact]
    public Task DelegatesAndComparersOfTheBase() => Runs("""
        public class B { public int Size; }

        public partial class X : object, B { }

        static class P
        {
            static void F<T>(T first, List<T> all) where T : B
            {
                Action<B> grow = b => b.Size++;
                Action<T> same = grow;
                same(first);
                all.ForEach(grow);
                Console.WriteLine(first.Size);

                Comparer<B> largestFirst = Comparer<B>.Create((a, b) => b.Size - a.Size);
                all.Sort(largestFirst);
                Console.WriteLine(string.Join(" ", all.Select(b => b.Size)));
                IComparer<T> comparer = largestFirst;
                Console.WriteLine(comparer.Compare(all[0], all[1]));

                var sameSize = EqualityComparer<B>.Create((a, b) => a!.Size == b!.Size, b => b.Size);
                Console.WriteLine(new HashSet<T>(sameSize) { first, all[1], first }.Count);
                Console.WriteLine(all.Distinct(sameSize).Count());
            }

            static void Main() => F(new X { Size = 4 }, [new X { Size = 1 }, new X { Size = 7 }, new X { Size = 1 }]);
        }
        """);

    [Fact]
    public Task InterfacesOfTheBase() => Runs("""
        public interface IMovable { string Move(); string MoveTwice() => Move() + Move(); }

        public class B : IMovable { public int Size = 3; public virtual string Move() => "moved " + Size; }

        public partial class X : object, B { }

        public class Registry<TBase, TList, TItem>(TList list)
            where TBase : B
            where TList : List<TItem>, new()
            where TItem : TBase, IMovable, new()
        {
            public TBase First => list[0];
            public TItem Add() { var item = new TItem { Size = list.Count }; list.Add(item); return item; }
            public class Part<T> where T : TItem { public string Show(T item) => item.Move() + item.Size; }
        }

        public abstract class Trip { public abstract string Go<T>(T item) where T : B; }

        public class ShortTrip : Trip { public override string Go<T>(T item) => P.Both(item); }

        static class P
        {
            // Neither says that T is an IMovable: the base is.
            static string Outer<T>(T b) where T : B, new()
            {
                Func<string> later = () => Both(b) + Only(b);
                return $"{Both(b)}; {Only(b)}; {later()}; {new Registry<B, List<T>, T>([b]).Add().Size}";
            }

            public static string Both<T>(T b) where T : B, IMovable => b.Move() + ((IMovable)b).MoveTwice() + b.Size;
            static string Only<T>(T b) where T : IMovable => b.Move();

            static void Main()
            {
                Console.WriteLine(Outer(new X()));
                Console.WriteLine(new ShortTrip().Go(new X()));
                Console.WriteLine(new Registry<B, List<X>, X>([new X()]).First.Move());
                Console.WriteLine(new Registry<B, List<X>, X>.Part<X>().Show(new X()));
            }
        }
        """);

    [Fact]
    public Task DelegateTypesWithAConstraint() => Runs("""
        public class B { public int Size = 3; }

        public partial class X : object, B { }

        public delegate TResult Job<in T, out TResult>(T item) where T : B;

        static class P
        {
            static void F<T>(T b) where T : B
            {
                Job<B, int> size = item => item.Size;
                Job<T, int> same = size;
                Job<T, T> self = item => item;
                Job<T, B> up = self;
                Console.WriteLine(same(b) + up(b).Size);
            }

            static void Main()
            {
                Job<B, string> show = item => "size " + item.Size;
                Job<X, object> other = show;
                Console.WriteLine(other(new X()));
                F(new X());
            }
        }
        """);

    [Fact]
    public Task FunctionPointers() => Runs("""
        public class B { public int Size = 3; }

        public partial class X : object, B { }

        static unsafe class P
        {
            static int Size(B b) => b.Size;
            static T Same<T>(T b) => b;

            static int F<T>(T b) where T : B
            {
                delegate*<B, int> size = &Size;
                delegate*<T, T> same = &Same<T>;
                return size(b) + same(b).Size;
            }

            static void Main() => Console.WriteLine(F(new X()));
        }
        """);

    [Fact]
    public Task FunctionsInsideFunctionsOfAGenericType() => Runs("""
        public class B { public int Size { get; set; } = 3; }

        public partial class X : object, B { }

        public class Dock<T> where T : B, new()
        {
            public int Run(T first)
            {
                return Local(first) + Make<T>().Size;

                static int Local<TItem>(TItem item) where TItem : B
                {
                    int total = 0;
                    foreach (TItem one in new[] { item, item })
                    {
                        total += Inner(one);
                    }

                    return total;

                    static int Inner<TInner>(TInner inner) where TInner : B => ++inner.Size;
                }

                static TNew Make<TNew>() where TNew : B, new() => new() { Size = 40 };
            }
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new Dock<X>().Run(new X()));
                Console.WriteLine(new Dock<B>().Run(new B()));
            }
        }
        """);

    [Fact]
    public Task TypeParametersOfTypeParameters() => Runs("""
        public class B { public int Size; }

        public partial class X : object, B { }

        public class Fleet<T, TBase>(List<T> all) where T : TBase where TBase : B
        {
            public void Show()
            {
                foreach (B b in all) { b.Size++; Console.WriteLine(b.Size); }
                foreach (TBase b in all) { b.Size *= 3; Console.WriteLine(b.Size); }
            }
        }

        static class P
        {
            static void Main()
            {
                new Fleet<X, B>([new X(), new X { Size = 5 }]).Show();
                new Fleet<X, X>([new X()]).Show();
            }
        }
        """);

    /// <summary>T is a class that embeds a base itself, so it's the constraint that .NET doesn't understand, not the type argument.</summary>
    [Fact]
    public Task AConstraintThatEmbeds() => Runs("""
        public class B { public int Size = 3; public virtual string Name => "B"; }

        public partial class X : object, B { public override string Name => "X"; }

        public class Y : X { }

        static class P
        {
            static string Show(B b) => b.Name + b.Size;
            static string Deeper<T>(T b) where T : B => b.Name + b.Size;

            static void F<T>(T x) where T : X, new()
            {
                List<T> all = [x, new T { Size = 5 }];
                IEnumerable<B> bases = all;
                Func<T, string> show = Show;
                Console.WriteLine(Show(x) + Deeper(x) + show(x));
                Console.WriteLine(string.Join(" ", bases.Select(b => b.Size)) + string.Join(" ", all.Select(Show)));
            }

            static void Main()
            {
                F(new X());
                F(new Y());
            }
        }
        """);

    [Fact]
    public Task AnExpressionTreeNextToATypeOf() => Runs("""
        using System.Linq.Expressions;

        public class B { public int Size = 3; }

        public partial class X : object, B { }

        static class P
        {
            static string F<T>(T b) where T : B
            {
                Expression<Func<B, bool>> isLarge = item => item.Size > 2;
                return $"{isLarge.Compile()(b)} {typeof(List<T>) == typeof(List<X>)}";
            }

            static void Main() => Console.WriteLine(F(new X()));
        }
        """);

    /// <summary>The generated code compares the hidden subclass of the base with the base, whose types both mention T.</summary>
    [Fact]
    public Task AGenericTypeThatOverridesPartOfAGenericBase() => Runs("""
        public class B { public int Size = 3; }

        public partial class X : object, B { }

        public abstract class Box<T>
        {
            public T? Content { get; init; }
            public abstract string Seal { get; }
            public virtual int Count { get; init; } = 1;
            public virtual T? Next() => Content;
            public virtual async IAsyncEnumerable<T?> LoadAsync() { await Task.Yield(); yield return Content; }
        }

        public partial class Crate<T> : object, Box<T> where T : B, new()
        {
            public override string Seal => "crate of " + Next()!.Size;
            public override int Count { get => base.Count + 1; init => base.Count = value * 2; }
        }

        public class Pallet<T> : Crate<T> where T : B, new()
        {
            public override T? Next() => new T { Size = base.Next()!.Size + 1 };
        }

        static class P
        {
            static async Task Main()
            {
                Crate<X> crate = new Pallet<X> { Content = new X { Size = 7 }, Count = 2 };
                Console.WriteLine($"{crate.Seal} {crate.Count} {((Box<X>)crate).Next()!.Size}");
                await foreach (X? x in crate.LoadAsync())
                {
                    Console.WriteLine(x!.Size);
                }
            }
        }
        """);

    [Fact]
    public Task AConstraintOnATypeParameterOfTheClass() => Runs("""
        public class A { public int Size = 3; }

        public partial class B : object, A { }

        public partial class X : object, B { }

        public class Convoy<TLead, TShip> where TLead : B where TShip : A
        {
            public List<TShip> Ships { get; } = [];
            public Convoy<TLead, TShip> With<TAny>(TAny ship) where TAny : TShip { Ships.Add(ship); return this; }
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new Convoy<X, B>().With(new X { Size = 5 }).With(new B()).Ships.Sum(s => s.Size));
                Console.WriteLine(new Convoy<B, A>().With(new X { Size = 5 }).Ships[0] is X);
            }
        }
        """);

    /// <summary>[Inherits&lt;Crate&lt;B&gt;&gt;] on the generated part is read when a list is used as a list of the base.</summary>
    [Fact]
    public Task AttributesThatMentionAGenericType() => Runs("""
        using System.Reflection;

        public class A { public int Size = 3; }

        public partial class B : object, A { }

        public class Crate<T> where T : A
        {
            public T? Content;
            public int Size => Content?.Size ?? 0;
        }

        public partial class BigCrate : object, Crate<B> { }

        [AttributeUsage(AttributeTargets.All)]
        public class UsesAttribute<T> : Attribute
        {
            public object? Any;
            public Type[] Several { get; set; } = [];
            public bool Fits => typeof(T) == typeof(Crate<B>) && Equals(Any, typeof(T)) && Several[0] == typeof(T);
        }

        [Uses<Crate<B>>(Any = typeof(Crate<B>), Several = [typeof(Crate<B>), typeof(int)])]
        public class Harbor<T> where T : A
        {
            [Uses<Crate<B>>(Any = typeof(Crate<B>), Several = [typeof(Crate<B>)])]
            public T? First;
            public int Size => First!.Size;
        }

        static class P
        {
            static bool Fits(MemberInfo member) => member.GetCustomAttribute<UsesAttribute<Crate<B>>>()!.Fits;

            static void Main()
            {
                IReadOnlyList<BigCrate> all = [new BigCrate { Content = new B { Size = 5 } }];
                IEnumerable<Crate<B>> crates = all;
                Console.WriteLine(crates.Sum(c => c.Size));

                var harbor = new Harbor<B> { First = new B() };
                Console.WriteLine($"{harbor.Size} {Fits(harbor.GetType())} {Fits(harbor.GetType().GetField("First")!)}");
            }
        }
        """);

    /// <summary>A method without a body in a class that is copied.</summary>
    [Fact]
    public Task AnAccessorInAGenericClass() => Runs("""
        using System.Runtime.CompilerServices;

        public class B { private int _size = 3; public int Size => _size; }

        public partial class X : object, B { }

        public class Dock<T> where T : B
        {
            public static int Grow(T b)
            {
                Of(b) += 4;
                return b.Size;

                [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_size")]
                static extern ref int Of(B b);
            }
        }

        static class P
        {
            static void Main() => Console.WriteLine(Dock<X>.Grow(new X()));
        }
        """);
}
