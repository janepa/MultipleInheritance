namespace ShippingCompany.Core;

/// <summary>Embeds an abstract class.</summary>
[Rated<Vessel>(3)]
public partial class Boat : object, Vessel
{
    public Boat() => Log("boat");

    public Boat(string name) : this() => Name = name;

    public override decimal Value => 1_000m * Crew;

    public override string Kind => "boat";

    public override string Name
    {
        get => base.Name.ToUpperInvariant();
        set => base.Name = value.Trim();
    }

    public override string Describe() => $"{Kind} {base.Describe()}";

    /// <summary>A covariant return type.</summary>
    public override Boat Copy() => new(base.Name) { Draft = Draft, Crew = Crew, Capacity = Capacity };

    protected override void Dispose(bool disposing)
    {
        Log("boat closed");
        base.Dispose(disposing);
    }

    public string Reveal() => Secret();

    public static int Launch() => ++Launched;
}
