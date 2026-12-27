using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>These run against IL woven by MultipleInheritance.Weaver.</summary>
public class RuntimeTests
{
    [Fact]
    public void IsOperator_SeesEveryBase()
    {
        object value = new Showjumper();

        Assert.True(value is Horse);
        Assert.True(value is Bird);
        Assert.True(value is Point);
        Assert.True(value is Animal);
        Assert.True(value is IComparable<Horse>);
        Assert.True(value is int or Horse);
        Assert.False(value is string);
        Assert.False(value is Unrelated);
        Assert.False(value is int);
    }

    [Fact]
    public void IsOperator_SeesIntBase()
    {
        object value = new Score(42, "answer");

        Assert.True(value is int);
        Assert.True(value is int and > 40);
        Assert.True(value is IComparable<int>);
        Assert.True(value is Tag { Label: "answer" });
        Assert.True(value is int i && i == 42);
    }

    [Fact]
    public void DeclarationPatterns_ReturnTheEmbeddedBases()
    {
        var showjumper = new Showjumper { Name = "Silver", Speed = 99, X = 5 };
        object value = showjumper;

        Horse horse = Expect<Horse>(value);
        Assert.Same(showjumper.AsHorse, horse);
        Assert.Equal(99, horse.Speed);

        Point point = Expect<Point>(value);
        Assert.Equal(5, point.X);

        // Diamond: Animal is reachable through Horse and Bird; the first declared base wins.
        Animal animal = Expect<Animal>(value);
        Assert.Same(showjumper.AsHorse, animal);
    }

    [Fact]
    public void Casts_UseTheEmbeddedBases()
    {
        var showjumper = new Showjumper();
        object value = showjumper;

        Assert.Same(showjumper.AsBird, (Bird)value);
        Assert.Same(showjumper.AsBird, value as Bird);
        Assert.Null(value as Unrelated);

        showjumper.Offset(1, 2);
        Point copy = (Point)value;
        Assert.Equal(1, copy.X);
        Assert.Equal(2, copy.Y);
        Assert.Equal(1, ((Point)value).X); // unbox + ldfld path
    }

    [Fact]
    public void Casts_ToUnrelatedTypes_StillThrow()
    {
        object value = new Showjumper();
        object? nothing = null;

        Assert.Throws<InvalidCastException>(() => (Unrelated)value);
        Assert.Throws<InvalidCastException>(() => (DateTime)value);
        Assert.Throws<NullReferenceException>(() => (int)nothing!);
        Assert.Null((Horse?)nothing);
        Assert.False(nothing is Horse);
    }

    [Fact]
    public void SwitchPatterns_SeeTheBases()
    {
        static string Classify(object value) => value switch
        {
            int n and > 100 => "big " + n,
            Bird b => "bird " + b.Wings,
            Point { X: 3 } => "point at three",
            int n => "number " + n,
            _ => "other",
        };

        Assert.Equal("bird 2", Classify(new Showjumper()));
        Assert.Equal("big 500", Classify(new Score(500, "")));
        Assert.Equal("number 7", Classify(new Score(7, "")));
        Assert.Equal("point at three", Classify(new TaggedPoint { X = 3 }));
        Assert.Equal("other", Classify("text"));
    }

    [Fact]
    public void GenericCode_SeesTheBases()
    {
        static bool IsA<T>(object value) => value is T;
        static T CastTo<T>(object value) => (T)value;

        Assert.True(IsA<Horse>(new Showjumper()));
        Assert.True(IsA<Point>(new Showjumper()));
        Assert.Equal(42, CastTo<int>(new Score(42, "")));
        Assert.Equal(42, CastTo<int?>(new Score(42, "")));
    }

    [Fact]
    public void BasesOfBases_AreFoundRecursively()
    {
        object value = new ArmoredShowjumper();

        Assert.True(value is Showjumper);
        Assert.True(value is Horse);
        Assert.True(value is Point);
        Assert.True(value is Tag);
    }

    [Fact]
    public void ForwardedMembers_ReadAndWriteTheBases()
    {
        var showjumper = new Showjumper { Speed = 50, Wings = 4 };
        showjumper.Offset(2, 3);
        showjumper.Y += 10;

        Assert.Equal(50, showjumper.AsHorse.Speed);
        Assert.Equal(4, showjumper.AsBird.Wings);
        Assert.Equal(2, showjumper.AsPoint.X);
        Assert.Equal(13, showjumper.AsPoint.Y);
        Assert.Equal("la x2", showjumper.Sing(repeats: [1, 2]));
    }

    [Fact]
    public void StructTargets_BoxAndForward()
    {
        var tagged = new TaggedPoint { X = 1, Label = "a" };
        tagged.Offset(1, 1);
        object boxed = tagged;

        Assert.Equal(2, tagged.X);
        Assert.True(boxed is Point { X: 2 });
        Assert.True(boxed is Tag { Label: "a" });
    }

    [Fact]
    public void ImplicitConversions_ReturnTheBases()
    {
        var showjumper = new Showjumper();
        Horse horse = showjumper;
        int score = new Score(9, "");
        Showjumper? none = null;
        Horse? noHorse = none;

        Assert.Same(showjumper.AsHorse, horse);
        Assert.Equal(9, score);
        Assert.Null(noHorse);
    }

    [Fact]
    public void StaticallyTypedReceiver_IsAsAndCasts()
    {
        var showjumper = new Showjumper { Name = "Silver", Speed = 99 };
        var score = new Score(42, "answer");

        Assert.True(showjumper is Horse);
        Assert.True(showjumper is Point or Bird);
        Assert.True(score is int or Tag);
        Assert.True(score is int and > 40);
        Assert.True(showjumper is Bird { Wings: 2 } && showjumper is Horse { Speed: 99 });
        Bird bird = showjumper;
        Assert.Same(showjumper.AsBird, bird);
        Assert.Same(showjumper.AsHorse, (Animal)showjumper); // diamond: first base wins
        Assert.Equal(42, score is int value ? value : -1);
    }

    [Fact]
    public void StaticallyTypedReceiver_SwitchStatementAndExpression()
    {
        var showjumper = new Showjumper { Wings = 6 };

        string expression = showjumper switch
        {
            Horse { Speed: > 1000 } => "fast horse",
            Bird { Wings: var wings } => $"bird with {wings} wings",
            _ => "other",
        };

        string statement;
        switch (showjumper)
        {
            case Point { X: > 0 }:
                statement = "moved";
                break;
            case Horse h when h.Speed < 0:
                statement = "backwards";
                break;
            case Bird:
                statement = "bird";
                break;
            default:
                statement = "other";
                break;
        }

        Assert.Equal("bird with 6 wings", expression);
        Assert.Equal("bird", statement);
    }

    [Fact]
    public void LaterTypeTests_AreNotPrunedAfterAnEarlierOneMatched()
    {
        // Without the rewriter the compiler drops the Bird test once Horse matched,
        // because a single object normally cannot be both.
        object value = new Showjumper();

        string result = value switch
        {
            Horse { Speed: > 1000 } => "fast horse",
            Bird => "bird",
            _ => "other",
        };

        Assert.Equal("bird", result);
        Assert.True(value is Horse { Speed: > 1000 } or Bird);
    }

    [Fact]
    public void StaticallyTypedReceiver_SeesBasesOfBases()
    {
        var armored = new ArmoredShowjumper();
        armored.AsShowjumper.Speed = 7;

        Assert.True(armored is Horse { Speed: 7 });
        Assert.True(armored is Point and { X: 0 });
        Assert.True(armored is Tag);
        Assert.True(armored is Animal);

        Horse horse = armored;
        Animal animal = armored;
        Assert.Same(armored.AsShowjumper.AsHorse, horse);
        Assert.Same(armored.AsShowjumper.AsHorse, animal);
    }

    [Fact]
    public void StructTarget_PatternsOnTheStructItself()
    {
        var tagged = new TaggedPoint { X = 4, Label = "t" };

        Assert.True(tagged is Point { X: 4 } && tagged is not Tag { Label: "x" });
        Assert.True(tagged is Tag { Label: "t" } or Point);
        Assert.Equal("t", tagged switch { Point { X: > 10 } => "far", Tag t => t.Label });
    }

    [Fact]
    public void SwitchWithAnArmForABase_MatchesEveryInstance()
    {
        static string Describe(Showjumper showjumper) => showjumper switch
        {
            Horse { Speed: > 100 } => "fast",
            Point { X: < 0 } => "left",
            Bird b => $"{b.Wings} wings",
        };

        Assert.Equal("2 wings", Describe(new Showjumper()));
        Assert.Equal("fast", Describe(new Showjumper { Speed = 500 }));
    }

    [Fact]
    public void PropertySubpatterns_SeeEveryBase()
    {
        var stable = new Stable(new Showjumper { Speed = 3 }, new Score(5, "five"));

        Assert.True(stable is { Resident: Horse { Speed: > 100 } or Bird });
        Assert.True(stable is { Boxed: int and > 100 or Tag { Label: "five" } });
        Assert.False(stable is { Resident: Horse { Speed: > 100 } or Point { X: 5 } });
    }

    [Fact]
    public void Downcasts_FindTheObjectThatEmbedsTheBase()
    {
        var showjumper = new Showjumper();
        Horse horse = showjumper;

        Assert.Same(showjumper, (Showjumper)horse);
        Assert.True(horse is Showjumper);
        object boxed = horse;
        Assert.True(boxed is Showjumper { Wings: 2 });
        Assert.Same(showjumper, boxed as Showjumper);
    }

    [Fact]
    public void CrossCasts_GoThroughTheObjectThatEmbedsTheBase()
    {
        var showjumper = new Showjumper();
        object horse = showjumper.AsHorse;

        Assert.Same(showjumper.AsBird, Expect<Bird>(horse));
        Assert.Equal(0, ((Point)horse).X);
    }

    [Fact]
    public void Downcasts_WorkThroughBasesOfBases()
    {
        var armored = new ArmoredShowjumper();
        Horse horse = armored;

        Assert.Same(armored, (ArmoredShowjumper)horse);
        Assert.Same(armored.AsShowjumper, (Showjumper)horse);
        Assert.True(horse is ArmoredShowjumper);
    }

    [Fact]
    public void Downcasts_WorkForHandWrittenConstructors()
    {
        var falcon = new Falcon(4);
        Bird bird = falcon;

        Assert.Same(falcon, (Falcon)bird);
    }

    [Fact]
    public void Downcasts_OfStandaloneBases_FailLikeReferenceDowncasts()
    {
        Horse standalone = new();
        Horse? nothing = null;

        Assert.Throws<InvalidCastException>(() => (Showjumper)standalone);
        Assert.False(standalone is Showjumper);
        Assert.Null((Showjumper?)nothing);
    }

    private static T Expect<T>(object value) =>
        value is T typed ? typed : throw new Xunit.Sdk.XunitException($"{value.GetType().Name} is not a {typeof(T).Name}");

    [Fact]
    public void InjectionConstructor_RejectsNullClassBases()
    {
        Assert.Throws<ArgumentNullException>(() => new Showjumper(null!, new Bird(), default));
    }

    [Fact]
    public void SharedDefaults_AreUsed_AndNeverLinkedBackToAnOwner()
    {
        var clock = new ClockBird { Wings = 3 };
        Assert.Same(Encoding.Default, clock.AsEncoding);
        Assert.Same(TimeProvider.System, clock.AsTimeProvider);

        // Default and System are shared by everything, so they never turn into this ClockBird.
        Assert.False((object)Encoding.Default is ClockBird);
        Assert.False((object)TimeProvider.System is ClockBird);
        Assert.True((object)clock.AsBird is ClockBird { Wings: 3 });
    }

    [Fact]
    public void BaseWithoutDefault_IsPassedToTheShorterConstructor()
    {
        var uri = new Uri("https://example.com/home");
        var pigeon = new HomingPigeon(uri) { Wings = 4 };

        Assert.Same(uri, pigeon.AsUri);
        Assert.Equal("example.com", pigeon.Host);
        Assert.True((object)uri is HomingPigeon { Wings: 4 });
        Assert.Throws<ArgumentNullException>(() => new HomingPigeon((Uri)null!));
    }

    [Fact]
    public void AndPatterns_ContinueAfterAStructBase()
    {
        var lyrebird = new Lyrebird(new Bird { Wings = 5 }, new DateTime(2020, 1, 4), new Point { X = 7 });
        object boxed = lyrebird;

        Assert.True(boxed is Bird b and DateTime d and Point { X: 7 } p && b.Wings == 5 && d.Day == 4 && p.X == 7);
        Assert.True(lyrebird is Point { X: 7 } and DateTime { Day: 4 } and Bird { Wings: 5 });
        Assert.True(lyrebird is DateTime and not Point { X: 8 });
        Assert.False(lyrebird is Point { X: 8 } and DateTime);
        Assert.Equal(1, boxed switch { DateTime and Point { X: > 0 } => 1, _ => 0 });
    }

    [Fact]
    public void CollectionBase_WorksWithForeach()
    {
        var songbird = new Songbird { Wings = 2 };
        songbird.Add("dawn chorus");
        songbird.Add("evensong");

        var sung = new System.Collections.Generic.List<string>();
        foreach (string song in songbird)
        {
            sung.Add(song);
        }

        Assert.Equal(["dawn chorus", "evensong"], sung);
        Assert.Equal(2, songbird.Count);
        Assert.Equal("evensong", songbird[1]);
        Assert.True((object)songbird is System.Collections.Generic.List<string> { Count: 2 });
    }

    [Fact]
    public void BaseListSyntax_WorksLikeInherits()
    {
        var seahorse = new Seahorse { Speed = 6, Wings = 2, X = 9 };
        Horse horse = seahorse;
        Bird bird = seahorse;
        object boxed = seahorse;

        Assert.True(horse is Seahorse { Wings: 2 } found && ReferenceEquals(found, seahorse));
        Assert.True((object)bird is Horse { Speed: 6 } && bird is Seahorse);
        Assert.Same(seahorse, (Seahorse)bird);
        Assert.True(boxed is Bird { Wings: 2 } b and Point { X: 9 } p && b.Wings + p.X == 11);
        Assert.Equal(9, ((Point)seahorse).X);
        Assert.Equal(2, boxed switch { Point { X: 0 } => 0, Bird => 2, _ => 1 });

        // The real base class and an embedded one in one pattern.
        Assert.True(seahorse is Horse { Speed: 6 } h and Bird { Wings: 2 } and Point { X: 9 } && h.Speed == 6);
        Assert.True(horse is Bird { Wings: 2 } && seahorse is Bird and Horse);
        Assert.False(new Horse() is Bird);

        // Its interface, next to a struct base: 'and' tests the Seahorse again, not the Point copy.
        Assert.True(seahorse is Horse and Point { X: 9 } point and ISwimmer s && point.X == 9 && ReferenceEquals(s, seahorse));
        Assert.True(boxed is Point and ISwimmer);
        ISwimmer swimmer = seahorse;
        Assert.True(swimmer is Point { X: 9 } && swimmer is Bird { Wings: 2 });
        Assert.Equal(9, swimmer switch { Point { X: var x } => x, _ => 0 });
        Assert.False((object)new Point { X = 9 } is ISwimmer);

        // The generator declares the embedded bases with [Inherits<T>], so other assemblies see them.
        Type[] declared = [.. typeof(Seahorse).GetCustomAttributes(inherit: false)
            .Select(a => a.GetType())
            .Where(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(InheritsAttribute<>))
            .Select(t => t.GetGenericArguments()[0])
            .OrderBy(t => t.Name)];
        Assert.Equal([typeof(Bird), typeof(Point)], declared);
        Assert.Equal(typeof(Horse), typeof(Seahorse).BaseType);
    }

    [Theory]
    [InlineData(typeof(Seahorse))]
    [InlineData(typeof(Mooring))]
    public void UnionPlumbing_IsHiddenFromTheDebugger(Type type)
    {
        System.Reflection.PropertyInfo[] plumbing = [.. type
            .GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Where(p => p.Name.EndsWith(".Value", StringComparison.Ordinal) || p.Name.EndsWith(".HasValue", StringComparison.Ordinal))];

        Assert.Equal(3, plumbing.Length); // IUnion.Value, IUnionMembers.Value, IUnionMembers.HasValue
        Assert.All(plumbing, p => Assert.Equal(
            System.Diagnostics.DebuggerBrowsableState.Never,
            Assert.Single(p.GetCustomAttributes(typeof(System.Diagnostics.DebuggerBrowsableAttribute), false).Cast<System.Diagnostics.DebuggerBrowsableAttribute>()).State));
    }

    [Fact]
    public void BaseListSyntax_WorksOnStructs()
    {
        var mooring = new Mooring(new Point { X = 4 }, new Bird { Wings = 3 }, new Tag { Label = "pier" });
        object boxed = mooring;

        Assert.True(boxed is Point { X: 4 } and Bird { Wings: 3 } and Tag { Label: "pier" });
        Assert.Equal(4, mooring.X);
        Assert.Equal("pier", mooring.Label);
    }

    [Fact]
    public void BasesOfStructBases_AreFound()
    {
        var diver = new Diver(new Depth(30), new TaggedPoint(new Point { X = 2 }, new Tag { Label = "reef" }));
        object boxed = diver;

        Assert.True(diver is int depth && depth == 30);
        Assert.True(boxed is Depth and int and 30 and Point { X: 2 } and Tag { Label: "reef" });
        Assert.Equal(30, diver switch { int d => d, _ => 0 });
        Assert.False(boxed is long);
    }

    [Fact]
    public void MembersOfBasesOfBases_AreForwarded()
    {
        // Through struct bases: int's members via Depth, Point's and Tag's via TaggedPoint, mutated in place.
        var diver = new Diver(new Depth(30), new TaggedPoint(new Point { X = 2 }, new Tag { Label = "reef" }));
        Span<char> buffer = stackalloc char[8];
        Assert.True(diver.TryFormat(buffer, out int written));
        Assert.Equal("30", buffer[..written].ToString());
        Assert.Equal(1, diver.CompareTo(29));
        diver.Offset(1, 5);
        diver.Label = "wreck";
        Assert.Equal((3, 5, "wreck"), (diver.X, diver.Y, diver.AsTaggedPoint.Label));

        // Through a class base: Horse's and Bird's members via Showjumper.
        var armored = new ArmoredShowjumper();
        armored.Speed = 7;
        armored.Wings = 6;
        Assert.Equal((7, 6), (armored.AsShowjumper.Speed, armored.AsShowjumper.AsBird.Wings));
        Assert.Equal("la x0", armored.Sing());
    }

    [Fact]
    public void ARealBaseClassThatInheritsToo_KeepsItsBasesFindable()
    {
        var seahorse = new SaddledSeahorse { Wings = 4, X = 2, Size = 9 };
        object boxed = seahorse;
        Saddle saddle = seahorse;

        Assert.True(boxed is Bird { Wings: 4 } and Point { X: 2 } and Saddle { Size: 9 });
        Assert.True(saddle is Bird { Wings: 4 });   // from the embedded Saddle to a base of the real base class
        Assert.Same(seahorse, saddle as Seahorse);
        Assert.Equal("point", boxed switch { Point { X: 2 } => "point", _ => "other" });
    }

    [Fact]
    public void OverridesOfAnEmbeddedBase_ApplyToIt_AndItStillFindsItsObject()
    {
        var courier = new Courier();
        Journal journal = courier;
        journal.Record("left");          // virtual call on the embedded Journal: the override
        courier.Record("right");

        Assert.Equal(["LEFT", "RIGHT"], courier.Entries);
        Assert.Same(courier, (Courier)journal);
        Assert.True(journal is Courier { Wings: 2 });
        Assert.True(journal is Bird);
    }

    [Fact]
    public void GenericTypes_CorrelateWithTheirInterfaces()
    {
        var flock = new Flock<int>(new Tag { Label = "birds" }) { 1, 2 };
        object boxed = flock;

        Assert.True(boxed is Tag { Label: "birds" } and System.Collections.Generic.ICollection<int> { Count: 2 });
        Assert.Equal("birds", flock.Label);
    }

    [Fact]
    public void RealBaseClass_WorksNextToEmbeddedBases()
    {
        var stallion = new Stallion { Speed = 7, Wings = 4, X = 3 };
        Horse horse = stallion;

        // Plain C# for the real base: no workaround needed.
        Assert.True(horse is Stallion { Wings: 4 } found && ReferenceEquals(found, stallion));
        Assert.Same(stallion, horse as Stallion);
        Assert.Equal("stallion", horse switch { Stallion => "stallion", _ => "horse" });

        // The embedded bases work as before.
        Assert.True(stallion is Bird { Wings: 4 } && stallion is not Point { X: 0 });
        Bird bird = stallion;
        Assert.Same(stallion, (Stallion)bird);
        Assert.True((object)bird is Horse { Speed: 7 });
        Assert.Equal(3, ((Point)stallion).X);
    }

    [Fact]
    public void QuickFixForms_WorkAtRunTime()
    {
        var showjumper = new Showjumper { Name = "Sky" };
        Horse horse = showjumper;
        Horse plain = new();

        Assert.True(horse is object and Showjumper { Wings: 2 });
        Assert.False(plain is object and Showjumper);
        Assert.True(showjumper is Horse && showjumper is Bird);
        Assert.Same(showjumper, (object)horse as Showjumper);
        Assert.Equal("showjumper", horse switch { object and Showjumper => "showjumper", _ => "horse" });
    }

    [Fact]
    public void FormsThatNeedRealInheritance_WorkAsWritten()
    {
        // Compiled with the compiler extension (on by default), then woven.
        var showjumper = new Showjumper { Name = "Sky" };
        Horse horse = showjumper;
        Bird bird = showjumper;
        Horse plain = new();

        Assert.True(horse is Showjumper { Wings: 2 } found && ReferenceEquals(found, showjumper));
        Assert.Same(showjumper, horse as Showjumper);
        Assert.Null(plain as Showjumper);
        Assert.False(plain is Showjumper);
        Assert.Same(showjumper.AsBird, showjumper as Bird);
        Assert.True(showjumper is Horse { Speed: 10 } and Bird { Wings: 2 });
        Assert.True(horse is Bird);
        Assert.False(plain is Bird);
        Assert.Equal("showjumper", horse switch { Showjumper => "showjumper", _ => "horse" });
        Assert.Equal("horse", plain switch { Showjumper => "showjumper", _ => "horse" });

        // Struct bases as the target: a copy of the Point inside the Showjumper the horse belongs to.
        showjumper.AsPoint.X = 5;
        Assert.True(horse is Point { X: 5 });
        Assert.True(showjumper is Horse and Bird and Point { X: 5 } point && point.X == 5);
        Assert.Equal(5, (bird as Point?)?.X);
        Assert.False(plain is Point);
        Assert.Null(plain as Point?);

        switch (bird)
        {
            case Showjumper { Name: "Sky" } sky:
                Assert.Same(showjumper, sky);
                break;
            default:
                Assert.Fail("the bird is part of a Showjumper");
                break;
        }
    }

    [Fact]
    public void CopyingARecord_CopiesItsBases()
    {
        var first = new Voyage("Ohrid") { Draft = 1 };
        Voyage second = first with { Destination = "Prespa" };
        second.Draft = 2;

        Assert.Equal(1, first.Draft);
        Assert.Equal(2, second.Draft);
        Assert.Same(first, (Voyage)first.AsBoat);
        Assert.Same(second, (Voyage)second.AsBoat);
    }

    [Fact]
    public void ProtectedMembers_OfAnEmbeddedBase_CanBeUsed()
    {
        Assert.True(new Amphibian().CanSwim);
        Assert.False(new Amphibian { Draft = 3 }.CanSwim);
    }

    [Fact]
    public void StaticMembersAndConstants_AreInherited()
    {
        const double max = Amphibian.MaxDraft;

        Assert.Equal(2.5, max);
        Assert.Equal(1.5, Amphibian.Create().Draft);
    }

    [Fact]
    public void BaseCalls_ReachMembersThatAreNotVirtual() => Assert.Equal("wheels up, sailing", new Amphibian().Sail());

    [Fact]
    public void ExtensionMethods_OfAnEmbeddedBase_CanBeCalled() => Assert.Equal("moored in 2 m", new Amphibian { Draft = 2 }.Moor());

    [Fact]
    public void OfTypeAndCast_FindEmbeddedBases()
    {
        var amphibian = new Amphibian();
        object[] things = [amphibian, new Horse(), "text"];

        Assert.Same(amphibian.AsBoat, Assert.Single(things.OfType<Boat>()));
        Assert.Same(amphibian.AsBoat, Assert.Single(things.Take(1).Cast<Boat>()));
        Assert.Throws<InvalidCastException>(() => things.Cast<Boat>().Count());
    }

    [Fact]
    public void Downcasts_ReachDerivedTypesInOneStep()
    {
        var rescue = new RescueAmphibian();
        Boat boat = rescue;
        Boat other = new Amphibian();

        Assert.Same(rescue, (RescueAmphibian)boat);
        Assert.Throws<InvalidCastException>(() => (RescueAmphibian)other);
    }

    [Fact]
    public void IndexersThatReturnByReference_CanBeOverridden()
    {
        var counting = new CountingRow();
        Row row = counting;
        row[1] = 7;

        Assert.Equal(7, counting[1]);
        Assert.Equal(2, counting.Uses);
    }

    [Fact]
    public void JsonDerivedTypes_CanHaveSeveralBases()
    {
        Vessel ferry = new Ferry { Seats = 2, Draft = 3 };

        string json = JsonSerializer.Serialize(ferry);

        Assert.Equal("""{"$type":"ferry","Draft":3,"Seats":2}""", json);
        Assert.True(JsonSerializer.Deserialize<Vessel>(json) is Ferry { Seats: 2, Draft: 3 });
    }

    [Fact]
    public void Operators_OfAnEmbeddedBase_CanBeUsed()
    {
        var detour = new Detour { Km = 3 };

        Assert.Equal(6, (detour + detour).Km);
        Assert.Equal(5, (detour + new Distance { Km = 2 }).Km);
        Assert.Equal(5, (new Distance { Km = 2 } + detour).Km);
        Assert.Equal(7.5, (detour * 2.5).Km);
        Assert.True(detour < new Detour { Km = 4 });
        Assert.Equal(9.0, Math.Pow(detour, 2));
    }

    [Fact]
    public void ListedInterfaces_CanBeImplementedByAnEmbeddedList()
    {
        var expedition = new Expedition { new Horse { Speed = 4 }, new Horse { Speed = 6 } };

        Assert.Equal(2, expedition.Count);
        Assert.Equal(10, expedition.Sum(horse => horse.Speed));
        Assert.Equal([4, 6], from horse in expedition orderby horse.Speed select horse.Speed);
    }

    [Fact]
    public void ConstructorBodies_FindTheObjectBehindItsBases() => Assert.True(new Expedition().SawItself);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExpressionsWithAnObjectAndItsBase_HaveTheTypeOfTheBase(bool first)
    {
        var amphibian = new Amphibian { Draft = 1 };
        var boat = new Boat { Draft = 2 };

        var chosen = first ? amphibian : boat;
        var switched = first switch { true => boat, false => amphibian };
        var both = new[] { amphibian, boat };
        Amphibian? none = null;

        Assert.Same(first ? amphibian.AsBoat : boat, chosen);
        Assert.Same(first ? boat : amphibian.AsBoat, switched);
        Assert.Equal([1, 2], both.Select(b => b.Draft));
        Assert.Same(boat, none ?? boat);
    }

    [Fact]
    public void AnOverloadForTheObject_DoesNotTakeItsBase()
    {
        Boat boat = new Amphibian();

        Assert.Equal("object", Overloads.Take(boat));
        Assert.Equal("amphibian", Overloads.Take((Amphibian)boat));
    }

    private static class Overloads
    {
        public static string Take(object value) => "object";

        public static string Take(Amphibian value) => "amphibian";
    }
}
