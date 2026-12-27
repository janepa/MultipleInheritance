namespace ShippingCompany.Core;

public interface ICargoCarrier
{
    double Load { get; set; }

    double Lift(double tons);

    string Report() => $"carrier with {Load} t";
}
