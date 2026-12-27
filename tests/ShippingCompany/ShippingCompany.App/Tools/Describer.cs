using System;
using System.Linq;
using ShippingCompany.Core;
using Bag = (string Name, int Count);

namespace ShippingCompany.App;

public sealed class Describer : IVisitor<string>, IVisitor<Bag>
{
    string IVisitor<string>.Visit(Vessel vessel) => $"{vessel.Kind} at {vessel.Draft} m";

    string IVisitor<string>.VisitTug<TTow>(Tug<TTow> tug) => $"tug for {typeof(TTow).Name}, {tug.Count()} towed";

    Bag IVisitor<Bag>.Visit(Vessel vessel) => (vessel.Name, vessel.Crew);
}
