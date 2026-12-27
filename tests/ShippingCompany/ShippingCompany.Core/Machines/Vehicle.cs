namespace ShippingCompany.Core;

public class Vehicle
{
    public string Plate { get; set; } = "V-1";

    public int Wheels { get; init; } = 4;

    public virtual string Drive(int km) => $"{Plate} drives {km} km on {Wheels} wheels";
}
