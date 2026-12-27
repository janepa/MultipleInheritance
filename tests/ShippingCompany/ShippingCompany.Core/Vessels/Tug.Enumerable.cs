using System.Collections.Generic;

namespace ShippingCompany.Core;

/// <content>Another base list, with an interface.</content>
public partial class Tug<TTow> : IEnumerable<TTow>
{
    public IEnumerator<TTow> GetEnumerator() => _towed.GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
