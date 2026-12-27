using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Other features of the language and of .NET.</summary>
public sealed class LanguageTests : ProgramTests
{
    [Fact]
    public Task FieldKeywordAndPartialMembers() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name { get => field ?? "d"; set; } = null!;
            public partial int Q { get; }
            public partial int Q => 4;
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Chk.Eq("d", x.Name);
                x.Name = "e";
                Chk.Eq("e", x.Name);
                Chk.Eq(4, x.Q);
            }
        }
        """);

    [Fact]
    public Task ExtensionMembersOnBases() => Runs("""
        public static class Exts
        {
            extension(Boat b)
            {
                public string Hail => "b" + b.Draft;

                public int Two() => 2;
            }

            public static string Old(this Car c) => "c";
            public static string Eng(this Engine e) => "e";
        }

        public partial class X : Car, Boat, Engine
        {
            public new string Name => "";
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Chk.Eq("c", x.Old());
                Chk.Eq("b0.5", x.AsBoat.Hail);
                Chk.Eq(2, ((Boat)x).Two());
                Chk.Eq("e", x.AsEngine.Eng());
            }
        }
        """);

    [Fact]
    public Task CollectionInitializerAndSpread() => Runs("""
        public partial class X : Car, List<int>
        {
        }

        static class P
        {
            static void Main()
            {
                var x = new X
                {
                };
                x.AddRange([1, 2]);
                int[] a = [..x.AsList, 3];
                Chk.Eq(3, a.Length);
                Chk.Eq(3, x.AsList.Sum());
                foreach (int i in x)
                    Chk.Ok(i > 0);
                Chk.Eq(2, x.AsList.Count(i => i > 0));
            }
        }
        """);

    [Fact]
    public Task LambdasLocalFunctionsAndIterators() => Runs("""
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "";
        }

        static class P
        {
            static IEnumerable<int> It(object o)
            {
                if (o is Boat { Draft: 9 } or Car)
                    yield return 1;
                if (o is Engine and Boat b)
                    yield return (int)(b.Draft * 2);
            }

            static async Task<int> As(object o)
            {
                await Task.Yield();
                if (o is Boat { Draft: 9 } or Engine and Car)
                {
                    await Task.Yield();
                    return 2;
                }

                return 0;
            }

            static async Task Main()
            {
                object o = new X();
                Chk.Eq(2, It(o).Sum());
                Chk.Eq(2, await As(o));
                Func<object, bool> f = static z => z is Boat { Draft: 9 } or Car;
                Chk.Ok(f(o));
                bool L(object z) => z is not Boat or Car;
                Chk.Ok(L(o));
                Func<X, int> g = x => x switch
                {
                    Boat { Draft: 9 } => 1,
                    Car => 2
                };
                Chk.Eq(2, g((X)o));
            }
        }
        """);

    [Fact]
    public Task EnumValuesAndStrings_AreUntouched() => Runs("""
        public enum E
        {
            A,
            B
        }

        static class P
        {
            static void Main()
            {
                object o = E.B;
                Chk.Ok(o is E.B);
                Chk.Ok(o is E and not E.A);
                object s = "abc";
                Chk.Ok(s is string { Length: 3 });
                Chk.Eq(2, s switch
                {
                    "x" => 1,
                    "abc" => 2,
                    _ => 3
                });
                int? n = 5;
                Chk.Ok(n is 5 and > 3);
            }
        }
        """);

    [Fact]
    public Task Events() => Runs("""
        public class Ev
        {
            public event EventHandler? Changed;
            public virtual void Raise() => Changed?.Invoke(this, EventArgs.Empty);
        }

        public partial class X : Car, Ev
        {
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                object? got = null;
                x.Changed += (s, e) => got = s;
                x.Raise();
                Chk.Ok(got is X);
                Chk.Ok(got is Car);
            }
        }
        """);

    [Fact]
    public Task RefReturnsAndSpans() => Runs("""
        public class Buf
        {
            int[] a = [1, 2, 3];
            public ref int At(int i) => ref a[i];
            public Span<int> All => a;

            public int Sum(params ReadOnlySpan<int> x)
            {
                int s = 0;
                foreach (var i in x)
                    s += i;
                return s;
            }

            public bool Try(ReadOnlySpan<char> s, scoped in int k, out int r)
            {
                r = s.Length + k;
                return true;
            }

            public void Any<Q>(Q q)
                where Q : allows ref struct
            {
            }
        }

        public partial class X : Car, Buf
        {
        }

        public partial struct Y : Buf, Engine
        {
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.At(1) = 9;
                Chk.Eq(9, x.All[1]);
                Chk.Eq(6, x.Sum(1, 2, 3));
                x.Try("abc", 4, out int r);
                Chk.Eq(7, r);
                x.Any<Span<int>>(default);
                var y = new Y();
                y.At(0) = 5;
                Chk.Eq(5, y.At(0));
            }
        }
        """);

    [Fact]
    public Task OptionalParameters() => Runs("""
        public enum Col
        {
            Red,
            Blue = 5
        }

        public class Opt
        {
            public string F(
                int a = -3, decimal m = 1.5m, Col c = Col.Blue, Col? d = Col.Blue, string s = "a\"\n{", char k = '\'', DateTime t = default,
                double x = double.NaN, float y = -0f, long l = long.MinValue, nint n = -1, byte b = 7, Engine e = default, int? q = null,
                object? o = null, bool z = true) => $"{a}{c}{d}{s}{k}{x}{b}{l}";
        }

        public partial class X : Car, Opt
        {
        }

        static class P
        {
            static void Main() => Chk.Eq(new Opt().F(), new X().F());
        }
        """);

    [Fact]
    public Task CallerInfo() => Runs("""
        public class Log
        {
            public string W([System.Runtime.CompilerServices.CallerMemberName] string m = "", [System.Runtime.CompilerServices.CallerLineNumber] int l = 0) => m + l;
        }

        public partial class X : Car, Log
        {
        }

        static class P
        {
            static void Main() => Chk.Eq("Main12", new X().W());
        }
        """);

    [Fact]
    public Task InterpolatedStringHandlerParameter() => Runs("""
        [System.Runtime.CompilerServices.InterpolatedStringHandler]
        public ref struct H
        {
            StringBuilder b;
            public H(int l, int f, Lg g)
            {
                b = new();
                b.Append(g.Pre);
            }

            public void AppendLiteral(string s) => b.Append(s);
            public void AppendFormatted<Q>(Q q) => b.Append(q);
            public string Get() => b.ToString();
        }

        public class Lg
        {
            public string Pre = ">";
            public string W([System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] H h) => h.Get();
        }

        public partial class X : Car, Lg
        {
        }

        static class P
        {
            static void Main() => Chk.Eq(">a1", new X().W($"a{1}"));
        }
        """);

    [Fact]
    public Task LinqAndExpressionTrees() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                var q =
                    from o in new object[]
                    {
                        new X(),
                        1
                    }

                    where o is Boat
                    select (Boat)o;
                Chk.Eq(1, q.Count());
                System.Linq.Expressions.Expression<Func<object, bool>> e = o => o is X;
                Chk.Ok(e.Compile()(new X()));
            }
        }
        """);

    [Fact]
    public Task Dynamic() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                dynamic d = new X();
                Chk.Eq("sails 1", (string)d.Sail(1.0));
                Boat b = d;
                Chk.Ok(b != null);
            }
        }
        """);

    [Fact]
    public Task FinalizerDisposeAndAsync() => Runs("""
        public class Res : IAsyncDisposable
        {
            public bool Done;
            public ValueTask DisposeAsync()
            {
                Done = true;
                return default;
            }

            ~Res()
            {
            }
        }

        public partial class X : Car, Res, IAsyncDisposable
        {
        }

        static class P
        {
            static async Task Main()
            {
                var x = new X();
                await using (x)
                {
                }

                Chk.Ok(x.Done);
            }
        }
        """);

    [Fact]
    public Task TaskLikeMembers() => Runs("""
        public class Aw
        {
            public System.Runtime.CompilerServices.TaskAwaiter<int> GetAwaiter() => Task.FromResult(4).GetAwaiter();
            public void Deconstruct(out int a, out int b)
            {
                a = 1;
                b = 2;
            }

            public IEnumerator<int> GetEnumerator()
            {
                yield return 1;
            }

            public int Count => 3;

            public int this[int i] => i * 2;
        }

        public partial class X : Car, Aw
        {
        }

        static class P
        {
            static async Task Main()
            {
                var x = new X();
                Chk.Eq(4, await x);
                var(a, b) = x;
                Chk.Eq(3, a + b);
                foreach (var i in x)
                    Chk.Eq(1, i);
                Chk.Eq(4, x[^1]);
            }
        }
        """);

    [Fact]
    public Task RequiredAndInitMembers() => Runs("""
        public class Req
        {
            public required int A { get; set; }
            public int B { get; init; }
        }

        public partial class X : Car, Req
        {
            public X() : this(new Req { A = 1, B = 2 })
            {
            }
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Chk.Eq(3, x.A + x.B);
            }
        }
        """);

    [Fact]
    public Task AsyncIteratorsAndLambdas() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "x";
        }

        static class P
        {
            static async Task Main()
            {
                await foreach (var i in It(new X()))
                    Chk.Eq(7, i);
                Func<object, bool> f = o => o is Car and Boat;
                Chk.Ok(f(new X()));
                bool L(object o) => o is Boat { Draft: 0.5 };
                Chk.Ok(L(new X()));
                Chk.Eq(2, new object[] { new X(), new X(), "s" }.Count(o => o is Boat));
            }

            static async IAsyncEnumerable<int> It(object o)
            {
                await Task.Yield();
                if (o is Car { Seats: 4 } and Boat b)
                    yield return 7;
            }
        }
        """);
}
