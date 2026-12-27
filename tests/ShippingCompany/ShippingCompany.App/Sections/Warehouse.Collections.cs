using System;
using System.Collections.Generic;
using System.Linq;
using ShippingCompany.Core;
using Boats = System.Collections.Generic.List<ShippingCompany.Core.Boat>;

namespace ShippingCompany.App;

public static partial class Warehouse
{
    public static void UseCollections(Report report)
    {
        List<RoyalFlagship> ships = [Fleet.NewFlagship("One"), Fleet.NewFlagship("Two"), Fleet.NewFlagship("Three")];
        ships[1].Draft = 0.5;
        IEnumerable<Vessel> vessels = ships;
        IReadOnlyList<Boat> boats = ships;
        IReadOnlyCollection<WorkBoat> workers = ships;
        report.Add($"{vessels.Count()} {boats[1].Draft} {workers.Count} {(vessels is List<RoyalFlagship>)} {((List<RoyalFlagship>)boats).Count}");

        Boat[] array = [.. ships, new Boat("Four")];
        Boats list = [with(capacity: 10), .. array, .. boats];
        list.AddRange(ships);
        report.Add($"{array.Length} {list.Count} {list.Capacity} {list.Distinct().Count()} {list.IndexOf(ships[2])} {list.Contains(ships[0])}");

        Comparer<Vessel> byName = Comparer<Vessel>.Create((a, b) => string.CompareOrdinal(a.Name, b.Name));
        ships.Sort(byName);
        report.Add($"{string.Join(" ", ships.Select(s => s.Name))}");
        ships.Sort(Compare);
        report.Add($"{string.Join(" ", ships.Select(s => s.Name))}");
        ships.ForEach(Load);
        report.Add($"{ships.TrueForAll(IsLoaded)} {ships.FindIndex(IsLoaded)} {ships.ConvertAll(NameOf)[0]} {ships.Sum(Crew)}");

        var counts = new Dictionary<Vessel, int> { [ships[0]] = 1, [array[^1]] = 2 };
        counts[ships[0]] += 5;
        report.Add($"{counts[ships[0]]} {counts.ContainsKey(ships[1])} {counts.TryGetValue(array[^1], out int count)} {count}");

        var byLetter = new HashSet<Boat>(EqualityComparer<Vessel>.Create((a, b) => a?.Name[0] == b?.Name[0], v => v.Name[0]));
        report.Add($"{ships.Count(byLetter.Add)} {byLetter.Count}");

        Shelf<Vessel> shelf = [with(5), ships[0], .. array[..2], new Barge()];
        report.Add($"{shelf.Size} {shelf.Count()} {shelf.Last().Kind}");

        var queue = new PriorityQueue<Vessel, double>(ships.Select(s => ((Vessel)s, s.Draft)));
        var linked = new LinkedList<Vessel>(ships);
        linked.AddFirst(new Boat("head"));
        report.Add($"{queue.Dequeue().Name} {linked.First!.Value.Name} {linked.Last?.Value.Name} {linked.Count}");

        Vessel[,] grid = { { ships[0], array[3] }, { ships[1], new Barge { Name = "g" } } };
        Vessel[][] jagged = [[ships[0]], [], [.. array]];
        report.Add($"{grid[1, 1].Name} {grid.GetLength(0)} {grid[0, 0] == ships[0]} {jagged[2][0].Name} {jagged.Sum(j => j.Length)}");
        foreach (Vessel vessel in grid)
        {
            vessel.Crew--;
        }

        report.Add($"{ships[0].Crew} {Array.Exists(array, b => b.Crew < 40)} {Array.FindLast(array, b => b is RoyalFlagship)?.Name}");

        static int Compare(Vessel a, Vessel b) => a.Draft.CompareTo(b.Draft) is var byDraft and not 0 ? byDraft : string.CompareOrdinal(b.Name, a.Name);
        static void Load(Boat boat) => boat.Flags |= Flags.Loaded;
        static bool IsLoaded(Vessel vessel) => (vessel.Flags & Flags.Loaded) != 0;
        static string NameOf(INamed named) => named.Label;
        static int Crew(Vessel vessel) => vessel.Crew;
    }
}
