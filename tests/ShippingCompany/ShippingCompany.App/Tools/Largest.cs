using System;

namespace ShippingCompany.App;

public ref struct Largest(ref double found)
{
    private ref double _found = ref found;

    public void Look(double value) => _found = Math.Max(_found, value);
}
