using System.Collections.Generic;
using MultipleInheritance;

namespace Tests;

public class Horse { }
public class Bird { }
public struct Point { }
[Inherits<Horse>, Inherits<Bird>] public partial class Showjumper { }

public static class Uses
{
    public static bool Down(Horse h) => h is Showjumper s; //! error
    public static Bird? As(Showjumper s) => s as Bird; //! error
    public static bool Cross(Showjumper s) => s is Horse and Bird; //! error
    public static IEnumerable<Bird> Views(List<Showjumper> all) => all; //! error
    public static void Constraint(Showjumper s) => Feed(s); //! error
    private static void Feed<T>(T bird) where T : Bird { }
}
