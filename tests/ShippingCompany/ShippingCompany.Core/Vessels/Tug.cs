using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace ShippingCompany.Core;

/// <summary>A generic class with a constraint that is a class of the main line.</summary>
public partial class Tug<TTow> : object, WorkBoat where TTow : Vessel
{
    private readonly List<TTow> _towed = [];

    public Tug() => Draft = 3;

    public TTow? First => _towed.FirstOrDefault();

    public override string Kind => "tug";

    public override decimal Value => base.Value + _towed.Sum(t => t.Value);

    public virtual Tug<TTow> Tow(params IEnumerable<TTow> vessels)
    {
        foreach (TTow vessel in vessels)
        {
            vessel.Flags |= Flags.Moored;
            _towed.Add(vessel);
        }

        Flags |= Flags.Towing;
        return this;
    }

    public bool TryRelease([NotNullWhen(true)] out TTow? vessel)
    {
        vessel = _towed.LastOrDefault();
        return vessel is not null && _towed.Remove(vessel);
    }

    /// <summary>A constraint between type parameters.</summary>
    public IEnumerable<TOnly> Towed<TOnly>() where TOnly : class, TTow => _towed.OfType<TOnly>();

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitTug(this);

    public override Tug<TTow> Copy() => new Tug<TTow> { Name = Name }.Tow(_towed);
}
