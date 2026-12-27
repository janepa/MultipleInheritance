using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Copies: <c>with</c>, <c>MemberwiseClone</c> and copy constructors.</summary>
public sealed class CopyTests : ProgramTests
{
    [Fact]
    public Task With_GivesTheCopyItsOwnBase() => Runs("""
        [Inherits<Hull>] partial record Rec(int A);
        class Hull { public int Draft = 1; public List<int> Log = new(); }
        class P
        {
            static void Main()
            {
                var r = new Rec(1) { Draft = 3 };
                var c = r with { A = 2 };
                c.Draft = 9;
                Chk.Eq(3, r.Draft);
                Chk.Eq(9, c.Draft);
                c.Log.Add(1); // what a base refers to stays shared, as in any record
                Chk.Eq(1, r.Log.Count);
                Hull h = c, o = r;
                Chk.Ok(ReferenceEquals((Rec)h, c), "copy's owner");
                Chk.Ok(ReferenceEquals((Rec)o, r), "original's owner");
            }
        }
        """);

    [Fact]
    public Task With_BaseOfTheCopyCallsOverridesOfTheCopy() => Runs("""
        class Hull { public int Draft = 1; public virtual string Who() => "hull"; public string Ask() => Who(); }
        partial record Rec(int A) : object, Hull { public override string Who() => "record " + A + " " + base.Who(); }
        class P
        {
            static void Main()
            {
                var r = new Rec(1) { Draft = 5 };
                var c = r with { A = 2 };
                c.Draft = 6;
                Chk.Eq("record 1 hull", r.Ask());
                Chk.Eq("record 2 hull", c.Ask());
                Chk.Eq(5, r.Draft);
                Hull h = c;
                Chk.Eq("record 2 hull", h.Ask());
                Chk.Ok(ReferenceEquals((Rec)h, c), "owner");
            }
        }
        """);

    [Fact]
    public Task WithOnDerivedAndGenericRecords() => Runs("""
        class Hull<T> { public T? Value; }
        partial record Rec<T>(T A) : object, Hull<T>;
        partial record Der<T>(T A, int B) : Rec<T>(A), Extra;
        class Extra { public int X; }
        class P
        {
            static void Main()
            {
                var r = new Der<string>("a", 1) { Value = "v", X = 1 };
                Rec<string> up = r;
                var c = (Der<string>)(up with { A = "b" });
                c.Value = "w";
                c.X = 2;
                Chk.Eq("v", r.Value);
                Chk.Eq(1, r.X);
                Chk.Eq("w", c.Value);
                Chk.Eq(2, c.X);
                Extra x = c;
                Chk.Ok(ReferenceEquals((Der<string>)x, c), "owner");
            }
        }
        """);

    [Fact]
    public Task With_RunsCopyConstructorsOfRecordBases() => Runs("""
        record Part(string N)
        {
            public Part() : this("n") { } public int Copies; protected Part(Part o) { N = o.N; Copies = o.Copies + 1; }
        }
        [Inherits<Part>] partial record Rec(int A);
        class P
        {
            static void Main()
            {
                var r = new Rec(1);
                var c = r with { A = 2 };
                Chk.Eq(1, c.Copies);
                Chk.Eq(0, r.Copies);
                Chk.Eq("n", c.N);
            }
        }
        """);

    [Fact]
    public Task WithAndNestedBasesValueTypesAndARealBaseClass() => Runs("""
        class Inner { public int I; }
        partial class Mid : object, Inner { public int M; }
        struct S { public int V; }
        partial record Rec(int A) : object, Mid, S;
        class P
        {
            static void Main()
            {
                var r = new Rec(1) { I = 1, M = 1, V = 1 };
                var c = r with { A = 2 };
                c.I = 2; c.M = 2; c.V = 2;
                Chk.Eq("1 1 1", $"{r.I} {r.M} {r.V}");
                Chk.Eq("2 2 2", $"{c.I} {c.M} {c.V}");
                Inner i = c;
                Chk.Ok(((object)i) is Rec q && ReferenceEquals(q, c), "is");
            }
        }
        """);

    [Fact]
    public Task WithAndHandwrittenCopyConstructor() => Runs("""
        class Hull { public int Draft; }
        [Inherits<Hull>] partial record Rec(int A)
        {
            protected Rec(Rec o) { A = o.A + 10; Draft = o.Draft + 1; }
        }
        class P
        {
            static void Main()
            {
                var r = new Rec(1) { Draft = 3 };
                var c = r with { };
                Chk.Eq(11, c.A);
                Chk.Eq(4, c.Draft);
                Chk.Eq(3, r.Draft);
                Hull o = r;
                Chk.Ok(ReferenceEquals((Rec)o, r), "original's owner");
            }
        }
        """);

    [Fact]
    public Task With_SharesWhatCannotBeCopied() => Runs("""
        class Fin { public int F; ~Fin() { } }
        partial record Rec(int A) : object, List<int>, Fin;
        class P
        {
            static void Main()
            {
                var r = new Rec(1);
                r.Add(1);
                r.Add(2);
                var c = r with { A = 2 };
                c.Add(3);
                c.F = 7;
                Chk.Eq(3, r.Count);
                Chk.Eq(7, r.F);
                List<int> l = c;
                Chk.Ok(ReferenceEquals((Rec)l, r), "still the original's");
            }
        }
        """);

    [Fact]
    public Task MemberwiseCloneAndClone() => Runs("""
        class Hull : ICloneable { public int Draft; public virtual object Clone() => MemberwiseClone(); }
        class Deck { public int D; }
        partial class Ship : object, Hull, Deck
        {
            public int Id;
            public override object Clone() => MemberwiseClone();
            public Ship Copy() { Func<object> f = MemberwiseClone; return (Ship)f(); }
        }
        partial class Tug : Ship, Tow { }
        class Tow { public int T; }
        class P
        {
            static void Main()
            {
                var t = new Tug { Id = 1, Draft = 1, D = 1, T = 1 };
                foreach (var c in new[] { (Tug)t.Clone(), (Tug)t.Copy() })
                {
                    c.Draft = 2; c.D = 2; c.T = 2;
                    Chk.Eq("1 1 1", $"{t.Draft} {t.D} {t.T}");
                    Hull h = c; Tow w = c;
                    Chk.Ok(ReferenceEquals(h as Tug, c), "hull");
                    Chk.Ok(ReferenceEquals((Tug)w, c), "tow");
                    Chk.Ok(ReferenceEquals(h.Clone().GetType(), typeof(Tug)), "clone");
                }
            }
        }
        """);

    [Fact]
    public Task OfTypeAndCast_FindEmbeddedBases() => Runs("""
        class Hull { public int Draft; }
        struct Motor { public int Hp; }
        partial class Van : object, Hull, Motor { }
        class P
        {
            static void Main()
            {
                object[] all = [new Van { Draft = 1, Hp = 5 }, "text", new Hull { Draft = 2 }, new Motor { Hp = 6 }];
                Chk.Eq(3, all.OfType<Hull>().Sum(h => h.Draft));
                Chk.Eq(11, all.OfType<Motor>().Sum(h => h.Hp));
                Chk.Eq(1, Enumerable.OfType<string>(all).Count());
                var hulls = all.OfType<Hull>().ToArray();
                Chk.Eq(1, hulls.OfType<Van>().Count());
                Chk.Eq(1, new[] { all[0] }.Cast<Hull>().Single().Draft);
                Chk.Eq(1, (from Hull h in new[] { all[0] } select h.Draft).Single());
                Func<System.Collections.IEnumerable, IEnumerable<Hull>> f = Enumerable.OfType<Hull>;
                Chk.Eq(2, f(all).Count());
                try { all.Cast<Hull>().ToArray(); Chk.Ok(false, "no exception"); } catch (InvalidCastException) { }
                List<int> ints = [1, 2];
                Chk.Ok(ReferenceEquals(ints, ints.Cast<int>()), "same sequence");
                Chk.Eq(2, new object?[] { null, 1 }.Cast<int?>().Count());
                try { ((IEnumerable<object>)null!).OfType<Hull>(); Chk.Ok(false, "null"); } catch (ArgumentNullException) { }
            }
        }
        """);

    [Fact]
    public Task CopyOfADerivedRecord_KeepsItsOwnBases() => Runs("""
        public partial record Cargo<T>(int Id) : object, Hold<T>;
        public class Hold<T> { public T? Load; public List<T> Log = []; }
        [Inherits<Hold<int>>]
        public partial record Crate(int Id) { public string? Label { get; set; } }
        public record HeavyCrate(int Id, int Kilos) : Crate(Id);
        static class P
        {
            static void Main()
            {
                var first = new HeavyCrate(1, 2) { Load = 3, Label = "l" };
                HeavyCrate second = first with { Kilos = 9 };
                second.Load = 8;
                Chk.Eq(3, first.Load);
                Chk.Eq("8 l 1 9", $"{second.Load} {second.Label} {second.Id} {second.Kilos}");

                Crate crate = first;
                Crate third = crate with { Id = 7 };
                third.Load = 100;
                Chk.Eq(3, first.Load);
                Chk.Ok(third is HeavyCrate { Kilos: 2, Id: 7 });
                Chk.Ok((Hold<int>)third is HeavyCrate);

                var cargo = new Cargo<string>(4) { Load = "x" };
                Chk.Eq("x", (cargo with { Id = 5 }).Load);
            }
        }
        """);

    [Fact]
    public Task With_KeepsTypeTestsRight() => Runs("""
        [Inherits<Boat>, Inherits<Engine>]
        public partial record R(int A)
        {
        }

        static class P
        {
            static void Main()
            {
                var r = new R(1)
                {
                    Draft = 2,
                    Power = 5
                };
                var s = r with
                {
                    A = 2
                };
                s.Power = 6;
                object o = r;
                Chk.Ok(o is Boat and Engine { Power: 5 });
                Chk.Ok(o is Boat and R { A: 1 });
                Chk.Ok(s is Boat and Engine { Power: 6 });
            }
        }
        """);
}
