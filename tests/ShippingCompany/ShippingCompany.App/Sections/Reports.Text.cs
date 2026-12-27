using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Reports
{
    private static ReadOnlySpan<byte> Header => "SHIP"u8;

    public static void Format(Report report)
    {
        RoyalFlagship ship = Fleet.NewFlagship();
        Vessel vessel = ship;
        string page = $$"""
            {
              "ship": "{{ship.Name}}",
              "draft": {{vessel.Draft.ToString("0.00", CultureInfo.InvariantCulture)}},
              "decks": [{{string.Join(", ", new[] { 1, 2 }.Select(i => $"\"{ship[i]}\""))}}]
            }
            """;
        report.Add(page.ReplaceLineEndings("").Length);
        using JsonDocument parsed = JsonDocument.Parse(page);
        report.Add($"{parsed.RootElement.GetProperty("ship").GetString()} {parsed.RootElement.GetProperty("decks")[1]}");
        report.Add($"{ship} [{ship,-10:K}] {ship.Value:N1} {(vessel is IFormattable f ? f.ToString("K", null).Length : 0)}");
        report.Add($"\e[1m{'\x41'}\u0042{@"c:\ships"}{ship.Name[^2..]}".Replace("\e[1m", ""));

        var text = new StringBuilder();
        text.Append(vessel.Name).AppendLine().Append(CultureInfo.InvariantCulture, $"{ship.Draft:0.0}");
        report.Add($"{text.Replace("\r", "").Replace("\n", "/")}");
        report.Add($"{string.Concat(Encoding.UTF8.GetString(Header).Reverse())} {Money.Parse("12.5", CultureInfo.InvariantCulture)} {0b1010_1010:X} {1_000.5e1:0}");

        MethodInfo describe = typeof(RoyalFlagship).GetMethod(nameof(Vessel.Describe))!;
        report.Add($"{describe.Invoke(ship, null)} {typeof(Boat).GetCustomAttribute<RatedAttribute<Vessel>>()?.Stars} {typeof(Boat).GetCustomAttribute<RatedAttribute<Vessel>>()?.Kind}");
        report.Add($"{Where()} {Checked(ship.Crew > 5)}");

        static string Where([CallerMemberName] string member = "", [CallerLineNumber] int line = 0) => $"{member} {line > 10}";

        static string Checked(bool value, [CallerArgumentExpression(nameof(value))] string? expression = null) => $"{expression}={value}";
    }
}
