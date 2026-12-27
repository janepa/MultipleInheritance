using System.Collections.Generic;

namespace ShippingCompany.Core;

public abstract record Document(string Number)
{
    public List<string> Stamps { get; init; } = [];

    public abstract Money Total { get; }

    public virtual string Title => $"No. {Number}";

    protected virtual int Pages => 1;

    public string Print() => $"{Title}, {Pages} p., {Total}, {string.Join("/", Stamps)}";
}
