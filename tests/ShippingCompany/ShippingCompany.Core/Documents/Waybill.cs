using System.Collections.ObjectModel;

namespace ShippingCompany.Core;

/// <summary>A collection class of .NET as the embedded base.</summary>
public partial class Waybill : object, Collection<string>
{
    public Waybill(params string[] items)
    {
        foreach (string item in items)
        {
            Add(item);
        }
    }

    protected override void InsertItem(int index, string item) => base.InsertItem(index, $"{index + 1}. {item}");
}
