namespace ShippingCompany.Core;

public record Letter
{
    public string Subject { get; init; } = "none";

    public int Copies { get; set; } = 1;

    public virtual string Head => $"{Subject} x{Copies}";
}
