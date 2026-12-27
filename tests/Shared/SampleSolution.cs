using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace MultipleInheritance.Tests.Shared;

/// <summary>
/// Copies of the sample projects of MultipleInheritance.Rider.Tests, and of the program in tests/ShippingCompany, in one
/// solution that uses a freshly packed package.
/// A line there that must be reported ends with <c>//! error</c> or <c>//! CS0184</c>.
/// </summary>
internal sealed partial class SampleSolution
{
    public static readonly string[] Projects = ["Valid", "Invalid", "OptedOut", "NoPackage"];

    /// <summary>A large program. The only error is in a file that is added to the copy of the app.</summary>
    public static readonly string[] Program = ["ShippingCompany.Core", "ShippingCompany.App"];

    /// <summary>A project whose package reference a test removes and adds.</summary>
    public const string Toggled = "Toggled";

    /// <summary>A project whose code a test edits, in <c>Edited.cs</c>. The bases are in <c>Bases.cs</c>.</summary>
    public const string Edited = "Edited";

    /// <summary>An application that a test debugs (WinExe: without a window), in <c>Program.cs</c> and <c>Plain.cs</c>.</summary>
    public const string Started = "Started";

    public static readonly string Repository = typeof(SampleSolution).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "Repository").Value!;

    /// <summary>
    /// Where this test project builds the package. A folder of its own, because Visual Studio runs all test projects at the
    /// same time, and the user may be building meanwhile.
    /// </summary>
    public static readonly string BuildFolder = Path.Combine(Repository, "artifacts", "ide-tests", typeof(SampleSolution).Assembly.GetName().Name!);

    /// <summary>Packed once, also for several solutions.</summary>
    private static readonly Lazy<(string Folder, string Version)> Package = new(Pack);

    private static readonly string[] All = [.. Projects, .. Program, Toggled, Edited, Started];

    private readonly string _ide;
    private readonly string _samples;

    /// <param name="ide">The name of the IDE in the marks that are only for one: <c>//! error (Rider only: why)</c>.</param>
    /// <param name="work">The folder for the copies. It is emptied.</param>
    public SampleSolution(string ide, string work)
    {
        _ide = ide;
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        // The same place relative to the samples folder, which the project Valid refers to.
        string original = Path.Combine(Repository, "tests", "MultipleInheritance.Rider.Tests");
        _samples = Path.Combine(work, "tests", "MultipleInheritance.Rider.Tests");
        Copy(Path.Combine(Repository, "samples", "MultipleInheritance.Examples"), Path.Combine(work, "samples", "MultipleInheritance.Examples"), "*.cs");
        Copy(original, _samples, "Directory.*");
        foreach (string project in Projects)
        {
            Copy(Path.Combine(original, project), Path.Combine(_samples, project), "*.cs*");
        }

        foreach (string project in Program)
        {
            string from = Path.Combine(Repository, "tests", "ShippingCompany", project);
            foreach (string folder in FoldersOf(from))
            {
                Copy(folder, Path.Combine(_samples, project, Path.GetRelativePath(from, folder)), "*.cs*");
            }
        }

        // Shows that the IDE has looked at the app, so that no other errors there means something.
        File.WriteAllText(Path.Combine(_samples, Program[^1], "Wrong.cs"), /*lang=c#-test*/ """
            public static class Wrong { public static string Text => new ShippingCompany.App.HarborTug().Draft; } //! error
            """);

        // The projects take the version from an environment variable, but the IDE may not get those of this process.
        string props = Path.Combine(_samples, "Directory.Build.props");
        File.WriteAllText(props, File.ReadAllText(props)
            .Replace("$(PackageUnderTest)", Version)
            .Replace("!= 'NoPackage'", $"!= 'NoPackage' and '$(MSBuildProjectName)' != '{Toggled}'"));
        File.WriteAllText(Path.Combine(_samples, "nuget.config"), $"""
            <configuration>
              <packageSources><clear /><add key="feed" value="{Package.Value.Folder}" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
              <config><add key="globalPackagesFolder" value="{Path.Combine(work, "packages")}" /></config>
            </configuration>
            """);

        Directory.CreateDirectory(Path.Combine(_samples, Toggled));
        File.WriteAllText(Path.Combine(_samples, Toggled, "Toggled.cs"), /*lang=c#-test*/ """
            public class Car { }
            public class Boat { public int Draft; }
            public partial class Amphibian : Car, Boat { }
            public static class Uses { public static int Draft(Amphibian a) => a.Draft; }
            """);
        ReferencePackage(true);
        Directory.CreateDirectory(Path.Combine(_samples, Edited));
        File.WriteAllText(Path.Combine(_samples, Edited, Edited + ".csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_samples, Edited, "Bases.cs"), /*lang=c#-test*/ """
            public class Car { }
            public class Boat
            {
                public virtual void Sail() { }
                public virtual void Anchor() { }
                public string Draft { get; set; } = "";
            }
            public class Plane { public void Fly() { } }
            """);
        File.WriteAllText(Path.Combine(_samples, Edited, "Edited.cs"), /*lang=c#-test*/ """
            public partial class Amphibian : Car, Boat
            {
                public override void Sail() => base.Sail();
                // more
            }

            internal class Ferry : Amphibian
            {
                // derived
            }
            """);
        Directory.CreateDirectory(Path.Combine(_samples, Started));
        File.WriteAllText(Path.Combine(_samples, Started, Started + ".csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>WinExe</OutputType>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_samples, Started, "Program.cs"), /*lang=c#-test*/ """
            using System;

            public class Car { public int Seats = 4; }
            public class Boat { public int Draft = 2; public string Sail() => "sails"; }
            public partial class Amphibian : Car, Boat { public Amphibian() { } }

            public static class Program
            {
                public static void Main()
                {
                    object vehicle = new Amphibian();
                    bool floats = vehicle is Boat; // the build rewrites and weaves this
                    string text = vehicle switch
                    {
                        Boat boat => boat.Sail(),
                        _ => "sinks",
                    };
                    var amphibian = (Amphibian)vehicle;
                    string described = Plain.Describe(vehicle);
                    Console.WriteLine(text + floats + amphibian.Draft + described); // stop here
                }
            }
            """);
        // This file only needs the weaver, not the rewriter.
        File.WriteAllText(Path.Combine(_samples, Started, "Plain.cs"), /*lang=c#-test*/ """
            public static class Plain
            {
                public static string Describe(object vehicle)
                {
                    return "first " + (vehicle is Boat);
                }
            }
            """);
        FullName = Path.Combine(_samples, "Samples.slnx");
        File.WriteAllText(FullName, $"<Solution>{string.Concat(All.Select(p => $"<Project Path=\"{p}/{p}.csproj\" />"))}</Solution>");
        Run("dotnet", $"restore \"{FullName}\"");
    }

    public string Version => Package.Value.Version;

    public string FullName { get; }

    public IEnumerable<string> SourceFiles => All.SelectMany(p => FoldersOf(Path.Combine(_samples, p))).SelectMany(f => Directory.GetFiles(f, "*.cs"));

    public string PathOf(string project, string file) => Path.Combine(_samples, project, file);

    /// <summary>The name of the project that a source file is in.</summary>
    public string ProjectOf(string file) => Path.GetRelativePath(_samples, file).Split('/', '\\')[0];

    /// <summary>What must be reported in the code as it is.</summary>
    public IEnumerable<Problem> Expected =>
        from file in SourceFiles
        from line in File.ReadLines(file).Select((text, index) => (Mark: Mark.Match(text), Number: index + 1))
        where line.Mark.Success && (line.Mark.Groups[2].Value == "" || line.Mark.Groups[2].Value == _ide)
        select new Problem(ProjectOf(file), Path.GetFileName(file), line.Number, line.Mark.Groups[1].Value);

    [GeneratedRegex(@"//! (\w+)(?: \((compiler|Rider) only)?")]
    private static partial Regex Mark { get; }

    /// <summary>Saves the project <see cref="Toggled"/> with or without the package, as an editor does.</summary>
    public void ReferencePackage(bool reference) => File.WriteAllText(Path.Combine(_samples, Toggled, Toggled + ".csproj"), $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <ItemGroup>
            {(reference ? $"<PackageReference Include=\"MultipleInheritance\" Version=\"{Version}\" />" : "")}
          </ItemGroup>
        </Project>
        """);

    private static (string Folder, string Version) Pack()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "package"), version = $"0.0.0-test.{DateTime.UtcNow:yyyyMMddHHmmss}";
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        string project = Path.Combine(Repository, "src", "MultipleInheritance.Package");
        Run("dotnet", $"pack \"{project}\" -c Release -o \"{folder}\" --artifacts-path \"{BuildFolder}\" -p:Version={version} -v q -nologo");
        return (folder, version);
    }

    /// <summary>The folder of a project and those in it that have source code.</summary>
    private static IEnumerable<string> FoldersOf(string project) =>
        Directory.GetDirectories(project).Where(f => Path.GetFileName(f) is not ("bin" or "obj")).Prepend(project);

    private static void Copy(string from, string to, string pattern)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from, pattern))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
    }

    public static void Run(string program, string arguments)
    {
        using Process process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, UseShellExecute = false })!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"'{program} {arguments}' failed:\n{output}");
        }
    }
}

/// <summary>A line that is reported. <paramref name="Id"/> is <c>error</c>, or the id of a warning.</summary>
internal sealed record Problem(string Project, string File, int Line, string Id)
{
    /// <summary>The warnings that the package is about, by their text: Visual Studio and Rider don't give their ids to other programs.</summary>
    private static readonly (string Text, string Id)[] Warnings =
    [
        ("The given expression is never of the provided", "CS0184"),
        ("The switch expression does not handle", "CS8509"),
        ("The 'switch' expression does not handle", "CS8509"),
        ("An expression of type", "CS8794"),
        ("Suspicious ", "SuspiciousTypeConversion.Global"),
    ];

    private const string ChangesCopy = "' changes a copy of '";
    private const string PassedBase = "' passed in here is an object of its own";
    private const string NotDisposed = "' disposes its base class '";
    private const string AmbiguousInterface = "' is implemented by both '";
    private const string HidesNothing = "does not hide an accessible member"; // the compiler's text
    private const string RedundantNew = "The keyword 'new' is redundant"; // Rider's
    private const string AbstractMembers = "' of its abstract base '";
    private const string HiddenMember = "' of the embedded base '";
    private const string LostAccessor = "' accessor, so '";
    private const string SharedBaseClass = "' twice, from '";

    /// <summary>What an IDE shows, or null for a warning that has nothing to do with the package.</summary>
    public static Problem? Create(string project, string file, int line, bool isError, string text)
    {
        string? id = isError ? "error"
            : text.Contains(ChangesCopy, StringComparison.Ordinal) ? "MI0014"
            : text.Contains(PassedBase, StringComparison.Ordinal) ? "MI0015"
            : text.Contains(NotDisposed, StringComparison.Ordinal) ? "MI0016"
            : text.Contains(AmbiguousInterface, StringComparison.Ordinal) ? "MI0017"
            : text.Contains(AbstractMembers, StringComparison.Ordinal) ? "MI0019"
            : text.Contains(HiddenMember, StringComparison.Ordinal) ? "MI0020"
            : text.Contains(LostAccessor, StringComparison.Ordinal) ? "MI0021"
            : text.Contains(SharedBaseClass, StringComparison.Ordinal) ? "MI0023"
            : text.Contains(HidesNothing, StringComparison.Ordinal) || text.StartsWith(RedundantNew, StringComparison.Ordinal) ? "CS0109"
            : Warnings.FirstOrDefault(w => text.StartsWith(w.Text, StringComparison.Ordinal)).Id;
        return id is null ? null : new Problem(project, file, line, id);
    }

    /// <summary>The same for an IDE that does give the ids.</summary>
    public static Problem? CreateById(string project, string file, int line, bool isError, string id) =>
        isError ? new Problem(project, file, line, "error")
        : id.StartsWith("MI", StringComparison.Ordinal) || id == "CS0109" || Warnings.Any(w => w.Id == id) ? new Problem(project, file, line, id)
        : null;
}
