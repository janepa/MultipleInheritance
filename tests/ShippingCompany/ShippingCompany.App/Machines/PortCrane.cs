using ShippingCompany.Core;

namespace ShippingCompany.App;

/// <summary>Derives from a type with several bases, and embeds one more that has several itself.</summary>
public partial class PortCrane : AmphibiousCrane, Station<string>
{
    public PortCrane() : this(new Station<string>("ch 9", "crane")) { }

    public override double Reach => base.Reach * 2;

    public override string Call(string who) => $"{Name}, {base.Call(who)}";

    public override double Lift(double tons) => base.Lift(tons / 2) * 2;
}
