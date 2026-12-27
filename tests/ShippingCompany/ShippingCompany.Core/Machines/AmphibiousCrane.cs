namespace ShippingCompany.Core;

/// <summary>A base that has several bases itself, and one of the main line, which has its own bases.</summary>
public partial class AmphibiousCrane : CraneTruck, WorkBoat
{
    public override double Lift(double tons)
    {
        Log($"lift {tons}");
        return base.Lift(tons) + Draft;
    }

    public override string Kind => "crane on a " + base.Kind;
}
