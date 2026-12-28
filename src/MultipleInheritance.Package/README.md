![MultipleInheritance: inherit from several classes and structs in C#](https://raw.githubusercontent.com/janepa/MultipleInheritance/main/assets/icon-128.svg)

# Multiple inheritance for C#

Inherit from more than one class, and structs

[![Build status](https://github.com/janepa/MultipleInheritance/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/janepa/MultipleInheritance/actions/workflows/ci.yml) [![Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fjanepa%2FMultipleInheritance%2Fbadges%2Ftests.json)](https://github.com/janepa/MultipleInheritance/actions/workflows/ci.yml) [![License: Apache 2.0](https://img.shields.io/badge/license-Apache%202.0-blue)](https://github.com/janepa/MultipleInheritance/blob/main/LICENSE.txt)

```csharp
var amphibian = new AmphibiousCar { Seats = 2, Draft = 0.9, HorsePower = 180 };
amphibian.Start();        // from Engine
amphibian.Drive();        // from Car:  Driving with 2 seats
amphibian.Sail();         // from Boat: Sailing with a draft of 0.9 m

public partial class AmphibiousCar : Car, Boat, Engine;

public class Car
{
    public int Seats { get; set; } = 4;
    public void Drive() => Console.WriteLine($"Driving with {Seats} seats");
}

public class Boat
{
    public double Draft { get; set; } = 0.5;
    public void Sail() => Console.WriteLine($"Sailing with a draft of {Draft} m");
}

public struct Engine
{
    public int HorsePower;
    public bool IsRunning;
    public void Start() => IsRunning = true;
}
```

`Car`, `Boat` and `Engine` are ordinary types. Casts, `is`, `as`, `switch` and more, work with all the bases.

```csharp
Boat boat = amphibian;                          // to a base
var whole = (AmphibiousCar)boat;                // and back: the same object as amphibian
Car? car = boat as Car;                         // from one base to another
```

You can also override members of every base class, and use classes and structs from .NET as bases.

## Requirements

- **.NET 11** with C# 15. Earlier versions aren't supported.
- **Visual Studio 2026**, or **VS Code** with the C# extension or the C# Dev Kit. They only need the package.
- **JetBrains Rider 2026.3**. Restart Rider once after you add the package, and accept the plugin that comes with it.

## Before you use it

This is a beta. Most of the time, composition and interfaces are simpler, so they should be your first choice. C# has no official way to do this, and the package patches the C# compiler in memory while it compiles your project. A new SDK can break that patch until the package is updated.

The [full README](https://github.com/janepa/MultipleInheritance#readme) explains how it works and lists the [limitations](https://github.com/janepa/MultipleInheritance#limitations).
