namespace ShippingCompany.Core;

public interface ISource<out T>
{
    T Next();
}

public interface ISink<in T>
{
    void Put(T item);
}
