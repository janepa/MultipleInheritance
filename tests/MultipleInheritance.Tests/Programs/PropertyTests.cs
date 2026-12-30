using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Init accessors and other properties of the bases.</summary>
public sealed class PropertyTests : ProgramTests
{
    [Fact]
    public Task InitOfAClass() => Runs("""
        public class Opt
        {
            public string Title { get; init; } = "t";
            public int? N { get; init; }
            public virtual int V { get; init; } = 1;
        }

        public partial class X : Car, Opt
        {
        }

        static class P
        {
            static void Main()
            {
                var x = new X
                {
                    Title = "a",
                    N = 3,
                    V = 5,
                    Seats = 2
                };
                Opt o = x;
                Chk.Eq("a", o.Title);
                Chk.Eq(3, o.N!.Value);
                Chk.Eq(5, x.V);
                Chk.Eq("t", new X().Title);
            }
        }
        """);

    [Fact]
    public Task Init_IsOnlyForInitializers() => Reports("CS8852", """
        public class Opt
        {
            public string Title { get; init; } = "t";
        }

        public partial class X : Car, Opt
        {
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.Title = "a";
            }
        }
        """);

    [Fact]
    public Task InitOfAStruct() => Runs("""
        public struct Opt
        {
            public string Title { get; init; }
            public readonly int R { get; init; }
        }

        public partial class X : Car, Opt
        {
        }

        public partial struct S : Boat, Opt
        {
        }

        public readonly partial struct RS : Car, Opt
        {
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("a", new X { Title = "a", R = 2 }.AsOpt.Title);
                Chk.Eq(2, new S { Title = "a", R = 2 }.R);
                var r = new RS
                {
                    Title = "b",
                    R = 3
                };
                Chk.Eq("b", r.Title);
                Chk.Eq(3, r.R);
            }
        }
        """);

    [Fact]
    public Task InitOfAGenericBase() => Runs("""
        public class Box<T>
        {
            public T? Value { get; init; }
            public List<T>? All { get; init; }
        }

        public class Two<K, V>
            where K : notnull where V : class, new()
        {
            public Dictionary<K, V>? Map { get; init; }
        }

        public partial class X : Car, Box<int[]>
        {
        }

        public partial class G<Q> : Car, Box<Q>, Two<string, List<Q>>
        {
        }

        static class P
        {
            static void Main()
            {
                var x = new X
                {
                    Value = [1, 2],
                    All = [[3]]
                };
                Chk.Eq(2, ((Box<int[]>)x).Value!.Length);
                var g = new G<string>
                {
                    Value = "q",
                    Map = new()
                    {
                        ["a"] = ["b"]
                    }
                };
                Chk.Eq("q", g.AsBox.Value);
                Chk.Eq("b", g.Map!["a"][0]);
            }
        }
        """);

    [Fact]
    public Task InitOfANestedGenericBase() => Runs("""
        public class Outer<T>
        {
            public class Inner<U>
            {
                public (T, U) Pair { get; init; }
            }
        }

        public partial class X : Car, Outer<int>.Inner<string>
        {
        }

        public partial class G<T>
        {
            public partial class H<U> : Boat, Outer<U>.Inner<T>
            {
            }
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("a", new X { Pair = (1, "a") }.Pair.Item2);
                Chk.Eq(4, new G<int>.H<string> { Pair = ("k", 4) }.Pair.Item2);
            }
        }
        """);

    [Fact]
    public Task InitInheritedAndChained() => Runs("""
        public class Opt0
        {
            public int A { get; init; }
        }

        public class Opt : Opt0
        {
            public int B { get; init; }
        }

        public partial class X : Car, Opt
        {
        }

        public partial class Y : Plane, X
        {
        }

        public partial class Z<T> : Boat, W<T>
        {
        }

        public partial class W<T> : Car, Wb<T>
        {
            public new string Name => "";
        }

        public class Wb<T>
        {
            public T? C { get; init; }
        }

        static class P
        {
            static void Main()
            {
                var x = new X
                {
                    A = 1,
                    B = 2
                };
                Chk.Eq(3, x.A + x.B);
                var y = new Y
                {
                    A = 4,
                    B = 5
                };
                Chk.Eq(9, ((Opt)y).A + ((X)y).B);
                Chk.Eq("c", new Z<string> { C = "c" }.C);
            }
        }
        """);

    [Fact]
    public Task InitOfARecordAndWith() => Runs("""
        public class Opt
        {
            public int A { get; init; }
        }

        [Inherits<Opt>]
        public partial record R(int N) : IDisposable
        {
            public void Dispose()
            {
            }
        }

        static class P
        {
            static void Main()
            {
                var r = new R(1)
                {
                    A = 2
                };
                Chk.Eq(2, r.A);
            }
        }
        """);

    [Fact]
    public Task InitInAPrivateNestedBase() => Runs("""
        public partial class Host
        {
            private class Opt
            {
                public int A { get; init; } = 3;
            }

            private partial class X : Car, Opt
            {
            }

            public static int F() => new X().A;
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq(3, Host.F());
            }
        }
        """);

    [Fact]
    public Task InitThroughAnInterface() => Runs("""
        public interface IT
        {
            string Title { get; init; }
        }

        public class Opt
        {
            public string Title { get; init; } = "t";
        }

        public partial class X : Car, Opt, IT
        {
        }

        static class P
        {
            static void Main()
            {
                IT x = new X
                {
                    Title = "z"
                };
                Chk.Eq("z", x.Title);
            }
        }
        """);

    [Fact]
    public Task AttributesOfForwardedMembers() => Runs("""
        public class Meta
        {
            [System.ComponentModel.DataAnnotations.Range(1, 5)]
            [System.ComponentModel.DefaultValue("x")]
            [System.Text.Json.Serialization.JsonPropertyName("the \"id\"")]
            public int Id { get; set; }

            [System.Text.Json.Serialization.JsonInclude, NonSerialized]
            public int Fld;
            [System.ComponentModel.TypeConverter(typeof(Hid))]
            public int H { get; set; }

            private class Hid : System.ComponentModel.TypeConverter
            {
            }
        }

        public partial class X : Car, Meta
        {
        }

        static class P
        {
            static void Main()
            {
                var p = typeof(X).GetProperty("Id")!;
                Chk.Eq(3, p.GetCustomAttributes(false).Length);
                Chk.Eq(1, typeof(X).GetProperty("H")!.GetCustomAttributes(false).Length);
                Chk.Eq(1, typeof(X).GetProperty("Fld")!.GetCustomAttributes(false).Length);
                Chk.Ok(System.Text.Json.JsonSerializer.Serialize(new X()).Contains("the "));
            }
        }
        """);

    [Fact]
    public Task StructWithItsOwnFields() => Runs("""
        public partial struct S : Boat, Engine
        {
            public int Own;
            public int Own2 { get; set; }
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq(3, new S { Own = 3 }.Own);
            }
        }
        """);

    [Fact]
    public Task LibrariesThatReadProperties_DoNotSeeTheBasesTwice() => Runs("""
        public partial class Amphibian : Car, Boat, Engine { }
        static class P
        {
            static void Main()
            {
                string hidden = string.Join(" ", typeof(Amphibian).GetProperties()
                    .Where(p => p.IsDefined(typeof(System.Runtime.Serialization.IgnoreDataMemberAttribute), false))
                    .Select(p => p.Name).Order());
                Chk.Eq("AsBoat AsEngine", hidden);
            }
        }
        """);

    [Fact]
    public Task VirtualIndexersWithOptionalAndParamsParameters() => Runs("""
        public class Grid
        {
            public string Log = "";
            public virtual int this[string a, int b = 2] { get => b; set => Log += a + b + value; }
            public virtual int this[char a, params int[] more] { get => more.Length; set => Log += $"{a}{more.Length}{value}"; }
        }

        public partial class Own : Car, Grid
        {
            public override int this[string a, int b = 2] { get => base[a, b] + 1; set => base[a, b] = value + 1; }
            public override int this[char a, params int[] more] { get => base[a, more] + 1; set => base[a, more] = value + 1; }
        }

        public partial class Loose : Car, Grid { }

        public class Under : Loose
        {
            public override int this[string a, int b = 2] { get => base[a, b] + 2; set => base[a, b] = value + 2; }
        }

        public partial class Hides : Car, Grid
        {
            public new int this[string a, int b = 2] { get => base[a, b] + 3; set => base[a, b] = value + 3; }
        }

        static class P
        {
            static void Main()
            {
                Grid own = new Own();
                own["x"] = 1;
                own['y', 1, 2] = 3;
                Chk.Eq("x22y24", own.Log);
                Chk.Eq(3, own["x"]);
                Chk.Eq(4, own['y', 1, 2, 3]);

                Grid under = new Under();
                under["x", 1] = 1;
                under['y'] = 3;
                Chk.Eq("x13y03", under.Log);
                Chk.Eq(4, under["x"]);

                var hides = new Hides();
                hides["h"] = 1;
                hides['z', 1] = 2;
                Chk.Eq("h24z12", hides.Log);
                Chk.Eq(5, hides["q"]);
            }
        }
        """);

    [Fact]
    public Task IndexersKeepTheNameOfTheBase() => Runs("""
        public abstract class Grid
        {
            [System.Runtime.CompilerServices.IndexerName("Cell")]
            public abstract int this[int x, int y = 2] { get; set; }
            public int Sum() => this[1, 1] + this[2];
        }

        public abstract partial class Board : Car, Grid { }

        public class Chess : Board
        {
            int _n;
            public override int this[int x, int y = 2] { get => _n + x * y; set => _n = value; }
        }

        static class P
        {
            static void Main()
            {
                Grid grid = new Chess { [1, 1] = 10 };
                Chk.Eq(11, grid[1, 1]);
                Chk.Eq(25, grid.Sum());
                Chk.Ok(typeof(Board).GetProperty("Cell") is not null);
            }
        }
        """);

    [Fact]
    public Task AttributesOfForwardedFieldsAndEvents() => Runs("""
        using System.ComponentModel;
        using System.Diagnostics.CodeAnalysis;
        using System.Reflection;

        public class Hull
        {
            [AllowNull] public string Flag = "";
            [EditorBrowsable(EditorBrowsableState.Never)] public int Depth;
            [EditorBrowsable(EditorBrowsableState.Never), Browsable(false)] public event Action? Sunk;
            public void Sink() => Sunk?.Invoke();
        }

        public partial class Amphibian : Car, Hull { }

        static class P
        {
            static void Main()
            {
                new Amphibian().Flag = null;
                Type type = typeof(Amphibian);
                Chk.Ok(type.GetProperty("Depth")!.GetCustomAttribute<EditorBrowsableAttribute>() is { State: EditorBrowsableState.Never });
                Chk.Ok(type.GetEvent("Sunk")!.GetCustomAttribute<EditorBrowsableAttribute>() is { State: EditorBrowsableState.Never });
                Chk.Ok(type.GetEvent("Sunk")!.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false });
            }
        }
        """);

    [Fact]
    public Task AttributesOfMembersLeftAbstract() => Runs("""
        using System.Diagnostics.CodeAnalysis;

        public abstract class Shape
        {
            [return: MaybeNull] public abstract string Describe();
            [AllowNull] public abstract string Label { get; set; }
        }

        public abstract partial class Drawing : Car, Shape { }

        public class Square : Drawing
        {
            [return: MaybeNull] public override string Describe() => null;
            [AllowNull] public override string Label { get; set; } = "";
        }

        static class P
        {
            static void Main()
            {
                Drawing drawing = new Square();
                drawing.Label = null;
                Chk.Ok(drawing.Describe()?.Length is null);
            }
        }
        """);

    [Fact]
    public Task InitOfAPointer() => Compiles("""
        public unsafe class Hull { public int* Data { get; init; } }
        public partial class Amphibian : Car, Hull { }
        """);
}
