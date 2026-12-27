using ShippingCompany.Core;

namespace ShippingCompany.App;

public interface IInspector
{
    string Inspect<T>(T vessel) where T : Vessel;
}

/// <summary>A generic virtual method, implemented and overridden without repeating the constraint.</summary>
public class Inspector : IInspector
{
    public virtual string Inspect<T>(T vessel) where T : Vessel => $"{typeof(T).Name} {vessel.Draft}";
}
