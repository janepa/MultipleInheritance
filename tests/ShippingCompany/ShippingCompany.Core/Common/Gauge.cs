using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace ShippingCompany.Core;

/// <summary>A struct that is changed in place, with ref returns.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Gauge
{
    public int Level;
    public int Limit;

    public Gauge() => Limit = 100;

    public readonly bool IsFull => Level >= Limit;

    public int Fill(int amount) => Level = Math.Min(Limit, Level + amount);

    [UnscopedRef]
    public ref int Raw => ref Level;
}
