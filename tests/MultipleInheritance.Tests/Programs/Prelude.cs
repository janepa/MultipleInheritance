// Added to the code of every test in this folder and in LikeInheritance. Not compiled into the test project.
using System.Runtime.CompilerServices;

public class Vehicle
{
    public string Name { get; set; } = "vehicle";
    public override string ToString() => GetType().Name;
}

public class Car : Vehicle
{
    public int Seats { get; set; } = 4;
    public string Drive(double km) => $"drives {km}";
}

public class Boat : Vehicle
{
    public double Draft { get; set; } = 0.5;
    public string Sail(double km) => $"sails {km}";
}

public class Speedboat : Boat
{
    public int Knots = 40;
}

public class Plane
{
    public int Wings = 2;
    public virtual string Fly() => "fly";
    public virtual int Alt { get; set; } = 7;
    protected virtual int Secret(int x) => x + 1;
    public int CallSecret(int x) => Secret(x);
}

public struct Engine
{
    public int Power;
    public bool On;
    public void Start() => On = true;
    public readonly int Twice() => Power * 2;
}

public struct Tag
{
    public Tag(string label) => Label = label;
    public string? Label { get; set; }
}

public interface IFloat { }

public interface INamed
{
    string Name { get; }
}

/// <summary>The checks that the code of a test makes in its <c>Main</c>; the test reads the failures.</summary>
public static class Chk
{
    public static readonly List<string> Failures = new();

    public static void Eq<A>(A expected, A actual, [CallerArgumentExpression(nameof(actual))] string? e = null)
    {
        if (!EqualityComparer<A>.Default.Equals(expected, actual))
        {
            Failures.Add($"{e}: expected {expected}, got {actual}");
        }
    }

    public static void Ok(bool condition, [CallerArgumentExpression(nameof(condition))] string? e = null)
    {
        if (!condition)
        {
            Failures.Add($"{e} is false");
        }
    }

    public static void Throws<X>(Action action, [CallerArgumentExpression(nameof(action))] string? e = null)
        where X : Exception
    {
        try
        {
            action();
            Failures.Add($"{e}: no exception");
        }
        catch (X)
        {
        }
        catch (Exception other)
        {
            Failures.Add($"{e}: threw {other.GetType()}");
        }
    }
}
