using System;
using System.Linq;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Harbor
{
    public static void Match(Report report)
    {
        Vessel[] vessels =
        [
            Fleet.NewFlagship(), new IceBreaker { Ice = 4, Name = "ice", Draft = 1 }, new Tug<Vessel> { Name = "tug", Crew = 0 },
            new Barge { Name = "full", Flags = Flags.Busy }, new MotorBoat { HorsePower = 300 }, new Boat { Draft = 7 }, new Boat("x"),
        ];
        foreach (Vessel vessel in vessels)
        {
            report.Add($"{Classify(vessel)}, {Berth(vessel)}, {Old(vessel)}");
        }

        report.Add($"{Sequence(vessels)} {Sequence(vessels[..1])} {Sequence([])} {Sequence([vessels[^1], vessels[3]])}");

        Freight[] freight = [new Freight(new Barge { Name = "u" }), new Freight(new Notice { Subject = "s" }), new Money(5), new Freight(Fleet.NewFlagship())];
        report.Add($"{string.Join(", ", freight.Select(Name))}");
        report.Add($"{Where(new Status.AtSea(12))} {Where(new Status.InPort("Split"))}");

        static string Classify(Vessel vessel) => vessel switch
        {
            Flagship { Signals: > 0, First.Name: "ALFA" } or RoyalFlagship { Crew: > 100 } => "flagship",
            IceBreaker { Ice: var ice and (>= 1 and < 10), Flags: 0 } => $"ice {ice}",
            Tug<Vessel> { Crew: 0 } => "empty tug",
            Barge { Flags: Flags.Busy } and INamed { Name: { Length: 4 } name } => $"busy {name}",
            MotorBoat { HorsePower: >= 200 } => "fast",
            (_, > 5) => "deep",
            Boat and not MotorBoat => "just a boat",
            _ => throw new InvalidOperationException(vessel.Kind),
        };

        static int Berth(Vessel vessel) => (vessel, vessel.Draft) switch
        {
            (WorkBoat { HorsePower: > 0 } work, < 5) when work.NextTool() is "hook" => 1,
            (MotorBoat or Barge, _) => 2,
            ({ Name: [.., 'x' or 'X'] }, _) => 3,
            var (boat, draft) => (int)(boat.Crew + draft),
        };

        static string Old(Vessel vessel)
        {
            switch (vessel)
            {
                case SalvageTug tug when tug.Any():
                    return "towing";
                case SalvageTug:
                case Tug<Vessel>:
                    goto default;
                case Boat { Draft: 7 }:
                    goto case null;
                case Boat boat:
                    return boat.Kind[..1];
                case null:
                    return "null";
                default:
                    return "default";
            }
        }

        static string Sequence(Vessel[] all) => all switch
        {
            [] => "none",
            [RoyalFlagship] => "one flagship",
            [RoyalFlagship first, .. var rest, Boat { Name: var last }] => $"{first.Name} {rest.Length} {last}",
            [_, Barge { Name: "FULL" }] => "full",
            _ => "many",
        };

        static string Name(Freight freight) => freight switch
        {
            Boat boat => boat.Name,
            Letter letter => letter.Head,
            Money money => money.ToString(),
        };

        static string Where(Status status) => status switch
        {
            Status.AtSea { Miles: var miles } => $"{miles} miles out",
            Status.InPort port => port.Port,
        };
    }
}
