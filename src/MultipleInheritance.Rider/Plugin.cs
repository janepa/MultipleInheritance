using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using JetBrains.Application;
using JetBrains.Application.BuildScript.Application.Zones;
using JetBrains.Application.Parts;
using JetBrains.ReSharper.Feature.Services.Daemon;
using JetBrains.ReSharper.Psi.CSharp;
using MultipleInheritance.Shared;

namespace MultipleInheritance.Rider;

[ZoneMarker]
public sealed class ZoneMarker : IRequire<ILanguageCSharpZone>, IRequire<DaemonZone>;

/// <summary>
/// Extends Rider's C# engine when Rider starts, and tells every build that Rider runs whether that worked: the build
/// processes inherit the variable, and MSBuild reads it as a property. Without it, the package's targets stop the build
/// with MIW008. They compare the version with that of the plugin in the package.
/// </summary>
[ShellComponent(Instantiation.ContainerAsyncAnyThreadSafe)]
public sealed class Plugin
{
    private const string ActiveVariable = "MultipleInheritanceRiderPlugin";
    private const string VersionVariable = "MultipleInheritanceRiderPluginVersion";

    public Plugin()
    {
        EnginePatches.Apply();
        Environment.SetEnvironmentVariable(ActiveVariable, EnginePatches.IsApplied ? "true" : null);
        Environment.SetEnvironmentVariable(VersionVariable, Version);
        DeleteOlderVersions(Version);
    }

    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>The package adds each version in a folder of its own, because a running one can't be replaced.</summary>
    private static void DeleteOlderVersions(string version)
    {
        string assembly = Assembly.GetExecutingAssembly().Location;
        if (assembly.Length == 0 || Path.GetDirectoryName(assembly) is not { } dotnet || Path.GetFileName(dotnet) != "dotnet")
        {
            return; // InspectCode has it elsewhere.
        }

        string own = Path.GetDirectoryName(dotnet)!;
        foreach (string other in Directory.GetDirectories(Path.GetDirectoryName(own)!, "MultipleInheritance*"))
        {
            string otherAssembly = Path.Combine(other, "dotnet", Path.GetFileName(assembly));
            if (other == own || !File.Exists(otherAssembly) || !PluginVersion.IsNewer(version, FileVersionInfo.GetVersionInfo(otherAssembly).ProductVersion ?? "0"))
            {
                continue;
            }

            try
            {
                Directory.Delete(Path.Combine(other, "lib"), recursive: true); // First: without it, Rider ignores the rest.
                Directory.Delete(other, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // In use, by another Rider for example. The next start tries again.
            }
        }
    }
}
