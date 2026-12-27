namespace ShippingCompany.Core;

/// <summary>Static abstract members, implemented by a class of the main line.</summary>
public interface IBuildable<TSelf> where TSelf : IBuildable<TSelf>
{
    static abstract string Yard { get; }

    static abstract TSelf Build(string name);

    static virtual string Motto => "built at " + TSelf.Yard;
}
