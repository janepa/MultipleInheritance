using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using MultipleInheritance.SourceGenerator;
using MultipleInheritance.Weaver;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>What the package does in Rider until its plugin runs: it adds the plugin, and tells the user to restart Rider.</summary>
public sealed class RiderPluginTests : IDisposable
{
    private const string Id = "org.janepa.multipleinheritance";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mi-rider-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _variables = [];

    public RiderPluginTests()
    {
        Directory.CreateDirectory(Config);
        Directory.CreateDirectory(Packaged);
        Write("Rider/product-info.json", """{ "dataDirectoryName": "Rider2026.3", "buildNumber": "263.9005.99" }""");
        Write("idea.properties", $"# My folders\nidea.config.path={Config.Replace(@"\", @"\\")}\nidea.plugins.path=${{idea.config.path}}/plugins\n");
        _variables["RIDER_BIN_DIR"] = Path.Combine(_folder, "Rider", "lib", "ReSharperHost");
        _variables["RIDER_PROPERTIES"] = Path.Combine(_folder, "idea.properties");
        Package("1.1.0", 263);
    }

    private string Config => Path.Combine(_folder, "config");

    private string Packaged => Path.Combine(_folder, "package");

    private string WithoutConsent => Path.Combine(Config, "alien_plugins.txt");

    private string Sources => Path.Combine(Config, "options", "pluginUpdateSources.xml");

    private string[] Installed => !Directory.Exists(Path.Combine(Config, "plugins"))
        ? []
        : [.. Directory.GetDirectories(Path.Combine(Config, "plugins")).Select(f => Path.GetFileName(f)).Order()];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Plugin_IsAdded_AndWaitsForTheUsersConsent()
    {
        Assert.Contains("Restart Rider, and choose 'Accept'", Add());

        Assert.Equal(["MultipleInheritance-1.1.0"], Installed);
        Assert.True(File.Exists(Path.Combine(Config, "plugins", "MultipleInheritance-1.1.0", "lib", "plugin.jar")));
        Assert.Equal([Id], File.ReadAllLines(WithoutConsent));
        Assert.Equal(["options", "plugins"], Directory.GetDirectories(Config).Select(Path.GetFileName).Order()); // no temporary folder stays
    }

    [Fact]
    public void OtherPluginsWithoutConsent_StayInTheList()
    {
        File.WriteAllLines(WithoutConsent, ["other.plugin"]);

        Add();

        Assert.Equal(["other.plugin", Id], File.ReadAllLines(WithoutConsent));
    }

    /// <summary>Otherwise Rider warns that it doesn't know where the plugin came from.</summary>
    [Fact]
    public void PackageIsNamed_AsTheSourceOfThePlugin()
    {
        Add();

        Assert.Equal($"""
            <application>
              <component name="PluginUpdateSources">
                <sources>
                  <entry pluginId="{Id}">
                    <updateSource host="https://www.nuget.org/packages/MultipleInheritance" isMarketplace="false" />
                  </entry>
                </sources>
              </component>
            </application>
            """.ReplaceLineEndings("\n"), File.ReadAllText(Sources));
    }

    [Theory]
    [InlineData("""<application><component name="PluginUpdateSources"><sources><entry pluginId="other.plugin"><updateSource /></entry></sources></component></application>""", 2)]
    [InlineData("""<application><component name="PluginUpdateSources" /></application>""", 1)]
    [InlineData($"""<application><component name="PluginUpdateSources"><sources><entry pluginId="{Id}"><updateSource /></entry></sources></component></application>""", 1)]
    public void OtherSources_Stay(string content, int count)
    {
        Write("config/options/pluginUpdateSources.xml", content);

        Add();

        XElement[] entries = [.. XElement.Load(Sources).Descendants("entry")];
        Assert.Equal(count, entries.Length);
        Assert.All(XElement.Parse(content).Descendants("entry"), e => Assert.Contains(entries, n => XNode.DeepEquals(n, e)));
    }

    [Fact]
    public void DamagedSourceFile_IsLeftAlone()
    {
        Write("config/options/pluginUpdateSources.xml", "<application");

        Assert.Contains("Restart Rider", Add());

        Assert.Equal("<application", File.ReadAllText(Sources));
        Assert.Single(Installed);
    }

    /// <summary>Rider empties the list when it asks. If the plugin still doesn't run, for example in an unknown Rider, it must not ask each time.</summary>
    [Fact]
    public void AddedPlugin_IsNotAskedAboutAgain()
    {
        Add();
        File.Delete(WithoutConsent);

        Assert.Contains("If you have done that already", Add());

        Assert.False(File.Exists(WithoutConsent));
    }

    [Fact]
    public void DisabledPlugin_StaysDisabled()
    {
        File.WriteAllLines(Path.Combine(Config, "disabled_plugins.txt"), [Id]);

        Assert.Contains("disabled in Rider", Add());

        Assert.Empty(Installed);
        Assert.False(File.Exists(WithoutConsent));
    }

    [Theory]
    [InlineData("1.0.0", true)]
    [InlineData("1.1.0-beta.2", true)]
    [InlineData(null, true)]
    [InlineData("1.1.0", false)]
    [InlineData("1.1.1-beta.1", false)]
    [InlineData("1.10.0", false)]
    public void RunningPlugin_IsUpdated_WhenThePackageHasANewerOne(string? running, bool updated)
    {
        _variables["MultipleInheritanceRiderPlugin"] = "true";
        _variables["MultipleInheritanceRiderPluginVersion"] = running;

        string advice = Add();

        Assert.Equal(updated ? ["MultipleInheritance-1.1.0"] : [], Installed);
        Assert.Equal(updated, advice.Contains("a new version of its plugin"));
        Assert.False(File.Exists(WithoutConsent)); // The user has accepted this plugin.
        Assert.Equal("", Add());
    }

    [Fact]
    public void PluginThatTheUserInstalled_IsLeftAlone()
    {
        ZipFile.ExtractToDirectory(Directory.GetFiles(Packaged).Single(), Path.Combine(Config, "plugins"));

        Add();

        Assert.Equal(["MultipleInheritance"], Installed);
    }

    [Fact]
    public void EachRider_GetsItsOwnPlugin()
    {
        Package("1.1.0", 271);
        Write("Rider/product-info.json", """{ "dataDirectoryName": "Rider2027.1", "buildNumber": "271.100.1" }""");
        Add();
        Assert.Contains("since-build=\"271\"", Manifest(Path.Combine(Config, "plugins", "MultipleInheritance-1.1.0", "lib", "plugin.jar")));

        Write("Rider/product-info.json", """{ "dataDirectoryName": "Rider2027.2", "buildNumber": "272.100.1" }""");
        Assert.Contains("has no plugin for Rider2027.2", Add());
    }

    [Fact]
    public void UnknownFolders_AreLeftAlone()
    {
        _variables.Remove("RIDER_BIN_DIR");
        Assert.Contains("Install Plugin from Disk", Add());

        _variables["RIDER_BIN_DIR"] = Path.Combine(_folder, "Rider", "lib", "ReSharperHost");
        Directory.Delete(Config);
        Assert.Contains("Install Plugin from Disk", Add());
        Assert.False(Directory.Exists(Config));
    }

    /// <summary>Without settings of its own, Rider has its folders where the operating system wants them.</summary>
    [Fact]
    public void DefaultFolders_AreFound()
    {
        _variables.Remove("RIDER_PROPERTIES");
        foreach (string name in new[] { "USERPROFILE", "HOME" })
        {
            _variables[name] = _folder;
        }

        _variables["APPDATA"] = Path.Combine(_folder, "Roaming");
        string config = Path.Combine(
            _folder, OperatingSystem.IsWindows() ? "Roaming" : OperatingSystem.IsMacOS() ? "Library/Application Support" : ".config", "JetBrains", "Rider2026.3");
        Directory.CreateDirectory(config);

        Add();

        string plugins = OperatingSystem.IsLinux() ? Path.Combine(_folder, ".local/share/JetBrains/Rider2026.3") : Path.Combine(config, "plugins");
        Assert.True(Directory.Exists(Path.Combine(plugins, "MultipleInheritance-1.1.0")));
        Assert.Equal([Id], File.ReadAllLines(Path.Combine(config, "alien_plugins.txt")));
    }

    [Fact]
    public void ProjectsBuildingInParallel_AddItOnce()
    {
        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => Assert.Contains("Restart Rider", Add()));

        Assert.Equal(["MultipleInheritance-1.1.0"], Installed);
        Assert.Equal([Id], File.ReadAllLines(WithoutConsent));
    }

    [Theory]
    [InlineData("true", 1)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public async Task Editor_SaysToRestartRider_OnlyWhileThePluginIsMissing(string? missing, int count)
    {
        // The interface is in the part that the generator writes.
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Test",
            [
                CSharpSyntaxTree.ParseText("public class Boat; public partial class AmphibiousCar; public class Duck : AmphibiousCar;", path: "a.cs", cancellationToken: TestContext.Current.CancellationToken),
                CSharpSyntaxTree.ParseText("partial class AmphibiousCar : MultipleInheritance.IMultipleInheritance;", path: "AmphibiousCar.Inherits.g.cs", cancellationToken: TestContext.Current.CancellationToken),
            ],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), MetadataReference.CreateFromFile(typeof(IMultipleInheritance).Assembly.Location)]);

        ImmutableArray<Diagnostic> found = await compilation
            .WithAnalyzers([new RiderPluginAnalyzer()], new AnalyzerOptions([], new Options(missing)))
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(count, found.Length);
        Assert.All(found, d => Assert.Contains("'AmphibiousCar'", d.GetMessage()));
        Assert.All(found, d => Assert.Equal(("MI0022", "a.cs"), (d.Id, d.Location.SourceTree!.FilePath)));
    }

    private string Add() => RiderPlugin.Add(Packaged, _variables.GetValueOrDefault);

    /// <summary>A plugin as BuildRiderPlugin packs it: a zip file with a jar file that has the manifest.</summary>
    private void Package(string version, int build)
    {
        using ZipArchive package = ZipFile.Open(Path.Combine(Packaged, $"MultipleInheritance.Rider.{version}-{build}.zip"), ZipArchiveMode.Create);
        using (package.CreateEntry("MultipleInheritance/dotnet/MultipleInheritance.Rider.dll").Open())
        {
        }

        using var jar = new ZipArchive(package.CreateEntry("MultipleInheritance/lib/plugin.jar").Open(), ZipArchiveMode.Create);
        using var manifest = new StreamWriter(jar.CreateEntry("META-INF/plugin.xml").Open());
        manifest.Write($"""<idea-plugin><id>{Id}</id><version>{version}</version><idea-version since-build="{build}" until-build="{build}.*" /></idea-plugin>""");
    }

    private static string Manifest(string jar)
    {
        using ZipArchive archive = ZipFile.OpenRead(jar);
        using var manifest = new StreamReader(archive.GetEntry("META-INF/plugin.xml")!.Open());
        return manifest.ReadToEnd();
    }

    private void Write(string file, string text)
    {
        string path = Path.Combine(_folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private sealed class Options(string? missing) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Global(missing);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

        private sealed class Global(string? missing) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) =>
                (value = key == "build_property.MultipleInheritanceRiderPluginMissing" ? missing : null) is not null;
        }
    }
}
