using System;
using System.Collections.Generic;
using System.Linq;

namespace ShippingCompany.Core;

/// <summary>Every type parameter's constraint uses the others.</summary>
public class Dock<TVessel, TTug, TCrate, TKey>(Func<TVessel, TKey> keyOf) : ISink<TVessel>
    where TVessel : Boat, INamed
    where TTug : Tug<TVessel>, new()
    where TCrate : Container<TVessel>, new()
    where TKey : notnull, IComparable<TKey>
{
    private readonly SortedDictionary<TKey, TCrate> _all = new();

    public event Action<TVessel, TKey>? Docked;

    public TTug Tug { get; } = new();

    public void Put(TVessel item)
    {
        TKey key = keyOf(item);
        var crate = new TCrate { Content = item };
        _all[key] = crate;
        Tug.Tow(item);
        Docked?.Invoke(item, key);
    }

    public string Show() => string.Join(", ", _all.Select(p => $"{p.Key}={p.Value.Content?.Name}")) + $"; {Tug.Count()} towed, {Tug.Value}";

    public TVessel? Heaviest() => _all.Values.Select(c => c.Content!).MaxBy(v => v.Draft);

    /// <summary>A nested type that adds a constraint of its own.</summary>
    public class Inspector<TWanted>(Dock<TVessel, TTug, TCrate, TKey> dock) where TWanted : class, TVessel
    {
        public IEnumerable<string> Find(Predicate<TWanted> isWanted) =>
            from crate in dock._all.Values
            let wanted = crate.Content as TWanted
            where wanted is not null && isWanted(wanted)
            orderby wanted.Draft descending, wanted.Name
            select $"{wanted.Name}:{wanted.Crew}";
    }
}
