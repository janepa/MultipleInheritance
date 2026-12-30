using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Abstract bases, and overrides, where an embedded base differs from a real one or C# has no equivalent.</summary>
public sealed class AbstractBaseTests : ProgramTests
{
    [Fact]
    public Task StructWithAnAbstractBase() => Runs("""
        public abstract class Tagged
        {
            public string Tag { get; set; } = "none";
            public virtual string Text() => "[" + Tag + "]";
        }

        public abstract class Sized(int size = 4) { public int Size => size; }
        public abstract record Noted { public string Note { get; init; } = "note"; }
        public partial struct Point : Tagged, Sized { public int X; public Point(int x) { X = x; } public Point() { X = 1; } }
        public partial record struct Mark : Noted { public int N; public Mark() { } }

        static class P
        {
            static void Main()
            {
                var point = new Point(3);
                point.Tag = "p";
                Chk.Eq("[p]4", point.Text() + point.Size);
                Tagged tagged = point;
                Chk.Eq("[p]", tagged.Text());
                Chk.Eq("note", new Mark().Note);
            }
        }
        """);

    [Fact]
    public Task NothingToOverride_AnotherObjectCanBePassed() => Runs("""
        public abstract class Tagged
        {
            public string Tag { get; set; } = "none";
            public virtual string Text() => "[" + Tag + "]";
        }

        public class Loud : Tagged { public override string Text() => Tag.ToUpperInvariant(); }
        public partial class X : Car, Tagged { }
        public partial class Own : Car, Tagged { public Own(int n) : this(new Loud { Tag = "n" + n }) { } }

        static class P
        {
            static void Main()
            {
                Chk.Eq("[none]", new X().Text());
                Chk.Eq("LOUD", new X(new Loud { Tag = "loud" }).Text());
                Chk.Eq("N3", new Own(3).Text());
                Tagged tagged = new X();
                Chk.Ok(tagged is X, "is X");
                Chk.Ok(tagged is Car, "is Car");
            }
        }
        """);

    [Fact]
    public Task NothingToOverride_OnlyAMissingConstructorIsReported() => Reports("MI0005", """
        public abstract class Sized(int size) { public int Size => size; }
        public partial class X : Car, Sized { public X(string text) { } }
        """);

    [Fact]
    public Task EmbeddingAClassWithAnAbstractBase() => Runs("""
        public abstract class Tagged { public string Tag = "t"; public virtual string Text() => Tag; }
        public partial class Crate : Car, Tagged { public int Weight = 2; }
        public partial class Box : Boat, Crate { public override string Text() => "box " + base.Text(); }
        public partial class Lid : Crate, Engine { }

        static class P
        {
            static void Main()
            {
                var box = new Box();
                Chk.Eq("box t", ((Tagged)box).Text());
                Chk.Eq("box t2", ((Crate)box).Text() + box.Weight);
                Chk.Eq("t", new Lid().Text());
            }
        }
        """);

    [Fact]
    public Task SameAbstractMember_InTheRealAndAnEmbeddedBase() => Runs("""
        public abstract class A1 { public abstract string Id(); public abstract int Size { get; set; } }

        public abstract class A2
        {
            public abstract string Id();
            public abstract int Size { get; set; }
            public string Run() => Id() + Size;
        }

        public abstract class A3 : A2 { public string Run3() => "3" + Run(); }
        public partial class X : A1, A2 { public override string Id() => "x"; public override int Size { get; set; } = 1; }
        public partial class Y : A1, A3, Car { public override string Id() => "y"; public override int Size { get; set; } = 2; }
        public class Z : X { public override string Id() => "z" + base.Id(); }

        static class P
        {
            static void Main()
            {
                A2 a = new X();
                a.Size = 5;
                Chk.Eq("x5", a.Run());
                Chk.Eq(5, ((A1)(X)a).Size);
                Chk.Eq("3y2", new Y().Run3());
                Chk.Eq("zx1", ((A2)new Z()).Run());
            }
        }
        """);

    [Fact]
    public Task AbstractToStringEqualsAndGetHashCode() => Runs("""
        public abstract class Value
        {
            public abstract override string ToString();
            public abstract override bool Equals(object? other);
            public abstract override int GetHashCode();
            public string Run() => ToString() + GetHashCode() + Equals(this);
        }

        public partial class X : Car, Value
        {
            public override string ToString() => "x";
            public override bool Equals(object? other) => other is X;
            public override int GetHashCode() => 7;
        }

        static class P
        {
            static void Main()
            {
                Value value = new X();
                Chk.Eq("x7True", value.Run());
                Chk.Eq("x", value.ToString());
            }
        }
        """);

    [Fact]
    public Task LeftOpen_SameMemberOfTwoBases() => Runs("""
        public abstract class A1 { public abstract string Id(); public abstract int Only { get; } }
        public abstract class A2 { public abstract string Id(); }
        public abstract partial class X : Car, A1, A2 { }
        public class Y : X { public override string Id() => "y"; public override int Only => 3; }

        static class P
        {
            static void Main()
            {
                var y = new Y();
                Chk.Eq("y", ((A1)y).Id());
                Chk.Eq("y", ((A2)y).Id());
                Chk.Eq(3, ((A1)y).Only);
            }
        }
        """);

    [Fact]
    public Task LeftOpen_OverriddenByAClassThatEmbedsIt() => Runs("""
        public abstract class Shape { public abstract double Area(); public string Text() => "area " + Area(); }
        public abstract partial class Tile : Car, Shape { public string Kind = "tile"; }
        public partial class Wall : Boat, Tile { public override double Area() => 6; }

        static class P
        {
            static void Main()
            {
                var wall = new Wall();
                Chk.Eq("area 6tile", wall.Text() + wall.Kind);
                Chk.Eq("area 6", ((Shape)wall).Text());
                Chk.Eq("area 6", ((Tile)wall).Text());
            }
        }
        """);

    [Fact]
    public Task LeftOpen_ForgottenInTheDerivedClass() => Reports("CS0534", """
        public abstract class B { public abstract string M(); }
        public abstract partial class X : Car, B { }
        public class Y : X { }
        """);

    [Fact]
    public Task LeftOpen_ForgottenByAClassThatEmbedsIt() => Reports("MI0019", """
        public abstract class Shape { public abstract double Area(); }
        public abstract partial class Tile : Car, Shape { }
        public partial class Wall : Boat, Tile { }
        """);

    [Fact]
    public Task LeftOpen_NotIfTheConstructorPassesTheBase() => Runs("""
        public abstract class Shape { public abstract double Area(); }
        public class Square(double side) : Shape { public override double Area() => side * side; }
        public abstract partial class Tile : Car, Shape { protected Tile(double side) : this(new Square(side)) { } }
        public class Floor : Tile { public Floor() : base(3) { } }

        static class P
        {
            static void Main()
            {
                Chk.Eq(9.0, new Floor().Area());
            }
        }
        """);

    [Fact]
    public Task LeftOpen_AMemberTheClassAlreadyHas() => Reports("MI0020", """
        public abstract class Shape { public abstract double Area(); }
        public class Square(double side) : Shape { public override double Area() => side * side; }
        public abstract partial class Tile : Car, Shape { public double Area() => 1; }
        """);

    /// <summary>Only a warning: nothing goes wrong as long as nobody uses that base.</summary>
    [Fact]
    public Task AbstractMembersNotOverridden_TheRestOfTheClassWorks() => Reports("MI0019", """
        public abstract class Shape { public abstract double Area(); public string Name = "shape"; }

        public partial class Tile : Car, Shape, Boat
        {
            public string Color;
            public Tile(string color) { Color = color; }
        }

        static class P
        {
            static void Main()
            {
                var tile = new Tile("red") { Draft = 4 };
                Chk.Eq("red4", tile.Color + tile.Draft);
                Car car = tile;
                Chk.Ok(car is Boat, "is Boat");
                Chk.Ok((Boat)tile == tile, "same object");
                Chk.Throws<NullReferenceException>(() => tile.Area());
            }
        }
        """);

    [Fact]
    public Task Struct_NamesTheMissingMembers() => Reports("MI0019", """
        public abstract class Shape { public abstract double Area(); }
        public partial struct Tile : Shape { }
        """);

    [Fact]
    public Task Struct_CanBePassedTheBase() => Runs("""
        public abstract class Shape { public abstract double Area(); }
        public class Square(double side) : Shape { public override double Area() => side * side; }
        public partial struct Tile : Shape { public Tile(double side) : this(new Square(side)) { } }

        static class P
        {
            static void Main()
            {
                Chk.Eq(4.0, new Tile(2).Area());
            }
        }
        """);

    [Fact]
    public Task ForgottenOverrideKeyword() => Reports("MI0020 MI0020 MI0020", """
        public class Named
        {
            public virtual string Id() => "named";
            public virtual int Size { get; set; }
            public virtual event Action? Done;
            public void Raise() => Done?.Invoke();
        }

        public partial class X : Car, Named
        {
            public string Id() => "x";
            public int Size { get; set; }
            public event Action? Done { add { } remove { } }
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("x", new X().Id());
                Chk.Eq("named", ((Named)new X()).Id());
            }
        }
        """);

    [Fact]
    public Task ForgottenOverrideKeyword_NewSaysItIsMeant() => Runs("""
        public class Named
        {
            public virtual string Id() => "named";
            public string Plain() => "plain";
            public int Field = 1;
            public virtual int Size { get; set; }
        }

        public partial class X : Car, Named
        {
            public new string Id() => "x" + base.Id();
            public new string Plain() => "p";
            public new int Field => 2;
            public new int Size = 4;
        }

        static class P
        {
            static void Main()
            {
                Chk.Eq("xnamed", new X().Id());
                Chk.Eq("named", ((Named)new X()).Id());
                Chk.Eq("p24", new X().Plain() + new X().Field + new X().Size);
            }
        }
        """);

    [Fact]
    public Task NewOnAMemberThatHidesNothing() => Reports("CS0109 CS0109", """
        public class Named { public virtual string Id() => "named"; }
        public partial class X : Car, Named { public new string Other() => "x"; public new string Id(int n) => "x"; }
        """);

    [Fact]
    public Task ForgottenOverrideKeyword_NotForOtherMembers() => Compiles("""
        public interface IId { string Id(); }

        public class Named
        {
            public virtual string Id() => "named";
            public string Plain() => "";
            public virtual string Shared() => "";
            public sealed override string ToString() => "";
        }

        public partial class X : Car, Named, IId
        {
            string IId.Id() => "i";
            public string Id(int n) => "x";
            public string Plain() => "p";
            public static string Shared(int n) => "s";
        }

        public partial struct S : Named { public string Id() => "s"; }
        """);

    [Fact]
    public Task InitAccessor_OnlyWhileCreated() => Reports("CS8852", """
        public class B { public virtual int V { get; init; } }

        public partial class X : Car, B
        {
            public override int V { get => base.V; init => base.V = value; }
            public X() { base.V = 3; }
            public void Later() { base.V = 4; }
        }
        """);

    [Fact]
    public Task InitAccessor_MustMatch() => Reports("CS0115 CS0115 MI0012 MI0012", """
        public class B { public virtual int P { get; init; } public virtual int Q { get; set; } }

        public partial class X : Car, B
        {
            public override int P { get => 1; set { } }
            public override int Q { get => 1; init { } }
        }
        """);

    [Fact]
    public Task MoreSpecificReturnType_NotForValuesOrSetters() => Reports("CS0115 CS0115 CS0115 MI0012 MI0012 MI0012", """
        public class B
        {
            public virtual object M() => "";
            public virtual object P { get => ""; set { } }
            public virtual string N() => "";
        }

        public partial class X : Car, B
        {
            public override int M() => 1;
            public override string P { get => ""; set { } }
            public override object N() => "";
        }
        """);

    [Fact]
    public Task OneAccessorOfAnAbstractProperty() => Reports("MI0013", """
        public abstract class B { public abstract int P { get; set; } }
        public partial class X : Car, B { public override int P => 1; }
        """);

    [Fact]
    public Task MembersOfAnAbstractBase_ListedWithTheAttribute() => Runs("""
        public abstract class Shape { public abstract double Area(); public virtual string Label { get; init; } = "shape"; }
        public abstract class Tagged { public string Tag = "t"; }
        [Inherits<Shape>, Inherits<Tagged>] public abstract partial class Tile { }

        [Inherits<Tile>] public partial class Floor : Car
        {
            public override double Area() => 2;
            public override string Label { get => base.Label; init => base.Label = value + "!"; }
        }

        static class P
        {
            static void Main()
            {
                var floor = new Floor { Label = "f" };
                Chk.Eq("2f!t", ((Shape)floor).Area() + ((Shape)floor).Label + floor.Tag);
            }
        }
        """);

    [Fact]
    public Task OverrideWithoutTheSetter() => Reports("MI0021 MI0021 MI0021", """
        public class B
        {
            public virtual int P { get; set; } = 1;
            public virtual string Label { get; init; } = "n";
            public virtual int this[int i] { get => i; set { } }
        }

        public partial class X : Car, B
        {
            public override int P => base.P * 2;
            public override string Label => "x";
            public override int this[int i] => i + 1;
        }

        static class P
        {
            static void Main()
            {
                B b = new X();
                b.P = 4;
                Chk.Eq(8, b.P);
                Chk.Eq(3, b[2]);
            }
        }
        """);

    [Fact]
    public Task OverrideWithoutTheSetter_AsAdvised() => Runs("""
        public class B
        {
            public virtual int P { get; set; } = 1;
            public virtual string Label { get; init; } = "n";
            public virtual int this[int i] { get => i; set { } }
            public virtual int ReadOnly => 1;
        }

        public partial class X : Car, B
        {
            public override int P { get => base.P * 2; set => base.P = value; }
            public override string Label { get => "x"; init => base.Label = value; }
            public override int this[int i] { get => i + 1; set => base[i] = value; }
            public override int ReadOnly => 2;
        }

        static class P
        {
            static void Main()
            {
                var x = new X { Label = "n" };
                x.P = 4;
                x[1] = 2;
                Chk.Eq(8, x.P);
            }
        }
        """);
}
