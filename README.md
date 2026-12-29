<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/icon.svg">
    <img alt="MultipleInheritance: inherit from several classes and structs in C#" src="assets/icon.svg" width="128">
  </picture>
</p>

<h1 align="center">Multiple inheritance for C#</h1>

<p align="center">Inherit from more than one class, and structs</p>

<p align="center">
  <a href="https://github.com/janepa/MultipleInheritance/actions/workflows/ci.yml"><img alt="Build status" src="https://github.com/janepa/MultipleInheritance/actions/workflows/ci.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/janepa/MultipleInheritance/actions/workflows/ci.yml"><img alt="Tests" src="https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fjanepa%2FMultipleInheritance%2Fbadges%2Ftests.json"></a>
  <a href="https://www.nuget.org/packages/MultipleInheritance"><img alt="NuGet" src="https://img.shields.io/nuget/vpre/MultipleInheritance?label=NuGet"></a>
  <a href="LICENSE.txt"><img alt="License: Apache 2.0" src="https://img.shields.io/badge/license-Apache%202.0-blue"></a>
</p>

![Visual Studio](assets/vs-screenshot.png)

## Quick start

1. Add the package to a project that targets .NET 11.

   ```
   dotnet add package MultipleInheritance --prerelease
   ```

2. Make your class `partial`, and list the bases.

3. If you use Rider, [restart it once](#jetbrains-rider) and accept the plugin that comes with the package.

## Examples

```csharp
var amphibian = new AmphibiousCar { Seats = 2, Draft = 0.9, HorsePower = 180 };
amphibian.Start();        // from Engine
amphibian.Drive();        // from Car:  Driving with 2 seats
amphibian.Sail();         // from Boat: Sailing with a draft of 0.9 m
amphibian.CrossRiver();   // from IAmphibious: drives, then sails
Moor(amphibian);          // a method that only accepts boats

static void Moor(Boat boat)
{
    Console.WriteLine($"Moored in {boat.Draft} m of water");
    if (boat is AmphibiousCar { IsRunning: true } whole)
    {
        Console.WriteLine($"Someone left the {whole.HorsePower} hp engine on");
    }
}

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

public interface IAmphibious
{
    void CrossRiver();
}

public partial class AmphibiousCar : Car, Boat, Engine, IAmphibious
{
    public void CrossRiver()
    {
        Drive();
        Sail();
    }
}
```

`Car`, `Boat` and `Engine` are ordinary types. Casts, `is`, `as`, `switch` and more, work with all of them.

```csharp
Boat boat = amphibian;                          // to a base
var whole = (AmphibiousCar)boat;                // and back: the same object as amphibian
Car? car = boat as Car;                         // from one base to another
if (amphibian is Car { Seats: 2 } and Boat { Draft: < 1 } and Engine { IsRunning: true })
{
    Console.WriteLine("Ready for the lake");
}
```

Classes and structs from .NET work as bases.

```csharp
using System.Collections.ObjectModel;
using System.Diagnostics;

public partial class AuditedList : ObservableCollection<string>, StringWriter, Stopwatch, IProgress<string>
{
    protected override void InsertItem(int index, string item)       // from ObservableCollection
    {
        base.InsertItem(index, item);
        WriteLine($"added {item}");
    }

    public override void WriteLine(string? value)                    // from StringWriter
        => base.WriteLine($"{ElapsedMilliseconds} ms: {value}");     // from Stopwatch

    public void Report(string value) => Add(value);                  // from IProgress<string>
}
```

```csharp
var list = new AuditedList();
list.Start();                              // it's a Stopwatch,
list.Add("first");                         // a collection,
IProgress<string> progress = list;         // an IProgress<string>,
progress.Report("second");
TextWriter writer = list;                  // and a TextWriter
writer.WriteLine("checkpoint");
Console.Write(list.GetStringBuilder());    // the log: "0 ms: added first", and so on
```

The [samples](samples/MultipleInheritance.Examples) have more, each in a file of its own.

## Before you use it

Most of the time you don't need multiple inheritance. Composition and interfaces are simpler, so they should be your first choice. This can help when they aren't enough:

- Your type really is two existing classes. You have to pass it to code that expects either one, and you can't change those classes. A wrapper around both won't do, because a wrapper isn't a `Car` or a `Boat`.
- You need to override members of more than one class. You can't override anything on an object you only wrap.
- The bases have fields. Interfaces can have default methods, but no state.
- You're porting code from C++, Python or another language that has multiple inheritance.

> [!WARNING]
> C# has no official way to do this, and the package patches the C# compiler in memory while it compiles your project (see [How it works](#how-it-works)). A new SDK can break that patch until the package is updated.

## Requirements

| .NET | C# | .NET SDK | Status |
|---|---|---|---|
| .NET 11 | C# 15 | 11.0.1xx | ✅ Supported |
| .NET 10 and earlier | C# 14 and earlier | 10.0 and earlier | ❌ Not supported: the build stops with error MIW007 |

| IDE | Version | Needs | Last tested |
|---|---|---|---|
| Visual Studio | 2026 or later | NuGet package | 18.13.0 |
| VS Code with the C# extension or the C# Dev Kit | Current | NuGet package | C# extension 11.17.17 |
| JetBrains Rider | 2026.3 | NuGet package, then [restart Rider once](#jetbrains-rider) | 2026.3.2 |

Newer versions of Visual Studio and VS Code normally work too. If one doesn't, warning MI0010 tells you. Each new Rider release needs a new version of the package.

## How it works

.NET itself only knows single inheritance, and the package doesn't change that. In `class AmphibiousCar : Car, Boat, Engine`, only `Car` becomes a real base class. The `AmphibiousCar` keeps a `Boat` and an `Engine` in private fields, and the package makes them behave like base classes.

### 1. A source generator generates a class with the members of every base

You write one part of the `partial` class, and a source generator writes the other. The generated part has the fields for the embedded bases, a constructor that takes them, and conversions, so that you can pass your object as a `Boat`. It also repeats the members of each base: `amphibian.Sail()` simply calls `Sail()` on the `Boat` inside. If you need that `Boat` itself, it's there as `amphibian.AsBoat`.

This works for methods, properties, indexers, fields, events and constants, including the ones that `Boat` inherits from its own base classes. Protected members stay protected, and static ones stay static.

The generator also marks the type as a [union](https://learn.microsoft.com/dotnet/csharp/language-reference/builtin-types/union) of its bases. Unions are new in C# 15: a union holds one of several types, and you can test which one. That's how the compiler accepts `amphibian is Boat`, although `AmphibiousCar` doesn't derive from `Boat`.

### 2. A source rewriter rewrites type tests that the compiler would skip

The compiler takes a shortcut when a `switch` or `is` expression tests for several types. It knows that nothing can be a `Boat` and a `Car` at the same time, so once it has found a `Boat`, it doesn't check for a `Car` any more. That's fine in normal C#. For an `AmphibiousCar`, it means that a `switch` could skip the right branch.

Before the code is compiled, the rewriter changes such tests so that the compiler can't tell they're about the same object. It works on a copy in the `obj` folder. Your own files stay as they are, and errors, breakpoints and stack traces still point at them.

### 3. An IL weaver replaces type tests and casts in the compiled code

Many type tests only happen at run time, for example when you have an `object` and ask whether it's a `Boat`. .NET sees an `AmphibiousCar` that derives from `Car`, and says no.

After compiling, the weaver goes through your assembly and replaces every type test, cast and `catch` with a call to a small runtime library. The library does the normal .NET test first. If that fails, it looks further:

- Does this object have an embedded base of that type? If so, the answer is yes after all.
- Is this object itself an embedded base of something bigger? Each embedded class instance is linked to the object that holds it. That's how `(AmphibiousCar)boat` finds its way back, and how `boat as Car` gets from one base to another.

An unrelated cast still throws `InvalidCastException`, as usual.

### 4. A compiler extension patches the compiler to accept the syntax

The normal C# compiler would reject some of the code you can write with this package. It reports an error for a second class in the base list, for `boat as AmphibiousCar`, and for an `override` of a member that isn't in the real base class.

C# has no extension point for these rules. So the package comes with an analyzer that uses [Harmony](https://github.com/pardeike/Harmony), a patching library, to change the checks inside the compiler while it's running. It only changes the compiler's memory, never the files of your SDK. The new answers only apply to types with several bases. For everything else, C# works as before.

If the package meets a compiler it doesn't recognize, for example after an SDK update, it patches nothing at all and shows warning MI0010. Your code is then compiled with the normal C# rules. The base-list syntax stops compiling until you update the package, but [the attribute](#the-inheritst-attribute) keeps working.

You can turn the extension off by setting the property `MultipleInheritanceCompilerExtension` to `false` in your project file. You then declare bases with the attribute, and quick fixes in the IDE help you rewrite type tests that normal C# doesn't accept.

If you want to know more, there are [implementation notes](CONTRIBUTING.md#implementation-notes) for contributors.

## The IDE experience

Your IDE accepts the same code as the build does, so you shouldn't see errors in the editor for code that compiles. In Visual Studio and VS Code this comes with the NuGet package.

When you type `override`, the completion list includes the members of your embedded bases. After `base.`, it includes the ones you've overridden. In a project you've just opened, it can take a moment before they show up.

Visual Studio runs source generators only when you save or build, unless you change that setting. The package asks for a run when you change a type's base list or its overrides, so you can use the members of a new base after a second or two. After other changes, such as adding an `[Inherits<T>]` attribute, save the file.

If the editor still shows errors after you've added the package, although the build succeeds, restart the IDE. This can happen when it had been open for a while before that.

Hot reload is off in projects that use the package. It compiles the code you edit without the package's build steps, and then `amphibian is Boat` would quietly be false. `dotnet watch` builds and restarts your app instead. If you don't mind that, set `SupportsHotReload` to `true` in the project file.

### JetBrains Rider

Rider doesn't use Microsoft's compiler to check your code. It has its own C# engine, and only a plugin can extend that. The plugin is in the package, which adds it to Rider when Rider loads your project. You only have to do this once:

1. Restart Rider after you add the package.
2. Rider asks if you want to use the MultipleInheritance plugin. Click **Accept**.

Until you do, the editor shows errors, including MI0022, and builds in Rider stop with error MIW008. The plugin doesn't run before you accept it.

When you update the package, it also adds the new version of the plugin. Rider uses it after its next start, and doesn't ask again. The package only writes to Rider's settings folder, and the plugin changes nothing in projects that don't use the package. To get rid of it, first remove the package from your projects, then uninstall the plugin under **Settings | Plugins | Installed**.

This only happens for projects that reference the package themselves. If you just use a library that was built with it, nothing is added to your Rider. Should the editor then show errors for that library's types, add the package to your project.

If you're the author of such a library, you can have the plugin added for your users too, for example for a package that's shared inside your company. Add a file named after your package, `buildTransitive/MyLibrary.props`:

```xml
<Project>
  <PropertyGroup>
    <MultipleInheritanceAddRiderPlugin>true</MultipleInheritanceAddRiderPlugin>
  </PropertyGroup>
</Project>
```

And put it in the package, in your project file:

```xml
<None Include="buildTransitive/MyLibrary.props" Pack="true" PackagePath="buildTransitive/" />
```

Your users then have to accept the plugin before they can build in Rider, so mention it at the top of your package's description.

Each version of the package supports one Rider release, now 2026.3. If you update Rider before there's a new package, set the property `MultipleInheritanceRiderCheck` to `false` in your project file. You can then build, but the editor will show errors.

## The base-list syntax

List the bases after the colon, and make the type `partial`:

```csharp
public partial class AmphibiousCar : Car, Boat, Engine, IAmphibious { … }
```

The first class is the real base class, as always in C#. All other classes and structs are embedded. Interfaces are just interfaces, and the members of any base can implement them.

Which class should be the real one? It gets some things that embedded bases don't: `(Car)amphibian` is the very same object as `amphibian`, derived classes can override all its virtual members, and code built without the package sees it too. So pick the class you rely on most. The one thing you can't do is pass in an existing `Car`, because a real base class is always created together with your object.

Records, generic types and nested types can have several bases too. So can structs (`partial struct Pixel : Point, Color`), but a struct can't have a real base class, so all its bases are embedded.

You can't inherit from a sealed or static class, a ref struct, an enum or a delegate.

### Constructor arguments

If every base can be created without arguments, so can your type. You can also pass in the embedded bases yourself, in the order you listed them:

```csharp
var standard = new AmphibiousCar();
var custom = new AmphibiousCar(new Boat { Draft = 2 }, new Engine { HorsePower = 90 });
```

If the real base class needs arguments, write a constructor with `: base(…)`, as you would in any C# class:

```csharp
public class Van(string model)
{
    public string Model => model;
}

public partial class Camper : Van, Boat
{
    public Camper(string model) : base(model) { }
}
```

If an embedded base needs arguments, create it yourself and pass it to the generated constructor with `: this(…)`. That constructor takes the embedded bases first, and then the arguments of the real base class:

```csharp
public class Radio(string station)
{
    public string Station => station;
}

public partial class TourBus : Van, Radio
{
    public TourBus(string model, string station) : this(new Radio(station), model) { }
}
```

### Two bases with the same member

If the real base class has the member, you get that one. When both have it from the same base class, warning MI0023 tells you, because it's easy to miss that one of the two then does nothing. If two embedded bases have it, neither is chosen, and warning MI0002 tells you so. Declare the member in your type and decide what it should do:

```csharp
public class Plane
{
    public string Name { get; set; } = "plane";
}

public class Ship
{
    public string Name { get; set; } = "ship";
}

public partial class Seaplane : Car, Plane, Ship
{
    public string Name
    {
        get => AsPlane.Name;
        set => AsPlane.Name = AsShip.Name = value;
    }
}
```

`AsPlane` and `AsShip` are generated. Every embedded base gets a property like that.

### Interfaces of a base

Your type also inherits the interfaces of its embedded bases, and the base implements them:

```csharp
public partial class Fleet : Car, List<Boat> { }
```

```csharp
var fleet = new Fleet { new Boat { Draft = 1 }, new Boat { Draft = 2 } };
double total = fleet.Sum(boat => boat.Draft);   // Fleet is an IEnumerable<Boat>
```

As with a real base class, `System.Text.Json` writes a `Fleet` as an array, without its `Seats`.

If two embedded bases have the same interface, your type doesn't inherit it, and you get warning MI0017 (or MI0002 for the member). Write the members yourself, and your type has the interface again.

Be careful with `IDisposable`. If the real base class is disposable too, its `Dispose` is the one that runs, and it doesn't know about the embedded base. Warning MI0016 reminds you to dispose both:

```csharp
public partial class Ferry : Truck, Generator   // both are IDisposable
{
    public new void Dispose()
    {
        base.Dispose();
        AsGenerator.Dispose();
    }
}
```

A few interfaces are left out, and info MI0018 says why. For example, your type keeps its own `ToString()`, so it doesn't inherit `IFormattable`, which would change its text in `$"{x}"`. If you want it anyway, list it: `class Trip : Car, DateTime, IFormattable`.

### Generic code

Generic methods and classes accept your type for an embedded base:

```csharp
public static T Repair<T>(T boat) where T : Boat
{
    boat.Draft = 0.5;
    return boat;
}
```

```csharp
AmphibiousCar repaired = Repair(new AmphibiousCar());
```

So do lists, comparers, delegates and method names. The base sees the same list, not a copy of it:

```csharp
List<AmphibiousCar> amphibians = [new(), new()];
List<Boat> harbor = [];
Comparer<Boat> byDraft = Comparer<Boat>.Create((a, b) => a.Draft.CompareTo(b.Draft));

IEnumerable<Boat> boats = amphibians;
Func<Boat> build = () => new AmphibiousCar();
harbor.AddRange(amphibians);
amphibians.Sort(byDraft);
amphibians.ForEach(Moor);   // static void Moor(Boat boat)
```

And C# finds the `T` of a generic base:

```csharp
public class Crate<T>
{
    public T? Content { get; set; }
}

public partial class ToolBox : Car, Crate<int> { }

public static T? Open<T>(Crate<T> crate) => crate.Content;
```

```csharp
int content = Open(new ToolBox { Content = 5 });
```

.NET itself checks `where T : Boat` when the program runs, and it would refuse an `AmphibiousCar`. So the build adds a hidden second version of `Repair` without that constraint, and only calls with types like `AmphibiousCar` use it. Your own code stays as you wrote it. In a stack trace you may see the name of the second version, `Repair__Embedded`.

This also works for generic code in a library, if the library was built with this package. [Limitations](#limitations) has the cases that don't work. For the errors that C# reports, the IDE often has a quick fix. To turn all of this off except the last example, set `<MultipleInheritanceGenerics>false</MultipleInheritanceGenerics>` in the project.

## Overriding members of any base

Write `override`. It doesn't matter which base the member comes from:

```csharp
public class Sailboat
{
    public virtual void Sail() => Console.WriteLine("Sailing");
}

public partial class SailingCar : Car, Sailboat
{
    public override void Sail()
    {
        Console.WriteLine("Wheels up");
        base.Sail();
    }
}
```

The override also runs when other code only sees the `Sailboat`:

```csharp
Sailboat sailboat = new SailingCar();
sailboat.Sail();     // Wheels up
```

The rules are those of C#: the member has to be `virtual` or `abstract`, and the signature has to match. If you forget the `override`, you get a warning. Write `new` instead if you want to hide the member.

If several embedded bases have the member, you override it in all of them. If the real base class has it, you only override that one, and any embedded bases where it's `abstract`. For example, `override ToString()` doesn't change what an embedded `StringWriter` returns from its own `ToString()`.

An abstract class can be an embedded base too. You override its abstract members, or make your type `abstract` and leave them to the classes that derive from it:

```csharp
public abstract class Shape
{
    public abstract double Area();
    public string Describe() => $"{Area()} m²";
}

public partial class Sail : Boat, Shape
{
    public override double Area() => 12;
}

public abstract partial class Deck : Boat, Shape { }

public class SunDeck : Deck
{
    public override double Area() => 30;
}
```

A struct can't override anything, so for a base with abstract members you have to pass an object to its constructor.

Classes that derive from your type can override the members of its embedded bases too, whether or not your type does:

```csharp
public class Sailboat
{
    public virtual void Sail() { }
    public virtual void Anchor() { }
}

public partial class SailingCar : Car, Sailboat { }

public class RacingCar : SailingCar
{
    public override void Anchor() { }
}
```

If the base needs arguments, or you want to give it some, create it in your constructor:

```csharp
public class Radio(string station)
{
    public virtual string Announce() => $"This is {station}";
}

public partial class TourBus : Van, Radio
{
    public TourBus(string model) : this(new Radio("Tour FM"), model) { }

    public override string Announce() => base.Announce() + ", on the bus";
}
```

There's one catch. An object that already exists can't get overrides, so the `new` has to be right there in `: this(…)` or `: base(…)`. If you pass in a base that was created elsewhere, calls on it don't run your overrides:

```csharp
public class RacingCar : SailingCar
{
    public RacingCar() : base(new Sailboat()) { }                // fine
    public RacingCar(Sailboat sailboat) : base(sailboat) { }     // warning MI0015
    public override void Anchor() { }
}
```

```csharp
var racer = new RacingCar(new Sailboat());
racer.Anchor();                  // runs the override
((Sailboat)racer).Anchor();      // doesn't
```

## JSON

`System.Text.Json` treats your type as one object with the properties of all its bases, for reading and for writing. You don't need to do anything for that, but there are a few gaps:

- It uses reflection, so it doesn't work with trimming or native AOT.
- A source-generated `JsonSerializerContext` leaves out the members of embedded bases.
- Fields of embedded bases are written too, even without `IncludeFields`, because they're properties of your type.
- A property of an embedded base with a private setter is written but not read, even with `[JsonInclude]`.
- If the real base class is a collection, only its elements are written, as for every collection. An embedded collection is the other way round: you get its properties, such as `Count`, but not its elements.

If you need something else, put your own `[JsonConverter]` on the type.

## Limitations

Most of these come down to one fact: an embedded base is a separate object inside yours.

1. **Identity.** `(Boat)amphibian` gives you the embedded `Boat`. Casting it back gives you `amphibian`, and `amphibian == boat` is `true`. But `ReferenceEquals(amphibian, boat)`, `(object)amphibian == boat`, tuples such as `(amphibian, 1) == (boat, 1)` and collections such as `HashSet<object>` see two objects. Inside `Boat`'s own code, `this` is the embedded `Boat`, and its virtual calls only reach your type for members that you, or a class derived from yours, override. The same goes for the `sender` of an event, although `sender is AmphibiousCar` is `true`. For `PropertyChanged`, `CollectionChanged` and similar events of .NET's own interfaces, `sender` is your object, so data binding works.
2. **Structs are copied.** `(Engine)amphibian` is a copy, and so is the `e` in `amphibian is Engine e`. To change the engine in place, call its members on your object, or use `amphibian.AsEngine`, which is a reference. A field of a base is a property of your type, so if the field is itself a struct, you get a copy of that as well. Warning MI0014 tells you when a call would change such a copy.
3. **Shared ancestors exist twice.** If `Car` and `Boat` both derive from `Vehicle`, an `AmphibiousCar` contains two vehicles. `amphibian.Name = "Duck"` only names the first one, and a cast to `Vehicle` gives you that one too. Warning MI0023 reminds you when `Car` is the real base class. For exceptions and attributes it doesn't, as you rarely need the second one there.
4. **Don't share a base instance.** If you pass the same `Boat` to two objects, it leads back to the last one.
5. **Copying a record with `with` copies its bases, with two exceptions.** Classes of .NET itself (unless they're `ICloneable`) and classes with a finalizer aren't safe to copy, so the original and the copy share them. And if an embedded base is a class without its own `Equals`, the copy isn't equal to the original, because it has a different `Boat`. `with` on a variable of the base's type copies only the base: for a `Notice` that embeds a `Letter`, `letter with { Copies = 2 }` is a plain `Letter`. If a struct inherits from a class, `with` copies the base too, but an ordinary copy doesn't: after `var other = raft;`, both share one `Boat`.
6. **Code that was built without the package can't see embedded bases.** That includes reflection, and other libraries that test an `object`, catch an exception or compile an expression tree. In your own code, `OfType<T>()`, `Cast<T>()`, `AsQueryable()` and `expression.Compile()` do find them.
7. **A few things aren't inherited** from embedded bases:

    - Nested types: write `Boat.Cabin`, not `AmphibiousCar.Cabin`.
    - `Equals` and `GetHashCode`. If `Boat` compares by name, a `HashSet<AmphibiousCar>` still keeps two amphibious cars with the same name, unless you write these two methods in your type as well.
    - [Some interfaces](#interfaces-of-a-base): those that two embedded bases have, those for text such as `IFormattable`, and those that only fit the base itself, such as `IParsable<DateTime>`.
    - Implicit conversions to `string`. Convert the base: `(Label)sign`.
    - `a && b` and `a || b` between two objects of your type, if a base has operators for that. Convert one of them: `(Filter)a && b`.
    - Implicit conversions to a `union` of C# 15 that has a case for the base. Write `new Freight(amphibian)`.
    - Operators that two embedded bases both have. Cast to the one you mean: `(Distance)a + b`.
    - Protected and static members that two embedded bases both have. You get neither, and there's no warning.
    - Attributes that are `internal` in another library. If two bases have different ones where a type can only have one, you get the one of the first base. Warning MIW011 tells you about both.
    - .NET's own attributes on the base class itself, such as `[TypeConverter]` or `[CustomValidation]`, because they're about the base. Those on its members are kept.
8. **[Generic code](#generic-code) has a few gaps** for embedded bases:

    - A library that was built without the package keeps its constraints. C# reports CS0311. For `Assert.Throws<OrderError>(…)`, for example, make `Exception` the real base class: `class OrderError : Exception, Order`.
    - An `AmphibiousCar[]` can't be a `Boat[]`, and a `List<AmphibiousCar>` can't be a `List<Boat>`. Copy it: `Boat[] boats = [.. amphibians];`. The same goes for `Array.Copy` and `CopyTo` into a `Boat[]`, but C# doesn't notice those, so they throw when they run.
    - If a type has two bases that fit, such as `Crate<int>` and `Crate<string>`, say which one you mean: `Open<int>(box)`. An overload for `IEnumerable<Car>` and one for `IEnumerable<Boat>` need a cast too.
    - A method that takes a struct base, such as an `Engine`, can't be passed by name: instead of `amphibians.ForEach(Start)`, write `amphibians.ForEach(car => Start(car))`.
    - Lists convert only to `IEnumerable<T>`, `IReadOnlyCollection<T>`, `IReadOnlyList<T>`, `IAsyncEnumerable<T>`, `IComparer<T>` and `IEqualityComparer<T>`, and to delegates. Your own `IProducer<out T>` doesn't convert.
    - `boats == amphibians` is `false`, because `boats` is a small object that reads from `amphibians`. Casting `boats` back gives you `amphibians`. The same goes for a `Func<Boat>` made from a `Func<AmphibiousCar>`.
    - Inside generic code with `where T : Boat`, a `T[]` used as a `Boat[]`, or an `IQueryable<T>` query that uses members of `Boat`, is error MIW009. You see it when you build, not while you type.
    - Reflection and dependency injection that use the open type, such as `typeof(Harbor<>)`, don't find `Harbor<AmphibiousCar>`. Warning MIW010 tells you.
    - Code that goes through all types of an assembly also finds the hidden version of a public class, `Harbor__Embedded<T>`. It has the attribute `[CompilerGenerated]`, so you can leave it out.
    - If a library calls a generic method that your class overrides, and passes it an `AmphibiousCar`, your project needs the package too.
9. **`required` members** of an embedded base aren't checked. If a base has them, your type has no default for it: pass one with `: this(new Boat { … })`.
10. **Overriding has a few gaps** for embedded bases:

    - A struct can't override members of its bases.
    - An embedded base that was created elsewhere and passed in doesn't call the overrides ([example](#overriding-members-of-any-base)).
    - You can't override members of a base that has `required` members, that has no constructor you can call, or that's abstract and always needs arguments.
    - If you override only the `get` of a property, your type has no `set` for it. C# doesn't look for one in an embedded base. Warning MI0021 shows what to add.
    - If your type uses a shared object for the base, such as `CultureInfo.InvariantCulture`, a class that derives from your type can only override what your type overrides. For anything else, C# reports CS0506.
    - Where something is overridden, the base is a hidden subclass, so its `GetType()` isn't `Boat`. If the base is a record, it therefore isn't equal to an ordinary one.
    - If you override something, the base can be created later than usual: on first use, or at the end of your constructor.
    - If your type implements an interface again that the base already implements, such as `IDisposable`, a variable of type `Boat` still uses the version of `Boat`. If the member is virtual, override it instead.
    - A class that derives from your type can only give an override a more specific return type (`override RescueCar Clone()`) if your type overrides that member too. Otherwise C# reports CS0508.

## Diagnostics

### In your code

| ID | Severity | What it means, and what to do |
|---|---|---|
| MI0001 | Error | The type isn't `partial`. Add `partial` to it, and to every type it's nested in |
| MI0002 | Warning | Two bases have this member, so neither is used. [Declare it yourself](#two-bases-with-the-same-member) |
| MI0003 | Error | This type can't be a base here. It's sealed, static, an interface in `[Inherits<T>]`, a ref struct, `object`, the type itself, or already an ancestor of the real base class |
| MI0004 | Warning | The same base is listed twice. The second one is ignored |
| MI0005 | Warning | An embedded base needs constructor arguments and your constructor doesn't pass it, so it would be `null`. [Pass an instance](#constructor-arguments) with `: this(…)` |
| MI0006 | Error | A static class or a ref struct can't inherit from several types |
| MI0007 | Warning | The project doesn't use C# 15, so type tests on this type won't compile. Remove `LangVersion`, or set it to 15 or later |
| MI0008 | Error | Going from a base to your type needs a cast: `(AmphibiousCar)boat`. Usually you'll see the compiler's own CS0266 or CS1503 for this. MI0008 is for projects that turn the compiler extension off |
| MI0009 | Error | You're converting from a struct base, or to a struct. Structs are copies, so there's no object to go back to |
| MI0010 | Warning | The compiler extension doesn't support this version of the compiler, so the normal C# rules apply. Update the package |
| MI0011 | Info | The type has no parameterless constructor, because some bases need arguments. The message shows which constructor to call |
| MI0012 | Error | This member of an embedded base can't be overridden. The message says why, for example because it isn't virtual |
| MI0013 | Error | You override members of an abstract embedded base, but not all the abstract ones |
| MI0014 | Warning | You call a method that changes a struct, on a copy: `amphibian.Position.Move(1)`, where `Position` is a field of an embedded base. Call it on the field itself: `amphibian.AsBoat.Position.Move(1)` |
| MI0015 | Warning | You override a member of an embedded base, but pass in one that already exists, with `: this(boat)` or `: base(boat)`. Calls on that `Boat` don't run the override. Create it there, if you can: `: base(new Boat())` |
| MI0016 | Warning | Your real base class and an embedded base are both `IDisposable` (or `IAsyncDisposable`), and only the first is disposed. [Write a `Dispose`](#interfaces-of-a-base) that calls both |
| MI0017 | Warning | Two embedded bases have this interface, so your type doesn't inherit it. [Implement it yourself](#interfaces-of-a-base) |
| MI0018 | Info | Your type doesn't inherit this interface of an embedded base. The message says why |
| MI0019 | Warning | An embedded base is abstract and you don't override its abstract members, so it can't be created. Override the members that the message names, make your type `abstract`, or [pass an instance](#constructor-arguments). In a struct, only the last one works |
| MI0020 | Warning | This member has the signature of a virtual member of an embedded base, but not `override`, so it hides that one. Add `override`, or `new` if you mean to hide it |
| MI0021 | Warning | You override only one accessor of a property of an embedded base, so your type doesn't have the other. Add it, for example `set => base.Speed = value;` |
| MI0022 | Error | Only in Rider's editor: [restart Rider](#jetbrains-rider), and accept the plugin |
| MI0023 | Warning | The real base class and an embedded base have the same base class, so your type contains two of it, and members from there only use the first. Declare one of them, or use the second one, for example through `AsBoat`. If the first one is all you need, turn the warning off with `#pragma warning disable MI0023` |

### In the build

| ID | Severity | What it means, and what to do |
|---|---|---|
| MIW001 | Error | The build tool crashed. Please report it, with the full message |
| MIW002 | Error | The project has no reference to the `MultipleInheritance` runtime library |
| MIW003 | Error | The build tool wasn't found. Restore the package again |
| MIW004 | Warning | The weaver couldn't resolve a type, so it left that type test as it was |
| MIW005 | Warning | The assembly has a strong name, but wasn't signed again after weaving |
| MIW006 | Warning | The build tool doesn't know your C# version or can't read a file, so type tests may not be rewritten. Update the package |
| MIW007 | Error | The project targets a version older than .NET 11 |
| MIW008 | Error | You're building in Rider, and the [plugin](#jetbrains-rider) doesn't run yet. The message says what to do, usually to restart Rider |
| MIW009 | Error | Generic code does something with `T` that only works if `T` derives from its constraint, and the program uses it with a type that embeds it. The message names the code and the type. [Change that line](#limitations), or use the code with the base itself |
| MIW010 | Warning | `typeof(Harbor<>)` isn't the definition of a `Harbor<AmphibiousCar>`, which is made from a hidden copy of `Harbor` |
| MIW011 | Warning | Your type or member doesn't get an attribute of a base, and the message says why. If something depends on it, such as security or validation, add an attribute with the same effect yourself |

### Hidden on purpose

Some warnings of the compiler and the IDE are wrong for types with several bases. The package hides them, only where they're wrong. You'll see these IDs if you look for suppressed warnings.

| ID | Hides |
|---|---|
| MIS0001 | CS8509, "the switch isn't exhaustive", when one arm covers a base that the value always has |
| MIS0002 | CS0184, "never of this type", for tests such as `car is AmphibiousCar` |
| MIS0003 | CA1852, "this class can be sealed", on a class that's used as a base |
| MIS0004 | CS0282, about the order of fields in a partial struct, when the other fields are generated |
| MIS0005 | IDE0004, "redundant cast", on casts that MI0008 asks for |
| MIS0006 | IDE0072, "add missing cases" to a switch expression, in the same situation as MIS0001 |
| MIS0007 | IDE0010, the same for a switch statement |
| MIS0008 | CA2021, "incompatible types", on calls such as `cars.OfType<Boat>()`, when a type has both bases |

## The `[Inherits<T>]` attribute

You can also declare bases with an attribute:

```csharp
using MultipleInheritance;

[Inherits<Car>]
[Inherits<Boat>]
[Inherits<Engine>]
public partial class AmphibiousCar { }
```

This is ordinary C#, so it doesn't depend on the compiler extension. Use it if you've turned the extension off, or if you want your declarations to compile after an SDK update no matter what.

Bases in attributes are always embedded. In this example there's no real base class at all.

## One real base class

You can mix the two. Here `Car` is the real base class, and the others are embedded:

```csharp
using MultipleInheritance;

[Inherits<Boat>]
[Inherits<Engine>]
public partial class AmphibiousCar : Car { }
```

It means the same as `class AmphibiousCar : Car, Boat, Engine`.

## Contributing

[CONTRIBUTING.md](CONTRIBUTING.md) explains how the repository is organized, how to build and test it, and how to try your own build of the package in another solution.

## License

Licensed under the [Apache License 2.0](LICENSE.txt). The package includes third-party software under the MIT License; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
