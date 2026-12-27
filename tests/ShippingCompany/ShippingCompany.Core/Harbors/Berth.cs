namespace ShippingCompany.Core;

public partial class Berth : object, Node<Berth>
{
    public int Length { get; init; }

    public override int Weight => Length * 2;

    protected override Berth Self => this;
}
