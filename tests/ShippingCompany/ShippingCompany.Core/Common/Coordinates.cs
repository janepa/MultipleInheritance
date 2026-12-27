using System;

namespace ShippingCompany.Core;

public readonly record struct Coordinates(double X, double Y)
{
    public static Coordinates Origin => default;

    public double Length => Math.Sqrt(X * X + Y * Y);

    public static Coordinates operator +(Coordinates a, Coordinates b) => new(a.X + b.X, a.Y + b.Y);

    public static Coordinates operator -(Coordinates a) => new(-a.X, -a.Y);
}
