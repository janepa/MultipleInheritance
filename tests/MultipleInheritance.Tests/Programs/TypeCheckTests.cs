using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Type tests with <c>is</c> and <c>switch</c>.</summary>
public sealed class TypeCheckTests : ProgramTests
{
    [Fact]
    public Task NestedStructs() => Runs("""
        public interface I2
        {
        }

        public interface I1
        {
        }

        public class P0
        {
        }

        public class P1 : P0
        {
        }

        public class P5 : P1
        {
        }

        public class P3 : I1
        {
        }

        public class P4 : P3, I1
        {
        }

        public partial class M0 : P0, P4, P5
        {
            public int FM0 = 40;
        }

        public partial struct M5 : P0, M0, I2
        {
            public int FM5 = 45;
            public M5()
            {
            }
        }

        static class P
        {
            static bool A(M5 x) => x is P1;
            static bool B(M5 x) => x is P5;
            static bool C(M5 x) => x is P0;
            static bool D(M5 x) => x is P4;
            static bool E(object x) => x is P1;
            static int F(M5 x) => x is P1 ? 1 : 0;
            static bool G(M5 x) => x is P1 { };
            static bool H(M0 x) => x is P1;
            static bool I(M5 x) => x switch
            {
                P1 => true,
                _ => false
            };
            static bool J(M5 x) => x is P3;
            static bool K(M5 x) => (x as P1) != null;
            static bool L(M5 x) => x is M0;
            static bool N(M5? x) => x is P1;
            static void Main()
            {
                var m = new M5();
                Chk.Ok(E(m));
                Chk.Ok(B(m));
                Chk.Ok(C(m));
                Chk.Ok(D(m));
                Chk.Ok(A(m));
                Chk.Eq(1, F(m));
                Chk.Ok(G(m));
                Chk.Ok(H(new M0()));
                Chk.Ok(I(m));
                Chk.Ok(J(m));
                Chk.Ok(K(m));
                Chk.Ok(L(m));
                Chk.Ok(N(m));
            }
        }
        """);

    [Fact]
    public Task StructWithInterfacesOfItsBases() => Runs("""
        public interface IA
        {
        }

        public interface IB
        {
        }

        public class Q0 : IA
        {
        }

        public partial struct S : Boat, Q0, Engine
        {
        }

        static class P
        {
            static void Main()
            {
                var s = new S();
                Chk.Ok(s is IA);
                Chk.Ok(!(s is IB));
                Chk.Ok((s as IA) != null);
                Chk.Ok(s is Vehicle);
                Chk.Ok((s as Vehicle) != null);
                Chk.Ok(s is Vehicle { Name: "vehicle" } and Engine and IA);
                S? n = s;
                Chk.Ok(n is Vehicle);
                Chk.Ok((n as Vehicle) != null);
                n = null;
                Chk.Ok(!(n is Vehicle));
                Chk.Ok((n as Boat) == null);
            }
        }
        """);

    [Fact]
    public Task PlainStruct_IsNeverAClass() => Reports("CS0184 CS0039", """
        public partial class X : Car, Boat, Engine
        {
        }

        static class P
        {
            static bool A(Engine e) => e is Boat;
            static object? B(Engine e) => e as Boat;
            static void Main()
            {
            }
        }
        """);

    [Fact]
    public Task UnrelatedStruct_IsAWarning() => Reports("CS0184", """
        public partial struct S : Boat, Engine
        {
        }

        static class P
        {
            static bool A(S e) => e is Tag;
            static void Main()
            {
            }
        }
        """);

    [Fact]
    public Task NegatedTests() => Runs("""
        public class P0
        {
        }

        public class P1 : P0
        {
        }

        public class P3 : P1
        {
        }

        public class P5
        {
        }

        public struct S1
        {
        }

        public struct S2
        {
        }

        public partial class M1 : P5, S1
        {
        }

        public partial class M4 : P3, Tag
        {
            public int FM4 = 44;
        }

        public partial class M5 : M4, M1, S2
        {
        }

        static class P
        {
            static int A(M4? x) => x is (S1 and not (S2 and M4 { FM4: 44 })) ? 1 : 0;
            static int B(M4? x) => x is S2 and M4 { FM4: 44 } ? 1 : 0;
            static int C(M4? x) => x is not (S2 and M4 { FM4: 44 }) ? 1 : 0;
            static int D(object? x) => x is (S1 and not (S2 and M4 { FM4: 44 })) ? 1 : 0;
            static int E(M4? x) => x is S1 and not (S2 and M4) ? 1 : 0;
            static int F(M4? x) => x is S1 and not S2 ? 1 : 0;
            static int G(M4? x) => x is S1 and M4 { FM4: 44 } ? 1 : 0;
            static void Main()
            {
                var m = new M5();
                Chk.Eq(1, B(m));
                Chk.Eq(0, C(m));
                Chk.Eq(0, D(m));
                Chk.Eq(0, E(m));
                Chk.Eq(0, F(m));
                Chk.Eq(1, G(m));
                Chk.Eq(0, A(m));
            }
        }
        """);

    [Fact]
    public Task NullableValue() => Runs("""
        public partial class X : Car, Boat
        {
        }

        static class P
        {
            static bool A(Boat? b) => b is X;
            static bool N(int? i) => i is int;
            static void Main()
            {
                Chk.Ok(A(new X()));
                Chk.Ok(!A(null));
                Chk.Ok(!A(new Boat()));
            }
        }
        """);

    [Fact]
    public Task NestedAndOrChains() => Runs("""
        public partial class X : Car, Boat, Engine
        {
        }

        static class P
        {
            static bool A(Car? c) => c is { Seats: 4 } and not (Engine and Boat);
            static bool B(object o) => o is not (Engine and not (Boat and Car { Seats: 4 }));
            static bool C(Car c) => c is Engine and (not Boat or (Boat { Draft: 0.5 } and X));
            static bool D(H h) => h is { C: Engine and not (Boat and X) };
            static bool E(Car c) => c switch
            {
                Engine and not (Boat and X) => false,
                not (Boat and Engine) => false,
                _ => true
            };
            static void Main()
            {
                var x = new X();
                Chk.Ok(!A(x));
                Chk.Ok(A(new Car()));
                Chk.Ok(B(x));
                Chk.Ok(!B(new Engine()));
                Chk.Ok(B(new Car()));
                Chk.Ok(C(x));
                Chk.Ok(!C(new Car()));
                Chk.Ok(!D(new H { C = x }));
                Chk.Ok(E(x));
                Chk.Ok(!E(new Car()));
            }
        }

        public class H
        {
            public Car? C;
        }
        """);

    [Fact]
    public Task InterfaceOfAStructBase() => Runs("""
        public interface I0
        {
        }

        public class P0
        {
        }

        public class P3 : P0
        {
        }

        public struct S1
        {
        }

        public struct S2
        {
            public int F = 5;
            public S2()
            {
            }
        }

        [Inherits<S1>, Inherits<S2>, Inherits<P3>]
        public partial class M6 : I0
        {
        }

        public sealed partial class M7 : P3, S1, S2, I0
        {
        }

        public partial struct M8 : S1, S2, I0
        {
        }

        static class P
        {
            static bool A(I0? x) => x is S2;
            static bool B(I0? x) => x is S2 { F: 5 };
            static bool C(I0? x) => x is S1;
            static bool D(I0? x) => x is P3;
            static bool E(I0 x) => x switch
            {
                S2 => true,
                _ => false
            };
            static int F(I0 x) => x is S2 s ? s.F : 0;
            static void Main()
            {
                foreach (I0 x in new I0[]
                {
                    new M6(),
                    new M7(),
                    new M8()
                }

                )
                {
                    Chk.Ok(A(x));
                    Chk.Ok(B(x));
                    Chk.Ok(C(x));
                    Chk.Ok(E(x));
                    Chk.Eq(5, F(x));
                }

                Chk.Ok(D(new M6()));
                Chk.Ok(D(new M7()));
                Chk.Ok(!A(null));
            }
        }
        """);

    [Fact]
    public Task InterfaceThatOnlyAStructImplements() => Runs("""
        public interface I0
        {
        }

        public struct S2
        {
            public int F = 5;
            public S2()
            {
            }
        }

        public partial struct M8 : Boat, S2, I0
        {
        }

        static class P
        {
            static bool A(I0? x) => x is S2;
            static bool B(I0? x) => x is S2 { F: 5 };
            static bool C(I0? x) => x is Boat and S2;
            static bool E(I0 x) => x switch
            {
                S2 => true,
                _ => false
            };
            static int F(I0 x) => (x as S2? )?.F ?? 0;
            static int G(I0 x) => ((S2)(object)x).F;
            static void Main()
            {
                var x = new M8();
                Chk.Ok(A(x));
                Chk.Ok(B(x));
                Chk.Ok(C(x));
                Chk.Ok(E(x));
                Chk.Eq(5, F(x));
                Chk.Eq(5, G(x));
            }
        }
        """);

    [Fact]
    public Task InterfaceThatNobodyImplements_IsReported() => Reports("CS0184 CS8121", """
        public interface I0
        {
        }

        public partial struct M8 : Boat, Engine
        {
        }

        static class P
        {
            static bool A(I0 x) => x is Tag;
            static bool B(I0 x) => x is Tag { };
            static void Main()
            {
            }
        }
        """);

    [Fact]
    public Task ArrayOfFunctionPointers() => Runs("""
        static unsafe class P
        {
            static void Main()
            {
                object o = new delegate*<int, void>[1];
                var pointers = (delegate*<int, void>[])o;
                Chk.Eq(1, pointers.Length);
            }
        }
        """);

    /// <summary>The two bases of the struct are both a <c>ValueType</c>, as every struct is.</summary>
    [Fact]
    public Task ImpossibleTestsNextToAStructWithSeveralBases_StayErrors() => Reports("CS8121 CS8121", """
        public interface IShape { }
        public partial struct Pixel : Engine, Tag, IShape { }

        static class T
        {
            static bool A(IShape shape) => shape is int i && i > 0;
            static bool B(object o) => o is int and long;
        }
        """);
}
