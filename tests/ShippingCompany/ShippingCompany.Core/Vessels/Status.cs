namespace ShippingCompany.Core;

/// <summary>A closed hierarchy: a switch over all its classes needs no default.</summary>
public closed class Status
{
    public sealed class AtSea(double miles) : Status { public double Miles => miles; }

    public sealed class InPort(string port) : Status { public string Port => port; }
}
