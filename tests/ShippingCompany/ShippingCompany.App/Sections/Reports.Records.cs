using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public static partial class Reports
{
    public static void UseRecords(Report report)
    {
        var invoice = new Invoice("17", 100) { Customer = "Ana", Stamps = ["paid"] };
        Invoice copy = invoice with { Number = "18", Customer = "Ben" };
        Document document = copy;
        report.Add($"{document.Print()}; {invoice.Print()}; {copy.Customer}");
        report.Add($"{invoice == copy} {invoice == (copy with { Number = "17", Customer = "Ana" })} {invoice.Equals((Document)invoice)}");

        var notice = new Notice { Subject = "storm", Copies = 2 };
        Notice urgent = notice with { IsUrgent = true };
        Letter letter = urgent;
        report.Add($"{notice.Head} {letter.Head} {notice == urgent} {notice == urgent with { IsUrgent = false }} {(urgent with { Copies = 5 }).Head}");
        report.Add($"{notice.GetHashCode() == (notice with { }).GetHashCode()} {new HashSet<Notice> { notice, notice with { }, urgent }.Count}");
        var warning = new Warning(3) { Subject = "ice", IsUrgent = true };
        Letter again = warning with { Level = 4, Subject = "fog" };
        report.Add($"{warning.Head} {again.Head} {again is Warning { Level: 4, Subject: ['f', ..] }}");

        Coordinates position = new(3, 4);
        report.Add($"{position.Length} {position} {-position == new Coordinates(-3, -4)} {Coordinates.Origin == default}");
        Money[] bills = [1.5m, Money.FromCents(250), new(3)];
        report.Add($"{bills.Total()} {bills.Max()} {bills[0].Discount(50)} {bills[0].IsFree} {bills[2] * 3} {(int)bills[1]}");

        string json = JsonSerializer.Serialize(new Crate<int> { Content = 4 });
        report.Add($"{json} {JsonSerializer.Deserialize<Crate<int>>(json)!.Content}");
    }
}
