using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MultipleInheritance.Examples;

// An object that is a car and a boat: it has the members of both, and works wherever one of them is expected.

internal static class VehiclesExample
{
    public static Task Run()
    {
        var amphibian = new AmphibiousCar { Name = "Otter", Seats = 2, Draft = 0.9, HorsePower = 180 };

        // The Boat inside raises the event, so it's the sender. A cast leads back to the whole object.
        amphibian.Docked += (sender, harbor) => Console.WriteLine($"{((AmphibiousCar)sender!).Name} docked in {harbor}");

        amphibian.Start();              // from Engine
        amphibian.Drive();              // from Car
        amphibian.Sail();               // from Boat
        amphibian.CrossRiver();         // from IAmphibious
        amphibian.Dock("Geneva");       // from Boat

        // Methods that know only one of the bases.
        Park(amphibian);
        Moor(amphibian);
        Moor(new Boat { Name = "Heron" });

        // The same method for a whole list.
        List<AmphibiousCar> fleet = [new() { Name = "Newt", Seats = 4 }, new() { Name = "Toad", Seats = 6 }];
        fleet.ForEach(Moor);

        // Type tests see every base.
        object[] vehicles = [amphibian, new Car { Name = "Van", Seats = 8 }, new Boat { Name = "Barge", Draft = 3 }];
        foreach (object vehicle in vehicles)
        {
            Console.WriteLine($"{((Vehicle)vehicle).Name}: {Route(vehicle)}");
        }

        // The engine is a struct. Members change it in place, and AsEngine is a reference to it.
        ref Engine engine = ref amphibian.AsEngine;
        engine.HorsePower += 20;
        Console.WriteLine($"After tuning: {amphibian.HorsePower} hp");
        return Task.CompletedTask;
    }

    private static void Park(Car car) => Console.WriteLine($"Parked: {car.Describe()}");

    private static void Moor(Boat boat)
    {
        Console.WriteLine($"Moored: {boat.Name}, in {boat.Draft} m of water");
        if (boat is AmphibiousCar { IsRunning: true } amphibian)    // from a base to the whole object
        {
            Console.WriteLine($"  Someone left the {amphibian.HorsePower} hp engine on");
        }

        if (boat as Car is { } car)                                 // from one base to another
        {
            Console.WriteLine($"  It has {car.Seats} seats for the road");
        }
    }

    private static string Route(object vehicle) => vehicle switch
    {
        Car and Boat { Draft: < 1 } => "road, river and lake",
        Car { Seats: > 5 } => "wide roads",
        Car => "road",
        Boat { Draft: > 2 } => "deep water",
        Boat => "river and lake",
        _ => "none",
    };
}

// Ordinary types. None of them knows about multiple inheritance.

public class Vehicle
{
    public string Name { get; set; } = "vehicle";

    public virtual string Describe() => Name;
}

public class Car : Vehicle
{
    public int Seats { get; set; } = 4;

    public void Drive() => Console.WriteLine($"Driving with {Seats} seats");

    public override string Describe() => $"{Name}, a car with {Seats} seats";
}

public class Boat : Vehicle
{
    public double Draft { get; set; } = 0.5;

    public event EventHandler<string>? Docked;

    public void Sail() => Console.WriteLine($"Sailing with a draft of {Draft} m");

    public void Dock(string harbor) => Docked?.Invoke(this, harbor);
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

/// <summary>
/// <c>Car</c> is the real base class, and <c>Boat</c> and <c>Engine</c> are embedded. Car and Boat both derive from
/// Vehicle, so there are two names inside. This type has a <c>Name</c> of its own that keeps them the same.
/// </summary>
public partial class AmphibiousCar : Car, Boat, Engine, IAmphibious
{
    public new string Name
    {
        get => base.Name;
        set => base.Name = AsBoat.Name = value;
    }

    public override string Describe() => $"{Name}, an amphibious car with {Seats} seats and {HorsePower} hp";

    public void CrossRiver()
    {
        Drive();
        Sail();
    }
}
