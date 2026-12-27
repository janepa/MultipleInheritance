namespace ShippingCompany.Core;

/// <summary>A struct with an embedded struct: a struct can't have a real base.</summary>
public partial struct FuelGauge : Gauge
{
    public string Fuel { get; set; }

    public readonly string Show() => $"{Fuel} {Level}/{Limit}";
}
