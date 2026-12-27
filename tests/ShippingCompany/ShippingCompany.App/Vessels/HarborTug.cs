using ShippingCompany.Core;

namespace ShippingCompany.App;

// Levels eight to twelve are in this folder, on top of a library that knows nothing of them.

public partial class HarborTug : object, SalvageTug
{
    private readonly int _id = ++s_count;
    private static int s_count;

    public HarborTug() => Log("harbor tug");

    protected string Port { get; init; } = "Porto";

    public override string Kind => $"harbor {base.Kind}";

    public override string Describe() => $"{base.Describe()} of {Port}#{(_id > 0 ? 1 : 0)}";

    public override HarborTug Copy() => new() { Name = Name, Port = Port + "'" };
}
