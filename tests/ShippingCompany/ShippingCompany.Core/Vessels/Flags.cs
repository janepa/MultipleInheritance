using System;

namespace ShippingCompany.Core;

[Flags]
public enum Flags : byte
{
    None = 0,
    Moored = 1,
    Loaded = 1 << 1,
    Towing = 1 << 2,
    Busy = Loaded | Towing,
}
