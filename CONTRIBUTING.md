# Contributing

Bug reports are welcome. For a bug, please add a small example that shows it, and say which version of the package, the SDK and the IDE you use.

**Before you start a pull request, please open an issue first**, so that we can agree on the change before you put work into it. A clear description may be all that's needed, and you may not have to write any code.

- [Build and test](#build-and-test)
- [Tests in the IDEs](#tests-in-the-ides)
- [Projects](#projects)
- [Where to start](#where-to-start)
- [Try the package in another solution](#try-the-package-in-another-solution)
- [The Rider plugin](#the-rider-plugin)
- [Releases](#releases)
- [Implementation notes](#implementation-notes)

## Build and test

You need the .NET 11 SDK.

```
dotnet build MultipleInheritance.slnx
dotnet test --project tests/MultipleInheritance.Tests
dotnet run --project samples/MultipleInheritance.Examples
dotnet run --project samples/MultipleInheritance.Examples -- Vehicles Job
```

The samples run all together, or only those you name.

The easiest way to add a test is to add a method to one of the classes in `tests/MultipleInheritance.Tests/Programs`. Its code is a small program that goes through the whole build and then runs:

```csharp
[Fact]
public Task InheritsBothBases() => Runs("""
    public partial class Tug : Car, Boat { }

    static class P
    {
        static void Main() => Chk.Eq(4, new Tug().Seats);
    }
    """);
```

`Runs` expects no errors or warnings, and that the checks in `Main` hold. `Compiles` is for code without a `Main`, and `Reports("MI0016", …)` for code that gives exactly those errors and warnings, each as often as you list it. The code can use the types in `Prelude.cs`, such as `Car` and `Boat`.

If embedded bases should simply behave like a real base class, add it to the `LikeInheritance` folder instead. The code of those tests runs twice, with `class X : object, Base` and with `class X : Base`, which is plain C#. Both must give the same errors, warnings and output, so you don't have to write down what's expected.

`tests/ShippingCompany` is a large program, a library and an app, that uses nearly all of C# together: every kind of member, class hierarchies up to twelve levels deep, constraints in every place, patterns, async code, `ref struct`s and so on. It prints a report. `ShippingCompanyTests` compiles the same code with embedded bases, with their order swapped and with real base classes, and each time the report must be the one in `Report.txt`. The tests in the IDEs open it too, and must find no errors. Types with several bases belong in the folder `Machines` of each project, because real base classes can't replace those. The tests look into the folders of a project, but not into folders in those. When you add to it, write the new report and check that the changes are what C# would print:

```
dotnet run --project tests/ShippingCompany/ShippingCompany.App -- tests/ShippingCompany/Report.txt
```

You can also see from the command line what the IDE sees. It compiles your code without the rewriter and the weaver, so turn those off. That also turns off the support for generic code, so turn it on again. The whole solution, tests included, must build this way without errors or warnings:

```
dotnet build MultipleInheritance.slnx --no-incremental -warnaserror -p:MultipleInheritanceRewrite=false -p:MultipleInheritanceWeave=false -p:MultipleInheritanceGenerics=true
```

Don't run what comes out of that build. Type tests can give wrong answers in it.

## Tests in the IDEs

Three more test projects start the real IDE, open a solution that uses a freshly packed package, and compare the errors it shows with the `//! error` marks in the sample projects. They also remove the package reference and add it again, and check that the errors follow. They need the IDE and about a minute each, so they aren't part of the default build. Run them before a release, and after an update of the IDE:

```
dotnet test --project tests/MultipleInheritance.VisualStudio.Tests
dotnet test --project tests/MultipleInheritance.VSCode.Tests
dotnet test --project tests/MultipleInheritance.RiderIde.Tests
```

- **Visual Studio** runs on a desktop that you don't see, next to any Visual Studio you have open. `EditorTests` checks what the package does while you type: completion, Go to Definition, and that new overrides and bases work before you save. `DebuggerTests` steps through a program and edits it while it runs. Each test class starts a Visual Studio of its own. The tests need Visual Studio 2026.
- **VS Code** runs on such a desktop too, with settings of its own and a copy of your C# extension. The tests need VS Code in its usual folder (or set `VSCODE_FOLDER`) and the C# extension, but not the C# Dev Kit. `Driver/driver.js` runs inside VS Code and does what the tests ask for.
- **Rider** runs there too, with settings, plugins and caches of its own, so yours don't change. The tests need Rider in its usual folder (or set `RIDER_HOME`) and a licence, such as JetBrains' free one for non-commercial use. They copy `%APPDATA%\JetBrains\Rider2026.3\rider.key`, which Rider writes when you activate it (or the file in `RIDER_LICENSE_FILE`), and delete the copy when they're done.

The tests in Visual Studio and VS Code also run on GitHub every week ([visual-studio.yml](.github/workflows/visual-studio.yml), [vscode.yml](.github/workflows/vscode.yml)). The Rider tests don't, because they'd need a licence there.

You can run them all at once, as **Run All Tests** in Visual Studio does. Each project builds the package in a folder of its own, and together they start no more than one IDE for each 8 GB of memory, and four at most.

## Projects

| Folder | What it is |
|---|---|
| `src/MultipleInheritance` | The runtime library (`net11.0`): the `[Inherits<T>]` attribute, and the helpers that the generated and rewritten code calls. |
| `src/MultipleInheritance.SourceGenerator` | The source generator, plus five analyzers and a suppressor (`netstandard2.0`, Roslyn 5.12). `TypeEmitter` does most of the work; it's split into one file for each part, such as `TypeEmitter.Overrides.cs` and `TypeEmitter.Operators.cs`. |
| `src/MultipleInheritance.CompilerExtension` | Extends the compiler's type rules, so that tests between a base and the type that inherits it compile as written (see [How it works](README.md#how-it-works)). Loaded like an analyzer (`netstandard2.0`). On by default. |
| `src/MultipleInheritance.CodeFixes` | IDE features: completion after `override` and `base.` for members of embedded bases, quick fixes (Ctrl+. / Alt+Enter) for generic code and for projects that turn the compiler extension off, and the compiler extension in the IDE's own process. A separate assembly, because these need parts of Roslyn that only IDEs have. |
| `src/MultipleInheritance.Weaver` | The build tool, with two steps: `rewrite` (Roslyn) and `weave` (Mono.Cecil). `build/MultipleInheritance.Weaver.targets` adds them to the build. |
| `src/MultipleInheritance.Rider` | The JetBrains Rider plugin: teaches Rider's own C# engine the compiler extension's rules (`net10.0`). Needs an installed Rider to build, so it isn't part of the default build. |
| `src/MultipleInheritance.Package` | Packs everything above into one NuGet package, `MultipleInheritance` (see [Try the package in another solution](#try-the-package-in-another-solution)). It has no code of its own. |
| `src/Shared` | What several of these projects need, such as the rules for which bases a type has, when two signatures are the same (`Signatures`), and the names in generated code (`SharedNames`). Compiled into each of them, so that they always agree. |
| `samples/MultipleInheritance.Examples` | Runnable examples, one in each file: `AmphibiousCar`, practical uses such as `TextConnection`, `Job<T>` and `Invoice`, and `AuditedList` from the README. The Rider and IDE tests compile them too. |
| `tests/MultipleInheritance.Tests` | xunit.v3 tests: run-time behaviour, generator diagnostics, what the IDE sees, rewriter output, the compiler extension (on and off), overrides of embedded bases, the quick fixes and completion lists, and the IDEs' own code-style rules. The `Programs` folder has more than 350 small programs that go through the whole build and run, and `LikeInheritance` more than 200 that must do the same with an embedded base as with a real one. `FrameworkSweepTests` inherits from the classes and structs of .NET itself. |
| `tests/MultipleInheritance.Rider.Tests` | Scripts that test the Rider plugin on Rider's own C# engine (JetBrains' InspectCode runs the same assemblies, here with the .NET settings that Rider uses), and what the package does in Rider's builds. |
| `tests/MultipleInheritance.VisualStudio.Tests` | xunit.v3 tests in the installed Visual Studio, through its automation interface (EnvDTE). See [Tests in the IDEs](#tests-in-the-ides). |
| `tests/MultipleInheritance.VSCode.Tests` | The same in the installed VS Code, through a small extension. |
| `tests/MultipleInheritance.RiderIde.Tests` | The same in the installed Rider with the plugin, through Rider's MCP server. Also what the completion lists show, and that Rider logs no errors. |
| `tests/ShippingCompany` | The large program described in [Build and test](#build-and-test). |
| `tests/Shared` | Code of all three: starts an IDE on a hidden desktop, and makes the solution from the sample projects in `MultipleInheritance.Rider.Tests`. |

## Where to start

| To change | Look at |
|---|---|
| Which members a type gets from its bases | `Builder.SelectMembers` in `TypeEmitter.Builder.cs`. It calls the steps in order, and each is in a `TypeEmitter` file of its own |
| What generated code looks like | `Builder.EmitBody` in `TypeEmitter.Emission.cs` |
| An error or warning of the generator | `Diagnostics.cs`. A new one also goes in `LiveDiagnosticsAnalyzer` (for VS Code), `AnalyzerReleases.Unshipped.md` and the README's table |
| How a type test is rewritten | `FileRewriter.Rewrite` in `SourceRewriter.File.cs` |
| What happens to the compiled assembly | `IlWeaver.Weave`, which calls the steps in order |
| What the compiler accepts | `Patches.cs` applies the patches. Each `Patches.*.cs` has those for one topic, with a list at the top. The rule itself is usually in `TypeRelations.cs`. Rider needs the same change (`EnginePatches.cs`) |

## Try the package in another solution

One package, `MultipleInheritance`, holds everything:

| In the package | What it is |
|---|---|
| `lib/net11.0/` | The runtime library |
| `analyzers/dotnet/cs/` | The source generator, compiler extension and IDE features |
| `tools/net11.0/` | The build tool (rewriter and weaver). It runs on .NET 11 or later |
| `build/`, `buildTransitive/` | Targets that run the build tool. Thanks to `buildTransitive`, a project that only references a library which uses the package gets the same type-test support |

Pack it into a folder, add that folder as a package source (you only need to do this once), and reference the package:

```
dotnet pack src/MultipleInheritance.Package -c Release -o C:\LocalNuGet -p:Version=0.2.0-test.1
dotnet nuget add source C:\LocalNuGet --name LocalNuGet
dotnet add package MultipleInheritance --version 0.2.0-test.1
```

Use a new version number each time you pack. NuGet caches packages by version, so it won't notice a changed package with the same number. If you do want to reuse a number, clear the cache with `dotnet nuget locals global-packages --clear`.

## The Rider plugin

The plugin is compiled against an installed Rider, so it isn't part of the normal build. You can test it without opening Rider: [InspectCode](https://www.nuget.org/packages/JetBrains.ReSharper.GlobalTools) of the same version uses the same C# engine.

```
dotnet build src/MultipleInheritance.Rider -c Release -t:BuildRiderPlugin -p:Version=0.2.0
dotnet tool install JetBrains.ReSharper.GlobalTools --version 2026.3.2 --tool-path artifacts/inspectcode
powershell -File tests/MultipleInheritance.Rider.Tests/Test-RiderPlugin.ps1 -ToolPath artifacts/inspectcode
powershell -File tests/MultipleInheritance.Rider.Tests/Test-RiderPackage.ps1
```

The first command writes `artifacts/rider/MultipleInheritance.Rider.0.2.0.zip`. To try it in Rider, use **Settings | Plugins | ⚙ | Install Plugin from Disk**. Or put it in a package, which adds it to Rider as a released package does:

```
dotnet pack src/MultipleInheritance.Package -c Release -o C:\LocalNuGet -p:Version=0.2.0 -p:RiderPlugin=C:\...\artifacts\rider\MultipleInheritance.Rider.0.2.0.zip
```

A package without `-p:RiderPlugin` works everywhere except in Rider.

The build tool adds the plugin when Rider loads a project ([RiderPlugin.cs](src/MultipleInheritance.Weaver/RiderPlugin.cs)). It does what Rider's own installer does, so Rider asks the user before it runs the plugin:

| In Rider's settings folder | |
|---|---|
| `plugins/MultipleInheritance-<version>` | The plugin. Each version has its own folder, because Rider has the files of the running one open. The new version deletes the old ones |
| `alien_plugins.txt` | The plugins that Rider asks about at its next start. Not for an update of a plugin that runs |
| `disabled_plugins.txt` | Only read: a plugin that the user disabled stays disabled |
| `options/pluginUpdateSources.xml` | Where each plugin comes from. Without it, Rider warns that it can't update the plugin |

The targets do this only for a project that references the package itself. NuGet gives them to everyone who uses a library built with the package, and those people didn't choose a plugin. A library can ask for it with the property `MultipleInheritanceAddRiderPlugin`, which the README describes.

The plugin repeats the rules of the compiler extension for Rider's engine. If you change one, change the other. If part of the engine isn't what the plugin expects, it patches nothing, and builds in Rider stop with MIW008.

The `Editor` folder has what Rider only needs while someone edits code, so InspectCode leaves it out: the completion lists, **Generate | Overriding members**, and `OutdatedErrors`, which has Rider analyze a solution again after a plugin update. Most of it uses Rider's own extension points instead of patches.

On Windows, the engine can only be patched if .NET ignores the machine code it ships with and compiles it when Rider starts. That has to include every assembly that builds on the patched ones. Otherwise .NET places some fields differently than the remaining machine code expects, and Rider reads wrong values or crashes. [AssembliesToCompile.txt](src/MultipleInheritance.Rider/Rider/org/janepa/multipleinheritance/AssembliesToCompile.txt) lists them. For a new version of Rider, run the tests in `MultipleInheritance.RiderIde.Tests`: one of them compares the list with the installed Rider.

## Releases

A tag such as `v1.0.0` publishes the package to NuGet ([release.yml](.github/workflows/release.yml)). The Rider plugin is in it, with the same version. It isn't on JetBrains Marketplace.

## Implementation notes

Start with [How it works](README.md#how-it-works) in the README. These are the details it leaves out.

### Source generator

- **Default values of bases.** A base without a parameterless constructor still gets a default if it has a constructor whose parameters all accept `null` (`new WeakReference(null)`), or a shared instance such as `Encoding.Default` or `TimeProvider.System`. A shared instance is never linked back to the object that holds it.
- **Shorter constructors.** If only some bases have a default, there's also a constructor that takes just the others. A type with `Boat` and `Uri` as embedded bases gets `new Link(uri)`, and info MI0011 says so.
- **Constructor arguments of the real base class.** If the real base class has no parameterless constructor and your type declares a constructor, the generator writes one for each constructor of the real base class, with the embedded bases first: `Camper(Boat boat, string model) : base(model)`.
- **Union members.** The union hands out the embedded base for a type test. For ancestors of the bases and for interfaces, it hands out the object itself, and the woven type check does the rest. A union also converts from each of its cases, which here is a downcast. The compiler extension removes that conversion, so that `flag ? amphibian : boat` and overloads work as with a real base class. Without the extension, MI0008 and MI0009 report it.
- **Overrides of embedded bases.** The generator embeds the base as a hidden subclass, whose overrides call your members. The subclass needs a reference to your object, so it's created on first use, or at the latest at the end of your constructor, and it isn't a parameter of the generated constructors. A base that needs arguments is one, but that constructor is `protected`: only another constructor can create the base (see below). If the constructor of the base already calls an override, the subclass registers itself as the base of your object first. Otherwise `base.Sail()` in that override would create another one, without end.
- **Overrides in derived classes.** The subclass also overrides the base's other virtual members, and their generated members in your type are virtual, so that a class derived from yours can override them. A virtual generated member calls the base's own implementation directly. If your type overrides nothing of a base, only objects of derived classes that do get the subclass. `InheritanceRuntime.OverridesBase` finds out with reflection, once per class. In all other objects, the base stays an ordinary `Boat`, so `GetType()` and an `Equals` that compares types work as usual. A copy that a base makes of itself isn't part of your object, so there these members do what the base does.
- **Abstract bases.** C# can only create a subclass of one. If your type overrides nothing of it and it has all its members, it's always created as that subclass (in a struct, an empty one). An abstract type doesn't have to override the abstract members: the generated part declares them again, as `public abstract`, and the subclass calls those (`LeaveAbstractMembersOpen`).
- **`init` accessors.** Only an object's own code may call one, so the subclass reaches the one of your type through an `[UnsafeAccessor]`, and so does `base.Speed = value` with the base's.
- **Creating the subclass.** It needs your object, but C# has no `this` in a field initializer or in `: this(new Boat("Anna"))`. The weaver fills it in: it passes the object to `__NewBase0`, and replaces that `new` with a call to `__NewBase0From`. `[EmbeddedBase]` on the parameters of generated constructors tells it where. A base that was created anywhere else stays what it is (MI0015).
- **Records as bases.** Only a record can derive from a record, so the subclass is one too. It leaves your object out of `Equals` and `GetHashCode`, and keeps the base's `ToString()`. A copy made with `with` isn't part of your object either.
- **Protected and static members.** They're repeated too, with the same accessibility. Where C# doesn't let your type reach a protected member of another class, the generated code goes through an `[UnsafeAccessor]`. If two bases have the same one, it's left out without MI0002: you never see those members from outside, so a warning would mostly be noise.
- **`base.` for other members.** The members that your type hides or overloads are in the generated interface too, so that `base.Sail()` finds the one of the base.
- **Overloads.** C# looks for overloads in the most derived class first: `Load(object)` of the `Boat` comes before `Load(int)` of its base class. In your type they're all next to each other, so the generated ones get an `[OverloadResolutionPriority]` that keeps this order (`RankOverloads`), after the ones you wrote yourself. An override can't have a priority. So if your type overrides two overloads that come from different classes, or overrides one and adds another, those are only compared by how well they match. Generated code that needs one exact overload uses an `[UnsafeAccessor]`. An accessor can't call a virtual method without its override, so for that the weaver writes the call.
- **Operators.** An operator of an embedded base is repeated for each combination of your type and the base, so that `x + x`, `x + base` and `base + x` all find it. `==` and `!=` are not: `x == base` compares objects, as with a real base class (see the source rewriter). An implicit conversion to `string` isn't either, because `switch (x)` would then switch on the text.
- **Interfaces.** The generated part lists the interfaces of the embedded bases (`SelectInterfaces`). Public forwarded members implement most of an interface. For what the base implements explicitly, or with another member than the public one, the generator writes explicit implementations. If the real base class has the interface too, it's only listed again if the type itself implements all of it. Left out are interfaces of two embedded bases (unless there's nothing to implement), text interfaces such as `IFormattable`, interfaces with static members about the base itself (`IParsable<DateTime>`), explicit implementations of structs that aren't `readonly`, and an interface that C# could confuse with another one (CS0695). Without telling the user, so are those that the type can't see. An interface that the user lists isn't checked: C# reports what's missing.
- **Public constructors.** `ConstructorAccess` knows the types that a framework creates, which need a single public constructor.
- **Copies.** A record's copy constructor first shares the bases, then `__CopyBases` gives the copy its own. A base is copied with `Clone()` if it's `ICloneable`, else member by member. Classes of .NET and classes with a finalizer are not: a member-by-member copy of a stream or a list would share its buffers. `InheritanceRuntime.CopyBase` decides. A struct has no copy constructor, so there the source rewriter helps with `with`. Nothing can help with `var b = a;`.
- **Events.** An event raised by an embedded `Boat` has the `Boat` as its `sender`, and in woven code, a cast finds the `AmphibiousCar`. But WPF looks up the bindings of a `PropertyChanged` by the object itself. So the events of interfaces in `System.ComponentModel` and `System.Collections.Specialized` go through an `EventRelay`: it adds one handler to the base, which calls the handlers of your object with the right `sender`. Other events don't, because a handler that was added to the object could then not be removed from its `Boat`.
- **JSON.** `InheritanceJsonConverter` gives System.Text.Json its own object converter, told which constructor to use: with the generated ones, it couldn't choose. That converter is internal to System.Text.Json. Without it, a converter based on the public API takes over, which can't do `[JsonDerivedType]` and references.
- **`foreach`.** `GetEnumerator` is a member like any other. With two embedded collections it's ambiguous, and `foreach` is error CS1579 until the type declares it: `public List<string>.Enumerator GetEnumerator() => AsList.GetEnumerator();`.
- **VS Code** doesn't show a generator's diagnostics while you type. In its language server only, an analyzer reports MI0001 to MI0007, MI0011 to MI0013, MI0016 to MI0021 and MI0023 as well. MI0014 and MI0015 always come from an analyzer.

### Source rewriter

When one object could pass two of the tested types, each test gets its own input:

- At the top level: `new TypeTestInput(x) switch { { Value: Boat {…} } => …, { Next.Value: Car } => … }`
- In property patterns: `{ Parked: { __TypeTests.Value: Boat {…} } or { __TypeTests.Next.Value: Car } }`
- In `and`: `amphibian is { __TypeTests.Value: Car c } and { __TypeTests.Next.Value: Engine e }`. Each part of an `and` tests the value that the part before it found. That value may not lead back to the object (a struct base is a copy), so each test gets the original.
- Across the arms of a `switch`: `{ Parked: Boat {…} } => …, { Parked: Car } => …`, also for tuples and lists. With the compiler extension, the compiler keeps these tests by itself, so the rewriter only does this without it (`RewriteMembers`).

It also rewrites `car is AmphibiousCar`, which the compiler would otherwise turn into `false`. What it writes is in parentheses, because in `$"{car is AmphibiousCar}"` the `:` of `global::` would start a format.

It also changes `amphibian == boat` to `InheritanceRuntime.IsSameObject(amphibian, boat)`, which compares the objects that the two belong to. Only operands of two different types that multiple inheritance relates are changed, so `(object)a == (object)b` still compares references. And for a struct that inherits from a class, `raft with { … }` becomes `InheritanceRuntime.CopyStruct(raft) with { … }`, or both would share the base.

The rewriter compiles the project under its real name and key, because `InternalsVisibleTo` of another project may name them. It runs with the environment variables of the compiler (`CscEnvironment`), because another package may extend the compiler through them, as ConstGenerics does.

The rewriter changes how code runs, never what compiles, so the build and the IDE report the same errors. The copies are in `obj/<config>/<tfm>/mi-rewrite/`, with an `.editorconfig` that has the settings of the original files. Warnings and breakpoints lead back to the original lines. After a rewritten type test, columns are too high until the next statement. If a type test uses a member that another source generator writes, the rewriter runs the project's other generators too.

### IL weaver

It replaces `isinst`, `castclass`, `unbox.any` and `unbox`. The links from embedded bases to their objects are in a weak table, which the weaver has filled in every constructor: right after the bases are created, so that the constructor's own code can use them, and again at the end, for bases that the constructor replaced. Debug symbols are updated too, and weaving an assembly twice changes nothing.

The runtime itself decides which `catch (T)` an exception belongs to. A filter is the only way to have a say in that, so each typed `catch` becomes `catch (object x) when (IsInst<T>(x))`, and the handler starts with a cast to `T`. `throw;` still throws the original object. .NET writes the stack trace only into the exception that was thrown, so the embedded one gets a copy when it's found.

Where the generator needs a base's own `Load(int)` but `base.Load(1)` would be another overload, it writes a method that throws, and the weaver replaces its body with the call (`CallExactBase`).

`InheritedAttributes` adds the attributes that .NET would find if the bases were real ones, since a lost `[Authorize]` would leave a page open. `AttributeRules` has the rules, which the generator uses too:

- Those of a base class go on the type, if they're inherited (`[AttributeUsage]`) and not .NET's own. One that lifts a restriction, such as `[AllowAnonymous]`, only goes on the generated methods of its base. If you add a rule, think of the other bases.
- Those of an overridden member go on the override. The hidden subclass shows which members those are.
- The generator repeats those of all other members. It can't write `[JsonConverter(typeof(Mask))]` if `Mask` is internal to another project, so it marks the member with `[RepeatAttributes]`, and the weaver adds the attribute.
- What can't be kept is warning MIW011, unless nothing outside its own project could look for it.

Calls to `Enumerable.OfType`, `Enumerable.Cast` and `MemberwiseClone` go to versions in `InheritanceRuntime` that know about embedded bases. The weaver also adds the call that copies the bases to a record's copy constructor.

Expression trees are data, which .NET compiles when the program runs. The weaver leaves them alone, because Entity Framework translates them to SQL. Instead, `Compile()` and `AsQueryable()` go to `InheritanceExpressions`, which changes the type tests in a copy of the tree just before it runs. So does `Expression.Convert`, which builds the casts of a tree: .NET knows no conversion for `(AmphibiousCar)boat`, so the cast goes through `object`. A tree that another library compiles isn't covered.

For generic code, it does three things (`GenericCopies` and `Conversions`):

- .NET checks `where T : Boat` at run time. So for `Repair<AmphibiousCar>(x)`, the weaver adds a copy, `Repair__Embedded<T>`, without that constraint. Where the original uses a `T` as a `Boat`, the copy has a cast. Only calls that need the copy go to it, and code that no such type uses isn't copied. A copy of a public method or type of a library is public, so that other projects can call it. These projects compile against the library's reference assembly, which doesn't have the copies, so nobody sees them in the IDE. Code that goes through the types of an assembly does find them, so they're marked `[CompilerGenerated]`. For NuGet, `_MultipleInheritancePackReferenceAssembly` puts that reference assembly into the library's package.
- Where a `List<AmphibiousCar>` is used as an `IEnumerable<Boat>`, it adds a cast. `InheritanceRuntime` answers it with a view of the list (`GenericView`).
- `amphibians.ForEach(Moor)` would give `Moor` the car where it expects a boat. So the weaver puts a method next to it, `<Moor>ForDelegate`, that takes the car and calls `Moor` with its boat, and the delegate gets that one. All uses share it, or `-= Moor` wouldn't find what `+= Moor` added.

### Compiler extension

Most of the patched checks decide that "a `T` can never be a `U`". They now answer "maybe, test it at run time" for:

- a type with several bases and each of its bases, in both directions;
- two bases of the same type (`car is Boat`). For a struct that inherits, only within one `and` pattern on the same boxed value: `o is Point { X: 4 } and Color { R: 255 }`;
- a struct base as the type tested for, when the value is a class: `boat is Engine e`. The other way round, `engine is Car` stays error CS8121, because a struct leads back to nothing;
- an interface of the type and one of its struct bases: `amphibian is Engine e and IAmphibious a`;
- a test after a struct base in an `and` pattern: `amphibian is Engine and Boat`;
- a class or struct after the first one in a base list.

Another one lets `==` compare two objects of such types (`amphibian == boat`), and two records with the same base.

As the types are unions, the compiler reads `amphibian is Boat` as a pattern. One patch has it use the ordinary operator in expression trees, which can't contain patterns, and for tests that can't succeed, so that `amphibian is string` is warning CS0184, as for any class.

Three more are for conversions: one for a cast that succeeds only at run time (`(RescueCar)boat`), and two for the first argument of an extension method (`amphibian.Moor()` for `Moor(this Boat boat)`). Another one takes a conversion away: the union would convert a `Boat` to an `AmphibiousCar` implicitly, so the compiler would pick the wrong overload, or the wrong type for `flag ? amphibian : boat`.

Five patches are for generic code. One finds the `T` of an embedded `Crate<int>`, one accepts a type for a `where T : Boat`, one converts a `List<AmphibiousCar>` to an `IEnumerable<Boat>`, and two accept the name of a method that takes or returns a base (`amphibians.ForEach(Moor)`). All but the first need the weaver, so they only work in projects with the symbol `MULTIPLE_INHERITANCE_GENERICS`, which the targets define, and for libraries with the assembly attribute that the targets add.

The compiler asks these questions for every type test, so `TypeRelations` has an index of the types with several bases. Don't loop over all of them for a question: a project with 600 such types took a minute to build that way.

Four more patches are for overrides of embedded bases. They accept the `override`, give an override of a generic method the constraints of the original, turn `base.WriteLine(…)` into a call to the embedded base, and show the original member (`TextWriter.WriteLine`) for hover, Go to Definition and Find References.

Patches work best in a fresh process. When .NET optimizes code that runs often, it copies small methods into the methods that call them, and there a patch no longer reaches them. Two builds of a large project were enough for that. So the targets give projects with the extension a compiler server of their own (`SharedCompilationId`), where the extension is loaded from the start. `dotnet build-server shutdown` doesn't stop that server. It ends by itself after ten minutes without work.

It's all or nothing: if anything it needs is missing from the compiler, nothing is patched, and warning MI0010 names what's missing. An error inside a patch also falls back to the normal rules. The tests fail if there was one (`SwallowedException`). Projects that turn the extension off get the normal rules even when they share a compiler server or an IDE with projects that use it.

Harmony is embedded in two builds, one for .NET 8 and later and one for Visual Studio's own .NET Framework process. It's a release candidate (3.0.0-rc.10), the first version that supports .NET 11.

### IDE features

Visual Studio runs generators and analyzers in a separate process, but hover, Go to Definition and completion run in its own. So `MultipleInheritance.CodeFixes` applies the compiler extension there too, as soon as the IDE first checks for refactorings or shows a completion list. Until then, hovering `base.WriteLine` in a freshly opened project may show nothing.

With Visual Studio's default setting for source generators ("Balanced"), generators run again only when you save or build. Until then, a new override of an embedded base would show CS0115, and the members of a new base wouldn't exist. To avoid that, the IDE components ask Visual Studio to run the generators again when a type's base list or overrides change. This uses an internal Roslyn method. In a version without it, the error goes away when you save.

These features are tested through Roslyn's own services, also on .NET Framework and with the "Balanced" setting.
