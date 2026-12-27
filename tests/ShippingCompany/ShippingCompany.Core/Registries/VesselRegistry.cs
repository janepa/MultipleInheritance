using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace ShippingCompany.Core;

public partial class VesselRegistry<TVessel> : object, NamedRegistry<TVessel> where TVessel : Vessel
{
    public override string Title => $"register of {typeof(TVessel).Name}";

    public override bool Add(TVessel item)
    {
        item.Log("registered");
        return base.Add(item);
    }

    public override async IAsyncEnumerable<TVessel> LoadAsync([EnumeratorCancellation] CancellationToken token = default)
    {
        await foreach (TVessel vessel in base.LoadAsync(token).WithCancellation(token))
        {
            vessel.Crew++;
            yield return vessel;
        }
    }
}
