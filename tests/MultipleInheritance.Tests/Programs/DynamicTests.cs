using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary><c>dynamic</c> in the members of embedded bases: C# chooses what such a call means when it runs, which it can't do for <c>base</c>.</summary>
public sealed class DynamicTests : ProgramTests
{
    [Fact]
    public Task CallsReachTheSameOverloadAsOnTheBase() => Runs("""
        public class Tool
        {
            public dynamic Last = 0;
            public dynamic Prop { get; set; } = 1;
            public dynamic this[dynamic i] { get => i; set => Last = value; }
            public string Show(dynamic d) => "dynamic";
            public string Show(string s) => "string";
            public dynamic Twice(dynamic d) => d + d;
            public void Out(out dynamic d) => d = "out";
            public void Ref(ref dynamic d) => d += 1;
            protected string Prot(dynamic d) => "p" + d;
        }

        public partial class Kit : Car, Tool
        {
            public string Reach(dynamic d) => Prot(d);
        }

        static class P
        {
            static void Main()
            {
                var kit = new Kit();
                object text = "x";
                Chk.Eq("dynamic", kit.Show(text));
                Chk.Eq("string", kit.Show("x"));
                Chk.Eq("xx", (string)kit.Twice("x"));
                Chk.Eq("p3", kit.Reach(3));

                kit.Out(out var o);
                Chk.Eq(3, (int)o.Length);
                dynamic r = 1;
                kit.Ref(ref r);
                Chk.Eq(2, (int)r);

                kit[2] = "v";
                Chk.Eq("v", (string)kit.Last);
                Chk.Eq(5, (int)kit[5]);
                kit.Prop = "q";
                Chk.Eq("q", (string)kit.Prop);
            }
        }
        """);

    [Fact]
    public Task Overrides() => Runs("""
        public class Tool
        {
            public string Last = "";
            public virtual string Show(dynamic d) => "dynamic";
            public virtual string Show(string s) => "string";
            public virtual dynamic Twice(dynamic d) => d + d;
            public virtual void Out(out dynamic d) => d = "out";
            public virtual void Ref(ref dynamic d) => d += 1;
            public virtual void In(in dynamic d, ref readonly dynamic e) => Last = "in" + d + e;
            public virtual string this[dynamic i] { get => "get" + i; set => Last = value + i; }
            protected virtual string Prot(dynamic d, params dynamic[] all) => "p" + d + all.Length;
            public string CallProt() => Prot(1, 2, 3);
        }

        public partial class Kit : Car, Tool
        {
            public override string Show(dynamic d) => "kit " + base.Show((object)d);
            public override dynamic Twice(dynamic d) => base.Twice((object)d) + 1;
            public override void Out(out dynamic d)
            {
                base.Out(out object x);
                d = x + "!";
            }

            public override void Ref(ref dynamic d) => d += 5;
            public override void In(in dynamic d, ref readonly dynamic e) => base.In((object)d, in e);
            public override string this[dynamic i] { get => base[(object)i] + "!"; set => base[(object)i] = value + "?"; }
            protected override string Prot(dynamic d, params dynamic[] all) => "k" + base.Prot((object)d, all);
        }

        // Overrides nothing itself: the class that derives from it does.
        public partial class Loose : Car, Tool { }

        public class Under : Loose
        {
            public override string Show(dynamic d) => "under " + base.Show((object)d);
            public override void Out(out dynamic d) => d = "u";
            public override string this[dynamic i] { get => "u" + i; set => base[(object)i] = value; }
        }

        static class P
        {
            static void Main()
            {
                var kit = new Kit();
                Tool tool = kit;
                object text = "x";
                Chk.Eq("kit dynamic", tool.Show(text));
                Chk.Eq("string", tool.Show("x"));
                Chk.Eq(5, (int)tool.Twice((object)2));
                tool.Out(out var o);
                Chk.Eq("out!", (string)o);
                dynamic r = 1;
                tool.Ref(ref r);
                Chk.Eq(6, (int)r);
                dynamic one = 1;
                tool.In(in one, in one);
                Chk.Eq("in11", kit.Last);
                Chk.Eq("get1!", tool[(object)1]);
                tool[(object)1] = "a";
                Chk.Eq("a?1", kit.Last);
                Chk.Eq("kp12", tool.CallProt());

                Tool under = new Under();
                Chk.Eq("under dynamic", under.Show(text));
                under.Out(out var u);
                Chk.Eq("u", (string)u);
                under[(object)2] = "z";
                Chk.Eq("z2", under.Last);
            }
        }
        """);

    [Fact]
    public Task ConstructorsAbstractMembersAndInterfaces() => Runs("""
        public interface IShow
        {
            string Say(dynamic d);
            dynamic this[dynamic d] { get; }
        }

        public class Van(dynamic model)
        {
            public string Model = "" + model;
        }

        public class Radio(dynamic station) : IShow
        {
            public string Station = "" + station;
            public virtual string Tell() => Station;
            string IShow.Say(dynamic d) => "say" + d;
            dynamic IShow.this[dynamic d] => d;
        }

        public abstract class Shape
        {
            public abstract dynamic Area(dynamic scale, out dynamic unit);
            public string Text() => Area(2, out var unit) + unit;
        }

        public partial class Bus : Van, Radio
        {
            public Bus(string model, int station) : this(new Radio(station), model) { }
            public override string Tell() => base.Tell() + "!";
        }

        public abstract partial class Deck : Car, Shape { }

        public class Sun : Deck
        {
            public override dynamic Area(dynamic scale, out dynamic unit)
            {
                unit = "m";
                return scale * 3;
            }
        }

        static class P
        {
            static void Main()
            {
                var bus = new Bus("m", 7);
                Chk.Eq("m", bus.Model);
                Chk.Eq("7!", ((Radio)bus).Tell());
                IShow show = bus;
                Chk.Eq("say1", show.Say((object)1));
                Chk.Eq(4, (int)show[(object)4]);
                Chk.Eq("6m", ((Shape)new Sun()).Text());
            }
        }
        """);

    [Fact]
    public Task BasesClosedOverDynamic() => Compiles("""
        public class Slot<T>
        {
            public virtual T? Echo(T? value) => value;
            public virtual T? this[T key] { get => key; set { } }
            protected virtual void Prot(T value) { }
        }

        public partial class Own : Car, Slot<dynamic>
        {
            public override dynamic? Echo(dynamic? value) => base.Echo((object?)value);
        }

        public partial class Loose : Car, Slot<dynamic> { }
        public class Under : Loose { protected override void Prot(dynamic value) { } }
        public partial class Many : Car, Slot<dynamic[]> { }
        public partial class Pair : Car, Slot<(dynamic Left, int Right)> { }
        """);
}
