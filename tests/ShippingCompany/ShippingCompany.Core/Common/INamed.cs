namespace ShippingCompany.Core;

public interface INamed
{
    string Name { get; }

    string Label => $"<{Name}>";
}
