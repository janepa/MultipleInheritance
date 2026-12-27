using System;
using System.Collections.Generic;
using System.Linq;
using ShippingCompany.Core;

namespace ShippingCompany.App;

file static class VesselExtensions
{
    /// <summary>Makes 'foreach (string deck in boat)' and 'await boat' work.</summary>
    public static IEnumerator<string> GetEnumerator(this Boat boat)
    {
        for (int deck = 1; boat[deck] is { } name; deck++)
        {
            yield return name;
        }
    }
}

public static partial class Harbor
{
    public static void UseStatements(Report report)
    {
        RoyalFlagship ship = Fleet.NewFlagship();
        foreach (string deck in (Boat)ship)
        {
            report.Add($"deck {deck}");
        }

        int seen = 0;
        fleet:
        foreach (Vessel vessel in (Vessel[])[ship, new Boat("stop"), new Barge()])
        {
            for (int i = 0; ; i++)
            {
                switch (vessel)
                {
                    case RoyalFlagship when i == 2:
                        continue fleet;
                    case Boat { Name: "STOP" }:
                        break fleet;
                }

                seen += i + 1;
            }
        }

        report.Add(seen);

        var log = new List<string>();
        for (Vessel? next = ship; next is not null; next = Towed(next))
        {
            log.Add(next.Name);
        }

        do
        {
            log.Add($"{ship.Crew}");
            ship.Crew /= 3;
        }
        while (ship.Crew > 1);
        while (true)
        {
            if (ship is Boat { Crew: <= 1 })
            {
                break;
            }
        }

        report.Add($"{string.Join(" ", log)}");

        Boat? caught = null;
        try
        {
            try
            {
                Throw(ship);
            }
            catch (RegistryException e) when (Keep(e.Items < 0, "filter"))
            {
                log.Add("wrong");
            }
            finally
            {
                caught = ship;
                log.Add("finally");
            }
        }
        catch (Exception e) when (e is RegistryException { Items: 3 } registry && Keep(true, registry.Message))
        {
            log.Add(e.Message);
        }

        report.Add($"{string.Join(" ", log.TakeLast(4))} {caught?.Name}");

        using WorkBoat first = new() { Name = "first" }, second = new Tug<Barge> { Name = "second" };
        using (Vessel inner = new Barge { Name = "inner" }, other = ship)
        {
            other.Logged += (_, e) => log.Add(e.Text);
            inner.Move();
        }

        report.Add($"{log[^1]} {ship.IsDisposed} {first.IsDisposed} {ship.History.Count(h => h.EndsWith("closed"))}");

        lock (ship)
        {
            checked
            {
                int crew = ship.Crew;
                ship.Crew = crew + 1;
            }
        }

        ref int crewOf = ref CrewOf([first, second], 1);
        crewOf = 77;
        report.Add($"{first.Crew} {second.Crew} {Count(5)}");

        static Vessel? Towed(Vessel vessel) => vessel is Tug<Barge> tug && tug.TryRelease(out Barge? barge) ? barge : null;

        static void Throw<T>(T vessel) where T : Vessel => throw new RegistryException("bad " + vessel.Name, 3);

        bool Keep(bool value, string text)
        {
            log.Add(text);
            return value;
        }

        static ref int CrewOf(WorkBoat[] boats, int index)
        {
            Vessel vessel = boats[index];
            return ref vessel.Crew;
        }

        static int Count(int n)
        {
            again:
            if (n % 7 != 0)
            {
                n += 3;
                goto again;
            }

            return n;
        }
    }
}
