using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Patterns and switches with embedded bases.</summary>
public sealed class PatternTests : ProgramTests
{
    [Fact]
    public Task SwitchExpressionInInterpolation() => Runs("""
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "";
        }

        static class P
        {
            static void Main()
            {
                object o = new X();
                Chk.Eq("[2]3", $"[{o switch {Boat { Draft: 9 } => 1, Car => 2, _ => 0}, 0:D}]{(o switch {Boat { Draft: 9 } => 0, Car c => c switch {X { Power: 9 } => 1, Boat => 3, _ => 4}, _ => 9})}".Replace(",0:D", ""));
            }
        }
        """);

    [Fact]
    public Task TypeTestsInInterpolation() => Runs(""""
        public partial class X : Car, Boat { public new string Name => ""; }
        public partial struct S : Car, Boat { public string Name => ""; }

        static class P
        {
            static void Main()
            {
                Boat boat = new X();
                Car car = (X)boat;
                S s = new();
                Chk.Eq("True", $"{boat is X}");
                Chk.Eq("True, True", $"{boat is X}, {car is X}");
                Chk.Eq("True ", $"{boat is X,-5}");
                Chk.Eq("True", $"{boat is X:G}");
                Chk.Eq("True", $@"{boat is X}");
                Chk.Eq("True", $"""{boat is X}""");
                Chk.Eq("{True}", $$"""{{{boat is X}}}""");
                Chk.Eq("[True]", $"[{$"{boat is X}"}]");
                Chk.Eq("yes", $"{(boat is X ? "yes" : "no")}");
                Chk.Eq("FalseTrue", $"{!(boat is X)}{boat is X x && x == car}");
                Chk.Eq("True", $"{s is Boat}");
            }
        }
        """");

    [Fact]
    public Task PatternsNextToVerbatimAndRawStrings() => Runs(""""
        public partial class X : Car, Boat { public new string Name => ""; }
        static class P { static void Main() { object o = new X(); string s = $"""
           a
           {(o is Boat { Draft: 9 } or Car ? 1 : 0)}
           """; Chk.Ok(s.EndsWith("1")); string t = $@"
        {(o is Boat { Draft: 9 } or Car)}"; Chk.Ok(t.EndsWith("True")); } }
        """");

    [Fact]
    public Task CommentsInsidePatterns() => Runs("""
        public partial class X : Car, Boat { public new string Name => ""; }
        static class P { static void Main() { object o = new X(); Chk.Ok(o is Boat /* a */ { Draft: 9 } // b
           or /* c */ Car // d
           ); var r = o switch
           {
        #pragma warning disable CS0162
              // first
              Boat { Draft: 9 } => 1, // x
        #if true
              Car => 2,
        #endif
              _ => 3
           }; Chk.Eq(2, r); } }
        """);

    [Fact]
    public Task GotoCaseAndWhen() => Runs("""
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "";
        }

        static class P
        {
            static int F(object o)
            {
                switch (o)
                {
                    case Boat { Draft: 9 }:
                    case Car { Seats: 7 }:
                        return 1;
                    case Engine e when e.Power == 3:
                        goto default;
                    case Car c when c.Seats == 4:
                        return 2;
                    case string:
                        goto case null;
                    case null:
                        return 5;
                    default:
                        return 4;
                }
            }

            static void Main()
            {
                Chk.Eq(2, F(new X()));
                Chk.Eq(4, F(new X { Power = 3 }));
                Chk.Eq(1, F(new X { Seats = 7 }));
                Chk.Eq(5, F("s"));
            }
        }
        """);

    [Fact]
    public Task AsAndCastChains() => Reports("CS0219", """
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "";
        }

        static class P
        {
            static void Main()
            {
                var x = new X
                {
                    Power = 5
                };
                Boat b = x;
                Car c = (Car)(object)b;
                Chk.Ok(ReferenceEquals(c, x));
                Chk.Eq(5, (b as Engine? )!.Value.Power);
                Chk.Eq(5, ((Engine)(object)b).Power);
                Chk.Ok((b as X) == x);
                Chk.Ok((X)b == x);
                Chk.Ok((new Boat() as X)is null);
                Chk.Ok((new Boat() as Engine? )is null);
                Chk.Throws<InvalidCastException>(() =>
                {
                    var q = (X)new Boat();
                });
                Chk.Throws<InvalidCastException>(() =>
                {
                    var q = (Engine)(object)new Boat();
                });
                Engine? n = (Engine? )(object)x;
                Chk.Eq(5, n!.Value.Power);
            }
        }
        """);

    [Fact]
    public Task NotNullAndNullablePatterns() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "";
        }

        public class H
        {
            public Car? C;
            public Boat? B;
        }

        static class P
        {
            static void Main()
            {
                var h = new H
                {
                    C = new X()
                };
                Chk.Ok(h is { C: Boat });
                Chk.Ok(h is { C: not null and Boat });
                Chk.Ok(h is { B: null or Car });
                Chk.Ok(h is { C: { } c } && c is Boat);
                Chk.Ok(!(h is { B: { } }));
                Chk.Eq(1, h switch
                {
                    { C: Boat { Draft: 9 } } => 0,
                    { C: X } => 1,
                    _ => 2
                });
                Chk.Ok(h is { C: { Seats: 4 } and Boat { Draft: 0.5 } });
                Chk.Ok(h is { C: var v } && v is X);
            }
        }
        """);

    [Fact]
    public Task PositionalPatterns() => Runs("""
        public class Pt2
        {
            public object? A;
            public Pt2? N;
            public void Deconstruct(out object? a, out Pt2? n)
            {
                a = A;
                n = N;
            }
        }

        public partial class X : Car, Boat, Pt2
        {
            public new string Name => "";
        }

        static class P
        {
            static void Main()
            {
                object o = new X
                {
                    A = new X
                    {
                        A = 1
                    },
                    N = new Pt2()
                };
                Chk.Ok(o is Pt2 (Boat { Draft: 9 } or Car, _));
                Chk.Ok(o is Pt2 (Boat and Car and Pt2 (1, null), (null, null)) and Boat);
                Chk.Ok(o is X (Boat, _) or Boat);
            }
        }
        """);

    [Fact]
    public Task GotoCaseWithConstants() => Runs("""
        public partial class X : Car, Boat { public new string Name => ""; }

        static class P
        {
            const int Two = 2;

            static string F(object o)
            {
                string r = "";
                switch (o)
                {
                    case Boat { Draft: 9 }: r += "b"; goto case 1;
                    case Car: r += "c"; goto case Two;
                    case 1: r += "1"; break;
                    case 2:
                    case 3:
                    {
                        switch (r)
                        {
                            case "c": r += "i"; goto case "z";
                            case "z": r += "z"; break;
                        }
                        r += "2"; goto case
                            "s";
                    }
                    case "s": r += "s"; goto case 1;
                    default: r += "d"; break;
                }
                return r;
            }

            static void Main()
            {
                Chk.Eq("cizs1".Replace("zs", "z2s"), F(new X()));
                Chk.Eq("b1", F(new Boat { Draft = 9 }));
                Chk.Eq("1", F(1));
                Chk.Eq("d", F(8.0));
            }
        }
        """);

    [Fact]
    public Task NullHandling() => Runs("""
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                X? n = null;
                Chk.Ok(!(n is Car));
                Chk.Ok(n is null);
                Chk.Ok(!(n is Boat));
                Boat? b = n;
                Chk.Ok(b is null);
                Chk.Ok((X? )b is null);
                Chk.Eq("null", S(null));
                Chk.Eq("car", S(new X()));
                Chk.Eq("null", O(null));
                Chk.Eq("boat", O(new X()));
                Chk.Eq("none", O("s"));
                Chk.Throws<NullReferenceException>(() =>
                {
                    Engine e = n!;
                });
            }

            static string S(X? x) => x switch
            {
                null => "null",
                Car => "car"
            };
            static string O(object? x) => x switch
            {
                null => "null",
                Boat { Draft: > 0 } => "boat",
                Car => "car",
                _ => "none"
            };
        }
        """);

    [Fact]
    public Task SwitchStatements() => Runs("""
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("ce", W(new X { Power = 5 }));
                Chk.Eq("b", W(new Boat()));
                Chk.Eq("c", W(new Car()));
                Chk.Eq("c", W(new X { Power = 1 }));
                Chk.Eq("d", W(3));
                Chk.Eq(3, G(new X { Seats = 9 }));
                Chk.Eq(2, G(new X { Draft = 7 }));
                Chk.Eq(1, G(new X()));
            }

            static string W(object o)
            {
                switch (o)
                {
                    case Boat { Draft: > 5 }:
                        return "deep";
                    case Engine { Power: > 3 } and Car:
                        return "ce";
                    case Car c when c.Seats > 100:
                        return "big";
                    case Car:
                        return "c";
                    case Boat b:
                        return "b";
                    default:
                        return "d";
                }
            }

            static int G(X x)
            {
                switch (x)
                {
                    case Car { Seats: > 5 }:
                        return 3;
                    case Boat { Draft: > 5 }:
                        return 2;
                    case Engine:
                        return 1;
                    default:
                        return 0;
                }
            }
        }
        """);

    [Fact]
    public Task TuplePatterns() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq(1, F(new X(), new X()));
                Chk.Eq(2, F(new Boat(), new X()));
                Chk.Eq(3, F("a", new X()));
                object a = new X();
                Chk.Ok((a, 1)is (Car and Boat, 1));
                Chk.Ok((a, a)is (Boat { Draft: > 1 }, _) or (Car, Boat));
            }

            static int F(object a, object b) => (a, b) switch
            {
                (Car, Boat) => 1,
                (Boat, Car) => 2,
                (_, Boat) => 3,
                _ => 0
            };
        }
        """);

    [Fact]
    public Task PropertyAndListPatterns() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "x";
        }

        public class Dock
        {
            public object? Slot;
            public Dock? Next;
            public object[] All = [];
        }

        static class P
        {
            static void Main()
            {
                var d = new Dock
                {
                    Slot = new X(),
                    Next = new Dock
                    {
                        Slot = new X
                        {
                            Draft = 3
                        }
                    },
                    All = [new X(), new Boat(), 5]
                };
                Chk.Ok(d is { Slot: Boat { Draft: > 2 } or Car });
                Chk.Ok(d is { Next.Slot: Boat { Draft: 3 } and Car });
                Chk.Ok(d is { Next: { Slot: Car { Seats: 1 } or Boat { Draft: 3 } } });
                Chk.Ok(d.All is [Car and Boat, Boat and not Car, int ]);
                Chk.Ok(d.All is [Boat { Draft: 9 } or Car, ..]);
                Chk.Eq(2, d.All switch
                {
                    [Boat { Draft: 9 }, ..] => 1,
                    [Car, ..] => 2,
                    _ => 3
                });
                Chk.Ok(d is { Slot: not (Car and Boat { Draft: 9 }) });
            }
        }
        """);

    [Fact]
    public Task NotAndOrAndParentheses() => Runs("""
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                object x = new X(), c = new Car();
                Chk.Ok(x is not (not Car or not Boat));
                Chk.Ok(c is not Boat and Car);
                Chk.Ok(c is (Boat or Car) and not Engine);
                Chk.Ok(x is (Boat or Plane) and (Car or Plane) and Engine);
                Chk.Ok(!(x is Car and not Boat));
                X y = (X)x;
                Chk.Ok(y is Car and Boat and Engine);
            }
        }

        public class Plane2
        {
        }
        """);

    [Fact]
    public Task DefiniteAssignmentAndCapturedVariables() => Runs("""
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                object o = new X
                {
                    Power = 3,
                    Seats = 8
                };
                if (o is Engine { Power: var p } e and Car { Seats: var s } c and Boat b)
                {
                    Chk.Eq(11, p + s);
                    Func<int> f = () => c.Seats + e.Power;
                    Chk.Eq(11, f());
                    Chk.Ok(ReferenceEquals(b, ((X)o).AsBoat));
                }
                else
                    Chk.Ok(false);
                if (o is not Boat q)
                    return;
                Chk.Eq(0.5, q.Draft);
            }
        }
        """);

    [Fact]
    public Task ConditionalAndNullCoalescingWithPatterns() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                object o = new X();
                string s = $"{(o is Boat or Car ? "y" : "n")}{o switch {Boat { Draft: 9 } => "1", Car => "2", _ => "3"}}";
                Chk.Eq("y2", s);
                var z = (o as Boat ?? new Boat
                {
                    Draft = 1
                }

                ).Draft;
                Chk.Eq(0.5, z);
                Car k = o is Car q ? q : new Car();
                Chk.Ok(ReferenceEquals(k, o));
            }
        }
        """);
}
