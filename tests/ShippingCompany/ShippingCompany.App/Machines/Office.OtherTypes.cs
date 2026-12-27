using System;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Office
{
    private static void UseOtherTypes(Report report)
    {
        var reading = new Reading { Power = 2, Hours = 3, Level = 4 };
        reading.Run(2);
        reading.Fill(1);
        Reading copy = reading;
        copy.AsGauge.Level = 50;
        Engine engine = reading;
        report.Add($"{reading.Total} {copy.Total} {engine.Hours} {reading is Gauge { Level: 5 }}");
        var fuel = new FuelGauge { Fuel = "diesel" };
        fuel.Fill(30);
        report.Add(fuel.Show());

        var label = new Label { Subject = "fragile", Color = "blue", Size = 2 };
        Label other = label with { Color = "green" };
        report.Add($"{label.Head} {label.Color} {other.Color} {label == other} {label == other with { Color = "blue" }} {((Tint)other).Color}");

        try
        {
            throw new LostException("cargo");
        }
        catch (RegistryException e) when (e.Items < 0)
        {
            report.Add($"{e.Message} {e is LostException}");
        }

        try
        {
            Lose();
        }
        catch (Exception e) when (e is RegistryException { Items: -1 } and LostException)
        {
            report.Add($"caught {((RegistryException)e).Message}");
        }

        static void Lose() => throw new LostException("anchor");
    }
}
