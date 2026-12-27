using ShippingCompany.Core;

namespace ShippingCompany.App;

public class Crew(Boat boat)
{
    public Boat Boat { get; } = boat;

    public static string Class => "crew";

    public string Greet(Vessel other) => $"{Boat.Name} greets {other.Name}";

    public virtual Boat Swap(Vessel other) => other as Boat ?? Boat;
}
