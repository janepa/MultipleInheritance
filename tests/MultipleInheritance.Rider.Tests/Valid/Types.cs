using System;
using MultipleInheritance;

namespace Tests;

// The types of CompilerExtensionTests.
public class Animal { public int Legs; }
public class Horse : Animal { public int Speed; public string Name { get; set; } = ""; }
public class Bird { public int Wings; }
public struct Point { public int X; }
public interface IThing { }

[Inherits<Horse>, Inherits<Bird>]
public partial class Showjumper { public string Name => AsHorse.Name; }

[Inherits<Bird>, Inherits<DateTime>]
public partial class Parrot { }

public class Pony : Horse { }

[Inherits<Horse>, Inherits<Point>]
public partial class Rider { }

[Inherits<Horse>, Inherits<Point>, Inherits<DateTime>]
public partial class Carousel { }

public partial class Seahorse : Horse, Bird, Point, IThing { }

public partial struct Buoy : Point, Bird { }

public struct Dial { public int Value; }
public struct Needle { public int Angle; }
public partial struct Gauge : Dial, Needle { }

public class Antler { public int Points; }
public partial class Elk : Seahorse, Antler { }
