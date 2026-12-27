using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Interfaces of the base that the type lists. <see cref="InheritedInterfaceTests"/> has the same without listing them.</summary>
public sealed class ListedInterfaceTests : LikeInheritanceTests
{
    [Fact]
    public Task SimpleInterfaces() => Runs("""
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

        public partial class X : object, B, IDisposable, INamed { }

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

    [Fact]
    public Task ExplicitImplementations() => Runs("""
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

        public partial class X : object, B, IEnumerable<int>, IComparable, ICloneable { }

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

    [Fact]
    public Task InterfacesOfAList() => Runs("""
        public partial class X : object, List<int>, IEnumerable<int> { }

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

    [Fact]
    public Task GenericList() => Runs("""
        public partial class X : object, List<int>, IList<int> { }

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

    [Fact]
    public Task GenericDictionary() => Runs("""
        public partial class X : object, Dictionary<string, int>, IDictionary<string, int> { }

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

    [Fact]
    public Task MembersOfAllKinds() => Runs("""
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

        public partial class X : object, B, IA { }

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

    [Fact]
    public Task PropertyChanged() => Runs("""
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

        public partial class X : object, B, System.ComponentModel.INotifyPropertyChanged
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

    [Fact]
    public Task DisposePatternOfAStream() => Runs("""
        public partial class X : object, MemoryStream, IDisposable { }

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

    [Fact]
    public Task NonGenericList() => Runs("""
        public partial class X : object, List<int>, IEnumerable<int> { }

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

    [Fact]
    public Task NonGenericDictionaryAndList() => Runs("""
        public partial class X : object, Dictionary<string, int>, IDictionary<string, int>, System.Collections.IDictionary { }

        public partial class L : object, List<string>, IList<string>, System.Collections.IList { }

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

    [Fact]
    public Task OwnInterfaceImplementedExplicitly() => Runs("""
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

        public partial class X : object, B, IShow { }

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

    [Fact]
    public Task DisposableImplementedExplicitly() => Runs("""
        public class B : IDisposable, ICloneable, IComparable<B>, IComparable
        {
            public int V;
            void IDisposable.Dispose() => Console.WriteLine("disp");
            object ICloneable.Clone() => new B { V = V };
            int IComparable<B>.CompareTo(B? o) => V.CompareTo(o!.V);
            int IComparable.CompareTo(object? o) => V.CompareTo(((B)o!).V);
        }

        public partial class X : object, B, IDisposable, ICloneable, IComparable<B>, IComparable { }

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
}
