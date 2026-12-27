using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Bases that have bases of their own.</summary>
public sealed class HierarchyTests : ProgramTests
{
    // A class with rules, and two classes that add one each. All members that a type with both inherits use the first one's.
    // lang=c#-test
    private const string Rules = """
        public abstract class Validator<T>
        {
            private readonly List<Func<T, string?>> _rules = [];
            protected void Rule(Func<T, string?> rule) => _rules.Add(rule);
            public string Validate(T value) => Check(value);
            protected virtual string Check(T value) => string.Join(",", _rules.Select(r => r(value)).Where(e => e is not null));
        }

        public record Person(string Name, int Age);
        public class NameValidator : Validator<Person> { public NameValidator() => Rule(p => p.Name == "" ? "name" : null); }
        public class AgeValidator : Validator<Person> { public AgeValidator() => Rule(p => p.Age < 0 ? "age" : null); }
        public class OrderValidator : Validator<int> { public OrderValidator() => Rule(o => o < 0 ? "order" : null); }

        """;

    [Fact]
    public Task SameBaseClassTwice_IsReported() => Reports("MI0023", Rules + /*lang=c#-test*/ """
        public partial class Both : NameValidator, AgeValidator { }

        static class P
        {
            static void Main()
            {
                var bad = new Person("", -1);
                var both = new Both();
                Chk.Eq("name", both.Validate(bad));
                Chk.Eq("age", ((AgeValidator)both).Validate(bad));
            }
        }
        """);

    [Fact]
    public Task SameBaseClassTwice_NoWarningOnceTheTypeUsesBoth() => Runs(Rules + /*lang=c#-test*/ """
        public partial class Overrides : NameValidator, AgeValidator
        {
            protected override string Check(Person value) => base.Check(value) + "+" + ((AgeValidator)this).Validate(value);
        }

        public partial class Uses : NameValidator, AgeValidator
        {
            public Uses() => Rule(p => AsAgeValidator.Validate(p));
        }

        static class P
        {
            static void Main()
            {
                var bad = new Person("", -1);
                Chk.Eq("name+age", new Overrides().Validate(bad));
                Chk.Eq("name,age", new Uses().Validate(bad));
            }
        }
        """);

    // lang=c#-test
    [Theory]
    [InlineData("public partial class X : NameValidator, OrderValidator { }")] // Validator<Person> and Validator<int>
    [InlineData("public class Shop : Exception { } public partial class X : Shop, KeyNotFoundException { }")]
    [InlineData("public class A : Attribute { } public class B : Attribute { } public partial class X : A, B { }")]
    [InlineData("""
        public class Text { public override string ToString() => ""; }
        public class A : Text { }
        public class B : Text { }
        public partial class X : A, B { }
        """)]
    [InlineData("""
        public class Shared { private int Get() => Y; public static int Y => 1; }
        public class A : Shared { }
        public class B : Shared { }
        public partial class X : A, B { }
        """)]
    [InlineData("""
        public partial class X : System.IO.StringWriter, System.ComponentModel.Component
        {
            protected override void Dispose(bool disposing) => AsComponent.Dispose();
        }
        """)]
    public Task DifferentBaseClasses_AndThoseEveryoneHas_AreNotReported(string code) => Compiles(Rules + code);

    // lang=c#-test
    [Theory]
    [InlineData("public class C : NameValidator { } public class D : AgeValidator { } public partial class X : C, D { }")]
    [InlineData("""
        public partial class X : Plane, NameValidator { }
        public partial class Y : X { }
        public partial class Z : NameValidator, X, AgeValidator { }
        """)]
    [InlineData("""
        public class Shop : Exception { public int Order; }
        public class A : Shop { }
        public class B : Shop { }
        public partial class X : A, B { }
        """)]
    [InlineData("[Inherits<AgeValidator>] public partial class X : NameValidator { }")]
    [InlineData("public class Horse { public int Speed; } public class Pony : Horse { } public partial class X : Horse, Pony { }")]
    [InlineData("public partial class X<T> : List<T>, Bag<T> { } public class Bag<T> : List<T> { }")]
    public Task FartherBaseClasses_AreReported(string code) => Reports("MI0023", Rules + code);

    [Fact]
    public Task ThreeLevels() => Runs("""
        public partial class A1 : Car, Engine
        {
        }

        public partial class A2 : A1, Boat
        {
            public new string Name => "x";
        }

        public partial class A3 : A2, Tag, Plane
        {
        }

        public partial class H : Plane, A2
        {
        }

        static class P
        {
            static void Main()
            {
                object o = new A3();
                Chk.Ok(o is Car and Boat and Engine and Tag and Plane);
                Boat b = (A3)o;
                Chk.Ok(b is A3 and A2 and A1);
                Chk.Ok(b is Plane);
                object h = new H();
                Chk.Ok(h is Plane and Boat and Car and Engine and A1 and A2);
                Boat hb = (H)h;
                Chk.Ok(hb is H and A2);
                Chk.Ok(ReferenceEquals((object)hb as H, h));
                H hh = (H)h;
                hh.Start();
                Chk.Ok(hh.On);
                Car hc = hh;
                Chk.Ok(hc is H);
                Engine e = hh;
                Chk.Ok(e.On);
            }
        }
        """);

    [Fact]
    public Task Diamond() => Runs("""
        public partial class D : Car, Boat
        {
            public new string Name { get => base.Name; set => base.Name = AsBoat.Name = value; }
        }

        static class P
        {
            static void Main()
            {
                var d = new D
                {
                    Name = "n"
                };
                Vehicle v = d;
                Chk.Eq("n", v.Name);
                Chk.Eq("n", ((Boat)d).Name);
                Chk.Ok(ReferenceEquals(v, d));
                Boat b = d;
                Vehicle bv = b;
                Chk.Ok(bv is D);
                Chk.Ok(bv is Car);
            }
        }
        """);

    [Fact]
    public Task InterfacesOfBases() => Runs("""
        public class Cmp : IComparable<Cmp>, IDisposable
        {
            public int N;
            public int CompareTo(Cmp? o) => N - (o?.N ?? 0);
            public bool Gone;
            public void Dispose() => Gone = true;
        }

        public partial class X : Car, Cmp, IDisposable
        {
        }

        public partial class Y : Car, Cmp
        {
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                using (x)
                {
                }

                Chk.Ok(x.Gone);
                object y = new Y
                {
                    N = 4
                };
                Chk.Ok(y is IComparable<Cmp>);
                ((IDisposable)y).Dispose();
                Chk.Ok(((Y)y).Gone);
                Chk.Eq(4, ((IComparable<Cmp>)y).CompareTo(null));
                Chk.Ok(y is IDisposable and Car);
            }
        }
        """);

    [Fact]
    public Task ExplicitInterfaceOfABase() => Runs("""
        public class Ex : IFormattable
        {
            string IFormattable.ToString(string? f, IFormatProvider? p) => "ex" + f;
        }

        public partial class X : Car, Ex
        {
        }

        static class P
        {
            static void Main()
            {
                object x = new X();
                Chk.Ok(x is IFormattable);
                Chk.Eq("exq", ((IFormattable)x).ToString("q", null));
            }
        }
        """);

    [Fact]
    public Task ArraysOfBases() => Runs("""
        public partial class X : Car, Boat
        {
            public new string Name => "x";
        }

        static class P
        {
            static void Main()
            {
                Boat[] a = [new X(), new Boat()];
                Chk.Eq(1, a.Count(b => b is Car));
                Car[] c = [new X()];
                Chk.Ok(c[0] is X);
                object o = c;
                Chk.Ok(o is Car[]);
                Chk.Ok(o is not Boat[]);
                List<Boat> l = new()
                {
                    new X()
                };
                Chk.Ok(l[0] is X);
                foreach (X x in a.Where(z => z is X))
                    Chk.Eq("x", x.Name);
            }
        }
        """);

    [Fact]
    public Task BasesFoundThroughSeveralRealBases() => Runs("""
        public class Wing { }
        public class Radio { }
        public partial class First : Car, Boat { }
        public class Plain : First { }
        public partial class Second : Plain, Wing { }
        public sealed partial class Last : Second, Radio { }
        public partial class Holder : Wing, Last2 { }
        public partial class Last2 : Second, Radio { }

        static class P
        {
            static void Main()
            {
                object last = new Last(), plain = new Plain(), second = new Second(), holder = new Holder();
                Chk.Ok(last is Car and Boat and Wing and Radio);
                Chk.Ok(second is Boat and Wing and not Radio);
                Chk.Ok(plain is Boat and not Wing);
                Chk.Ok(holder is Boat and Radio);
                Chk.Ok(ReferenceEquals((Boat)(First)last, (Boat)last));
                Chk.Ok(((Boat)last) is Last);
            }
        }
        """);

    [Fact]
    public Task RealBaseGeneratedByAnOlderVersion() => Runs("""
        public class Wing { }
        public class Radio { }
        public class Older : IMultipleInheritance
        {
            private readonly Wing _wing = new();
            bool IMultipleInheritance.TryGetBase(Type type, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out object? value) => __TryGetBase(type, out value);
            protected virtual bool __TryGetBase(Type type, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out object? value)
            {
                value = type.IsInstanceOfType(_wing) ? _wing : null;
                return value is not null;
            }
        }
        public partial class Newer : Older, Radio { }

        static class P
        {
            static void Main()
            {
                object o = new Newer();
                Chk.Ok(o is Radio);
                Chk.Ok(InheritanceRuntime.TryGetBase((IMultipleInheritance)o, out Wing? _));
            }
        }
        """);
}
