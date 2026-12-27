namespace ShippingCompany.Core;

public abstract class Container<T> : ISource<T?>
{
    public T? Content { get; set; }

    public abstract string Seal { get; }

    public virtual T? Next() => Content;

    public Container<T> Put(T content)
    {
        Content = content;
        return this;
    }

    public (Container<T> Container, T? Content) Open() => (this, Content);
}
