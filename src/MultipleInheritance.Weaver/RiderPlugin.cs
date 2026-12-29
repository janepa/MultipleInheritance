using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using MultipleInheritance.Shared;

namespace MultipleInheritance.Weaver;

/// <summary>
/// Adds the plugin that comes in the package to the Rider that runs the build. It does what Rider's own installer does:
/// it puts the plugin in Rider's plugins folder and in the list of plugins that need the user's consent. When Rider
/// starts the next time, it asks the user to accept or disable the plugin, and doesn't run it before that.
/// </summary>
public static class RiderPlugin
{
    private const string FolderName = "MultipleInheritance";
    private const string Source = "https://www.nuget.org/packages/MultipleInheritance";

    /// <summary>
    /// Returns what the user has to do before the plugin runs, or nothing when it does. A plugin that the user disabled
    /// stays disabled, and one that is as new as the package's is left alone.
    /// </summary>
    /// <param name="packagedPlugins">The folder in the package that has the plugins, one zip for each Rider release.</param>
    /// <param name="variable">Reads an environment variable. Rider sets some for its builds.</param>
    public static string Add(string packagedPlugins, Func<string, string?> variable)
    {
        bool runs = variable("MultipleInheritanceRiderPlugin") == "true";
        if (RiderFolders.Find(variable) is not { } rider)
        {
            return runs ? "" : "MultipleInheritance needs its plugin in Rider, but didn't find the folder of this Rider's settings. " + ByHand(packagedPlugins);
        }

        string? file = PackagedFor(rider.Build, packagedPlugins);
        if (file is null)
        {
            return runs ? "" : $"This version of the MultipleInheritance package has no plugin for {rider.Name}. Update the package. "
                + "If there is no newer one yet, set the property MultipleInheritanceRiderCheck to false to build without the plugin: Rider then shows errors in code that compiles.";
        }

        string id = Manifest.OfPackage(file)!.Id;
        if (!runs && ReadList(rider.DisabledPlugins).Contains(id))
        {
            return "The MultipleInheritance plugin is disabled in Rider, so Rider shows errors in code that compiles. Enable it under Settings | Plugins | Installed, then restart Rider.";
        }

        try
        {
            bool added = Install(file, rider, variable("MultipleInheritanceRiderPluginVersion"), runs);
            return !runs
                ? "MultipleInheritance added its plugin to Rider, because Rider checks C# with its own engine. Restart Rider, and choose 'Accept' when it asks about the plugin. "
                    + "If you have done that already, the plugin doesn't support this version of Rider: update the package."
                : added ? "MultipleInheritance added a new version of its plugin to Rider. Restart Rider to use it." : "";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return runs ? "" : $"MultipleInheritance needs its plugin in Rider, but couldn't add it: {exception.Message} " + ByHand(packagedPlugins);
        }
    }

    private static string ByHand(string packagedPlugins) =>
        $"In Rider, choose Settings | Plugins, 'Install Plugin from Disk' in the gear menu, and the zip file in {Path.GetFullPath(packagedPlugins)}. Then restart Rider.";

    private static string? PackagedFor(int build, string packagedPlugins) =>
        !Directory.Exists(packagedPlugins) ? null : Directory.GetFiles(packagedPlugins, "*.zip").FirstOrDefault(f => Manifest.OfPackage(f)?.Build == build);

    /// <summary>False when Rider has this version or a newer one, which may still wait for Rider's restart.</summary>
    private static bool Install(string file, RiderFolders rider, string? runningVersion, bool runs)
    {
        // The projects of a solution build in parallel.
        using var mutex = new Mutex(false, "MultipleInheritance.RiderPlugin");
        try
        {
            mutex.WaitOne();
        }
        catch (AbandonedMutexException)
        {
            // Another build was stopped. The mutex is this one's now.
        }

        string? temporary = null;
        try
        {
            Manifest plugin = Manifest.OfPackage(file)!;
            if (!runs)
            {
                NameSource(rider.UpdateSources, plugin.Id);
            }

            IEnumerable<string> installed = !Directory.Exists(rider.Plugins) ? [] : Directory.GetDirectories(rider.Plugins, FolderName + "*")
                .Select(Manifest.OfFolder).Where(m => m?.Id == plugin.Id).Select(m => m!.Version);
            if (installed.Append(runningVersion).OfType<string>().Any(v => !PluginVersion.IsNewer(plugin.Version, v)))
            {
                return false;
            }

            // The list comes first: Rider must never find the plugin without it.
            if (!runs && !ReadList(rider.PluginsWithoutConsent).Contains(plugin.Id))
            {
                File.WriteAllLines(rider.PluginsWithoutConsent, [.. ReadList(rider.PluginsWithoutConsent), plugin.Id]);
            }

            // In a folder of its own: Rider has the files of the running version open. It loads the newest version, which
            // deletes the older ones. The folder appears in one step, so Rider can't find half a plugin.
            temporary = Path.Combine(Path.GetDirectoryName(rider.Plugins)!, $"{FolderName}.{Guid.NewGuid():N}.tmp");
            ZipFile.ExtractToDirectory(file, temporary);
            Directory.CreateDirectory(rider.Plugins);
            Directory.Move(Path.Combine(temporary, FolderName), Path.Combine(rider.Plugins, $"{FolderName}-{plugin.Version}"));
            return true;
        }
        finally
        {
            if (temporary is not null && Directory.Exists(temporary))
            {
                Directory.Delete(temporary, recursive: true);
            }

            mutex.ReleaseMutex();
        }
    }

    /// <summary>
    /// Tells Rider that the plugin comes from this package, in the file that Rider has for plugins that it didn't install
    /// itself. Otherwise it shows a warning that it can't look for updates. It doesn't look for any at this address, as
    /// it isn't one of the user's plugin repositories.
    /// </summary>
    private static void NameSource(string file, string id)
    {
        try
        {
            XElement root = File.Exists(file) ? XElement.Load(file) : new XElement("application");
            if (root.Name != "application" || root.Descendants("entry").Any(e => (string?)e.Attribute("pluginId") == id))
            {
                return;
            }

            XElement component = root.Elements("component").FirstOrDefault(c => (string?)c.Attribute("name") == "PluginUpdateSources")
                ?? Added(root, new XElement("component", new XAttribute("name", "PluginUpdateSources")));
            (component.Element("sources") ?? Added(component, new XElement("sources"))).Add(new XElement(
                "entry",
                new XAttribute("pluginId", id),
                new XElement("updateSource", new XAttribute("host", Source), new XAttribute("isMarketplace", "false"))));

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temporary = file + ".tmp";
            File.WriteAllText(temporary, root.ToString().ReplaceLineEndings("\n"));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
        {
            // Then Rider shows the warning. The plugin works.
        }

        static XElement Added(XElement parent, XElement child)
        {
            parent.Add(child);
            return child;
        }
    }

    private static string[] ReadList(string file) =>
        File.Exists(file) ? [.. File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0)] : [];

    /// <summary>What a plugin says about itself, in META-INF/plugin.xml of its jar file.</summary>
    private sealed record Manifest(string Id, string Version, int Build)
    {
        public static Manifest? OfPackage(string file)
        {
            using ZipArchive package = ZipFile.OpenRead(file);
            ZipArchiveEntry? jar = package.Entries.FirstOrDefault(e => e.FullName.StartsWith(FolderName + "/lib/", StringComparison.Ordinal) && e.Name.EndsWith(".jar", StringComparison.Ordinal));
            return jar is null ? null : OfJar(jar.Open());
        }

        public static Manifest? OfFolder(string folder)
        {
            string library = Path.Combine(folder, "lib");
            return Directory.Exists(library) && Directory.GetFiles(library, "*.jar").FirstOrDefault() is { } jar
                ? OfJar(new FileStream(jar, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                : null;
        }

        private static Manifest? OfJar(Stream stream)
        {
            using var jar = new ZipArchive(stream, ZipArchiveMode.Read);
            if (jar.GetEntry("META-INF/plugin.xml") is not { } entry)
            {
                return null;
            }

            using Stream text = entry.Open();
            XElement root = XElement.Load(text);
            return new Manifest(
                (string?)root.Element("id") ?? "",
                (string?)root.Element("version") ?? "",
                int.TryParse(((string?)root.Element("idea-version")?.Attribute("since-build"))?.Split('.')[0], out int build) ? build : 0);
        }
    }
}

/// <summary>Where a Rider keeps its settings and plugins.</summary>
/// <param name="Name">Such as 'Rider2026.3', the name of its settings folder.</param>
/// <param name="Build">The first part of its build number, such as 263. A plugin is for one of these.</param>
internal sealed record RiderFolders(string Name, int Build, string Config, string Plugins)
{
    /// <summary>One plugin ID in each line. When Rider starts, it asks the user about these and empties the list.</summary>
    public string PluginsWithoutConsent => Path.Combine(Config, "alien_plugins.txt");

    public string DisabledPlugins => Path.Combine(Config, "disabled_plugins.txt");

    /// <summary>Where Rider looks for a new version of each plugin.</summary>
    public string UpdateSources => Path.Combine(Config, "options", "pluginUpdateSources.xml");

    /// <summary>The Rider that runs this build, or null when it can't be found or has never been started.</summary>
    public static RiderFolders? Find(Func<string, string?> variable)
    {
        if (variable("RIDER_BIN_DIR") is not { Length: > 0 } host)
        {
            return null;
        }

        string home = Path.GetFullPath(Path.Combine(host, "..", ".."));
        string? product = new[] { home, Path.Combine(home, "Resources") }.Select(f => Path.Combine(f, "product-info.json")).FirstOrDefault(File.Exists);
        if (product is null)
        {
            return null;
        }

        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(product));
        string name = json.RootElement.GetProperty("dataDirectoryName").GetString()!;
        int build = int.Parse(json.RootElement.GetProperty("buildNumber").GetString()!.Split('.')[0]);

        // The user can move the folders, in files that Rider reads in this order.
        string user = variable(OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME") ?? "";
        Dictionary<string, string> moved = [];
        ReadProperties(variable("RIDER_PROPERTIES"));
        ReadProperties(Path.Combine(home, "bin", "idea.properties"));
        string config = moved.GetValueOrDefault("idea.config.path") ?? DefaultFolder("APPDATA", "XDG_CONFIG_HOME", ".config");
        ReadProperties(Path.Combine(config, "idea.properties"));
        string plugins = moved.GetValueOrDefault("idea.plugins.path")
            ?? (OperatingSystem.IsLinux() && !moved.ContainsKey("idea.config.path") ? DefaultFolder("", "XDG_DATA_HOME", ".local/share") : Path.Combine(config, "plugins"));
        return Directory.Exists(config) ? new RiderFolders(name, build, Path.GetFullPath(config), Path.GetFullPath(plugins)) : null;

        string DefaultFolder(string onWindows, string onLinux, string inHome) => Path.Combine(
            OperatingSystem.IsWindows() ? variable(onWindows) ?? ""
                : OperatingSystem.IsMacOS() ? Path.Combine(user, "Library", "Application Support")
                : variable(onLinux) is { Length: > 0 } folder ? folder : Path.Combine(user, inHome),
            "JetBrains",
            name);

        void ReadProperties(string? file)
        {
            foreach (string line in File.Exists(file) ? File.ReadAllLines(file) : [])
            {
                if (line.Split('=', 2) is [string key, string value] && !key.TrimStart().StartsWith('#'))
                {
                    moved.TryAdd(key.Trim(), value.Trim().Replace(@"\\", @"\")
                        .Replace("${user.home}", user)
                        .Replace("${idea.home.path}", home)
                        .Replace("${idea.config.path}", moved.GetValueOrDefault("idea.config.path")));
                }
            }
        }
    }
}
