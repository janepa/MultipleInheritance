using System.Collections.Generic;
using System.Linq;

namespace ShippingCompany.Core;

/// <summary>Two generic bases with the same definition, and one that needs an argument.</summary>
public partial class Station<T> : Radio, Crate<T>, List<int> where T : notnull
{
    public Station(string channel, T content) : base(channel) => Content = content;

    public override string Call(string who) => base.Call(who) + $" [{Content}, {this.Sum()}]";
}
