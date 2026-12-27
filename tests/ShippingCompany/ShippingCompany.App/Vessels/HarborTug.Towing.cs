using System.Collections.Generic;
using System.Linq;
using ShippingCompany.Core;

namespace ShippingCompany.App;

/// <content>The base list is in the other file.</content>
public partial class HarborTug
{
    /// <summary>Overrides a method that embedded bases override at three levels already.</summary>
    public override HarborTug Tow(params IEnumerable<Barge> vessels)
    {
        base.Tow(vessels.OrderBy(b => b.Name));
        return this;
    }
}
