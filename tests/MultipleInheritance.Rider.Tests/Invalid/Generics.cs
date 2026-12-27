using System;
using System.Collections.Generic;
using System.Reflection;

namespace Tests;

public class Crate<T> { }
public class Whale { }
public partial class TwoCrates : Horse, Crate<int>, Crate<string> { }
public partial class Badge : Horse, Attribute { }
public interface IPerch<out T> { T Next { get; } }

/// <summary>What stays an error in generic code.</summary>
public static class Generics
{
    private static void Open<T>(Crate<T> crate) { }
    private static void Dive<T>(T whale) where T : Whale { }
    private static void Feed<T>(T bird) where T : Bird { }
    private static void Swim(IEnumerable<Whale> whales) { }
    private static void DiveOne(Whale whale) { }
    private static void FeedOne(Bird bird) { }
    private static void FeedMine(Seahorse seahorse) { }
    private static void Replace(ref Bird bird) { }
    private static Bird MakeBird() => new();
    private delegate void Replacing(ref Seahorse seahorse);

    public static void Accepted(Seahorse s, List<Seahorse> all, TwoCrates two)
    {
        Feed(s);
        IEnumerable<Bird> birds = all;
        Open<int>(two);
    }

    public static void TwoBases(TwoCrates two) => Open(two); //! error
    public static void NotABase(Seahorse s) => Dive(s); //! error
    public static void OnlyTheRealBase(Horse horse) => Feed(horse); //! error
    public static void ListOfOthers(List<Seahorse> all) => Swim(all); //! error
    public static Bird[] Array(Seahorse[] all) => all; //! error
    public static List<Bird> List(List<Seahorse> all) => all; //! error
    public static IList<Bird> Writable(List<Seahorse> all) => all; //! error
    public static IEnumerable<Seahorse> Down(List<Bird> all) => all; //! error
    public static Func<Seahorse> DownDelegate(Func<Bird> make) => make; //! error
    public static void OtherMethod(List<Seahorse> all) => all.ForEach(DiveOne); //! error
    public static void NarrowMethod(List<Bird> all) => all.ForEach(FeedMine); //! error
    public static void PlainMethod(List<Horse> all) => all.ForEach(FeedOne); //! error
    public static Func<Seahorse> DownMethod() => MakeBird; //! error
    private static Replacing ByReference() => Replace; //! error
    public static IPerch<Bird> Own(IPerch<Seahorse> perch) => perch; //! error
    public static object? Library(Type type) => type.GetCustomAttribute<Badge>(); //! error
}
