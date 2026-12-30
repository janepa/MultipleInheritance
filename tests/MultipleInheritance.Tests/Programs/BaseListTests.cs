using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>What can be a base, and what is reported when it cannot.</summary>
public sealed class BaseListTests : ProgramTests
{
    [Fact]
    public Task ClassThatEmbedsItself_IsReported() => Reports("MI0003 MI0003", """
        [Inherits<B>]
        public partial class A
        {
        }

        [Inherits<A>]
        public partial class B
        {
        }
        """);

    [Fact]
    public Task StructThatEmbedsItself_IsReported() => Reports("MI0003 MI0003", """
        public partial struct A : Engine, B
        {
        }

        public partial struct B : Boat, A
        {
        }
        """);

    [Fact]
    public Task TupleAsBase() => Runs("""
        public partial struct Pt : ValueTuple<int, int>, Tag
        {
        }

        static class P
        {
            static void Main()
            {
                var p = new Pt();
                p.Item1 = 3;
                object o = p;
                Chk.Ok(o is ValueTuple<int, int> { Item1: 3 } and Tag);
                Chk.Ok(o is (3, 0));
            }
        }
        """);

    [Fact]
    public Task NullableAndEnumBases_AreErrors() => Reports("CS0527", """
        public enum E
        {
            A
        }

        public partial class X : Car, E
        {
        }
        """);

    [Fact]
    public Task DelegateAsBase_IsAnError() => Reports("CS0527", """
        public delegate void D();
        public partial class X : Car, D
        {
        }
        """);

    [Fact]
    public Task ArrayAndPointerBases_AreErrors() => Reports("CS1521 CS0527", """
        public partial class X : Car, int[]
        {
        }
        """);

    [Fact]
    public Task SealedStaticAndRefStructBases_AreErrors() => Reports("CS1721 CS1721 CS0527", """
        public sealed class Se
        {
        }

        public static class St
        {
        }

        public ref struct Rs
        {
        }

        public partial class X : Car, Se, St, Rs
        {
        }
        """);

    [Fact]
    public Task SameBaseTwice_IsReported() => Reports("MI0004", """
        public partial class X : Car, Boat, Boat
        {
            public new string Name => "";
        }
        """);

    [Fact]
    public Task AttributeClassAsBase() => Runs("""
        public class InfoAttribute : Attribute
        {
            public string? Text { get; set; }
        }

        public partial class MarkAttribute : Attribute, InfoAttribute
        {
        }

        [Mark]
        public class U
        {
        }

        static class P
        {
            static void Main()
            {
                var m = (MarkAttribute)typeof(U).GetCustomAttributes(false)[0];
                Chk.Ok((object)m is InfoAttribute);
            }
        }
        """);

    [Fact]
    public Task RealBaseClassTwice_IsAnError() => Reports("CS1721", """
        public partial class X : Car, Car
        {
        }
        """);

    [Fact]
    public Task RealBaseClassTwiceAndAnotherBase_IsAnError() => Reports("CS1721", """
        public partial class X : Car, Boat, Car
        {
            public new string Name => "";
        }
        """);

    [Fact]
    public Task ClassAfterInterface() => Runs("""
        public partial class X : IDisposable, Car, Boat
        {
            public new string Name => "";

            public void Dispose()
            {
            }
        }

        static class P
        {
            static void Main()
            {
                Chk.Ok(new X()is Boat and IDisposable);
                Car c = new X();
                Chk.Ok(c is X);
            }
        }
        """);

    [Fact]
    public Task IntAsBase() => Runs("""
        public partial class Score : Car, int
        {
        }

        static class P
        {
            static void Main()
            {
                var s = new Score(5);
                Chk.Ok(s is int);
                Chk.Ok((object)s is int and > 4);
                Chk.Ok((object)s is 5);
                int i = s;
                Chk.Eq(5, i);
                Chk.Eq(2, (object)s switch
                {
                    4 => 1,
                    5 => 2,
                    _ => 3
                });
                Chk.Ok((object)s is int n && n == 5);
                Chk.Eq(7, s + 2);
            }
        }
        """);

    [Fact]
    public Task InheritedTypeThatIsNotPartial_IsReported() => Reports("MI0001", """
        public class X : Car, Boat
        {
        }
        """);

    [Fact]
    public Task FileLocalType_IsReported() => Reports("MI0006", """
        file partial class Hidden : Car, Boat
        {
            public new string Name => "x";
        }
        """);
}
