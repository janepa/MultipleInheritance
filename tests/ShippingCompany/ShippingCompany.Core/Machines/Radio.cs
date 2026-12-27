namespace ShippingCompany.Core;

public class Radio(string channel)
{
    public string Channel => channel;

    public virtual string Call(string who) => $"{channel}: {who}, over";
}
