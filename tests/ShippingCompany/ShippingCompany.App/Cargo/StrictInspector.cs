using System;

namespace ShippingCompany.App;

public class StrictInspector : Inspector
{
    public override string Inspect<T>(T vessel)
    {
        vessel.Draft += 1;
        Func<T, string> inspect = base.Inspect;
        return "strict " + inspect(vessel);
    }
}
