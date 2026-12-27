using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Types and bases that are not public.</summary>
public sealed class AccessibilityTests : ProgramTests
{
    [Fact]
    public Task PrivateNestedTypes() => Runs("""
        public partial class Outer
        {
            private class B1
            {
                public int X = 1;
            }

            private protected class B2
            {
                public int Y = 2;
            }

            private partial class T1 : B1, B2
            {
            }

            public static int Go()
            {
                var t = new T1();
                B2 b = t;
                return t.X + t.Y + (b is T1 ? 10 : 0);
            }
        }

        static class P
        {
            static void Main() => Chk.Eq(13, Outer.Go());
        }
        """);

    [Fact]
    public Task ProtectedNestedTypeWithAnInternalBase() => Compiles("""
        internal class Low
        {
            public int L = 1;
        }

        public partial class Outer
        {
            protected partial class T1 : Car, Low
            {
            }

            protected internal partial class T2 : Car, Low
            {
            }
        }
        """);

    [Fact]
    public Task PublicTypeWithAnInternalBase() => Runs("""
        internal class Low
        {
            public int L = 1;
        }

        public partial class T1 : Car, Low
        {
        }

        static class P
        {
            static void Main()
            {
                var t = new T1();
                Chk.Eq(1, t.L);
                Chk.Ok(((object)t) is Low);
            }
        }
        """);
}
