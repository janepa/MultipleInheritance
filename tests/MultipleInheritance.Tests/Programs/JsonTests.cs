using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>System.Text.Json.</summary>
public sealed class JsonTests : ProgramTests
{
    [Fact]
    public Task DerivedTypeOfTheTypeItself() => Runs(""""
        using System.Text.Json; using System.Text.Json.Serialization;
        [JsonDerivedType(typeof(Truck), "truck")] partial class Amph : Car, Hull { }
        class Hull { public int Draft { get; set; } }
        class Truck : Amph { public int Load { get; set; } }
        class P
        {
            static void Main()
            {
                string json = JsonSerializer.Serialize<Amph>(new Truck { Load = 3, Draft = 2 });
                Chk.Ok(json.StartsWith("""{"$type":"truck",""") && json.Contains("\"Draft\":2"), json);
                Chk.Ok(JsonSerializer.Deserialize<Amph>(json) is Truck { Load: 3, Draft: 2 });
                Chk.Ok(!JsonSerializer.Serialize(new Amph()).Contains("$type"));
                Chk.Ok(JsonSerializer.Deserialize<List<Amph>>($"[{json},{{\"Draft\":7}}]") is [Truck, { Draft: 7 } and not Truck]);
            }
        }
        """");

    [Fact]
    public Task DerivedTypeWithSeveralBases() => Runs(""""
        using System.Text.Json; using System.Text.Json.Serialization;
        [JsonPolymorphic(TypeDiscriminatorPropertyName = "kind"), JsonDerivedType(typeof(Mi), "mi"), JsonDerivedType(typeof(Rec), 7)]
        interface IRoot { }
        class Root : IRoot { public int R { get; set; } } class Hull { public int Draft { get; set; } }
        partial class Mi : Root, Hull { }
        [Inherits<Hull>] partial record Rec(int A, string B = "b", int C = 1, int D = 2, int E = 3) : IRoot;
        class P
        {
            static void Main()
            {
                IRoot mi = new Mi { R = 1, Draft = 2 }, rec = new Rec(5) { Draft = 6 };
                string json = JsonSerializer.Serialize(mi);
                Chk.Ok(json.StartsWith("""{"kind":"mi",""") && json.Contains("\"Draft\":2"), json);
                Chk.Ok(JsonSerializer.Deserialize<IRoot>(json) is Mi { R: 1, Draft: 2 });
                json = JsonSerializer.Serialize(rec);
                Chk.Ok(json.StartsWith("""{"kind":7,""") && json.Contains("\"Draft\":6"), json);
                Chk.Ok(JsonSerializer.Deserialize<IRoot>(json) is Rec { A: 5, B: "b", E: 3, Draft: 6 });
                Hull hull = (Rec)JsonSerializer.Deserialize<IRoot>(json)!;
                Chk.Ok(hull is Rec { Draft: 6 });
            }
        }
        """");

    [Fact]
    public Task ReferencesErrorsAndConstructors() => Runs(""""
        using System.Text.Json; using System.Text.Json.Serialization;
        class Hull { public int Draft { get; set; } } partial class Node : Car, Hull { public Node? Next { get; set; } }
        partial class Own : Car, Hull
        {
            [JsonConstructor] internal Own(int size) => Size = size; public Own() { } public int Size { get; }
        }
        partial class Primary(int size) : Car, Hull { public int Size => size; }
        partial struct Raft : Hull { public int Own { get; set; } }
        class P
        {
            static void Main()
            {
                var options = new JsonSerializerOptions { ReferenceHandler = ReferenceHandler.Preserve };
                var node = new Node { Draft = 4 }; node.Next = node;
                var copy = JsonSerializer.Deserialize<Node>(JsonSerializer.Serialize(node, options), options)!;
                Chk.Ok(ReferenceEquals(copy, copy.Next)); Chk.Eq(4, copy.Draft);
                try
                {
                    JsonSerializer.Deserialize<Node>("""{"Next":{"Draft":"x"}}"""); Chk.Ok(false);
                }
                catch (JsonException e) { Chk.Eq("$.Next.Draft", e.Path); }
                Chk.Ok(JsonSerializer.Deserialize<Own>("""{"Size":3,"Draft":2}""") is { Size: 3, Draft: 2 });
                Chk.Ok(JsonSerializer.Deserialize<Primary>("""{"Size":3,"Draft":2}""") is { Size: 3, Draft: 2 });
                Chk.Ok(JsonSerializer.Deserialize<Raft>("""{"Own":3,"Draft":2}""") is { Own: 3, Draft: 2 });
            }
        }
        """");

    [Fact]
    public Task ConverterWithoutTheObjectConverterOfDotNet() => Runs("""
        using System.Reflection; using System.Text.Json; using System.Text.Json.Serialization;
        class Info
        {
            [JsonPropertyName("the_id")] public int Id { get; set; }
            [JsonIgnore] public string Secret { get; set; } = "s";
            [JsonInclude] internal int Hidden = 3;
        }
        class Extra
        {
            public string Note { get; set; } = "n";
            public string Init { get; init; } = "i";
            [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }
        }
        partial class M : Info, Extra { public M? Next { get; set; } }
        [Inherits<Extra>] partial record R(int A, string B = "b") { public required int Must { get; set; } }
        partial struct S : Extra { public int Own { get; set; } }
        class P
        {
            static void Same<T>(T value)
            {
                var options = new JsonSerializerOptions();
                Type converter = typeof(InheritanceJsonConverter).GetNestedType("Converter`1", BindingFlags.NonPublic)!.MakeGenericType(typeof(T));
                options.Converters.Add((JsonConverter)Activator.CreateInstance(converter, options)!);
                string json = JsonSerializer.Serialize(value);
                Chk.Eq(json, JsonSerializer.Serialize(value, options));
                Chk.Eq(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<T>(json, options)));
                Chk.Eq(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<T>(json)));
            }
            static void Main()
            {
                Same(new M { Id = 1, Note = "x", Hidden = 4, Next = new M { Id = 2, Init = "z" } });
                Same(new R(3) { Must = 5, Note = "q" });
                Same(new S { Own = 2, Note = "k" });
            }
        }
        """);

    [Fact]
    public Task WriteAndReadBack() => Runs(""""
        public class Info
        {
            [System.Text.Json.Serialization.JsonPropertyName("the_id")] public int Id { get; set; }
            [System.Text.Json.Serialization.JsonIgnore] public string Secret { get; set; } = "s";
        }
        public class Extra
        {
            [System.Text.Json.Serialization.JsonPropertyName("note!")] public string Note { get; set; } = "n";
            public string Init { get; init; } = "i";
        }
        public partial class M : Info, Extra, Engine { public M? Next { get; set; } }
        [Inherits<Extra>] public partial record R(int A, string B = "b");
        public partial struct S : Extra, Engine { public int Own { get; set; } }
        public class D : M { public int More { get; set; } = 6; }

        static class P
        {
            static string Ser<T>(T v) => System.Text.Json.JsonSerializer.Serialize(v);
            static T De<T>(string s) => System.Text.Json.JsonSerializer.Deserialize<T>(s)!;

            static void Main()
            {
                Chk.Eq("""{"Next":{"Next":null,"note!":"n","Init":"i","Power":0,"On":false,"the_id":2},"note!":"x","Init":"i","Power":3,"On":false,"the_id":1}""".Length,
                    Ser(new M { Id = 1, Note = "x", Power = 3, Next = new M { Id = 2 } }).Length);
                var m = De<M>("""{"the_id":5,"note!":"y","Init":"z","Power":4,"Next":{"the_id":6}}""");
                Chk.Eq(5, m.Id);
                Chk.Eq("y", m.Note);
                Chk.Eq("z", m.Init);
                Chk.Eq(4, m.Power);
                Chk.Eq(6, m.Next!.Id);
                Extra e = m;
                Chk.Ok(e is M);
                var r = De<R>("""{"A":3,"note!":"q"}""");
                Chk.Eq(3, r.A);
                Chk.Eq("b", r.B);
                Chk.Eq("q", r.Note);
                var s = De<S>(Ser(new S { Own = 2, Power = 3, Note = "k" }));
                Chk.Eq(2, s.Own);
                Chk.Eq(3, s.Power);
                Chk.Eq("k", s.Note);
                Chk.Ok(Ser(new D()).Contains("\"More\":6"));
                Chk.Eq("null", Ser<M?>(null));
            }
        }
        """");

    [Fact]
    public Task GenericBase() => Runs(""""
        using System.Text.Json;

        public class Shelf<T> { public T? Top { get; set; } }

        public partial class Named<T>(string label) : Car, Shelf<T> { public string Label => label; }

        static class P
        {
            static void Main()
            {
                Named<int> named = JsonSerializer.Deserialize<Named<int>>("""{"Label":"x","Top":3}""")!;
                Chk.Eq("x", named.Label);
                Chk.Eq(3, named.Top);
            }
        }
        """");
}
