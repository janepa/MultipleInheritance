using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Abstract bases, and overrides of their members: overridden, left to a derived class, or none at all.</summary>
public sealed class AbstractMemberTests : LikeInheritanceTests
{
    [Fact]
    public Task NothingToOverride() => Runs("""
        public abstract class B
        {
            public int N = 3;
            protected int Hidden => N * 2;
            public virtual string V() => "v" + N;
            public string Run() => V() + Hidden;
        }

        public partial class X : object, B { public int Own() => Hidden + N; }
        public class Y : X { public override string V() => "y" + base.V(); }

        static class P
        {
            static void Main()
            {
                var x = new X { N = 4 };
                Console.WriteLine(x.Run() + x.Own());
                B b = new Y();
                Console.WriteLine(b.Run() + b.V());
                Console.WriteLine(b is X);
            }
        }
        """);

    [Fact]
    public Task NothingToOverride_WithOwnConstructors() => Runs("""
        public abstract class B
        {
            public string Log = "b";
            protected B() { Log += Name(); }
            protected virtual string Name() => "n";
        }

        public partial class X : object, B { public X(int n) { Log += n; } public X() : this(7) { Log += "!"; } }
        public class Y(int n) : X(n + 1) { public string Get() => Log; }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().Log);
                Console.WriteLine(new X(2).Log);
                Console.WriteLine(new Y(5).Get());
            }
        }
        """);

    [Fact]
    public Task NothingToOverride_ProtectedMembersAndEvents() => Runs("""
        using System.ComponentModel;
        public abstract class Observable : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler? PropertyChanged;
            protected void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
        public partial class Invoice : object, Observable
        {
            private int _total;
            public int Total { get => _total; set { _total = value; OnChanged(nameof(Total)); } }
        }

        static class P
        {
            static void Main()
            {
                var invoice = new Invoice();
                invoice.PropertyChanged += (sender, e) => Console.WriteLine(e.PropertyName + (sender is Invoice));
                invoice.Total = 5;
                INotifyPropertyChanged changed = invoice;
                changed.PropertyChanged += (_, _) => Console.WriteLine("second");
                invoice.Total = 6;
            }
        }
        """);

    [Fact]
    public Task NothingToOverride_Generic() => Runs("""
        public abstract class Store<T>
        {
            private readonly System.Collections.Generic.List<T> _items = new();
            public void Add(T item) => _items.Add(Convert(item));
            protected virtual T Convert(T item) => item;
            public int Count => _items.Count;
            public T Last => _items[^1];
        }

        public partial class X<T> : object, Store<T> { }
        public class Y : X<string> { protected override string Convert(string item) => item + "!"; }

        static class P
        {
            static void Main()
            {
                var x = new X<int>();
                x.Add(4);
                Console.WriteLine(x.Count + x.Last);
                Store<string> y = new Y();
                y.Add("a");
                Console.WriteLine(y.Last);
            }
        }
        """);

    [Fact]
    public Task NothingToOverride_Record() => Runs("""
        public abstract record B { public int N { get; init; } = 1; public string Text() => "n" + N; }
        public partial record X : B { public int M { get; init; } }
        public partial record Z : object, B { public int M { get; init; } }

        static class P
        {
            static void Main()
            {
                var z = new Z { N = 2, M = 3 };
                Z other = z with { N = 5 };
                Console.WriteLine(z.Text() + other.Text() + (z == other) + (z == other with { N = 2 }));
            }
        }
        """);

    [Fact]
    public Task LeftOpen_MembersOfAllKinds() => Runs("""
        public abstract class B
        {
            public abstract string M(int a, string b = "z", params int[] rest);
            public abstract T G<T>(T value) where T : class;
            public abstract int P { get; protected set; }
            public abstract int I { get; init; }
            public abstract string this[int i] { get; set; }
            public abstract event System.Action? E;
            protected abstract string Hidden(ref int n, out int m, in int k);
            public abstract ref int R { get; }
            public string Run()
            {
                int n = 1;
                P = 5;
                this[2] = "i";
                E += () => { };
                R++;
                return M(1) + G("g") + P + I + this[3] + Hidden(ref n, out int m, 4) + n + m + R;
            }
        }
        public abstract partial class X : object, B
        {
            public string Own()
            {
                int n = 2;
                return M(2, "own", 3) + Hidden(ref n, out _, 1) + this[9];
            }
        }

        public class Y : X
        {
            private string _i = "";
            private int _r = 8;
            public override string M(int a, string b = "z", params int[] rest) => a + b + rest.Length;
            public override T G<T>(T value) => value;
            public override int P { get; protected set; }
            public override int I { get; init; }
            public override string this[int i] { get => _i + i; set => _i = value + i; }
            public override event System.Action? E { add => Console.WriteLine("add"); remove { } }
            protected override string Hidden(ref int n, out int m, in int k) { n += k; m = 6; return "h"; }
            public override ref int R => ref _r;
        }

        static class P
        {
            static void Main()
            {
                var y = new Y { I = 7 };
                B b = y;
                Console.WriteLine(b.Run());
                Console.WriteLine(y.Own());
                X x = y;
                Console.WriteLine(x.P + x.I + x[1]);
            }
        }
        """);

    [Fact]
    public Task DerivedClassOverridesWhatItsBaseClassDoesNot() => Runs("""
        public abstract class B
        {
            public abstract string M();
            public virtual string V() => "v";
            public virtual int P { get; set; } = 1;
            protected virtual string H() => "h";
            public string Run() => M() + V() + P + H();
        }

        public partial class X : object, B { public override string M() => "xm"; }

        public class Y : X
        {
            public override string V() => "y" + base.V();
            public override int P { get => base.P + 1; set => base.P = value * 2; }
            protected override string H() => "yh" + base.H();
        }

        public class Z : Y { public override string M() => "z" + base.M(); public override string V() => "z" + base.V(); }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().Run());
                B b = new Y { P = 3 };
                Console.WriteLine(b.Run() + b.V() + ((X)b).V());
                b = new Z();
                b.P = 5;
                Console.WriteLine(b.Run() + b.P);
            }
        }
        """);

    [Fact]
    public Task LeftOpen_ThroughSeveralClasses() => Runs("""
        public abstract class A
        {
            public abstract string M();
            public abstract string N();
            public abstract int P { get; }
            public string Run() => M() + N() + P;
        }

        public abstract class B : A { public override string M() => "bm"; }
        public abstract partial class X : object, B { public override string M() => "xm" + base.M(); }
        public abstract class Y : X { public override string N() => "yn"; public sealed override int P => 3; }
        public class Z : Y { public override string M() => "z" + base.M(); }

        static class P
        {
            static void Main()
            {
                A a = new Z();
                Console.WriteLine(a.Run());
                Console.WriteLine(((X)a).M() + ((X)a).N());
            }
        }
        """);

    [Fact]
    public Task LeftOpen_InAGenericClass() => Runs("""
        public abstract class B<T>
        {
            public abstract T Make();
            public abstract void Take(System.Collections.Generic.List<T> items);
            public T Run()
            {
                var all = new System.Collections.Generic.List<T>();
                Take(all);
                return all.Count > 0 ? all[0] : Make();
            }
        }

        public abstract partial class X<T> : object, B<T> { }

        public class Y : X<int>
        {
            public override int Make() => 4;
            public override void Take(System.Collections.Generic.List<int> items) { }
        }

        public class Z<T> : X<T> where T : new()
        {
            public override T Make() => new();
            public override void Take(System.Collections.Generic.List<T> items) => items.Add(Make());
        }

        static class P
        {
            static void Main()
            {
                B<int> b = new Y();
                Console.WriteLine(b.Run());
                B<double> d = new Z<double>();
                Console.WriteLine(d.Run());
            }
        }
        """);

    [Fact]
    public Task LeftOpen_Record() => Runs("""
        public abstract record B { public abstract string Name { get; init; } public string Hello() => "hello " + Name; }
        public abstract partial record X : object, B { public int N { get; init; } }
        public record Y : X { public override string Name { get; init; } = "y"; }

        static class P
        {
            static void Main()
            {
                var y = new Y { N = 2, Name = "ann" };
                B b = y with { Name = "bob" };
                Console.WriteLine(b.Hello() + y.Hello());
                Console.WriteLine(y == y with { N = 2 });
                Console.WriteLine(y == y with { Name = "x" });
            }
        }
        """);

    [Fact]
    public Task LeftOpen_WithConstructorArguments() => Runs("""
        public abstract class B(int n = 3) { protected int N => n; public abstract int Twice(); }
        public abstract partial class X : object, B { protected X() { } }
        public class Y : X { public override int Twice() => N * 2; }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new Y().Twice());
            }
        }
        """);

    [Fact]
    public Task InitAccessor() => Runs("""
        public abstract class B
        {
            public virtual int V { get; init; } = 1;
            public abstract string A { get; init; }
            protected internal virtual int Q { get; init; }
            public string Run() => V + A + Q;
        }

        public partial class X : object, B
        {
            private readonly string _a = "none";
            public override int V { get => base.V + 1; init => base.V = value * 10; }
            public override string A { get => _a; init => _a = value + "!"; }
        }
        public class Y : X { public override int V { get => base.V; init => base.V = value + 1; } }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().Run());
                Console.WriteLine(new X { V = 2, A = "a" }.Run());
                B b = new Y { V = 3, A = "y" };
                Console.WriteLine(b.Run() + b.V + b.A);
            }
        }
        """);

    [Fact]
    public Task InitAccessor_AutoProperty() => Runs("""
        public class B { public virtual string Name { get; init; } = "b"; public string Hello() => "hello " + Name; }
        public partial class X : object, B { public override string Name { get; init; } = "x"; }
        public partial class G<T> : object, B { public override string Name { get; init; } = typeof(T).Name; }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().Hello() + new X { Name = "ann" }.Hello());
                B b = new G<int> { Name = "g" };
                Console.WriteLine(b.Hello() + new G<int>().Hello());
            }
        }
        """);

    [Fact]
    public Task PrivateNestedTypes() => Runs("""
        public partial class Outer
        {
            private abstract class Part
            {
                public virtual string Kind { get; init; } = "part";
                protected abstract Tag Mark();
                public string Run() => Kind + Mark().Text;
            }

            private abstract class Plain { public string Hello() => "hello"; }
            private class Tag { public virtual string Text => "tag"; }
            private class Red : Tag { public override string Text => "red"; }
            private abstract partial class Open : object, Part
            {
                public override string Kind { get => base.Kind; init => base.Kind = value + "+"; }
            }

            private class Closed : Open { protected override Tag Mark() => new Red(); }
            private partial class Both : object, Plain { }

            private partial class Own : object, Part
            {
                protected override Red Mark() => new Red();
                public override string Kind { get; init; } = "own";
            }

            public static string All() => new Closed { Kind = "k" }.Run() + new Both().Hello() + new Own().Run() + new Own { Kind = "o" }.Run();
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(Outer.All());
            }
        }
        """);

    [Fact]
    public Task InitAccessor_InTheConstructor() => Runs("""
        public class B { public virtual int V { get; init; } = 1; public string Run() => "v" + V; }

        public partial class X : object, B
        {
            public override int V { get => base.V; init => base.V = value * 2; }
            public X() { base.V = 3; }
            public X(int n) { V = n; }
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().Run() + new X(4).Run() + new X(5) { V = 6 }.Run());
            }
        }
        """);

    [Fact]
    public Task InitAccessor_OfAGenericBase() => Runs("""
        public abstract class B<T>
        {
            public abstract T Value { get; init; }
            public virtual T Other { get; init; } = default!;
            public string Run() => Value + "," + Other;
        }

        public partial class X<T> : object, B<T>
        {
            public override T Value { get; init; } = default!;
            public override T Other { get => base.Other; init => base.Other = value; }
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X<int> { Value = 3, Other = 4 }.Run());
                Console.WriteLine(new X<string> { Value = "v", Other = "o" }.Run());
            }
        }
        """);

    [Fact]
    public Task InitAccessor_Record() => Runs("""
        public record B { public virtual int N { get; init; } = 1; public string Text() => "n" + N; }
        public partial record X : object, B { public override int N { get => base.N; init => base.N = value * 2; } }

        static class P
        {
            static void Main()
            {
                var x = new X { N = 3 };
                X y = x with { N = 4 };
                Console.WriteLine(x.Text() + y.Text());
            }
        }
        """);

    /// <summary>The more specific type only embeds the other one.</summary>
    [Fact]
    public Task ReturnTypeThatEmbeds() => Runs("""
        public abstract class B
        {
            public int Size { get; set; } = 1;
            public abstract B Copy();
            public virtual B? Next => null;
            public B Grow() { B copy = Copy(); copy.Size++; return copy; }
        }

        public partial class X : object, B
        {
            public override X Copy() => new() { Size = Size * 10 };
            public override X? Next => Size > 5 ? null : new X { Size = Size + 5 };
        }

        public class Y : X { public override Y Copy() => new() { Size = Size * 100 }; }

        public partial class Z : object, Y
        {
            public override Z Copy() => new() { Size = base.Copy().Size + 1 };
            public string Own => "z" + Size;
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine($"{new X().Grow().Size} {new Y().Grow().Size} {new Z().Grow().Size} {new Z().Copy().Own}");
                B b = new Z { Size = 2 };
                Console.WriteLine($"{b.Copy() is Z} {((Z)b.Copy()).Own} {b.Next!.Size} {b.Next.Next is null}");
            }
        }
        """);

    [Fact]
    public Task MoreSpecificReturnType() => Runs("""
        public class Part { public virtual string Id => "part"; }
        public class Wheel : Part { public override string Id => "wheel"; }
        public class BigWheel : Wheel { public override string Id => "big"; }

        public abstract class B
        {
            public virtual object Tag() => "b";
            public abstract Part Main { get; }
            public virtual System.Collections.Generic.IEnumerable<object> All(int n) => new object[] { n };
            public string Run()
            {
                string all = "";
                foreach (object o in All(2)) all += o;
                return Tag() + Main.Id + all;
            }
        }

        public partial class X : object, B
        {
            public override string Tag() => "x" + base.Tag();
            public override Wheel Main => new Wheel();
            public override System.Collections.Generic.List<string> All(int n)
            {
                var all = new System.Collections.Generic.List<string>();
                for (int i = 0; i < n; i++) all.Add("s" + i);
                return all;
            }
        }
        public class Y : X { public override BigWheel Main => new BigWheel(); }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.Run() + x.Tag().Length + x.All(3).Count);
                Wheel wheel = x.Main;
                Console.WriteLine(wheel.Id);
                B b = new Y();
                Console.WriteLine(b.Run() + b.Main.Id + ((X)b).Main.Id);
            }
        }
        """);
}
