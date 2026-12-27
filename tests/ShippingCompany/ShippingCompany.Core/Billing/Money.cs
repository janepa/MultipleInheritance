using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;

namespace ShippingCompany.Core;

/// <summary>A number of .NET's generic math.</summary>
public readonly struct Money(decimal amount) :
    IAdditionOperators<Money, Money, Money>, IAdditiveIdentity<Money, Money>, IComparable<Money>, IEquatable<Money>, IParsable<Money>
{
    public decimal Amount { get; } = amount;

    public static Money AdditiveIdentity => default;

    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount);

    public static Money operator >>>(Money a, int digits) => new(Math.Round(a.Amount, digits));

    public static bool operator ==(Money a, Money b) => a.Equals(b);

    public static bool operator !=(Money a, Money b) => !(a == b);

    public static implicit operator Money(decimal amount) => new(amount);

    public static explicit operator int(Money money) => (int)money.Amount;

    public static explicit operator checked int(Money money) => checked((int)money.Amount);

    public int CompareTo(Money other) => Amount.CompareTo(other.Amount);

    public bool Equals(Money other) => Amount == other.Amount;

    public override bool Equals([NotNullWhen(true)] object? obj) => obj is Money other && Equals(other);

    public override int GetHashCode() => Amount.GetHashCode();

    public override string ToString() => Amount.ToString("0.00", CultureInfo.InvariantCulture);

    public static Money Parse(string s, IFormatProvider? provider) => decimal.Parse(s, provider);

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out Money result)
    {
        bool isNumber = decimal.TryParse(s, provider, out decimal amount);
        result = amount;
        return isNumber;
    }
}
