using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace ShippingCompany.App;

// A made-up shipping company that uses nearly every feature of C# together with multiple inheritance. It prints a report,
// which must be the one in Report.txt. ShippingCompanyTests also compiles the same code with real base classes and compares.

public static partial class Office
{
    public static async Task WriteAsync(TextWriter output)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var report = new Report(output);
        report.Section("Fleet", Fleet.Show);
        report.Section("Type tests", Fleet.TestTypes);
        report.Section("Members", Fleet.UseMembers);
        report.Section("Warehouse", Warehouse.Show);
        report.Section("Constraints", Warehouse.UseConstraints);
        report.Section("Collections", Warehouse.UseCollections);
        report.Section("Patterns", Harbor.Match);
        report.Section("Delegates", Harbor.UseDelegates);
        report.Section("Statements", Harbor.UseStatements);
        report.Section("Expressions", Harbor.UseExpressions);
        report.Section("Queries", Routes.Query);
        await report.SectionAsync("Async", Routes.RunAsync);
        await report.SectionAsync("Registry", Routes.UseRegistryAsync);
        report.Section("Memory", Reports.UseMemory);
        report.Section("Text", Reports.Format);
        report.Section("Records", Reports.UseRecords);
        report.Section("Workshop", Workshop.Show);
        await SeveralBasesAsync(report);
    }

    /// <summary>In the folder Machines, which can't be compiled with real base classes.</summary>
    private static ValueTask SeveralBasesAsync(Report report)
    {
        ValueTask done = default;
        AddSeveralBases(report, ref done);
        return done;
    }

    static partial void AddSeveralBases(Report report, ref ValueTask done);
}
