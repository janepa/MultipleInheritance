using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Reports
{
    public static void UseMemory(Report report)
    {
        RoyalFlagship[] ships = [Fleet.NewFlagship("a1"), Fleet.NewFlagship("b2"), Fleet.NewFlagship("c3")];
        using (var cursor = new Cursor<RoyalFlagship>(ships))
        {
            foreach (ref RoyalFlagship ship in cursor)
            {
                ship = ship.Name == "B2*" ? Fleet.NewFlagship("new") : ship;
            }
        }

        report.Add($"{string.Join(" ", ships.Select(s => s.Name + s.Crew))}");

        ReadOnlySpan<Vessel> span = [.. ships, new Barge { Draft = 11 }];
        double largest = 0;
        var search = new Largest(ref largest);
        foreach (ref readonly Vessel vessel in span)
        {
            search.Look(vessel.Draft);
        }

        report.Add($"{largest} {span[^1].Kind} {span[1..].Length} {span is [RoyalFlagship, .., Barge { Crew: 2 }]}");

        Span<int> crews = stackalloc int[4];
        for (int i = 0; i < span.Length; i++)
        {
            crews[i] = span[i].Crew;
        }

        crews.Sort();
        report.Add($"{crews[0]} {crews[^1]} {Sum(crews)} {Sum([1, 2, 3])} {Longest(span)}");

        Vessel[] rented = ArrayPool<Vessel>.Shared.Rent(3);
        rented[0] = ships[0];
        Memory<Vessel> memory = rented.AsMemory(0, 1);
        report.Add($"{memory.Span[0].Name} {memory.Length}");
        ArrayPool<Vessel>.Shared.Return(rented, clearArray: true);

        var quarters = new Quarters();
        quarters[0] = 10;
        quarters[^1] = 2.5m;
        foreach (ref Money money in quarters[1..3])
        {
            money += 1;
        }

        report.Add($"{((ReadOnlySpan<Money>)quarters).ToArray().Total()} {quarters[3]}");

        var gauge = new Gauge { Level = 5 };
        gauge.Raw += 7;
        ref int level = ref gauge.Raw;
        level *= 10;
        report.Add($"{gauge.Level} {gauge.IsFull} {gauge.Fill(1)}");

        unsafe
        {
            int[] numbers = [1, 2, 3];
            fixed (int* p = numbers)
            {
                *(p + 1) = ships[0].Crew;
            }

            Gauge* pointer = &gauge;
            pointer->Level = 3;
            report.Add($"{numbers[1]} {gauge.Level} {sizeof(Gauge)} {Header.Length} {(char)Header[1]}");
        }

        Dictionary<string, Vessel> named = ships.ToDictionary(s => s.Name, Vessel (s) => s);
        ref Vessel? slot = ref CollectionsMarshal.GetValueRefOrAddDefault(named, "added", out bool exists);
        slot = new Barge { Name = "slot" };
        report.Add($"{exists} {named["added"].Name} {named.Count}");

        static int Sum(params ReadOnlySpan<int> numbers)
        {
            int sum = 0;
            foreach (int number in numbers)
            {
                sum += number;
            }

            return sum;
        }

        static int Longest<T>(scoped ReadOnlySpan<T> all) where T : INamed
        {
            int longest = 0;
            foreach (T item in all)
            {
                longest = Math.Max(longest, item.Name.Length);
            }

            return longest;
        }
    }
}
