namespace ShippingCompany.Core;

/// <summary>A record that embeds a record, and a record that derives from it.</summary>
public partial record Notice : object, Letter
{
    public bool IsUrgent { get; init; }

    public override string Head => (IsUrgent ? "URGENT " : "") + base.Head;
}
