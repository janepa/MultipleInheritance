using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MultipleInheritance.Examples;

// An exception that belongs to two hierarchies. The shop has a base class for all its errors, and code that knows nothing
// about the shop expects .NET's KeyNotFoundException for a missing item. Both can catch it.

internal static class ExceptionsExample
{
    private static readonly Dictionary<string, decimal> Prices = new() { ["t-shirt"] = 0.4m };

    public static Task Run()
    {
        // Knows only .NET's exceptions.
        Console.WriteLine($"Price of a blouse, or a default: {GetOrDefault("blouse", FindPrice, 1m)}");

        // Knows the shop's.
        try
        {
            FindPrice("hat");
        }
        catch (ShopException e)
        {
            Console.WriteLine($"{e.Message} (error {e.Code})");
        }

        return Task.CompletedTask;
    }

    private static decimal FindPrice(string id) =>
        Prices.TryGetValue(id, out decimal price) ? price : throw new ProductNotFoundException(id);

    private static TValue GetOrDefault<TKey, TValue>(TKey key, Func<TKey, TValue> find, TValue value)
    {
        try
        {
            return find(key);
        }
        catch (KeyNotFoundException e)
        {
            Console.WriteLine($"Caught: {e.Message}");
            return value;
        }
    }
}

public class ShopException(string message, int code) : Exception(message)
{
    public int Code => code;
}

/// <summary>Each base has a message of its own, so both get the same one.</summary>
public partial class ProductNotFoundException : ShopException, KeyNotFoundException
{
    public ProductNotFoundException(string id) : this($"There's no product '{id}'", 404)
    {
    }

    private ProductNotFoundException(string message, int code) : this(new KeyNotFoundException(message), message, code)
    {
    }
}
