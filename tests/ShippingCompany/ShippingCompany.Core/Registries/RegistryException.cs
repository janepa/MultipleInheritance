using System;

namespace ShippingCompany.Core;

public class RegistryException(string message, int count) : Exception(message)
{
    public int Items => count;
}
