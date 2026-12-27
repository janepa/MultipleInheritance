using System;
using System.Collections.Generic;
using System.Linq;

namespace ShippingCompany.App;

public sealed partial class RoyalFlagship : object, Flagship
{
    public static readonly RoyalFlagship Example = new() { Name = "Example" };

    public override string Kind => "royal " + base.Kind;

    public override IEnumerable<(string Part, T Value)> Inspect<T>(T start, Func<T, T> next, int count) =>
        base.Inspect(start, next, count).Append(("last", start));

    protected override void Dispose(bool disposing)
    {
        Log("flag down");
        base.Dispose(disposing);
    }
}
