using System;
using System.Collections.Generic;
using System.Linq;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Routes
{
    private static List<Boat> Boats() =>
    [
        Fleet.NewFlagship(), new Barge { Name = "blue", Draft = 4, Crew = 3 }, new WorkBoat { Name = "white", Crew = 3 },
        new Boat { Name = "black", Draft = 0.5 }, new Tug<Boat> { Name = "tan", Crew = 1 },
    ];

    public static void Query(Report report)
    {
        List<Boat> boats = Boats();
        var byCrew =
            from boat in boats
            let length = boat.Name.Length
            where boat.Draft > 0
            orderby boat.Crew descending, boat.Name
            group (boat, length) by boat.Crew into crews
            select new { crews.Key, Names = string.Join("+", crews.Select(c => c.boat.Name + c.length)) };
        report.Add($"{string.Join(", ", byCrew.Select(g => $"{g.Key}:{g.Names}"))}");

        var joined =
            from WorkBoat work in boats.OfType<WorkBoat>()
            join boat in boats on work.Crew equals boat.Crew into same
            from other in same.DefaultIfEmpty()
            where (Vessel?)other != work
            select $"{work.Name}~{other?.Name}";
        report.Add($"{string.Join(", ", joined)}");

        IEnumerable<Vessel> all = boats.Concat<Vessel>([new Barge { Name = "extra" }]).Append(Fleet.NewFlagship("Zulu"));
        report.Add($"{all.Count()} {all.MinBy(v => v.Draft)!.Name} {all.Zip(boats, (a, b) => a == b).Count(same => same)} {all.Skip(1).Aggregate("", (text, v) => text + v.Name[0])}");
        report.Add($"{string.Join(" ", all.Chunk(3).Select(c => c.Length))} {all.ToLookup(v => v is WorkBoat)[true].Count()} {all.ToDictionary(v => v.Name)["TAN"].Crew}");
        report.Add($"{string.Join(" ", all.Index().Where(p => p.Item is Barge).Select(p => p.Index))} {all.OfType<INamed>().Last().Label} {boats.CountBy(b => b.Crew).Count()}");
        report.Add($"{string.Join(" ", boats.AsParallel().AsOrdered().Select(b => b.Kind[0]))} {boats.SelectMany(b => b.Name.Take(1), (b, c) => $"{c}{b.Crew}").Last()}");
        report.Add($"{string.Join(" ", Walk(boats[0], 3).Select(v => v.Kind.Split(' ')[^1]))}");

        static IEnumerable<Vessel> Walk<T>(T start, int count) where T : Vessel
        {
            try
            {
                yield return start;
                if (count == 0)
                {
                    yield break;
                }

                foreach (Vessel copy in Walk(start.Copy(), count - 1))
                {
                    yield return copy;
                }
            }
            finally
            {
                start.Log("walked");
            }
        }
    }
}
