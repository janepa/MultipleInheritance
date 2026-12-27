using System;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public delegate Vessel Builder(string name);

public delegate void Loader(Barge barge, params Span<int> tons);
