namespace ShippingCompany.Core;

public class Truck : Vehicle
{
    public double Load { get; set; }

    public override string Drive(int km) => base.Drive(km) + $" with {Load} t";
}
