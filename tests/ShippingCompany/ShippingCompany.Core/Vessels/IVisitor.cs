namespace ShippingCompany.Core;

public interface IVisitor<out TResult>
{
    TResult Visit(Vessel vessel);

    TResult VisitTug<TTow>(Tug<TTow> tug) where TTow : Vessel => Visit(tug);
}
