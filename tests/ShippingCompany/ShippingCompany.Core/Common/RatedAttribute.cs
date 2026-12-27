using System;

namespace ShippingCompany.Core;

[AttributeUsage(AttributeTargets.All)]
public sealed class RatedAttribute<T>(int stars) : Attribute
{
    public int Stars => stars;

    public string Kind => typeof(T).Name;
}
