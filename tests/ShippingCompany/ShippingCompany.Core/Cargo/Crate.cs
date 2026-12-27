namespace ShippingCompany.Core;

public partial class Crate<T> : object, Container<T>
{
    public override string Seal => $"crate of {typeof(T).Name}";
}
