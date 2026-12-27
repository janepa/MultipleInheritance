#define HEAVY
#define LIGHT
#undef LIGHT
#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using global::ShippingCompany.Core;
using Parts = System.Collections.Generic;

[assembly: Rated<Barge>(5)]
[module: Rated<Boat>(4)]

// The parts of C# that are old or rarely used. This file has an ordinary namespace, and directives in odd places.
namespace ShippingCompany.App
{
    /// <summary>
    /// Has the operators that <see cref="Vessel"/> doesn't: not <see cref="Vessel.operator +(Vessel, Vessel)"/>, but
    /// <see cref="operator ^(Weight, Weight)"/>. See <see cref="Vessel.this[int]"/>, <see cref="Vessel.Move(double, string)"/>,
    /// <see cref="Vessel.explicit operator double(Vessel)"/>, <see cref="int"/> and <see cref="global::System.Int32.Parse(string)"/>.
    /// <!-- A comment in a comment. -->
    /// <list type="bullet"><item><![CDATA[a < b]]></item></list>
    /// <?hint none?><x:y xmlns:x="urn:x"/>
    /// </summary>
    [type: Rated<Ballast>(1)]
    public class Weight
    {
        public int Kg { get; set; }

        [method: MethodImpl(MethodImplOptions.NoInlining)]
        [return: Rated<Weight>(2)]
        public virtual string Add<[typevar: Rated<Weight>(3)] T>(
            [param: Rated<Weight>(3)] T item, sbyte a = -1, short b = 2, ushort c = 3, uint d = 4, ulong e = ulong.MaxValue, long f = long.MinValue,
            float g = 1.5f, double h = double.NaN, decimal i = 1.10m, char j = '\'', byte k = 0xF, bool l = true, nint m = 7, nuint n = 8,
            string? o = "a\"\n", Flags p = Flags.Busy, DateTime q = default, int? r = null, Vessel? s = null) =>
            string.Create(CultureInfo.InvariantCulture, $"{item} {a} {b} {c} {d} {e} {f} {g} {h} {i} {j} {k} {l} {m} {n} {o?.Length} {p} {q.Year} {r is null} {s is null}");

        public static Weight operator +(Weight weight) => new() { Kg = Math.Abs(weight.Kg) };

        public static Weight operator -(Weight weight) => new() { Kg = -weight.Kg };

        public static Weight operator ~(Weight weight) => new() { Kg = ~weight.Kg };

        public static bool operator !(Weight weight) => weight.Kg == 0;

        public static Weight operator ^(Weight a, Weight b) => new() { Kg = a.Kg ^ b.Kg };

        public static Weight operator %(Weight a, int b) => new() { Kg = a.Kg % b };

        public static Weight operator <<(Weight a, int b) => new() { Kg = a.Kg << b };

        public static Weight operator >>(Weight a, int b) => new() { Kg = a.Kg >> b };

        public static Weight operator >>>(Weight a, int b) => new() { Kg = a.Kg >>> b };

        public static Weight operator &(Weight a, Weight b) => new() { Kg = a.Kg & b.Kg };

        public static Weight operator |(Weight a, Weight b) => new() { Kg = a.Kg | b.Kg };

        public static bool operator true(Weight weight) => weight.Kg != 0;

        public static bool operator false(Weight weight) => weight.Kg == 0;

        public void operator ^=(int b) => Kg ^= b;

        public void operator %=(int b) => Kg %= b;

        public void operator <<=(int b) => Kg <<= b;

        public void operator >>=(int b) => Kg >>= b;

        public void operator >>>=(int b) => Kg >>>= b;

        public void operator --() => Kg--;
    }

    public partial class Ballast : object, Weight
    {
        /** <summary>Defaults that differ from the ones of the base.</summary> */
        public override string Add<T>(T item, sbyte a, short b, ushort c, uint d, ulong e, long f, float g, double h, decimal i, char j, byte k, bool l, nint m, nuint n, string? o, Flags p, DateTime q, int? r, Vessel? s) =>
            "ballast " + base.Add(item, a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p, q, r, s);
    }

    public class Slip
    {
        public virtual string Moor<T>(T? item) => $"{typeof(T).Name}:{item?.ToString() ?? "none"}";

        public virtual string Moor<T>(T?[] items) where T : struct => $"{items.Length} of {typeof(T).Name}";
    }

    public partial class DrySlip : object, Slip
    {
        public override string Moor<T>(T? item) where T : default => "dry " + base.Moor(item);

        public override string Moor<T>(T?[] items) => "dry " + base.Moor(items);
    }

    public interface IGauge
    {
        double Read();
    }

    public readonly ref struct Gauge<T>(T vessel) : IGauge
        where T : Vessel
    {
        public double Read() => vessel.Draft;
    }

    internal static class Workshop
    {
        #region Generic code

        private static double Measure<TGauge, T>(scoped TGauge gauge, T boat)
            where TGauge : IGauge, allows ref struct
            where T : Boat =>
            gauge.Read() + boat.Crew;

        private static unsafe string Bytes<T>(T value) where T : unmanaged
        {
            byte* start = (byte*)&value;
            return $"{sizeof(T)}:{*start}:{start[sizeof(T) - 1]}";
        }

        private static ref readonly T Last<T>(scoped ReadOnlySpan<int> order, ReadOnlySpan<T> boats) where T : Vessel => ref boats[order[^1]];

        #endregion

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_near")]
        private static extern ref Vessel? NearOf(Wreck wreck);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int Twice(int crew) => crew * 2;

        private static string Where([CallerFilePath] string file = "", [CallerLineNumber] int line = 0) => $"{System.IO.Path.GetFileName(file)}:{line}";

        [Conditional("NEVER_DEFINED")]
        private static void Vanish(Report report) => report.Add($"not here");

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Sink(int count)
        {
            for (int i = 0; i < count; i++)
                _ = new Wreck { Name = "wreck" }.Near(new Barge());
        }

        public static void Show(Report report)
        {
            Ballast ballast = new() { Kg = -12 };
            Weight weight = ballast;
            report.Add($"{(+ballast).Kg} {(-ballast).Kg} {(~ballast).Kg} {!ballast} {(ballast ^ weight).Kg} {(weight ^ ballast).Kg} {(ballast % 5).Kg} {(ballast << 2).Kg} {(ballast >> 1).Kg} {(ballast >>> 28).Kg}");
            report.Add($"{(ballast && (Weight)new Ballast { Kg = 4 } ? "both" : "one")} {((Weight)new Ballast() || ballast ? "either" : "none")} {(ballast & ballast).Kg} {(ballast | weight).Kg}");
            ballast.Kg = 77;
            ballast ^= 3;
            ballast %= 50;
            ballast <<= 3;
            ballast >>= 1;
            ballast >>>= 1;
            --ballast;
            report.Add($"{ballast.Kg} {weight.Kg}");
            report.Add($"{weight.Add("x")}");
            report.Add($"{((Weight)ballast).Add(1, k: 3, s: new Barge())}");

            int bits = +0b1100_0011;
            bits ^= 0x0F;
            bits %= 100;
            bits <<= 4;
            bits >>= 1;
            bits >>>= 1;
            --bits;
            ;
            unchecked
            {
                bits += (int)uint.MaxValue ^ (bits >> 2);
            }

            report.Add($"{bits} {(sbyte)bits} {(ushort)bits} {(ulong)(uint)bits} {(short)bits / 3f:0.00}");

            var slip = new DrySlip();
            report.Add($"{slip.Moor<string>(null)}; {((Slip)slip).Moor(5)}; {slip.Moor(new Barge { Name = "b" }.Name)}; {slip.Moor<int>([1, null])}");

            Barge barge = new() { Name = "alias" };
            Parts::List<Barge> barges = [barge, new Wreck { Name = "wreck", Draft = 2 }, global::ShippingCompany.Core.Barge.Build("built")];
            Func<Vessel, string> name = delegate (Vessel vessel) { return vessel.Name; };
            EventHandler moved = delegate { ; };
            barge.Moved += moved;
            barge.Move(by: "crane");
            report.Add($"{string.Join(",", barges.Select(name))} {string.Join(",", from b in barges orderby b.Draft ascending, b.Name descending select b.Draft)}");
            report.Add($"{Measure(new Gauge<Barge>(barge), barge)} {Measure(new Gauge<Vessel>(barges[1]), barges[1])} {Last<Barge>([0, 1], CollectionsMarshal.AsSpan(barges)).Name}");
            report.Add($"{Bytes(258)} {Bytes((byte)3)} {Bytes(new Coordinates(1, 2)).Split(':')[0]} {((Wreck)barges[1]).Near(barge).NearName} {NearOf((Wreck)barges[1])!.Name}");

            Span<int> crews = stackalloc[] { barge.Crew, 5, barges.Sum(b => b.Crew) };
            unsafe
            {
                delegate* unmanaged[Cdecl]<int, int> twice = &Twice;
                fixed (int* first = crews)
                {
                    report.Add($"{twice(*first)} {twice(first[2])} {*(first + 1)}");
                }
            }

            TypedReference typed = __makeref(barge);
            __refvalue(typed, Barge).Crew = 8;
            report.Add($"{__reftype(typed).Name} {__refvalue(typed, Barge).Crew} {barge.Crew}");

#if LIGHT
#error This code isn't built.
            report.Add($"light");
#elif HEAVY && !NEVER_DEFINED
            report.Add($"heavy");
#else
#warning Neither is this.
            report.Add($"neither");
#endif

#pragma warning disable CS0219 // a variable that isn't used
            int unused = 0;
#pragma warning restore CS0219
            Vanish(report);

#pragma checksum "blueprint.txt" "{406EA660-64CF-4C82-B6F0-42D48172A799}" "AB007F1D23D9"
#line 1000 "blueprint.txt"
            report.Add($"{(barges[1] is Wreck { Name: "WRECK" } and Boat ? Where() : "")}");
#line (2, 3) - (2, 40) 13 "drawing.txt"
            string drawing = barges[0] is Wreck or not Barge ? "" : Where();
#line hidden
            report.Add(drawing + " " + (barges[0] is Barge));
#line default

            /* A comment, and three kinds of strings. */
            report.Add($"""{barge.Name} says "hi" """ + """ and "bye" """ + $@"\{barge.Crew}\" + """
                 twice
                """ + """raw"""u8.Length + """
                more
                """u8.Length);

            Sink(3);
            for (int i = 0; i < 50 && Wreck.Sunk < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            report.Add($"{Wreck.Sunk >= 3} {typeof(Workshop).Assembly.GetCustomAttribute<RatedAttribute<Barge>>()!.Stars} {typeof(Workshop).Module.GetCustomAttributes(false).OfType<RatedAttribute<Boat>>().Single().Kind}");
        }
    }
}
