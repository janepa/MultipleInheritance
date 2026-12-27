using System;

namespace ShippingCompany.Core;

public abstract class Crane
{
    public abstract double Reach { get; }

    protected int Lifts { get; private set; }

    public event Action<int>? Lifted;

    public virtual double Lift(double tons)
    {
        Lifts++;
        Lifted?.Invoke(Lifts);
        return tons * Reach;
    }
}
