namespace ShippingCompany.Core;

public struct Engine
{
    public int Power;
    public int Hours;

    public readonly double Wear => Hours / 10.0;

    public int Run(int hours) => Hours += hours;
}
