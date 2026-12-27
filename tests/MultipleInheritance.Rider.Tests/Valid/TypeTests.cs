namespace Tests;

/// <summary>The forms of CompilerExtensionTests that compile only with the compiler extension.</summary>
public static class TypeTests
{
    public static bool Test1(Horse h) => h is Showjumper p && p.Wings > 0;
    public static bool Test2(Animal a) => a is Showjumper { Wings: 2 };
    public static bool Test3(Pony p) => p is Showjumper;
    public static Showjumper? Test4(Horse h) => h as Showjumper;
    public static Bird? Test5(Showjumper p) => p as Bird;
    public static bool Test6(Showjumper p) => p is Horse { Speed: > 1 } h and Bird { Wings: 2 } b && h.Speed + b.Wings > 0;
    public static bool Test7(object o) => o is Horse and not Bird;
    public static bool Test8(Horse h) => h is Bird;
    public static int Test9(Horse h) => h switch { Showjumper { Wings: > 1 } => 2, Showjumper => 1, _ => 0 };
    public static int Test10(Horse h) { switch (h) { case Showjumper p: return p.Wings; default: return 0; } }
    public static bool Test11(Parrot p) => p is System.DateTime d && d.Day > 0;
    public static bool Test12(Rider c) => c is Horse { Speed: > 1 } h and Point { X: 0 } p && h.Speed + p.X > 0;
    public static bool Test13(Horse h) => h is Point p && p.X == 0;
    public static int Test14(Horse h) => h switch { Point { X: > 0 } => 1, _ => 0 };
    public static Point? Test15(Rider c) => c as Point?;
    public static Point? Test16(Horse h) => h as Point?;
    public static bool Test17(Carousel c) => c is Horse h and System.DateTime s and Point p && h.Speed + s.Day + p.X > 0;
    public static bool Test18(Carousel c) => c is Point { X: 1 } and Horse { Speed: 2 };
    public static bool Test19(Carousel c) => c is System.DateTime { Day: > 0 } and (Point or Horse);
    public static bool Test20(Carousel c) => c is Point and not System.DateTime;
    public static bool Test21(object o) => o is Horse and Point and System.DateTime;
    public static int Test22(Carousel c) => c switch { System.DateTime and Point { X: > 0 } => 1, _ => 0 };
    public static int Test23(object o) => o switch { System.DateTime and Point { X: > 0 } => 1, _ => 0 };
    public static bool Test24(object o) => o is System.DateTime and Point { X: > 0 };
    public static bool Test25(Seahorse k) => k is Bird { Wings: 2 } b and Point p && b.Wings + p.X > 0;
    public static bool Test26(Horse h) => h is Seahorse k && k.Wings > 0;
    public static bool Test27(Bird b) => b is Seahorse or Horse;
    public static Bird Test28(Seahorse k) => k;
    public static bool Test29(Seahorse k) => k is Horse { Speed: > 0 } h and Bird { Wings: 2 } b && h.Speed + b.Wings > 0;
    public static bool Test30(Seahorse k) => k is Bird and Horse and Point { X: 1 };
    public static int Test31(Horse h) => h switch { Bird { Wings: 2 } => 2, _ => 0 };
    public static bool Test32(Buoy b) => b is Bird { Wings: > 0 } and Point { X: 1 };
    public static bool Test33(Seahorse k) => k is Point { X: 1 } p and IThing t && p.X > 0 && t != null;
    public static bool Test34(object o) => o is Point and IThing;
    public static bool Test35(IThing t) => t is Point { X: 1 } p;
    public static int Test36(IThing t) => t switch { Point { X: 1 } => 1, _ => 0 };
    public static bool Test37(object o) => o is Dial { Value: 1 } and Needle { Angle: 2 };
    public static bool Test38(Antler a) => a is Bird { Wings: 2 } b && b.Wings > 0;
    public static bool Test39(Elk e) => e is Point { X: 1 } and Antler { Points: 6 } and Bird;
}
