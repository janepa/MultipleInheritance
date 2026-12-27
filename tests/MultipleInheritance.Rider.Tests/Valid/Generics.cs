using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Tests;

public class Crate<T> { public T? Content; }
public partial class SeedCrate : Horse, Crate<int> { }
public partial class CrateOf<T> : Horse, Crate<List<T>> { }

public class Stable<T> where T : Bird
{
    private readonly List<T> _all = [];
    public void Add(T item) => _all.Add(item);
    public int Wings => _all.Sum(b => b.Wings);
}

public abstract class Trainer
{
    public abstract int Train<T>(T bird) where T : Bird;
}

public class LoudTrainer : Trainer
{
    public override int Train<T>(T bird) => bird.Wings;
}

/// <summary>Type arguments found in an embedded base, and constraints that it meets.</summary>
public static class GenericCode
{
    private static T Open<T>(Crate<T> crate) where T : new() => crate.Content ?? new T();
    private static string Item<T>(Crate<List<T>> crate) => typeof(T).Name;
    private static T Feed<T>(T bird) where T : Bird { bird.Wings++; return bird; }
    private static T Named<T>(T bird) where T : Bird, IThing, new() => Feed(bird);
    private static int Both<T, U>(T bird, U other) where T : U where U : Bird => bird.Wings + other.Wings;
    private static int FeedMine<T>(T mine) where T : Seahorse => Feed(mine).Wings;
    private static int Label<T>(this Crate<T> crate) => typeof(T).Name.Length;
    private static string Kind<T>(T bird) where T : Bird => bird is { Wings: > 2 } ? "large" : "small";

    public static int Inferred(SeedCrate seeds) => Open(seeds) + seeds.Label();
    public static string InferredNested(CrateOf<string> crates) => Item(crates);
    public static int Constraint(Seahorse seahorse) => Feed(seahorse).Speed + Feed<Seahorse>(seahorse).Wings + Named(seahorse).Speed;
    public static int Constraints(Seahorse seahorse, Bird bird) => Both(seahorse, seahorse) + Both(seahorse, bird) + FeedMine(seahorse);
    public static string InAnExpression(Seahorse seahorse) => Kind(seahorse);
    public static int Method(Trainer trainer, Seahorse seahorse) => trainer.Train(seahorse) + new LoudTrainer().Train(seahorse);

    public static int Type(Seahorse seahorse)
    {
        var stable = new Stable<Seahorse>();
        stable.Add(seahorse);
        return stable.Wings;
    }
}

/// <summary>Lists, comparers and delegates of a type as ones of its embedded base.</summary>
public static class Views
{
    private static int Count(IEnumerable<Bird> birds) => birds.Count();
    private static int At(IReadOnlyList<Bird> birds, int i) => birds[i].Wings;
    private static int Largest(this IEnumerable<Bird> birds) => birds.Max(b => b.Wings);
    private static void Do(Action<Seahorse> action, Seahorse seahorse) => action(seahorse);

    public static IEnumerable<Bird> Return(List<Seahorse> all) => all;
    public static IEnumerable<Bird> ReturnQuery(Seahorse[] all) => all.Where(s => s.Speed > 1);
    public static async Task<IEnumerable<Bird>> ReturnLater(List<Seahorse> all) { await Task.Yield(); return all; }
    public static int Arguments(List<Seahorse> list, Seahorse[] array) => Count(list) + Count(array) + At(list, 0) + At(array, 0) + list.Largest();
    public static IAsyncEnumerable<Bird> Async(IAsyncEnumerable<Seahorse> all) => all;

    public static void Lists(List<Bird> birds, List<Seahorse> all)
    {
        birds.AddRange(all);
        Bird[] copy = [.. all];
        List<Bird> more = [new Bird(), .. all];
        IReadOnlyCollection<Bird> view = all;
        Console.WriteLine(birds.Concat(all).Count() + copy.Length + more.Count + view.Count);
    }

    public static bool Back(IEnumerable<Bird> birds, List<Seahorse> all) =>
        birds is List<Seahorse> || ((List<Seahorse>)birds).Count > 0 || birds as Seahorse[] is not null || birds == all;

    public static void Delegates(Func<Seahorse> make, Action<Bird> feed, Seahorse seahorse)
    {
        Func<Bird> makeBird = make;
        Do(feed, seahorse);
        Console.WriteLine(makeBird().Wings);
    }

    private static void FeedOne(Bird bird) => bird.Wings++;
    private static string Describe(Bird bird, int times) => bird.Wings + "x" + times;
    private static bool Same(Bird one, Bird other) => one.Wings == other.Wings;
    private static Seahorse Make() => new();
    private static Seahorse Twin(this Seahorse seahorse) => new() { Wings = seahorse.Wings };
    private static T Itself<T>(T value) => value;
    private static void On(object? sender, Bird bird) => bird.Wings++;
    private static string With(this string text, Bird bird) => text + bird.Wings;
    public static event Action<Seahorse>? Fed;
    public static event EventHandler<Seahorse>? Born;

    public static void MethodNames(List<Seahorse> all, Seahorse seahorse)
    {
        all.ForEach(FeedOne);
        Action<Seahorse> feed = FeedOne;
        Func<Seahorse, int, string> describe = Describe;
        Func<Seahorse, Seahorse, bool> same = Same;
        Func<Bird> make = Make;
        Func<Bird> twin = seahorse.Twin;
        Func<Seahorse, Bird> inferred = Itself;
        Func<Seahorse, Bird> itself = Itself<Seahorse>;
        var created = new Action<Seahorse>(Views.FeedOne);
        Func<Seahorse, string> with = "wings: ".With;
        Do(FeedOne, seahorse);
        Fed += FeedOne;
        Fed -= FeedOne;
        Born += On;
        feed(seahorse);
        created(seahorse);
        Fed?.Invoke(seahorse);
        Born?.Invoke(null, seahorse);
        Console.WriteLine(describe(seahorse, 2) + same(seahorse, seahorse) + make().Wings + twin().Wings + inferred(seahorse).Wings + itself(seahorse).Wings + with(seahorse));
        Console.WriteLine(string.Join(" ", all.Select(Describe)));
    }

    private static void InGenericCode<T>(List<T> all) where T : Bird => all.ForEach(FeedOne);
    public static void CallsGenericCode(List<Seahorse> all) => InGenericCode(all);

    public static void Sorted(List<Seahorse> all, IComparer<Bird> byWings, IEqualityComparer<Bird> same)
    {
        all.Sort(byWings);
        Console.WriteLine(new HashSet<Seahorse>(all, same).Count);
    }
}
