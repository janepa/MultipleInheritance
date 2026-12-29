using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.LikeInheritance;

/// <summary>Overrides of the members of the base, in the type itself.</summary>
public sealed class VirtualMemberTests : LikeInheritanceTests
{
    [Fact]
    public Task ProtectedMembersThroughThisAndOtherObjects() => Runs("""
        public class B
        {
            protected int N = 1;
            protected int M() => N;
            protected void Set(int n) => N = n;
        }

        public partial class X : object, B
        {
            public int Other(X o) => o.N + o.M();
            public void Swap(X o) => (N, o.N) = (o.N, N);
            public static int S(X o)
            {
                o.Set(4);
                return o.N;
            }
        }

        public class Y : X
        {
            public int Z()
            {
                N = 6;
                Set(M() + 1);
                return base.N + this.M();
            }

            public Func<int> F() => () => base.M() + N;
        }

        public class Z : Y
        {
            public int Q(Z o) => o.N++ + ++N;
        }

        static class P
        {
            static void Main()
            {
                var a = new X();
                var b = new X();
                Console.WriteLine(X.S(a));
                a.Swap(b);
                Console.WriteLine(a.Other(b));
                Console.WriteLine(new Y().Z() + new Y().F()());
                var z = new Z();
                Console.WriteLine(z.Q(z));
            }
        }
        """);

    [Fact]
    public Task ProtectedMembersInLambdasIteratorsAndAsyncMethods() => Runs("""
        public class B
        {
            protected int N = 1;
            protected virtual int M(int x) => N + x;
            protected event Action? Ev;
            protected void Raise() => Ev?.Invoke();
        }

        public partial class X : object, B
        {
            public IEnumerable<int> It()
            {
                yield return N;
                N++;
                yield return M(1);
            }

            public async Task<int> As()
            {
                await Task.Yield();
                N += 5;
                return M(N);
            }

            public void E()
            {
                Ev += () => Console.WriteLine("ev" + N);
                Raise();
            }

            protected override int M(int x) => base.M(x) * 10;
            public Func<int, int> D() => base.M;
            public Func<int, int> D2() => M;
        }

        static class P
        {
            static async Task Main()
            {
                var x = new X();
                Console.WriteLine(string.Join(",", x.It()));
                Console.WriteLine(await x.As());
                x.E();
                Console.WriteLine(x.D()(1) + " " + x.D2()(1));
            }
        }
        """);

    [Fact]
    public Task AbstractBaseWithMembersOfAllKinds() => Runs("""
        public abstract class B
        {
            public abstract int P { get; set; }

            public abstract string M(int x);
            public abstract event Action E;
            public abstract int this[string s] { get; }

            protected abstract void Pr();
            public void Run()
            {
                P = 3;
                Console.WriteLine(M(P) + this["abc"]);
                Pr();
            }

            public abstract T G<T>(T x)
                where T : struct;
            public virtual string Virt() => "bv";
            public abstract ref int R { get; }
        }

        public partial class X : object, B
        {
            int _p;
            int _r = 6;
            public override int P { get => _p; set => _p = value + 1; }

            public override string M(int x) => "m" + x;
            public override event Action E
            {
                add
                {
                    Console.WriteLine("add");
                }

                remove
                {
                    Console.WriteLine("rem");
                }
            }

            public override int this[string s] => s.Length;
            protected override void Pr() => Console.WriteLine("pr");
            public override T G<T>(T x) => x;
            public override ref int R => ref _r;
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                x.Run();
                B b = x;
                b.E += () =>
                {
                };
                b.E -= () =>
                {
                };
                Console.WriteLine(b.G(4) + b.Virt());
                b.R = 5;
                Console.WriteLine(x.R);
            }
        }
        """);

    [Fact]
    public Task SealedAndNewMembersInTheChain() => Runs("""
        public class A
        {
            public virtual string M() => "A";
            public virtual string N() => "An";
        }

        public class B : A
        {
            public override string M() => "B" + base.M();
            public new virtual string N() => "Bn";
            public sealed override string ToString() => "BT";
        }

        public partial class X : object, B
        {
            public override string M() => "X" + base.M();
            public override string N() => "Xn" + base.N();
        }

        public class Y : X
        {
            public override string M() => "Y" + base.M();
        }

        static class P
        {
            static void Main()
            {
                A a = new Y();
                Console.WriteLine(a.M() + a.N());
                B b = new X();
                Console.WriteLine(b.N() + b.M());
                Console.WriteLine(((A)b).N());
            }
        }
        """);

    [Fact]
    public Task BaseConstructor_CallsVirtualMemberAndCapturesThis() => Runs("""
        public class B
        {
            public static List<B> All = new();
            public string Log = "";
            public B()
            {
                All.Add(this);
                Log += Virt();
            }

            public virtual string Virt() => "b";
            public B Self => this;

            public Func<B> F() => () => this;
        }

        public partial class X : object, B
        {
            string _s = "init";
            public override string Virt() => "x" + (_s ?? "null");
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.Log);
                Console.WriteLine(B.All[0] is X);
                Console.WriteLine(((X)B.All[0]) == x);
                Console.WriteLine(x.Self is X);
                Console.WriteLine((X)x.Self == x);
                Console.WriteLine((X)x.F()() == x);
            }
        }
        """);

    [Fact]
    public Task VisitorAndDoubleDispatch() => Runs("""
        public interface IV<R>
        {
            R Visit(B b);
            R Visit(X x);
        }

        public class B
        {
            public virtual R Acc<R>(IV<R> v) => v.Visit(this);
        }

        public class V : IV<string>
        {
            public string Visit(B b) => "b" + (b is X);
            public string Visit(X x) => "x";
        }

        public partial class X : object, B
        {
            public override R Acc<R>(IV<R> v) => v.Visit(this);
        }

        static class P
        {
            static void Main()
            {
                B b = new X();
                Console.WriteLine(b.Acc(new V()));
                Console.WriteLine(new V().Visit(b));
                Console.WriteLine(new V().Visit((X)b));
                Console.WriteLine(new V().Visit(new X()));
            }
        }
        """);

    [Fact]
    public Task ProtectedInternalMembers() => Runs("""
        public abstract class H
        {
            protected internal abstract string Send(string s);
            public string Go(string s) => Send(s);
        }

        public partial class X : object, H
        {
            protected internal override string Send(string s) => s + "!";
        }

        static class P
        {
            static void Main()
            {
                H h = new X();
                Console.WriteLine(h.Go("a"));
                Console.WriteLine(new X().Send("q"));
            }
        }
        """);

    [Fact]
    public Task TemplateMethodWithGenericSelf() => Runs("""
        public abstract class E<TSelf>
            where TSelf : E<TSelf>
        {
            public int Id;
            public virtual bool Same(TSelf o) => o.Id == Id;
            public TSelf Me => (TSelf)this;
        }

        public class C1 : E<C1> { }

        public partial class X : object, C1 { }

        static class P
        {
            static void Main()
            {
                var x = new X { Id = 3 };
                Console.WriteLine(x.Same(x));
                Console.WriteLine(x.Me.Id);
                Console.WriteLine(x.Me is X);
            }
        }
        """);

    [Fact]
    public Task CuriouslyRecurringBase() => Runs("""
        public abstract class E<TSelf>
        {
            public int Id;
            public virtual string Same(TSelf o) => typeof(TSelf).Name;
        }

        public partial class X : object, E<X>
        {
            public override string Same(X o) => "x" + o.Id + base.Same(o);
        }

        static class P
        {
            static void Main()
            {
                E<X> x = new X { Id = 3 };
                Console.WriteLine(x.Same(new X { Id = 4 }));
            }
        }
        """);

    [Fact]
    public Task BaseConstructor_KnowsTheObject() => Runs("""
        public class B
        {
            public virtual string N() => "B";
            public string Call() => N();
            public object Self => this;
        }

        public partial class X : object, B
        {
            public string Log;
            public override string N() => "X" + base.N();
            public X()
            {
                Log = Call() + (Self is X);
            }
        }

        static class P
        {
            static void Main()
            {
                Console.WriteLine(new X().Log);
            }
        }
        """);

    [Fact]
    public Task ProtectedMemberHidesAVirtualOne() => Runs("""
        public class A
        {
            public virtual string M() => "A";
            public string CallA() => M();
        }

        public class B : A
        {
            protected new virtual int M() => 2;
            public string CallB() => "" + M();
            public virtual void N() { }
        }

        public partial class X : object, B
        {
            public override void N() { }
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                Console.WriteLine(x.CallA() + x.CallB());
                Console.WriteLine(((A)x).M());
            }
        }
        """);

    [Fact]
    public Task MembersOfThreeClassesWithOneSignature() => Runs("""
        public class A
        {
            internal virtual void M() => Console.WriteLine("A");
        }

        public class B : A
        {
            internal virtual object M(ref string s) => s;
            public new int M() => 2;
        }

        public partial class X : object, B
        {
            internal override object M(ref string s) => "X" + base.M(ref s);
        }

        static class P
        {
            static void Main()
            {
                var x = new X();
                string s = "s";
                Console.WriteLine(x.M());
                Console.WriteLine(x.M(ref s));
                ((A)x).M();
            }
        }
        """);
}
