namespace ShippingCompany.Core;

/// <summary>An exception that embeds its base: catch clauses and filters must still see it.</summary>
public partial class LostException : object, RegistryException
{
    public LostException(string what) : this(new RegistryException("lost " + what, -1))
    {
    }
}
