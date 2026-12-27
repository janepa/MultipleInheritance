using System.IO;

namespace Tests;

/// <summary>The forms of CompilerExtensionTests that stay errors: unrelated types, and struct bases on their own.</summary>
public static class TypeTests
{
    public static bool Test1(Horse h) => h is Unrelated u; //! error
    public static bool Test2(Unrelated u) => u is string; //! CS0184
    public static bool Test3(string s) => s is Parrot p; //! error
    public static Parrot? Test4(string s) => s as Parrot; //! error
    public static bool Test5(Point p) => p is Rider c; //! error
    public static bool Test6(Point p) => p is Rider; //! CS0184
    public static bool Test7(Bird b) => b is Buoy; //! CS0184
    public static bool Test8(Point p) => p is IThing t; //! error
    public static bool Test9(Point p) => p is IThing; //! CS0184
    public static bool Test10(Point p) => p is Horse h; //! error
    public static bool Test11(System.DateTime s) => s is Point p; //! error
    public static bool Test12(System.DateTime s) => s is Horse and Point; //! error
    public static bool Test13(Dial d) => d is Needle n; //! error

    // Arms and patterns that multiple inheritance doesn't make possible.
    public static int Twice(object o) => o switch { Bird => 1, Bird { Wings: 1 } => 2, _ => 0 }; //! error
    public static int TwiceRelated(Horse h) => h switch { Bird => 1, Bird { Wings: 1 } => 2, _ => 0 }; //! error (compiler only: Rider looks no further once a pattern does not fit, in plain C# too)
    public static int Unreachable(object o) => o switch { Horse => 1, Seahorse => 2, _ => 0 }; //! error
    public static int NotExhaustive(Seahorse s) => s switch { Bird { Wings: 1 } => 1, Horse { Speed: 1 } => 2 }; //! CS8509
    public static void Missing(Seahorse s) => s.NoSuchMember(); //! error

    // Casts and extension methods that no base makes possible.
    public static Unrelated Cast1(Horse h) => (Unrelated)h; //! error
    public static Horse Cast2(string s) => (Horse)s; //! error
    public static Rider Cast3(Point p) => (Rider)p; //! error
    public static void Extension1(Seahorse s) => s.Greet(); //! error
    public static void Extension2(Bird b) => b.Trot(); //! error
    public static void Extension3(Gauge g) => g.Turn(); //! error
    private static void Greet(this Unrelated u) { }
    private static void Turn(this ref Dial d) { }
    private static void Trot(this Horse h) { }
}

public partial class BaseCalls : Horse, StringWriter
{
    public override void Write(char value) => base.Write(value);
    public void Calls() => base.NoSuchMember(1); //! error
    public void Flushes() => base.Flush();
}
