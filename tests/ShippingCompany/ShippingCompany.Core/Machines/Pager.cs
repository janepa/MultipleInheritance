namespace ShippingCompany.Core;

public class Pager(string number)
{
    public string Number => number;

    public virtual string Call(string who) => number + who;
}
