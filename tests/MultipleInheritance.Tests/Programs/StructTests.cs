using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Structs with several bases.</summary>
public sealed class StructTests : ProgramTests
{
    [Fact]
    public Task ValueEquality() => Runs("""
        public partial struct S : Engine, Tag
        {
        }

        static class P
        {
            static void Main()
            {
                var a = new S
                {
                    Power = 1,
                    Label = "q"
                };
                var b = a;
                Chk.Ok(a.Equals(b));
                b.Power = 2;
                Chk.Ok(!a.Equals(b));
                Chk.Eq(1, a.Power);
                object o = a;
                Chk.Ok(o is Engine { Power: 1 } and Tag { Label: "q" });
                Engine e = a;
                e.Power = 9;
                Chk.Eq(1, a.Power);
                a.AsEngine.Power = 9;
                Chk.Eq(9, a.Power);
                S? m = a;
                Chk.Ok(m is Engine);
                Chk.Ok(m is { Power: 9 });
                m = null;
                Chk.Ok(m is not Engine);
            }
        }
        """);

    [Fact]
    public Task DefaultValue() => Runs("""
        public partial struct S : Engine, Boat
        {
        }

        static class P
        {
            static void Main()
            {
                S s = default;
                object o = s;
                Chk.Ok(o is Engine);
                Chk.Ok(o is not Boat);
                Chk.Ok(s is not Boat);
                Chk.Ok(new S() is Boat);
            }
        }
        """);

    [Fact]
    public Task ReadonlyStruct() => Runs("""
        public readonly partial struct X : Engine, Tag, Boat
        {
            public X(int p) : this()
            {
            }
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Chk.Eq(0, x.Power);
                Chk.Ok((object)x is Boat);
            }
        }
        """);
}
