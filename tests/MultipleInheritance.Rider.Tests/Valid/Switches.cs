namespace Tests;

public static class Switches
{
    public static int Exhaustive(Seahorse s) => s switch { Bird { Wings: > 2 } => 1, Point { X: 1 } => 2, Horse => 3 };
    public static int ExhaustiveDeclaration(Seahorse s) => s switch { Bird { Wings: > 2 } => 1, Horse h => h.Speed };
    public static int ThroughObject(object o) => o switch { Bird { Wings: > 2 } => 1, Horse => 2, _ => 0 };
    public static int Statement(Horse h)
    {
        switch (h)
        {
            case Bird { Wings: > 2 }: return 1;
            case Seahorse { X: 1 } s: return s.Wings;
            case Point: return 3;
            default: return 0;
        }
    }

    public static bool InProperty(Holder h) => h is { Value: Bird { Wings: > 2 } or Horse };
    public static bool InPropertyAnd(Holder h) => h is { Value: Bird and Horse { Speed: 1 } };
    public static bool Negated(Horse h) => h is not Bird and not Point;
}

public sealed record Holder(object Value);
