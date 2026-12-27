namespace ShippingCompany.Core;

public partial class Barge : object, Boat, IBuildable<Barge>
{
    public static string Yard => "Barge & Sons";

    public override string Kind => "barge";

    public override int Capacity { get => base.Capacity * 100; init => base.Capacity = value; }

    public static Barge Build(string name) => new() { Name = name, Draft = 4 };

    public override Barge Copy() => new() { Name = Name };
}
