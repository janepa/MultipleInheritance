namespace ShippingCompany.Core;

public sealed record Invoice(string Number, Money Net) : Document(Number)
{
    public required string Customer { get; init; }

    public override Money Total => new Money(Net.Amount * 1.2m) >>> 2;

    protected override int Pages => base.Pages + Stamps.Count;
}
