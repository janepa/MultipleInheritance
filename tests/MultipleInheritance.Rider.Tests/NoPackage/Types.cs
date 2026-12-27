namespace Tests;

public class Horse { }
public class Bird { }
public struct Point { }

public static class Uses
{
    public static bool Cross(Horse h) => h is Bird b; //! error
}
