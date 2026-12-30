using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Interfaces of the base. The type has them whether it lists them (<c>class X : B, IDisposable</c>) or not.</summary>
public sealed class InheritedInterfaceTests : LikeInheritanceTests
{
    [Theory]
    [InlineData("")]
    [InlineData(", IDisposable, INamed")]
    public Task SimpleInterfaces(string listed) => Runs($$"""
        public class B : IDisposable, IEnumerable<int>, IComparable<B>, INamed
        {
            public string Name => "nm";

            public void Dispose() => Console.WriteLine("d");
            public IEnumerator<int> GetEnumerator()
            {
                yield return 1;
                yield return 2;
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
            public int CompareTo(B? b) => 0;
        }

        public partial class X : object, B{{listed}} { }

        static class P
        {
            static void Main()
            {
                using var x = new X();
                INamed n = x;
                Console.WriteLine(n.Name);
                Console.WriteLine(n is X);
                foreach (var i in x)
                    Console.WriteLine(i);
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", IEnumerable<int>, IComparable, ICloneable")]
    public Task ExplicitImplementations(string listed) => Runs($$"""
        public class B : IEnumerable<int>, IComparable, ICloneable
        {
            public IEnumerator<int> GetEnumerator()
            {
                yield return 1;
                yield return 2;
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
            int IComparable.CompareTo(object? b) => 5;
            object ICloneable.Clone() => "cl";
        }

        public partial class X : object, B{{listed}} { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.Sum());
                Console.WriteLine(string.Join(",", x));
                int[] a = [..x];
                Console.WriteLine(a.Length);
                IComparable c = x;
                Console.WriteLine(c.CompareTo(1));
                Console.WriteLine(((ICloneable)x).Clone());
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", IEnumerable<int>")]
    public Task InterfacesOfAList(string listed) => Runs($$"""
        public partial class X : object, List<int>{{listed}} { }

        static class P
        {
            static void Main()
            {
                var x = new X { 1, 2, 3 };
                Console.WriteLine(x.Sum());
                int[] a = [..x];
                Console.WriteLine(a.Length);
                foreach (var i in x)
                    Console.Write(i);
                IEnumerable<int> e = x;
                Console.WriteLine(e.Count());
                Console.WriteLine(string.Join(",", x.Select(i => i + 1)));
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", IList<int>")]
    public Task GenericList(string listed) => Runs($$"""
        public partial class X : object, List<int>{{listed}} { }

        static class P
        {
            static void Main()
            {
                IList<int> x = new X { 1, 2, 3 };
                x.Add(4);
                x[0] = 9;
                Console.WriteLine(x.IndexOf(9) + x.Count);
                Console.WriteLine(x.IsReadOnly);
                x.Insert(1, 5);
                Console.WriteLine(x.Contains(5));
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", IDictionary<string, int>")]
    public Task GenericDictionary(string listed) => Runs($$"""
        public partial class X : object, Dictionary<string, int>{{listed}} { }

        static class P
        {
            static void Main()
            {
                IDictionary<string, int> x = new X { ["a"] = 1 };
                x.Add("b", 2);
                Console.WriteLine(x.Count + x["b"]);
                Console.WriteLine(x.Keys.Count);
                Console.WriteLine(x.Contains(new("a", 1)));
                foreach (var q in x)
                    Console.Write(q.Key);
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", IA")]
    public Task MembersOfAllKinds(string listed) => Runs($$"""
        public interface IA
        {
            int P { get; set; }

            event Action E;
            int this[int i] { get; }

            T G<T>(T t)
                where T : notnull;
            ref int R { get; }

            void Def() => Console.WriteLine("def");
            static abstract int Sa();
            static virtual int Sv() => 3;
        }

        public class B : IA
        {
            int _r = 4;
            public int P { get; set; } = 1;

            public event Action? E;
            public int this[int i] => i;
            public T G<T>(T t)
                where T : notnull => t;
            public ref int R => ref _r;

            public static int Sa() => 6;
            public void Go() => E?.Invoke();
        }

        public partial class X : object, B{{listed}} { }

        static class P
        {
            static int S<T>(T t)
                where T : IA => T.Sa() + T.Sv() + t.P;
            static void Main()
            {
                IA a = new X();
                a.P = 5;
                a.E += () => Console.WriteLine("e");
                ((X)a).Go();
                Console.WriteLine(a.P + a[3] + a.G(2) + a.R);
                a.Def();
                Console.WriteLine(S(new X()));
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", System.ComponentModel.INotifyPropertyChanged")]
    public Task PropertyChanged(string listed) => Runs($$"""
        public class B : System.ComponentModel.INotifyPropertyChanged
        {
            public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
            protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? n = null) =>
                PropertyChanged?.Invoke(this, new(n));
            protected bool Set<T>(ref T f, T v, [System.Runtime.CompilerServices.CallerMemberName] string? n = null)
            {
                if (EqualityComparer<T>.Default.Equals(f, v))
                    return false;
                f = v;
                OnPropertyChanged(n);
                return true;
            }
        }

        public partial class X : object, B{{listed}}
        {
            int _a;
            public int A { get => _a; set => Set(ref _a, value); }

            public int C
            {
                set
                {
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(A));
                }
            }
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                System.ComponentModel.INotifyPropertyChanged i = x;
                i.PropertyChanged += (s, e) => Console.WriteLine(e.PropertyName + (s is X));
                x.A = 3;
                x.A = 3;
                x.C = 1;
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", IDisposable")]
    public Task DisposePatternOfAStream(string listed) => Runs($$"""
        public partial class X : object, MemoryStream{{listed}} { }

        static class P
        {
            static void Main()
            {
                using var x = new X();
                x.WriteByte(5);
                x.Position = 0;
                Console.WriteLine(x.ReadByte());
                Console.WriteLine(x.Length);
                using var w = new StreamWriter(x, leaveOpen: true);
                w.Write("hey");
                w.Flush();
                Console.WriteLine(x.ToArray().Length);
                Stream s = x;
                Console.WriteLine(s.CanRead);
                Console.WriteLine(s is MemoryStream);
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", IEnumerable<int>")]
    public Task NonGenericList(string listed) => Runs($$"""
        public partial class X : object, List<int>{{listed}} { }

        static class P
        {
            static void Main()
            {
                var x = new X { 1, 2, 3 };
                Console.WriteLine(x.Count);
                Console.WriteLine(x.Where(i => i > 1).Sum());
                Console.WriteLine(string.Join(",", x));
                foreach (var i in x)
                    Console.Write(i);
                Console.WriteLine();
                IEnumerable<int> e = x;
                Console.WriteLine(e.Count());
                X y = [4, 5];
                Console.WriteLine(y.Count);
                Console.WriteLine(x.Select(i => i * 2).ToList().Count);
            }
        }
        """);

    [Theory]
    [InlineData("", "")]
    [InlineData(", IDictionary<string, int>, System.Collections.IDictionary", ", IList<string>, System.Collections.IList")]
    public Task NonGenericDictionaryAndList(string listedByX, string listedByL) => Runs($$"""
        public partial class X : object, Dictionary<string, int>{{listedByX}} { }

        public partial class L : object, List<string>{{listedByL}} { }

        static class P
        {
            static void Main()
            {
                var x = new X { ["a"] = 1, ["b"] = 2 };
                IDictionary<string, int> d = x;
                Console.WriteLine(d["a"] + d.Keys.Count + d.Count);
                d.Add(new KeyValuePair<string, int>("c", 3));
                Console.WriteLine(x.Count);
                Console.WriteLine(d.IsReadOnly);
                var x2 = new X
                {
                    {
                        "z",
                        9
                    }
                };
                Console.WriteLine(x2["z"]);
                System.Collections.IDictionary nd = x;
                Console.WriteLine(nd.Contains("a"));
                L l = new() { "q" };
                IList<string> il = l;
                il.Insert(0, "p");
                il[1] = "r";
                Console.WriteLine(string.Join(",", il));
                System.Collections.IList nl = l;
                nl.Add("s");
                Console.WriteLine(l.Count);
                Console.WriteLine(x.OrderBy(k => k.Key).First().Value);
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", IShow")]
    public Task OwnInterfaceImplementedExplicitly(string listed) => Runs($$"""
        public interface IShow
        {
            string Show(int n = 3);
            string Name { get; set; }

            event Action? Ev;
            int this[int i] { get; }

            T Id<T>(T t)
                where T : class;
            string Def() => "def";
            string Def2() => "d2";
        }

        public class B : IShow
        {
            string IShow.Show(int n) => "show" + n;
            string IShow.Name { get; set; } = "nm";

            Action? _e;
            event Action? IShow.Ev { add => _e += value; remove => _e -= value; }

            public void Fire() => _e?.Invoke();
            int IShow.this[int i] => i * 2;
            T IShow.Id<T>(T t) => t;
            string IShow.Def() => "bdef";
        }

        public partial class X : object, B{{listed}} { }

        static class P
        {
            static void Main()
            {
                IShow s = new X();
                Console.WriteLine(s.Show());
                s.Name = "z";
                Console.WriteLine(s.Name);
                s.Ev += () => Console.WriteLine("ev");
                ((X)s).Fire();
                Console.WriteLine(s[4]);
                Console.WriteLine(s.Id("i"));
                Console.WriteLine(s.Def() + s.Def2());
            }
        }
        """);

    [Theory]
    [InlineData("")]
    [InlineData(", IDisposable, ICloneable, IComparable<B>, IComparable")]
    public Task DisposableImplementedExplicitly(string listed) => Runs($$"""
        public class B : IDisposable, ICloneable, IComparable<B>, IComparable
        {
            public int V;
            void IDisposable.Dispose() => Console.WriteLine("disp");
            object ICloneable.Clone() => new B { V = V };
            int IComparable<B>.CompareTo(B? o) => V.CompareTo(o!.V);
            int IComparable.CompareTo(object? o) => V.CompareTo(((B)o!).V);
        }

        public partial class X : object, B{{listed}} { }

        static class P
        {
            static void Main()
            {
                using (new X())
                    Console.WriteLine("in");
                IDisposable d = new X();
                d.Dispose();
                var a = new[]
                {
                    new X { V = 3 },
                    new X { V = 1 }
                };
                Array.Sort(a);
                Console.WriteLine(a[0].V);
                Console.WriteLine(((ICloneable)a[0]).Clone().GetType().Name);
            }
        }
        """);

    [Fact]
    public Task ConversionsConstraintsAndOverloads() => Runs("""
        public interface ISail { string Sail(); }
        public interface IFast : ISail { int Knots { get; } }
        public class B : IFast { public string Sail() => "sails"; int IFast.Knots => 9; }
        public partial class X : object, B { }
        public class Y : X { }

        static class P
        {
            static string One(ISail s) => s.Sail();
            static int Two<T>(T t) where T : IFast => t.Knots;
            static string Pick(object o) => "object";
            static string Pick(ISail s) => "sail";
            static string Pick(IFast s) => "fast";
            static void Main()
            {
                var x = new X();
                Console.WriteLine(One(x) + Two(x) + Pick(x) + Two(new Y()));
                ISail s = x;
                Console.WriteLine(s is X);
                Console.WriteLine(s is IFast { Knots: 9 });
                Console.WriteLine(ReferenceEquals(s, x));
                IEnumerable<ISail> all = new List<X> { x, new Y() };
                Console.WriteLine(all.Count());
                ISail[] array = new X[] { x };
                Console.WriteLine(array[0].Sail());
                Func<X> make = () => x;
                Func<ISail> made = make;
                Console.WriteLine(made().Sail());
                Console.WriteLine(typeof(ISail).IsAssignableFrom(typeof(X)));
                ISail? maybe = x.Sail().Length > 9 ? x : null;
                Console.WriteLine(maybe is null);
                Console.WriteLine(((IFast)(object)x).Knots);
            }
        }
        """);

    [Fact]
    public Task GenericInterfacesOfAGenericBase() => Runs("""
        public interface IBox<T> { T Item { get; set; } bool Has(T item); }
        public class B<T> : IBox<T>, IEnumerable<T>
        {
            public T Item { get; set; } = default!;
            bool IBox<T>.Has(T item) => EqualityComparer<T>.Default.Equals(item, Item);
            public IEnumerator<T> GetEnumerator() { yield return Item; }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
        public partial class X<U> : object, B<U[]> { }
        public partial class Z : object, B<(int A, string B)> { }

        static class P
        {
            static void Main()
            {
                IBox<int[]> box = new X<int> { Item = [1, 2] };
                Console.WriteLine(box.Item.Length);
                Console.WriteLine(box.Has(box.Item));
                Console.WriteLine(new X<string> { Item = ["a"] }.First()[0]);
                IBox<(int A, string B)> pair = new Z();
                pair.Item = (4, "z");
                Console.WriteLine(pair.Item.A + pair.Item.B);
                Console.WriteLine(((Z)pair).Single().B);
            }
        }
        """);

    [Fact]
    public Task PublicMemberNextToTheExplicitOne() => Runs("""
        public interface IA { string M(); string N(); int V { get; } }
        public class A : IA
        {
            public string M() => "public M"; string IA.M() => "explicit M"; public string N() => "N of A"; public int V => 1;
        }
        public class B : A { public new string N() => "N of B"; public new int V => 2; }
        public partial class X : object, B { }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.M() + ", " + x.N() + ", " + x.V);
                IA a = x;
                Console.WriteLine(a.M() + ", " + a.N() + ", " + a.V);
            }
        }
        """);

    [Fact]
    public Task Overrides_AreCalledThroughTheInterface() => Runs("""
        public interface IA { string M(); string N(); int V { get; } }
        public class B : IA { public virtual string M() => "M"; public virtual string N() => "N"; public virtual int V => 1; }
        public partial class X : object, B { public override string M() => "x" + base.M(); }
        public class Y : X { public override string N() => "y" + base.N(); public override int V => 5; }

        static class P
        {
            static void Main()
            {
                foreach (IA a in new IA[] { new X(), new Y() })
                    Console.WriteLine(a.M() + a.N() + a.V);
            }
        }
        """);

    [Fact]
    public Task DefaultMembers() => Runs("""
        public interface IA { string D() => "a" + E(); string E() => "e"; }
        public interface IB : IA { string IA.E() => "eb"; }
        public class B : IB { public string Own() => "own"; }
        public class C : IA { public string E() => "ce"; }
        public partial class X : object, B { }
        public partial class Z : object, C { }

        static class P
        {
            static void Main()
            {
                IA x = new X(), z = new Z();
                Console.WriteLine(x.D() + x.E() + z.D() + z.E());
                Console.WriteLine(x is IB);
                Console.WriteLine(z is IB);
            }
        }
        """);

    [Fact]
    public Task Record() => Runs("""
        public interface IA { int V { get; init; } }

        public record B : IA, IComparable<B>
        {
            public int V { get; init; } = 3;
            public int CompareTo(B? other) => V.CompareTo(other!.V);
        }

        public partial record X : object, B { }

        static class P
        {
            static void Main()
            {
                IA x = new X { V = 5 };
                Console.WriteLine(x.V);
                Console.WriteLine(((IComparable<B>)x).CompareTo(new B()));
                Console.WriteLine(x is IEquatable<B>);
            }
        }
        """);

    [Fact]
    public Task ExceptionAndStream() => Runs("""
        public class B : Exception, IDisposable { public bool Done; void IDisposable.Dispose() => Done = true; }
        public partial class X : object, MemoryStream { }
        public partial class Z : object, B { }

        static class P
        {
            static async Task Copy(X x) { await using (x) { await x.WriteAsync(new byte[] { 1, 2 }); } }
            static void Main()
            {
                var x = new X();
                Copy(x).Wait();
                Console.WriteLine(x.CanRead);
                var z = new Z();
                using (z) { }
                Console.WriteLine(z.Done);
                Console.WriteLine(z is System.Runtime.Serialization.ISerializable);
            }
        }
        """);

    [Fact]
    public Task LinqForeachSpreadsAndCollectionExpressions() => Runs("""
        public partial class X : object, List<int> { public string Name = "n"; }
        public partial class D : object, Dictionary<string, int> { }
        public partial class S : object, HashSet<int> { }

        static class P
        {
            static int Sum(IEnumerable<int> e) => e.Sum();
            static void Main()
            {
                X x = [3, 1, 2];
                Console.WriteLine(Sum(x) + x.Max());
                Console.WriteLine(string.Join(",", from i in x orderby i select i * 2));
                Console.WriteLine(string.Join(",", x));
                int[] a = [.. x, 9];
                Console.WriteLine(a.Length);
                IList<int> l = x;
                l.RemoveAt(0);
                IReadOnlyCollection<int> r = x;
                Console.WriteLine(r.Count);
                var d = new D { ["a"] = 1, ["b"] = 2 };
                Console.WriteLine(d.Sum(p => p.Value));
                IReadOnlyDictionary<string, int> rd = d;
                Console.WriteLine(rd.ContainsKey("a"));
                ISet<int> s = new S { 1, 2 };
                s.UnionWith(x);
                Console.WriteLine(s.Count);
                Console.WriteLine(x is [1, 2]);
                Console.WriteLine(new List<int>(x).Count);
                System.Collections.IList o = x;
                o.Add(7);
                Console.WriteLine(x[^1]);
            }
        }
        """);

    [Fact]
    public Task SortABaseThatComparesItself() => Runs("""
        public class A : IComparable<A>
        {
            public int N;
            public int CompareTo(A? other) => other is null ? 1 : N - other.N;
        }

        public class B : A { }

        public partial class X : object, B { }

        public partial class Z : object, X { }

        static class P
        {
            static void Main()
            {
                var list = new List<X> { new() { N = 2 }, new() { N = 1 }, new() { N = 3 } };
                list.Sort();
                Console.WriteLine(list[0].N);
                Console.WriteLine(list.Max()!.N + " " + list.Min()!.N);
                Console.WriteLine(list.OrderByDescending(x => x).First().N);
                Console.WriteLine(new SortedSet<X>(list) { new X { N = 2 } }.Count);
                Console.WriteLine(Comparer<X>.Default.Compare(list[0], null) + " " + Comparer<X>.Default.Compare(null, list[0]));
                IComparable<X> comparable = list[0];
                Console.WriteLine(comparable.CompareTo(list[1]));
                Console.WriteLine((object)list[0] is IComparable<X>);
                var further = new List<Z> { new() { N = 5 }, new() { N = 4 } };
                further.Sort();
                Console.WriteLine(further[0].N);
                Console.WriteLine(Larger(further[0], further[1]).N);

                static T Larger<T>(T a, T b)
                    where T : IComparable<T> => a.CompareTo(b) > 0 ? a : b;
            }
        }
        """);

    [Fact]
    public Task SortABaseThatComparesItself_WithOwnComparison() => Runs("""
        public class B : IComparable<B>
        {
            public int N;
            public int CompareTo(B? other) => N - other!.N;
        }

        public partial class X : object, B, IComparable<X>
        {
            public int CompareTo(X? other) => other!.N - N;
        }

        static class P
        {
            static void Main()
            {
                var list = new List<X> { new() { N = 1 }, new() { N = 2 } };
                list.Sort();
                Console.WriteLine(list[0].N);
            }
        }
        """);
}
