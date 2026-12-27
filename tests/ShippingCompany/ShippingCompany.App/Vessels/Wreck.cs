using System.Threading;
using ShippingCompany.Core;

namespace ShippingCompany.App;

/// <summary>With a finalizer, which must run once for each object.</summary>
public partial class Wreck : object, Barge
{
    private static volatile int s_sunk;
    private volatile Vessel? _near;

    public static int Sunk => s_sunk;

    public Wreck Near(Vessel vessel)
    {
        _near = vessel;
        return this;
    }

    public string? NearName => _near?.Name;

    ~Wreck() => Interlocked.Increment(ref s_sunk);
}
