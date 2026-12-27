using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Routes
{
    public static async Task UseRegistryAsync(Report report)
    {
        var lines = new List<string>();
        await using (var registry = new VesselRegistry<Boat>())
        {
            registry.Subscribe(new Log<Boat>(lines));
            IDisposable subscription = registry.Subscribe(new Log<INamed>(lines));
            registry.Adding += boat => boat.Draft < 100;
            Func<Vessel, bool> hasCrew = v => v.Crew > 0;
            registry.Adding += new Func<Boat, bool>(hasCrew);

            RoyalFlagship ship = Fleet.NewFlagship();
            report.Add($"{registry.Add(ship)} {registry.Add(new Barge { Name = "too deep", Draft = 500 })} {registry.Add(new Boat { Crew = 0 })}");
            subscription.Dispose();
            registry.Add(new Tug<Vessel> { Name = "tug" });
            report.Add($"{registry.Summary()} {registry["aurora*"] == ship} {registry.TryGet("nobody", out Boat? nobody)} {nobody is null}");

            await foreach (Vessel vessel in registry.LoadAsync())
            {
                lines.Add($"{vessel.Name}{vessel.Crew}");
            }

            int saved = await registry.SaveAsync(async boat =>
            {
                await Task.Yield();
                lines.Add("saved " + boat.Name);
            });
            report.Add(saved);

            try
            {
                _ = registry["missing"];
            }
            catch (RegistryException e)
            {
                report.Add($"{e.Message} {e.Items}");
            }

            NamedRegistry<Boat> named = registry;
            Registry<string, Boat> plain = named;
            IReadOnlyCollection<Vessel> collection = plain;
            report.Add($"{named.Title} {plain.Count} {collection.Count} {ship.History[^1]}");
        }

        report.Add($"{string.Join(", ", lines)}");
        var bill = new Waybill("coal", "wood") { "iron" };
        bill.Insert(1, "salt");
        bill[0] = "gold";
        report.Add($"{string.Join("; ", bill)} {bill.Count} {bill.IndexOf("3. iron")}");
    }
}
