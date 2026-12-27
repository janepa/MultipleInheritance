namespace ShippingCompany.Core;

public partial record Label : Letter, Tint
{
    public int Size { get; init; }
}
