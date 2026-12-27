using System;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public partial class PolarTug : object, IceBreaker
{
    private event EventHandler? Moving;

    public override string Name
    {
        get => $"{base.Name}*";
        set => base.Name = value.TrimEnd('*');
    }

    public override event EventHandler? Moved
    {
        add => Moving += value;
        remove => Moving -= value;
    }

    public override void Move(double miles, string by)
    {
        Moving?.Invoke(this, EventArgs.Empty);
        base.Move(miles, by);
    }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.Visit(this);

    public new virtual string Rescued => "polar " + base.Rescued;
}
