namespace ShippingCompany.Core;

public sealed record Warning(int Level) : Notice
{
    public override string Head => $"{base.Head} ({Level})";
}
