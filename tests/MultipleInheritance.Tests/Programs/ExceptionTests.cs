using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Exceptions as bases, thrown and caught.</summary>
public sealed class ExceptionTests : ProgramTests
{
    [Fact]
    public Task CatchTheTypeOfAnEmbeddedBase() => Runs("""
        public class ShopException(string message) : Exception(message) { public string Support = "s"; }
        public partial class Missing : ShopException, KeyNotFoundException
        {
            public Missing(string message) : this(new KeyNotFoundException(message), message) { }
        }
        static class P
        {
            static void Throw() => throw new Missing("m");
            static void Main()
            {
                string seen = "";
                try { Throw(); }
                catch (InvalidOperationException) { seen = "wrong"; }
                catch (KeyNotFoundException e)
                {
                    Chk.Eq("m", e.Message);
                    Chk.Ok(e is Missing { Support: "s" });
                    Chk.Ok(e.StackTrace!.Contains("Throw"), "stack trace");
                    Chk.Ok(e.ToString().Contains("Throw"), "text");
                    seen = "key";
                }
                catch (ShopException) { seen = "shop"; }
                Chk.Eq("key", seen);

                try { Throw(); }
                catch (ShopException e) { seen = e.Support; }
                catch (KeyNotFoundException) { seen = "key"; }
                Chk.Eq("s", seen);

                try { Throw(); } catch (SystemException) { seen = "ancestor"; }
                Chk.Eq("ancestor", seen);
                try { throw new KeyNotFoundException(); } catch (ShopException) { seen = "shop"; } catch (KeyNotFoundException) { seen = "plain"; }
                Chk.Eq("plain", seen);
                try { try { Throw(); } catch (ArgumentException) { seen = "wrong"; } } catch (Missing) { seen = "outer"; }
                Chk.Eq("outer", seen);
            }
        }
        """);

    [Fact]
    public Task CatchAndThrowAgain() => Runs("""
        public class ShopException(string message) : Exception(message) { public string Support = "s"; }
        public partial class Missing : ShopException, KeyNotFoundException
        {
            public Missing(string message) : this(new KeyNotFoundException(message), message) { }
        }
        static class P
        {
            static void Main()
            {
                var thrown = new Missing("m");
                string order = "";
                try
                {
                    try
                    {
                        try { throw thrown; }
                        catch (KeyNotFoundException) { order += "1"; throw; }
                        finally { order += "2"; }
                    }
                    catch (Missing e) { Chk.Ok(ReferenceEquals(e, thrown)); order += "3"; throw (KeyNotFoundException)e; }
                }
                catch (Missing e) { Chk.Ok(ReferenceEquals(e, thrown)); order += "4"; }
                Chk.Eq("1234", order);
            }
        }
        """);

    [Fact]
    public Task CatchInAsyncMethodsIteratorsAndGenerics() => Runs("""
        public class ShopException(string message) : Exception(message) { public string Support = "s"; }
        public partial class Missing : ShopException, KeyNotFoundException
        {
            public Missing(string message) : this(new KeyNotFoundException(message), message) { }
        }
        static class P
        {
            static async Task<string> Async()
            {
                try { await Task.Yield(); throw new Missing("m"); }
                catch (KeyNotFoundException e) { await Task.Yield(); return "async " + e.Message; }
            }
            static IEnumerable<string> Iterate()
            {
                string seen = "";
                for (int i = 0; i < 2; i++)
                {
                    try { throw new Missing("m"); } catch (KeyNotFoundException e) { seen = i + e.Message; }
                    yield return seen;
                }
            }
            static string Generic<T>() where T : Exception
            {
                try { throw new Missing("m"); } catch (T e) { return e.Message; }
            }
            static string When(int n)
            {
                try { throw new Missing("m"); }
                catch (KeyNotFoundException) when (n == 1) { return "first"; }
                catch (KeyNotFoundException e) when (e is ShopException { Support: "s" }) { return "second"; }
            }
            static async Task Main()
            {
                Chk.Eq("async m", await Async());
                Chk.Eq("0m 1m", string.Join(" ", Iterate()));
                Chk.Eq("m", Generic<KeyNotFoundException>());
                Chk.Eq("m", Generic<Missing>());
                Chk.Eq("first", When(1));
                Chk.Eq("second", When(2));
                Func<string> lambda = () => { try { throw new Missing("m"); } catch (KeyNotFoundException e) { return e.Message; } };
                Chk.Eq("m", lambda());
            }
        }
        """);

    [Fact]
    public Task CatchAtTheEndOfALongTry() => Runs("""
        public class ShopException(string message) : Exception(message) { public string Support = "s"; }
        public partial class Missing : ShopException, KeyNotFoundException
        {
            public Missing(string message) : this(new KeyNotFoundException(message), message) { }
        }
        static class P
        {
            static int Long(int n)
            {
                int sum = 0;
                for (int i = 0; i < 2; i++)
                {
                    try
                    {
                        if (n == i) { throw new Missing("m"); }
                        sum += i;
                        continue;
                    }
                    catch (ArgumentException e) { sum += e.Message.Length + 1000; if (sum > 5000) { break; } }
                    catch (InvalidOperationException e) { sum += e.Message.Length + 2000; if (sum > 5000) { break; } }
                    catch (FormatException e) { sum += e.Message.Length + 3000; if (sum > 5000) { break; } }
                    catch (KeyNotFoundException e) { sum += e.Message.Length + 10; continue; }
                    catch (IOException e) { sum += e.Message.Length + 4000; if (sum > 5000) { break; } }
                }
                return sum;
            }
            static void Main()
            {
                Chk.Eq(12, Long(0));
                Chk.Eq(11, Long(1));
                Chk.Eq(1, Long(2));
            }
        }
        """);

    [Fact]
    public Task CatchByEmbeddedBase() => Reports("CS0162", """
        public class CodeError
        {
            public int Code;
        }

        public partial class Ex : Exception, CodeError
        {
            public Ex() : base("m")
            {
            }
        }

        static class P
        {
            static void Main()
            {
                try
                {
                    throw new Ex
                    {
                        Code = 4
                    };
                }
                catch (Exception e)when (e is CodeError { Code: 4 } c)
                {
                    Chk.Eq(4, c.Code);
                    Chk.Eq("m", e.Message);
                    return;
                }

                Chk.Ok(false);
            }
        }
        """);

    [Fact]
    public Task ExceptionAsEmbeddedBase() => Runs("""
        public partial class Ex : Car, InvalidOperationException
        {
            public Ex()
            {
            }
        }

        static class P
        {
            static void Main()
            {
                Exception e = new Ex();
                Chk.Ok(e is Ex);
                Chk.Ok(e is Car);
                try
                {
                    throw (Exception)new Ex();
                }
                catch (InvalidOperationException x)
                {
                    Chk.Ok(x is Car and Ex);
                }
            }
        }
        """);

    [Fact]
    public Task ExceptionWithAnEmbeddedBase() => Runs("""
        public class EngineFailure : Exception
        {
            public int Code = 4;
            public EngineFailure() { }
            public EngineFailure(string message) : base(message) { }
        }
        public partial class BoatFailure : EngineFailure, Boat
        {
            public BoatFailure() : base("leak") { }
        }
        static class P
        {
            static void Main()
            {
                string seen = "";
                try { throw new BoatFailure { Draft = 3 }; }
                catch (EngineFailure e) when (e is Boat { Draft: 3 })
                {
                    seen = e.Message + e.Code + ((Boat)e).Draft + ((BoatFailure)e).Draft;
                }
                Chk.Eq("leak433", seen);
                try { throw new BoatFailure { Code = 9 }; }
                catch (Exception e) when (e is EngineFailure { Code: 9 } and Boat) { seen = "both"; }
                Chk.Eq("both", seen);
            }
        }
        """);

    [Fact]
    public Task CatchAndFilter() => Runs("""
        public class Err : Exception
        {
            public int Code = 4;
            public Err() : base("e")
            {
            }
        }

        public class Info
        {
            public string Text = "t";
        }

        public partial class X : Err, Info
        {
        }

        static class P
        {
            static void Main()
            {
                try
                {
                    throw new X();
                }
                catch (Err e)when (e is Info { Text: "t" })
                {
                    Chk.Eq(4, e.Code);
                    Chk.Ok(e is X);
                }
            }
        }
        """);

    [Fact]
    public Task CatchOfAGenericExceptionWithAnEmbeddingArgument() => Runs("""
        public partial class AmphibiousCar : Car, Boat { }
        public class HarborException<T>(T boat) : Exception where T : Boat { public string Sail() => boat.Sail(2); }

        static class P
        {
            static void Main()
            {
                int caught = 0;
                try { throw new HarborException<AmphibiousCar>(new AmphibiousCar()); }
                catch (HarborException<AmphibiousCar> e) { Chk.Eq("sails 2", e.Sail()); caught++; }

                try { throw new HarborException<AmphibiousCar>(new AmphibiousCar()); }
                catch (HarborException<AmphibiousCar>) { caught++; }

                Chk.Eq(2, caught);
            }
        }
        """);
}
