using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Overrides of the members of the base, in a class derived from the type.</summary>
public sealed class DerivedClassTests : LikeInheritanceTests
{
    [Fact]
    public Task OverridesWhatTheTypeDoesNot() => Runs("""
        public class Barge
        {
            public virtual void Anchor() => Console.WriteLine("barge anchors");
            public virtual void Sail() => Console.WriteLine("barge sails");
            public virtual void Sail(int miles) => Console.WriteLine("barge sails " + miles);
            public void Trip() { Anchor(); Sail(); Sail(3); }
        }

        public partial class Ferry : object, Barge
        {
            public sealed override void Anchor() { Console.WriteLine("ferry"); base.Anchor(); }
            public void Work() { Sail(); base.Sail(); base.Sail(1); }
        }

        public partial class CarFerry : Ferry
        {
            public override void Sail() { Console.WriteLine("car ferry"); base.Sail(); }
        }

        public class NightFerry : CarFerry
        {
            public sealed override void Sail() { Console.WriteLine("night"); base.Sail(); }
            public override void Sail(int miles) => base.Sail(miles * 2);
        }

        static class P
        {
            static void Main()
            {
                foreach (Ferry ferry in new Ferry[] { new(), new CarFerry(), new NightFerry() })
                {
                    Console.WriteLine("-- " + ferry.GetType().Name);
                    ferry.Sail();
                    ferry.Sail(2);
                    ferry.Work();
                    ferry.Trip();
                    Barge barge = ferry;
                    barge.Trip();
                    barge.Sail(5);
                    Action<int> sail = barge.Sail;
                    sail(7);
                }
            }
        }
        """);

    [Fact]
    public Task OverridesPropertiesEventsIndexersAndGenericMethods() => Runs("""
        public class Store
        {
            private readonly int[] _items = new int[4];
            public virtual string Name { get; set; } = "store";
            public virtual int Count { get; private set; } = 1;
            public virtual int Size { get; protected set; } = 2;
            public virtual int Year { get; init; } = 3;
            protected virtual int Secret { get; set; } = 4;
            public virtual int this[int i] { get => _items[i]; set => _items[i] = value; }
            public virtual event Action<int>? Changed;
            public virtual T Make<T>(T value, params object[] more) where T : notnull
            {
                Console.WriteLine(typeof(T) + " " + more.Length); return value;
            }
            protected virtual void Raise(int i, ref int count, out string text, in long n = 5)
            {
                Changed?.Invoke(i); count++; text = "t" + n;
            }
            public virtual ref int First => ref _items[0];
            public virtual void Reset() { }
            public string All()
            {
                int count = 0;
                Raise(9, ref count, out string text);
                Name += "+"; Secret++; Count++; Size++; this[1] += 5; First += 2;
                return $"{Name} {Count} {Size} {Year} {Secret} {this[1]} {First} {count} {text} {Make('c', 1, 2)}";
            }
        }

        public partial class Shop : object, Store
        {
            public override void Reset() => Console.WriteLine("reset");
        }

        public class Kiosk : Shop
        {
            public override string Name { get => "[" + base.Name + "]"; set { Console.WriteLine("name " + value); base.Name = value; } }
            public override int Count => base.Count + 100;
            public override int Size { get => base.Size + 10; protected set => base.Size = value; }
            protected override int Secret { get => base.Secret * 2; set => base.Secret = value; }
            public override int this[int i] { get => base[i] + 1; set => base[i] = value; }
            public override event Action<int>? Changed { add
            {
                Console.WriteLine("add"); base.Changed += value;
            }
            remove => base.Changed -= value; }
            public override T Make<T>(T value, params object[] more) { Console.WriteLine("make"); return base.Make(value, more); }
            protected override void Raise(int i, ref int count, out string text, in long n)
            {
                base.Raise(i + 1, ref count, out text, n); count++;
            }
            public override ref int First { get { Console.WriteLine("first"); return ref base.First; } }
        }

        static class P
        {
            static void Main()
            {
                foreach (Shop shop in new Shop[] { new(), new Kiosk() })
                {
                    shop.Changed += i => Console.WriteLine("changed " + i);
                    Console.WriteLine(shop.All());
                    Store store = shop;
                    Console.WriteLine(store.All());
                    Console.WriteLine(store.Name + store.Count + store.Size + store[1] + store.First);
                }
            }
        }
        """);

    [Fact]
    public Task BaseConstructor_CallsVirtualMembers() => Runs("""
        public class Barge
        {
            public string Log = "";
            public int Draft;
            public Barge() { Launch(); Paint("red"); Name = "x"; }
            public virtual string Name { get; set; }
            public virtual void Launch() { Log += "launch;"; Draft++; }
            public virtual void Paint(string color) => Log += color + ";";
        }

        public partial class Ferry : object, Barge
        {
            public override void Launch() { base.Launch(); Log += "ferry;"; }
        }

        public class CarFerry : Ferry
        {
            public override void Paint(string color) { base.Paint("dark " + color); Log += (this is Barge) + ";"; }
            public override string Name { get => base.Name + "!"; set => base.Name = value + "?"; }
        }

        static class P
        {
            static void Main()
            {
                var ferry = new CarFerry();
                Console.WriteLine(ferry.Log + ferry.Draft + ferry.Name);
                Console.WriteLine(((Barge)ferry).Log + new Ferry().Log);
            }
        }
        """);

    [Fact]
    public Task WhatCannotBeOverridden_IsAnError() => Reports("CS0239 CS0115", """
        public class Barge
        {
            public virtual void Anchor() { }
            public virtual void Sail() { }
        }

        public partial class Ferry : object, Barge
        {
            public sealed override void Anchor() { }
        }

        public class CarFerry : Ferry
        {
            public override void Anchor() { }
            public override void Fly() { }
        }
        """);

    [Fact]
    public Task HidesAMember() => Runs("""
        public class Barge
        {
            public virtual void Anchor() { }
            public virtual void Sail() => Console.WriteLine("barge");
            public void Sink() => Console.WriteLine("sinks");
            public void Trip() => Sail();
        }

        public partial class Ferry : object, Barge { public override void Anchor() { } }
        public class CarFerry : Ferry { public new void Sail() => Console.WriteLine("car ferry"); public new void Sink() { } }
        public class NightFerry : Ferry { public new virtual void Sail() => Console.WriteLine("night ferry"); }

        static class P
        {
            static void Main()
            {
                new CarFerry().Sail(); ((Ferry)new CarFerry()).Sail(); new CarFerry().Trip();
                new NightFerry().Sail(); new NightFerry().Trip();
            }
        }
        """);

    [Fact]
    public Task GenericTypesAndConstraints() => Runs("""
        public class Repository<T> where T : class, new()
        {
            public virtual T Create() => new();
            public virtual IEnumerable<TResult> Map<TResult>(Func<T, TResult> map) where TResult : struct { yield return map(Create()); }
            public virtual TKey? Key<TKey>(T item) where TKey : class => null;
            public virtual void Clear() { }
            public string Test() => string.Join(",", Map(x => x.ToString()!.Length)) + (Key<string>(Create()) ?? "none");
        }
        public class Item { public override string ToString() => "item"; }
        public class Big : Item { public override string ToString() => "big item"; }
        public partial class Cache<T> : object, Repository<T> where T : class, new() { public override void Clear() { } }
        public partial class Items : Cache<Item>
        {
            public override Item Create() => new Big();
            public override IEnumerable<TResult> Map<TResult>(Func<Item, TResult> map) => base.Map(map).Concat(base.Map(map));
            public override TKey? Key<TKey>(Item item) where TKey : class => (TKey)(object)item.ToString()!;
        }

        static class P
        {
            static void Main() => Console.WriteLine(new Items().Test() + new Cache<Item>().Test());
        }
        """);

    [Fact]
    public Task OverridesOfADotNetBase() => Runs("""
        public partial class Log : object, System.IO.StringWriter
        {
            public override void Write(char value) => base.Write(char.ToUpperInvariant(value));
        }
        public class IndentedLog : Log
        {
            public int Lines;
            public override void WriteLine(string? value) { Lines++; base.WriteLine("  " + value); }
            public override void Write(string? value) => base.Write("<" + value + ">");
            protected override void Dispose(bool disposing) { Console.WriteLine("dispose " + disposing); base.Dispose(disposing); }
            public override System.Text.Encoding Encoding => System.Text.Encoding.Latin1;
        }

        static class P
        {
            static void Main()
            {
                foreach (Log log in new[] { new Log(), new IndentedLog() })
                {
                    using System.IO.TextWriter writer = log;
                    writer.WriteLine("a");
                    writer.Write("b");
                    writer.Write('c');
                    writer.Write(5);
                    writer.WriteLine("{0} {1}", 1, 2);
                    writer.WriteAsync("async").Wait();
                    Console.WriteLine(writer.ToString() + writer.Encoding.WebName + (log as IndentedLog)?.Lines);
                }
            }
        }
        """);

    [Fact]
    public Task OverridesOverSeveralLevels() => Runs("""
        public class Barge
        {
            public virtual string Sail() => "barge";
            public virtual string Dock() => "dock";
            public virtual string Anchor() => "anchor";
            public string Trip() => Sail() + Dock() + Anchor();
        }
        public partial class Ferry : object, Barge { public override string Dock() => "ferry" + base.Dock(); }
        public partial class CarFerry : object, Ferry { public override string Sail() => "car" + base.Sail(); }
        public partial class NightFerry : object, CarFerry { public override string Anchor() => "night" + base.Anchor(); }
        public class FastFerry : NightFerry
        {
            public override string Sail() => "fast" + base.Sail(); public override string Dock() => "fast" + base.Dock();
        }

        static class P
        {
            static void Main()
            {
                foreach (NightFerry f in new[] { new NightFerry(), new FastFerry() })
                {
                    Barge barge = f; Ferry ferry = f; CarFerry car = f;
                    Console.WriteLine(f.Trip() + " " + barge.Trip() + " " + ferry.Trip() + " " + car.Trip());
                    Console.WriteLine(f.Sail() + " " + barge.Sail() + " " + ferry.Sail() + " " + car.Dock());
                }
            }
        }
        """);

    [Fact]
    public Task BaseConstructor_CallsVirtualMembers_WithoutOverridesInTheType() => Runs("""
        public class Barge
        {
            public string Log = "";
            public int Draft;
            public Barge() { Launch(); Paint("red"); Name = "x"; }
            public virtual string Name { get; set; }
            public virtual void Launch() { Log += "launch;"; Draft++; }
            public virtual void Paint(string color) => Log += color + ";";
        }

        public partial class Ferry : object, Barge { }

        public class CarFerry : Ferry
        {
            public override void Paint(string color) { base.Paint("dark " + color); Log += (this is Barge) + ";"; }
            public override string Name { get => base.Name + "!"; set => base.Name = value + "?"; }
        }

        static class P
        {
            static void Main()
            {
                var ferry = new CarFerry();
                Console.WriteLine(ferry.Log + ferry.Draft + ferry.Name);
                Console.WriteLine(((Barge)ferry).Log + new Ferry().Log);
            }
        }
        """);

    [Fact]
    public Task GenericTypesAndConstraints_WithoutOverridesInTheType() => Runs("""
        public class Repository<T> where T : class, new()
        {
            public virtual T Create() => new();
            public virtual IEnumerable<TResult> Map<TResult>(Func<T, TResult> map) where TResult : struct { yield return map(Create()); }
            public virtual TKey? Key<TKey>(T item) where TKey : class => null;
            public virtual void Clear() { }
            public string Test() => string.Join(",", Map(x => x.ToString()!.Length)) + (Key<string>(Create()) ?? "none");
        }
        public class Item { public override string ToString() => "item"; }
        public class Big : Item { public override string ToString() => "big item"; }
        public partial class Cache<T> : object, Repository<T> where T : class, new() { }
        public partial class Items : Cache<Item>
        {
            public override Item Create() => new Big();
            public override IEnumerable<TResult> Map<TResult>(Func<Item, TResult> map) => base.Map(map).Concat(base.Map(map));
            public override TKey? Key<TKey>(Item item) where TKey : class => (TKey)(object)item.ToString()!;
        }

        static class P
        {
            static void Main() => Console.WriteLine(new Items().Test() + new Cache<Item>().Test());
        }
        """);

    [Fact]
    public Task OverridesOfADotNetBase_WithoutOverridesInTheType() => Runs("""
        public partial class Log : object, System.IO.StringWriter
        { }
        public class IndentedLog : Log
        {
            public int Lines;
            public override void WriteLine(string? value) { Lines++; base.WriteLine("  " + value); }
            public override void Write(string? value) => base.Write("<" + value + ">");
            protected override void Dispose(bool disposing) { Console.WriteLine("dispose " + disposing); base.Dispose(disposing); }
            public override System.Text.Encoding Encoding => System.Text.Encoding.Latin1;
        }

        static class P
        {
            static void Main()
            {
                foreach (Log log in new[] { new Log(), new IndentedLog() })
                {
                    using System.IO.TextWriter writer = log;
                    writer.WriteLine("a");
                    writer.Write("b");
                    writer.Write('c');
                    writer.Write(5);
                    writer.WriteLine("{0} {1}", 1, 2);
                    writer.WriteAsync("async").Wait();
                    Console.WriteLine(writer.ToString() + writer.Encoding.WebName + (log as IndentedLog)?.Lines);
                }
            }
        }
        """);

    [Fact]
    public Task OverridesOverSeveralLevels_WithoutOverridesInTheType() => Runs("""
        public class Barge
        {
            public virtual string Sail() => "barge";
            public virtual string Dock() => "dock";
            public virtual string Anchor() => "anchor";
            public string Trip() => Sail() + Dock() + Anchor();
        }
        public partial class Ferry : object, Barge { public override string Dock() => "ferry" + base.Dock(); }
        public partial class CarFerry : object, Ferry { public override string Sail() => "car" + base.Sail(); }
        public partial class NightFerry : object, CarFerry { }
        public class FastFerry : NightFerry
        {
            public override string Sail() => "fast" + base.Sail(); public override string Dock() => "fast" + base.Dock();
        }

        static class P
        {
            static void Main()
            {
                foreach (NightFerry f in new[] { new NightFerry(), new FastFerry() })
                {
                    Barge barge = f; Ferry ferry = f; CarFerry car = f;
                    Console.WriteLine(f.Trip() + " " + barge.Trip() + " " + ferry.Trip() + " " + car.Trip());
                    Console.WriteLine(f.Sail() + " " + barge.Sail() + " " + ferry.Sail() + " " + car.Dock());
                }
            }
        }
        """);

    [Fact]
    public Task GenericMethodOverriddenAgain() => Runs("""
        public class B
        {
            public virtual string Class<T>(T value) where T : class => "B" + typeof(T).Name;
            public virtual string Disposes<T>(T value) where T : IDisposable, new() => "B";
            protected virtual T? Struct<T>(T value) where T : struct => value;
            public virtual string NotNull<T, U>(T value, U other) where T : notnull where U : List<T> => "B" + other.Count;
        }

        public partial class X : object, B
        {
            public override string Class<T>(T value) => "X" + base.Class(value);
            public override string Disposes<T>(T value) { value.Dispose(); return "X" + base.Disposes(value); }
            protected override T? Struct<T>(T value) => base.Struct(value);
            public override string NotNull<T, U>(T value, U other) { other.Add(value); return "X" + base.NotNull(value, other); }
        }

        public class Y : X
        {
            public override string Class<T>(T value) => "Y" + base.Class(value) + base.Class("s");
            public override string Disposes<T>(T value) { value.Dispose(); new T().Dispose(); return "Y" + base.Disposes(value); }
            protected override T? Struct<T>(T value) => base.Struct<T>(value) is { } v ? v : null;
            public override string NotNull<T, U>(T value, U other) { other.Add(value); return "Y" + base.NotNull(value, other); }
            public string Run() => Class(new Y()) + Disposes(new System.IO.MemoryStream()) + Struct(5) + NotNull(1, new List<int>());
        }

        public class Z : Y
        {
            public override string Class<T>(T value) where T : class => "Z" + base.Class(value);
            public override string Disposes<T>(T value) { value.Dispose(); return "Z" + base.Disposes(value); }
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new Y().Run() + new Z().Run());
                B b = new Z();
                Console.WriteLine(b.Class(b) + b.Disposes(new System.IO.MemoryStream()) + b.NotNull("a", new List<string>()));
            }
        }
        """);

    [Fact]
    public Task GenericMethodOverriddenAgain_ConstraintsAreChecked() => Reports("CS1061 CS8666", """
        public class B { public virtual string F<T>(T value) where T : class => "b"; public virtual string G<T>(T value) => "b"; }
        public partial class X : object, B
        {
            public override string F<T>(T value) => "x";
            public override string G<T>(T value) => "x";
        }
        public class Y : X
        {
            public override string F<T>(T value) where T : struct => "y";
            public override string G<T>(T value) => "y" + value.Name;
        }
        """);

    [Fact]
    public Task InitAccessorsThatAreNotPublic() => Runs("""
        public class B<T>
        {
            protected virtual T? Protected { get; init; }
            internal virtual int Inside { get; init; } = 1;
            protected internal virtual int Either { get; init; } = 2;
            private protected virtual int Both { get; init; } = 3;
            public virtual int Public { get; protected init; } = 4;
            protected int NotVirtual { get; init; } = 5;
            public string Text => $"{Protected} {Inside} {Either} {Both} {Public} {NotVirtual}";
        }

        public partial class X : object, B<string>
        {
            public X() { Protected = "p"; Public = 40; NotVirtual = 50; }
        }

        public class Y : X
        {
            protected override string? Protected { get => base.Protected + "!"; init => base.Protected = value + "?"; }
            internal override int Inside { get; init; } = 10;
            protected internal override int Either { get => base.Either + 1; init => base.Either = value * 2; }
            private protected override int Both { get => base.Both; init => base.Both = value; }
            public override int Public { get => base.Public; protected init => base.Public = value + 1; }
            public Y() { Protected = "y"; Both = 30; Public = 41; NotVirtual = 51; }
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().Text);
                Console.WriteLine(new X { Inside = 11, Either = 21 }.Text);
                Console.WriteLine(new Y().Text);
                Console.WriteLine(new Y { Inside = 11, Either = 21 }.Text);
            }
        }
        """);
}
