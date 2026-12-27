using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Unusual names, and names that clash.</summary>
public sealed class NameTests : ProgramTests
{
    [Fact]
    public Task MemberNamedLikeAGeneratedOne() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "";

            public int AsBoat = 3;
            public int Value;
            public bool HasValue;
            public void TryGetValue()
            {
            }
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Chk.Eq(3, x.AsBoat);
                Chk.Ok(x is Boat);
                Chk.Ok((object)x is Boat);
            }
        }
        """);

    [Fact]
    public Task BasesWithTheSameSimpleName() => Runs("""
        namespace A1
        {
            public class Same
            {
                public int P1;
            }
        }

        namespace A2
        {
            public class Same
            {
                public int P2;
            }
        }

        namespace A3
        {
            public partial class X : Car, A1.Same, A2.Same
            {
            }

            static class P
            {
                static void Main()
                {
                    var x = new X
                    {
                        P1 = 1,
                        P2 = 2
                    };
                    Chk.Eq(2, x.AsSame1.P2);
                    object o = x;
                    Chk.Ok(o is A1.Same { P1: 1 } and A2.Same { P2: 2 });
                }
            }
        }
        """);

    [Fact]
    public Task TypeNamedLikeItsBase() => Runs("""
        namespace A1
        {
            public class Same
            {
                public int P1;
            }
        }

        namespace A2
        {
            public partial class Same : Car, A1.Same
            {
            }

            static class P
            {
                static void Main()
                {
                    Chk.Eq(0, new Same().P1);
                    Chk.Ok((object)new Same() is A1.Same);
                }
            }
        }
        """);

    [Fact]
    public Task NamespacesThatHideSystemAndGlobal() => Runs("""
        namespace My.System
        {
            public class String
            {
            }

            public partial class X : Car, Boat, Engine
            {
                public new string Name => "";
            }

            static class P
            {
                static void Main()
                {
                    object o = new X();
                    Chk.Ok(o is Boat and Engine and Car);
                }
            }
        }
        """);

    [Fact]
    public Task MembersNamedObjectAndType() => Runs("""
        public class Type
        {
        }

        public class Object
        {
        }

        public partial class X : Car, Boat
        {
            public new string Name => "";

            public Type? T;
            public object? global;
        }

        static class P
        {
            static void Main()
            {
                Chk.Ok((object)new X() is Boat);
            }
        }
        """);

    [Fact]
    public Task KeywordsAsTypeNames() => Compiles("""
        public partial class @event : Car, Boat
        {
            public string @class => "c";
            public new string Name => AsBoat.Name;
        }
        """);

    [Fact]
    public Task KeywordsAsBasesAndMembers() => Runs("""
        public class @base
        {
            public int @if = 1;
            public int @while(int @for) => @for;
            public event Action? @do;
            public void Raise() => @do?.Invoke();
            public int @await => 3;
        }

        public partial class K : Car, @base
        {
        }

        static class P
        {
            static void Main()
            {
                var k = new K();
                Chk.Eq(1, k.@if);
                Chk.Eq(5, k.@while(5));
                int n = 0;
                k.@do += () => n++;
                k.Raise();
                Chk.Eq(1, n);
                @base b = k;
                Chk.Ok(b is K);
            }
        }
        """);

    [Fact]
    public Task KeywordAsNamespace() => Compiles("""
        namespace My.@class.@event
        {
            public partial class K : Car, Engine
            {
            }
        }
        """);

    [Fact]
    public Task NamesThatDifferOnlyInCase() => Reports("CS8981", """
        public partial class foo : Car, Engine
        {
        }

        public partial class Foo : Car, Engine
        {
        }
        """);

    [Fact]
    public Task MethodTypeParameterNamedLikeTheTypes() => Runs("""
        public class Conv<T>
        {
            public string Map<U>(T a, U b) => typeof(T).Name + typeof(U).Name;
        }

        public partial class X<U> : Car, Conv<U>
        {
        }

        static class P
        {
            static void Main() => Chk.Eq("Int32String", new X<int>().Map(1, "s"));
        }
        """);

    [Fact]
    public Task MethodTypeParameter_HidesTheTypes() => Runs("""
        public class Conv
        {
            public string Map<T>(T a) => typeof(T).Name;
        }

        public partial class X<T> : Car, Conv
        {
        }

        static class P
        {
            static void Main() => Chk.Eq("String", new X<int>().Map("s"));
        }
        """);

    [Fact]
    public Task IndexerAndAMemberCalledItem() => Compiles("""
        public class A1
        {
            public int this[int i] => i;
        }

        public class A2
        {
            public int Item = 5;
        }

        public partial class X : A1, A2
        {
        }

        public partial class Y : Car, A2, A1
        {
        }

        public partial class Z : Car, A1
        {
            public int Item => 3;
        }
        """);

    [Fact]
    public Task NamedIndexer() => Runs("""
        public class A1
        {
            [System.Runtime.CompilerServices.IndexerName("Chars")]
            public int this[int i] => i;
        }

        public class A2
        {
            public string this[string i] => i;
        }

        public partial class X : Car, A1, A2
        {
        }

        public partial class Y : Car, A1
        {
            [System.Runtime.CompilerServices.IndexerName("Zed")]
            public string this[string i] => i;
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq(3, new X()[3]);
                Chk.Eq("3", new X()["3"]);
            }
        }
        """);

    [Fact]
    public Task MembersNamedLikeAccessors() => Compiles("""
        public class A1
        {
            public int Speed { get; set; }
        }

        public class A2
        {
            public int get_Speed() => 1;
            public void add_Ev()
            {
            }
        }

        public class A3
        {
            public event Action? Ev;
            public void R() => Ev?.Invoke();
        }

        public partial class X : Car, A1, A2, A3
        {
        }
        """);
}
