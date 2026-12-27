using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Several files, directives and usings.</summary>
public sealed class SourceFileTests : ProgramTests
{
    [Fact]
    public Task ExternAliasAndGlobalUsings() => Reports("CS0430", """
        #define FOO
        extern alias none2;
        global using Zed = System.Text.StringBuilder;
        """);

    [Fact]
    public Task DefineDirective() => Runs("""
        #define FOO
        using System.Text;
        public partial class X : Car, Boat { public new string Name => "x"; } public class Dock { public object? S; }
        static class P { static void Main() {
        #if FOO
         object o = new X(); Chk.Ok(o is Boat { Draft: 9 } or Car); Chk.Ok(new Dock { S = o } is { S: Boat { Draft: 9 } or Car }); Chk.Ok(o is Boat and Car);
        #else
         Chk.Ok(false);
        #endif
        } }
        """);

    [Fact]
    public Task FileScopedNamespaceAndUsings() => Runs("""
        using System.Text;

        namespace A.B;
        public partial class X : Car, Boat, Engine
        {
            public new string Name => "x";
        }

        public class Dock
        {
            public object? S;
        }

        static class P
        {
            static void Main()
            {
                object o = new X();
                Chk.Ok(new Dock { S = o }is { S: Engine and Car });
                Chk.Ok(o is Engine and Boat);
            }
        }
        """);

    [Fact]
    public Task BasesInTwoParts() => Reports("CS0263 MI0002", """
        public partial class X : Car
        {
        }

        public partial class X : Boat
        {
            public new string Name => AsBoat.Name;
        }

        public partial class X : Engine, IFloat
        {
        }

        static class P
        {
            static void Main()
            {
                object x = new X();
                Chk.Ok(x is Car and Boat);
                Chk.Ok(x is Engine and IFloat);
            }
        }
        """);

    [Fact]
    public Task BasesInTwoFiles() => Reports("CS0263 MI0002", """
        public partial class X : Car
        {
        }

        static class P
        {
            static void Main()
            {
                object x = new X();
                Chk.Ok(x is Car and Boat and Engine);
            }
        }
        """, """
        public partial class X : Boat
        {
            public string Name => AsBoat.Name;
        }
        """, """
        public partial class X : Engine
        {
        }
        """);
}
