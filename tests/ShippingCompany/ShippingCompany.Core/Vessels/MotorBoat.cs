using System;

namespace ShippingCompany.Core;

public class MotorBoat : Boat
{
    public MotorBoat() => Speed = 25;

    public virtual int HorsePower { get; set; } = 90;

    public override string Kind => "motor " + base.Kind;

    protected internal override double Speed
    {
        get => base.Speed + HorsePower / 100.0;
        protected set => base.Speed = value;
    }

    public override MotorBoat Copy() => new() { Name = Name, HorsePower = HorsePower };

    public override event EventHandler? Moved
    {
        add { base.Moved += value; Log("motor heard"); }
        remove => base.Moved -= value;
    }

    public new string Reveal() => "motor " + base.Reveal();

    public static MotorBoat operator *(MotorBoat boat, int factor) => new() { HorsePower = boat.HorsePower * factor };

    public static MotorBoat operator checked *(MotorBoat boat, int factor) => new() { HorsePower = checked(boat.HorsePower * factor) };
}
