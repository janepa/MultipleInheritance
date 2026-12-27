using System;
using System.Collections.Generic;

namespace ShippingCompany.Core;

// The main line of classes, seven levels deep here and five more in the app. ': object, Vessel' embeds the Vessel, where
// ': Vessel' would derive from it. Both must behave the same.

public abstract class Vessel : Asset, IComparable<Vessel>
{
    /// <summary>A nested type, with access to the private members around it.</summary>
    public class Cabin(Vessel vessel, int number)
    {
        public string Door => $"{vessel.Name}-{vessel._prefix}{number}";
    }

    private readonly SortedDictionary<int, string> _decks = new();
    private readonly string _prefix = "c";
    private EventHandler? _moved;

    /// <summary>A field, as in old code.</summary>
    public int Crew = 2;

    protected static int Launched;

    public virtual double Draft { get; set; } = 1.5;

    public Flags Flags { get; set; }

    public virtual int Capacity { get; init; } = 10;

    public abstract string Kind { get; }

    protected internal virtual double Speed { get; protected set; } = 10;

    public string? this[int deck]
    {
        get => _decks.GetValueOrDefault(deck);
        set
        {
            if (value is null)
            {
                _decks.Remove(deck);
            }
            else
            {
                _decks[deck] = value;
            }
        }
    }

    public virtual string this[string text, params ReadOnlySpan<int> decks]
    {
        get
        {
            string all = text;
            foreach (int deck in decks)
            {
                all += this[deck] ?? "-";
            }

            return all;
        }
    }

    public virtual event EventHandler? Moved
    {
        add { _moved += value; Log("+moved"); }
        remove { _moved -= value; Log("-moved"); }
    }

    public virtual void Move(double miles = 1, string by = "sea")
    {
        Log($"moved {miles} by {by}");
        _moved?.Invoke(this, EventArgs.Empty);
    }

    public abstract Vessel Copy();

    public virtual TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.Visit(this);

    public virtual IEnumerable<(string Part, T Value)> Inspect<T>(T start, Func<T, T> next, int count)
        where T : struct
    {
        for (int i = 0; i < count; i++, start = next(start))
        {
            yield return ($"{Name}{i}", start);
        }
    }

    protected double Hours(double miles) => miles / Speed;

    public string Speeds() => $"{Speed:0.0}/{Hours(30):0.00}h";

    private protected string Secret() => "secret of " + Name;

    public int CompareTo(Vessel? other) => other is null ? 1 : Draft.CompareTo(other.Draft);

    public void Deconstruct(out string name, out double draft) => (name, draft) = (Name, Draft);

    public static bool operator <(Vessel a, Vessel b) => a.CompareTo(b) < 0;

    public static bool operator >(Vessel a, Vessel b) => a.CompareTo(b) > 0;

    public static double operator +(Vessel a, Vessel b) => a.Draft + b.Draft;

    public static bool operator true(Vessel vessel) => vessel.Crew > 0;

    public static bool operator false(Vessel vessel) => vessel.Crew <= 0;

    public void operator +=(int crew) => Crew += crew;

    public void operator ++() => Crew++;

    public static explicit operator double(Vessel vessel) => vessel.Draft;

    public static implicit operator Coordinates(Vessel vessel) => new(vessel.Crew, vessel.Draft);
}
