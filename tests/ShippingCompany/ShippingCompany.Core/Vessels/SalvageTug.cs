using System.Collections.Generic;

namespace ShippingCompany.Core;

/// <summary>A closed generic base, at the seventh level. Its type argument embeds the constraint's class itself.</summary>
public partial class SalvageTug : object, Tug<Barge>
{
    private int _rescued;

    public override string Kind => "salvage " + base.Kind;

    public override SalvageTug Tow(params IEnumerable<Barge> vessels)
    {
        Barge[] all = [.. vessels];
        _rescued += all.Length;
        base.Tow(all);
        return this;
    }

    public virtual string Rescued => $"{_rescued} rescued";

    protected override void OnLogged(LogEventArgs e) => base.OnLogged(new LogEventArgs("! " + e.Text));

    public override SalvageTug Copy() => new() { Name = Name };
}
