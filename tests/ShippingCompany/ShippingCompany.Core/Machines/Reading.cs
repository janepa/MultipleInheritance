namespace ShippingCompany.Core;

public partial struct Reading : Engine, Gauge
{
    public readonly int Total => Power + Hours + Level;
}
