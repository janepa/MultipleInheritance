using System;

namespace ShippingCompany.App;

public class IceBreaker : HarborTug, IFormattable
{
    public int Ice { get; init; }

    public override double Draft => base.Draft + Ice;

    protected override double Speed => base.Speed / (Ice + 1);

    public override void Move(double miles = 5, string by = "ice") => base.Move(miles / 2, by);

    public string ToString(string? format, IFormatProvider? provider) => format switch
    {
        "K" => Kind,
        _ => Name,
    };

    public override string ToString() => ToString(null, null);

    public (double Now, double Slow) SpeedTwice()
    {
        double now = Speed;
        Speed = 3;
        return (now, Speed);
    }
}
