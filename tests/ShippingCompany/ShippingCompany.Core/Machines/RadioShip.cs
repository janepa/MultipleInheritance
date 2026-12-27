namespace ShippingCompany.Core;

/// <summary>Embedded bases with arguments. Both have a 'Call', so the class decides.</summary>
public partial class RadioShip : Boat, Radio, Pager
{
    public RadioShip(string channel, string number) : this(new Radio(channel), new Pager(number)) => Draft = 2;

    public override string Call(string who) => $"{AsRadio.Channel}/{AsPager.Number} {Name}: {who}";
}
