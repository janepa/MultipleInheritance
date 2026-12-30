using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Overrides of the virtual and abstract members of embedded bases. See also <see cref="DerivedClassTests"/>.</summary>
public sealed class VirtualMemberTests : ProgramTests
{
    [Fact]
    public Task AbstractTypeWithSeveralBases() => Runs("""
        public abstract partial class Ab : Car, Boat
        {
            public new string Name => "a";

            public abstract int Go();
        }

        public class Dv : Ab
        {
            public override int Go() => 3;
        }

        public sealed partial class Dw : Ab, Engine
        {
            public override int Go() => Power;
        }

        static class P
        {
            static void Main()
            {
                object o = new Dv();
                Chk.Ok(o is Car and Boat and Ab);
                object w = new Dw
                {
                    Power = 2
                };
                Chk.Ok(w is Boat and Engine and Ab { Name: "a" });
                Chk.Eq(2, ((Ab)w).Go());
                Boat b = (Dw)w;
                Chk.Ok(b is Dw and Ab);
            }
        }
        """);

    [Fact]
    public Task ProtectedInternalMembersAndAccessors() => Runs("""
        public class Pi
        {
            protected internal virtual int A() => 1;
            internal virtual int B() => 2;
            private protected virtual int C() => 3;
            public virtual int Pz { get; protected set; } = 5;

            public int Sum()
            {
                Pz = 6;
                return A() + B() + C() + Pz;
            }
        }

        public partial class X : Car, Pi
        {
            protected internal override int A() => base.A() * 10;
            internal override int B() => base.B() * 10;
            private protected override int C() => base.C() * 10;
            public override int Pz { get => base.Pz; protected set => base.Pz = value * 2; }
        }

        static class P
        {
            static void Main() => Chk.Eq(72, new X().Sum());
        }
        """);

    [Fact]
    public Task Override_IsCalledFromBaseConstructor() => Runs("""
        public class Cc
        {
            public string S;
            public Cc()
            {
                S = Init();
            }

            protected virtual string Init() => "b";
        }

        public partial class X : Car, Cc
        {
            string f = "f";
            protected override string Init() => f + "x";
        }

        static class P
        {
            static void Main() => Chk.Eq("fx", new X().S);
        }
        """);

    [Fact]
    public Task OverrideOfMemberThatTwoBasesHave() => Runs("""
        public class V1
        {
            public virtual string W() => "1";
        }

        public class V2
        {
            public virtual string W() => "2";
        }

        public partial class X : Car, V1, V2
        {
            public override string W() => "x";
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Chk.Eq("xx", ((V1)x).W() + ((V2)x).W());
            }
        }
        """);

    [Fact]
    public Task ToStringEqualsAndGetHashCode() => Runs("""
        public class Eqq
        {
            public int I;
            public override bool Equals(object? o) => o is Eqq e && e.I == I;
            public override int GetHashCode() => I;
            public override string ToString() => "eq" + I;
        }

        public partial class X : Car, Eqq
        {
        }

        static class P
        {
            static void Main()
            {
                var x = new X
                {
                    I = 3
                };
                Chk.Eq("eq3", x.AsEqq.ToString());
                Chk.Ok(x.AsEqq.Equals(x));
            }
        }
        """);

    [Fact]
    public Task Override_IsCalledThroughTheBase() => Runs("""
        public partial class X : Car, Plane
        {
            public override string Fly() => "x" + base.Fly();
            public override int Alt { get => base.Alt + 1; set => base.Alt = value * 2; }

            protected override int Secret(int x) => base.Secret(x) * 10;
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Plane p = x;
                Chk.Eq("xfly", p.Fly());
                Chk.Eq("xfly", x.Fly());
                p.Alt = 5;
                Chk.Eq(11, x.Alt);
                Chk.Eq(40, p.CallSecret(3));
                Chk.Ok(p is X);
                Chk.Ok(p.GetType() != typeof(Plane));
            }
        }
        """);

    [Fact]
    public Task GenericMethodWithAConstraint() => Runs("""
        public class G
        {
            public virtual Q Make<Q>()
                where Q : new() => new Q();
            public virtual Q? Get<Q>(Q? q)
                where Q : class => q;
            public virtual Q? Opt<Q>(Q? q) => q;
        }

        public partial class X : Car, G
        {
            public override Q? Get<Q>(Q? q)
                where Q : class => q;
            public override Q? Opt<Q>(Q? q)
                where Q : default => base.Opt(q);
        }

        static class P
        {
            static void Main()
            {
                G g = new X();
                Chk.Eq("s", g.Get("s"));
                Chk.Eq(4, g.Opt(4));
            }
        }
        """);

    [Fact]
    public Task BaseCall_WhenTheRealBaseClassHasAnotherOverload() => Runs("""
        public class R1
        {
            public string Put(int a) => "r" + a;
        }

        public class R2
        {
            public virtual string Put(string a, int b) => "e" + a + b;
            public virtual string Put(string a) => "e" + a;
        }

        public partial class X : R1, R2
        {
            public override string Put(string a, int b) => base.Put(a, b) + "!";
            public override string Put(string a) => base.Put(a) + "?" + base.Put(1);
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Chk.Eq("ea1!", x.Put("a", 1));
                Chk.Eq("ea?r1", x.Put("a"));
            }
        }
        """);

    [Fact]
    public Task NestedAbstractTypeInTheBase() => Runs("""
        public class Q1
        {
            public virtual int V() => 1;
            public abstract class Inner
            {
            }
        }

        public partial class X : Car, Q1
        {
            public override int V() => base.V() + 1;
        }

        static class P
        {
            static void Main() => Chk.Eq(2, ((Q1)new X()).V());
        }
        """);

    [Fact]
    public Task AbstractType() => Runs("""
        public abstract partial class X : Car, Boat
        {
            public new string Name => "x";

            public abstract int F();
        }

        public class Y : X
        {
            public override int F() => 1;
        }

        static class P
        {
            static void Main()
            {
                var y = new Y();
                Chk.Ok((object)y is Boat);
                Boat b = y;
                Chk.Ok(b is Y);
                Chk.Ok(b is X);
                var z = b as Y;
                Chk.Ok(z == y);
                Chk.Ok((Y)(object)b == y);
            }
        }
        """);

    [Fact]
    public Task SealedType() => Runs("""
        public sealed partial class X : Car, Boat
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                Boat b = new X();
                Chk.Ok(b is X);
                Chk.Ok(b as X != null);
                Chk.Ok((X)b != null);
                Car c = new X();
                Chk.Ok(c is Boat);
            }
        }
        """);

    [Fact]
    public Task OverridesOfUnusualSignatures() => Runs("""
        public class Odd
        {
            public int Count;
            public virtual T? Maybe<T>(T? value) => value;
            public virtual T? MaybeClass<T>(T? value) where T : class => value;
            public virtual T? MaybeStruct<T>(T? value) where T : struct => value;
            public virtual U Pick<T, U>(T from, U other) where T : Exception, new() where U : notnull => other;
            public virtual void Spans(scoped ReadOnlySpan<int> a, params ReadOnlySpan<string> rest) => Count = a.Length + rest.Length;
            public virtual Span<char> Cut(Span<char> text) => text[1..];
            public virtual unsafe int* Raw(int* p) => p + 1;
            public virtual unsafe delegate*<int, int> Function(delegate*<int, int> f) => f;
            public virtual int Half { get; private set; } = 3;
            public virtual int Quarter { protected get; set; } = 4;
            public int Sum() => Half + Quarter;
        }

        public partial class All : Car, Odd
        {
            public override T? Maybe<T>(T? value) where T : default => base.Maybe(value);
            public override T? MaybeClass<T>(T? value) where T : class => base.MaybeClass(value);
            public override T? MaybeStruct<T>(T? value) => base.MaybeStruct(value);
            public override U Pick<T, U>(T from, U other) => base.Pick(from, other);
            public override void Spans(scoped ReadOnlySpan<int> a, params ReadOnlySpan<string> rest)
            {
                base.Spans(a, rest);
                Count++;
            }

            public override Span<char> Cut(Span<char> text) => base.Cut(text)[1..];
            public override unsafe int* Raw(int* p) => base.Raw(p) + 1;
            public override unsafe delegate*<int, int> Function(delegate*<int, int> f) => base.Function(f);
            public override int Half => base.Half * 2;
            public override int Quarter { protected get => base.Quarter * 2; set => base.Quarter = value; }
        }

        public partial class Loose : Car, Odd { }

        public class Under : Loose
        {
            public override T? Maybe<T>(T? value) where T : default => default;
            public override unsafe int* Raw(int* p) => base.Raw(p) + 2;
            public override int Quarter { protected get => base.Quarter * 3; set => base.Quarter = value; }
        }

        static class P
        {
            static unsafe long Moved(Odd odd) => (long)odd.Raw(null);

            static void Main()
            {
                Odd all = new All();
                Chk.Eq("a", all.Maybe("a"));
                Chk.Eq("b", all.MaybeClass("b"));
                Chk.Eq(1, all.MaybeStruct<int>(1));
                Chk.Eq(4, all.Pick(new Exception(), 4));
                all.Spans([1, 2], "x");
                Chk.Eq(4, all.Count);
                Chk.Eq("c", all.Cut("abc".ToCharArray()).ToString());
                Chk.Eq(8L, Moved(all));
                Chk.Eq(14, all.Sum());

                Odd under = new Under();
                Chk.Eq(null, under.Maybe("a"));
                Chk.Eq(12L, Moved(under));
                Chk.Eq(15, under.Sum());
            }
        }
        """);

    [Fact]
    public Task InitAccessorsOverriddenOnTwoLevels() => Runs("""
        public class Doc
        {
            public virtual string Title { get; init; } = "t";
            public virtual int Pages { get; init; } = 1;
            public string Text() => Title + Pages;
        }

        public partial class Book : Car, Doc
        {
            public override string Title { get => base.Title; init => base.Title = value + "!"; }
        }

        public class Novel : Book
        {
            public override string Title { get => base.Title; init => base.Title = "N:" + value; }
            public override int Pages { get => base.Pages + 1; init => base.Pages = value * 2; }
        }

        static class P
        {
            static void Main()
            {
                Doc novel = new Novel { Title = "x", Pages = 3 };
                Chk.Eq("N:x!7", novel.Text());
                Doc book = new Book { Title = "y" };
                Chk.Eq("y!1", book.Text());
            }
        }
        """);

    [Fact]
    public Task OverridesInheritTheConstraints() => Runs("""
        public class Store<K> where K : Exception
        {
            public virtual string Show<T>(T item) where T : K => item.Message;
            public virtual T Make<T>() where T : new() => new T();
            public virtual T? Try<T>() where T : new() => default;
            public virtual T Same<T>(T item) where T : class, new() => item;
            public virtual int Compare<T>(T a, T b) where T : IComparable<T> => a.CompareTo(b);
            public virtual string Both<T, U>(T from, U to) where T : Exception, new() where U : notnull => from.Message + to;
            public virtual string Any<T>(scoped T item) where T : allows ref struct => typeof(T).Name;
        }

        public class Shelf<K> : Store<K> where K : Exception
        {
            public override string Show<T>(T item) => "shelf " + base.Show(item);
        }

        // The overrides use what the constraints allow.
        public partial class Own : Car, Shelf<IOException>
        {
            public override string Show<T>(T item) => item.HResult.GetType().Name + " " + base.Show(item);
            public override T Make<T>() => new T();
            public override T? Try<T>() where T : default => new T();
            public override T Same<T>(T item) => new T();
            public override int Compare<T>(T a, T b) => -a.CompareTo(b);
            public override string Both<T, U>(T from, U to) => new T().GetType().Name + to.GetHashCode();
            public override string Any<T>(scoped T item) => "own " + base.Any(item);
        }

        public partial class Open<K> : Car, Store<K> where K : Exception
        {
            public override string Show<T>(T item) => "open " + item.Message;
        }

        static class P
        {
            static void Main()
            {
                Store<IOException> own = new Own();
                var error = new FileNotFoundException("lost");
                Chk.Eq("Int32 shelf lost", own.Show(error));
                Chk.Eq(0, own.Make<int>());
                Chk.Ok(own.Try<Car>() is not null);
                Chk.Ok(own.Same(error) != error);
                Chk.Eq(1, own.Compare(1, 2));
                Chk.Eq("Exception5", own.Both(new Exception(), 5));
                Chk.Eq("own Span`1", own.Any(new Span<int>()));
                Store<Exception> open = new Open<Exception>();
                Chk.Eq("open lost", open.Show(error));
            }
        }
        """);

    [Fact]
    public Task OverridesWithTypeParametersInsideOtherTypes() => Compiles("""
        public unsafe class Hull
        {
            public virtual void Fill<T>(List<T>.Enumerator items) { }
            public virtual void Copy<T>(T* items) where T : unmanaged { }
        }

        public unsafe partial class Amphibian : Car, Hull
        {
            public override void Fill<U>(List<U>.Enumerator items) { }
            public override void Copy<U>(U* items) { }
        }
        """);
}
