using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Office
{
    private static async Task UseAsync(Report report)
    {
        List<AmphibiousCrane> cranes = [new() { Name = "a", Load = 1 }, new() { Name = "b", Load = 2 }];
        IAsyncEnumerable<AmphibiousCrane> all = Stream(cranes);
        IAsyncEnumerable<Vessel> vessels = all;
        await foreach (Vessel vessel in vessels)
        {
            report.Add($"{vessel.Name} {(vessel as Truck)?.Load}");
        }

        Truck truck = await Task.FromResult(cranes[0]);
        report.Add($"{truck is Vessel} {await Heaviest(cranes)}");

        await using var registry = new VesselRegistry<AmphibiousCrane>();
        cranes.ForEach(c => registry.Add(c));
        report.Add($"{registry.Summary()} {registry["b"].Load}");
        return;

        static async IAsyncEnumerable<T> Stream<T>(IEnumerable<T> all) where T : Truck
        {
            foreach (T item in all)
            {
                await Task.Yield();
                item.Load *= 2;
                yield return item;
            }
        }

        static async Task<double> Heaviest<T>(IReadOnlyList<T> all) where T : Truck
        {
            await Task.Yield();
            return all.Max(t => t.Load);
        }
    }
}
