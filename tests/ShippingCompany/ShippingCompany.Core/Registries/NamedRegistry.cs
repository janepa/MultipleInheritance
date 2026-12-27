using System.Linq;

namespace ShippingCompany.Core;

/// <summary>Leaves the key to a derived class.</summary>
public abstract partial class NamedRegistry<TItem> : object, Registry<string, TItem> where TItem : class, INamed
{
    protected override string KeyOf(TItem item) => item.Name.ToLowerInvariant();

    public abstract string Title { get; }

    public string Summary() => $"{Title}: {Count} ({string.Join(" ", this.Select(i => i.Name))})";
}
