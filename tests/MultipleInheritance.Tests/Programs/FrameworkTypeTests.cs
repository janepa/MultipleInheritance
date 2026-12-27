using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>Types made of .NET's own classes and structs, in different combinations.</summary>
public sealed class FrameworkTypeTests : ProgramTests
{
    [Fact]
    public Task DictionaryAndStopwatch() => Runs("""
        using System.Diagnostics;
        public partial class TimedCache : Dictionary<string, string>, Stopwatch { }

        static class P
        {
            static void Main()
            {
                var cache = new TimedCache { ["pi"] = "3.14" };
                cache.Start();
                cache.Stop();
                Stopwatch watch = cache;
                Chk.Ok(!watch.IsRunning && watch is IDictionary<string, string> { Count: 1 });
                Chk.Eq("3.14", (watch as TimedCache)?["pi"]);
                Chk.Ok(!(new Stopwatch() is IDictionary<string, string>));
            }
        }
        """);

    [Fact]
    public Task GenericListAndRecordStruct() => Runs("""
        public readonly record struct Label(string Text, ConsoleColor Tint);
        public partial class Labeled<T> : List<T>, Label
        {
            public override string ToString() => $"{Text}: {string.Join(", ", this)}";
        }

        static class P
        {
            static string Name<T>(T value) => value is Label { Text: var name } ? name : "none";
            static void Main()
            {
                var primes = new Labeled<int>(new Label("primes", ConsoleColor.Green)) { 2, 3, 5 };
                var (text, tint) = primes;
                Chk.Eq("primes", text);
                Chk.Eq(ConsoleColor.Green, tint);
                object boxed = primes;
                Chk.Ok(boxed is Label { Tint: ConsoleColor.Green } and ICollection<int> { Count: 3 });
                Chk.Eq("primes", Name(primes));
                Chk.Eq("primes: 2, 3, 5", primes.ToString());
            }
        }
        """);

    [Fact]
    public Task StructOfStructsAndAClass() => Runs("""
        using System.Drawing;
        using System.Numerics;
        public partial struct Particle : Vector3, Color, Random, IComparable<Particle>
        {
            public void Drift() => X += NextSingle() + 1;
            public readonly int CompareTo(Particle other) => LengthSquared().CompareTo(other.LengthSquared());
        }

        static class P
        {
            static void Main()
            {
                var spark = new Particle(new Vector3(1, 2, 2), Color.Orange, new Random(42));
                spark.Drift();
                Chk.Ok(spark.X >= 2, "changed in place");
                Particle[] all = [spark, new Particle(Vector3.One, Color.SkyBlue, new Random(7))];
                Array.Sort(all);
                Chk.Eq("SkyBlue", all[0].Name);
                Chk.Ok(Vector3.Distance(spark, Vector3.Zero) > 3);
                object boxed = spark;
                Chk.Ok(boxed is Vector3 { Z: 2 } and Color { R: 255, G: 165 } and IComparable<Particle>);
            }
        }
        """);
}
