using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Records as types and as bases.</summary>
public sealed class RecordTests : ProgramTests
{
    [Fact]
    public Task ReadonlyAndRecordStructs() => Runs("""
        public readonly partial struct Rs : Engine, Tag
        {
        }

        public partial record struct Rr(int N) : Tag, Engine
        {
        }

        public readonly partial record struct Rq(int N) : Tag
        {
        }

        static class P
        {
            static void Main()
            {
                object a = new Rs(new Engine { Power = 1 }, new Tag { Label = "l" });
                Chk.Ok(a is Engine { Power: 1 } and Tag { Label: "l" });
                var r = new Rr(2)
                {
                    Power = 4
                };
                Chk.Ok(r is Engine { Power: 4 });
                Chk.Eq(2, r.N);
                var q = r with
                {
                    N = 3
                };
                Chk.Eq(4, q.Power);
                Chk.Ok(r.Equals(r));
                Chk.Ok(!r.Equals(q));
            }
        }
        """);

    [Fact]
    public Task RecordClassWithDerivedRecord() => Runs("""
        public record Rb(int A);
        public partial record Rd(int A, int B) : Rb(A), Boat, Engine
        {
        }

        static class P
        {
            static void Main()
            {
                var r = new Rd(1, 2)
                {
                    Power = 3
                };
                Chk.Ok(r is Rb { A: 1 } and Boat and Engine { Power: 3 });
                var(a, b) = r;
                Chk.Eq(3, a + b);
                var s = r with
                {
                    B = 5
                };
                Chk.Eq(5, s.B);
                Chk.Eq(3, s.Power);
                Chk.Ok(r.ToString().StartsWith("Rd"));
            }
        }
        """);

    [Fact]
    public Task RecordAsBase_OverriddenInTheType() => Runs("""
        public record Point
        {
            public int N { get; init; } = 3;
            public virtual int X() => N;
            public virtual int Y { get; set; } = 1;
            public int Sum() => X() + Y;
            public virtual event Action? Moved;
            protected virtual int Hidden(int x) => x;
            public int CallHidden() => Hidden(1);
            public void Move() => Moved?.Invoke();
        }
        public partial class Pixel : Car, Point
        {
            public override int X() => base.X() * 10;
            protected override int Hidden(int x) => base.Hidden(x) + 1;
        }
        public class BigPixel : Pixel
        {
            public override int X() => base.X() + 5; public override int Y { get => base.Y + 100; set => base.Y = value; }
        }
        public sealed record Dot : Point { }

        static class P
        {
            static void Main()
            {
                Point p = new Pixel(), big = new BigPixel();
                Chk.Eq(31, p.Sum());
                Chk.Eq(2, p.CallHidden());
                Chk.Eq(35 + 101, big.Sum());
                big.Y = 7;
                Chk.Eq(35 + 107, big.Sum());
                Chk.Eq("Point { N = 3, Y = 1 }", p.ToString());
                Chk.Eq(true, p == (Point)new Pixel());
                Chk.Eq(p.GetHashCode(), ((Point)new Pixel()).GetHashCode());
                Chk.Eq(false, p == new Point()); // like any derived record

                // A copy isn't part of the pixel. It has values of its own.
                Point copy = p with { N = 4 };
                Chk.Eq(4, copy.X());
                Chk.Eq(1, copy.CallHidden());
                Chk.Eq(false, copy is Pixel);
                Chk.Eq(30, p.X());
                Chk.Eq(true, p is Pixel);
            }
        }
        """);

    [Fact]
    public Task RecordAsBase_OverriddenOnlyInADerivedClass() => Runs("""
        public record Point
        {
            public Point() { }
            protected Point(Point other) { N = other.N; Log = other.Log + "copied " + X() + ";"; }
            public string Log { get; init; } = "";
            public int N { get; init; } = 3;
            public virtual int X() => N;
            public sealed override string ToString() => "sealed";
        }
        public partial record Pixel : Car0, Point { }
        public record Car0;
        public record PlainPixel : Pixel;
        public record BigPixel : Pixel { public override int X() => base.X() + 5; }

        static class P
        {
            static void Main()
            {
                Chk.Eq(true, new Pixel().AsPoint == new Point());
                Chk.Eq(true, new PlainPixel().AsPoint == new Point());
                var big = new BigPixel();
                Chk.Eq(8, big.AsPoint.X());
                Chk.Eq("sealed", big.AsPoint.ToString());
                Chk.Eq(true, big == new BigPixel());
                var copy = big with { };
                Chk.Eq(false, ReferenceEquals(copy.AsPoint, big.AsPoint));
                Chk.Eq(8, copy.AsPoint.X());
                Chk.Eq(true, copy.AsPoint is BigPixel b && ReferenceEquals(b, copy));
                Chk.Eq("copied 3;", copy.AsPoint.Log);
            }
        }
        """);

    [Fact]
    public Task AbstractAndGenericRecordsAndRecordsWithParameters() => Runs("""
        public abstract record Shape { public abstract double Area(); public string Show() => $"{Area()}"; }
        public partial class Tile : Car, Shape { public override double Area() => 4; }
        public record Pair<T>(T First, T Second) { public virtual string Join() => $"{First}{Second}"; }
        public partial class Couple<T> : Car, Pair<T>
        {
            public Couple(T a, T b) : this(new Pair<T>(a, b)) { } public override string Join() => "(" + base.Join() + ")";
        }
        public class LoudCouple(int a) : Couple<int>(a, a) { public override string Join() => base.Join() + "!"; }

        static class P
        {
            static void Main()
            {
                Chk.Eq("4", ((Shape)new Tile()).Show());
                Pair<int> pair = new Couple<int>(1, 2);
                Chk.Eq("(12)", pair.Join());
                Chk.Eq("Pair { First = 1, Second = 2 }", pair.ToString());
                Chk.Eq("(33)!", ((Pair<int>)new LoudCouple(3)).Join());
                var (x, y) = pair;
                Chk.Eq(3, x + y);
            }
        }
        """);

    [Fact]
    public Task OverrideOfASynthesizedMember_IsAnError() => Reports("CS0115 MI0012", """
        public record Point { public int N; }
        public partial class Pixel : Car, Point { public override bool Equals(Point? other) => true; }
        """);

    [Fact]
    public Task AbstractRecordWithoutAllItsMembers_IsReported() => Reports("MI0013", """
        public abstract record Shape { public abstract double Area(); public abstract int Sides(); }
        public partial class Tile : Car, Shape { public override double Area() => 4; }
        """);

    [Fact]
    public Task RecordClass() => Runs("""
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
                Chk.Eq(2, s.A);
                Chk.Eq(5, s.Power);
                s.Power = 6;
                Chk.Eq(5, r.Power);
                Chk.Ok((object)r is Boat { Draft: 2 } and Engine { Power: 5 });
                _ = r.ToString();
                _ = r.GetHashCode();
                Chk.Ok(r.Equals(r));
            }
        }
        """);

    [Fact]
    public Task RecordWithABaseList() => Runs("""
        public record Rb(int Z = 1);
        public partial record R(int A) : Rb, Boat, Engine
        {
        }

        static class P
        {
            static void Main()
            {
                var r = new R(1);
                Chk.Eq(1, r.Z);
                Chk.Ok((object)r is Boat and Engine);
                _ = r.ToString();
            }
        }
        """);

    [Fact]
    public Task RecordStruct() => Runs("""
        public partial record struct R(int A) : Engine, Boat
        {
        }

        public readonly partial record struct Q(int A) : Engine, Tag
        {
        }

        static class P
        {
            static void Main()
            {
                var r = new R(1)
                {
                };
                r.Power = 4;
                Chk.Eq(4, r.Power);
                Chk.Eq(r, r);
                var q = new Q(1);
                Chk.Eq(0, q.Power);
                _ = q.ToString();
            }
        }
        """);

    /// <summary>C# copies a struct field by field, so the copy would have the same Boat.</summary>
    [Fact]
    public Task WithOnAStruct_LeavesTheOriginalAsItIs() => Runs("""
        public interface IFloating
        {
            double Draft { get; set; }
        }

        public partial record struct Raft(int Id) : Boat, IFloating;
        public readonly partial record struct Fixed(int Id) : Boat;
        public partial record struct Convoy : Raft;
        public partial record Fleet : object, Raft;

        static class P
        {
            static void Main()
            {
                var raft = new Raft(1) { Draft = 1 };
                Raft deeper = raft with { Draft = 5, Id = 2 };
                Chk.Eq((1, 1, 5, 2), (raft.Draft, raft.Id, deeper.Draft, deeper.Id));
                Chk.Eq("6 1", $"{(raft with { Draft = 6 }).Draft} {raft.Draft}");
                Chk.Eq(7, (raft with { Draft = 7 } with { Id = 3 }).Draft);
                Chk.Eq(9, Deepen(raft).Draft);
                Chk.Eq(1, raft.Draft);

                var fixedRaft = new Fixed(1);
                ((Boat)fixedRaft).Draft = 1;
                Fixed other = fixedRaft with { Id = 2 };
                ((Boat)other).Draft = 5;
                Chk.Eq((1, 5), (fixedRaft.Draft, other.Draft));

                var convoy = new Convoy(new Raft(1)) { Draft = 1 };
                Convoy convoy2 = convoy with { Draft = 5 };
                Chk.Eq((1, 5), (convoy.Draft, convoy2.Draft));
                var fleet = new Fleet(new Raft(1)) { Draft = 1 };
                Fleet fleet2 = fleet with { Draft = 5 };
                Chk.Eq((1, 5), (fleet.Draft, fleet2.Draft));
            }

            static T Deepen<T>(T value) where T : struct, IFloating => value with { Draft = 9 };
        }
        """);

    [Fact]
    public Task RecordAsEmbeddedBase() => Runs("""
        public record Rb(int Z)
        {
            public Rb() : this(1)
            {
            }
        }

        public partial class X : Car, Rb
        {
        }

        static class P
        {
            static void Main()
            {
                var r = new X();
                Chk.Eq(1, r.Z);
                var(z, w) = (r.Z, 1);
                Chk.Ok((object)r is Rb { Z: 1 } and Rb (1));
            }
        }
        """);

    [Fact]
    public Task Equality_OfTwoRecordsWithTheSameBase() => Reports("CS0252 CS0252", """
        public record Letter;

        public partial record Notice : object, Letter;

        public partial record Bill : object, Letter;

        static class P
        {
            static void Main()
            {
                var notice = new Notice();
                var bill = new Bill();
                Chk.Ok(!(notice == bill));
                Chk.Ok(notice != bill);
                Letter letter = notice;
                Chk.Ok(notice == letter);
            }
        }
        """);
}
