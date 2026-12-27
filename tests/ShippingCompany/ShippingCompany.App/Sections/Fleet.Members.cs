using System;
using System.Linq;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Fleet
{
    public static void UseMembers(Report report)
    {
        var ship = new PolarTug { Ice = 2, Name = " ice queen " };
        report.Add($"{ship} {ship:K} {ship.Name} {ship.Draft} {ship.SpeedTwice():0}");
        report.Add($"{Boat.Launch()} {Barge.Launch()} {RoyalFlagship.Launch()} {RoyalFlagship.MaxNameLength} {Tug<Barge>.Classes[^1]}");

        ship.Crew = 5;
        ship.Crew += 2;
        ship.Crew++;
        ship += 10;
        ship++;
        report.Add(ship.Crew);

        ship.Flags |= Flags.Busy;
        ship.Flags &= ~Flags.Loaded;
        report.Add($"{ship.Flags} {ship.Flags.HasFlag(Flags.Towing)}");
        ship[3] ??= "mess";
        ship[3] += " hall";
        ship[4] = null;
        report.Add(ship[3]);

        Vessel other = new Boat { Draft = 2 };
        report.Add($"{ship > other} {ship < other} {ship + other} {(double)ship} {(ship ? "crewed" : "empty")} {ship.CompareTo(other)}");
        Coordinates position = ship;
        report.Add($"{position.X}/{position.Y} {(position + ship).X} {position with { Y = 0 }}");
        MotorBoat stronger = ship * 3;
        report.Add($"{stronger.HorsePower} {Overflows(() => checked(ship * int.MaxValue))} {unchecked(ship * int.MaxValue).HorsePower}");

        (string name, double draft) = ship;
        (ship.Name, ship.Crew) = ("swapped", ship.Crew - 1);
        report.Add($"{name} {draft} {ship.Name} {ship.Crew}");

        try
        {
            ship.Name = "a name that is much too long";
        }
        catch (ArgumentException e) when (e.ParamName == "value")
        {
            report.Add($"{e.Message}");
        }

        PolarTug? maybe = ship.Crew > 100 ? ship : null;
        maybe?.Crew = 1;
        maybe?.Moved += (_, _) => report.Add($"never");
        report.Add($"{maybe?.Name.Length} {maybe?[3]} {ship?.Name.Length}");

        report.Add($"{ship!.NextTool()} {ship.NextTool()} {ship.NextTool() ?? "no tool"}");
        using (var held = new WorkBoat.Lock(ship))
        {
            report.Add($"{held.Text}");
        }

        report.Add($"{ship.History[^1]}; {ship.Accept<string>(new Describer())}");
        ship.Tow(new Barge { Name = "one" }, new Barge { Name = "two" });
        report.Add($"{ship.TryRelease(out Barge? released)} {released?.Name} {string.Join(",", from barge in ship select barge.Name)}");
        report.Add($"{ship.Towed<Barge>().Count()} {ship.Tag} {ship.Crewed(3).Deepen(0.5).Kind} {Vessel.Smaller(ship, other).Kind} {ship[true]}");

        static bool Overflows(Func<object> compute)
        {
            try
            {
                return compute() is null;
            }
            catch (OverflowException)
            {
                return true;
            }
        }
    }
}
