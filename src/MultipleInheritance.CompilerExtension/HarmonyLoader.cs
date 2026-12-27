using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace MultipleInheritance.CompilerExtension;

/// <summary>
/// Supplies Harmony from this assembly's resources. Analyzer hosts load dependencies only from the
/// analyzer's own folder, and IDEs shadow-copy analyzers one file at a time, so a separate
/// 0Harmony.dll next to this one would not reliably be found.
/// </summary>
internal static class HarmonyLoader
{
    private static readonly object Lock = new();
    private static int _registered;
    private static Assembly? _harmony;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
        {
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }
    }

    private static Assembly? Resolve(object? sender, ResolveEventArgs args)
    {
        if (new AssemblyName(args.Name).Name != "0Harmony")
        {
            return null;
        }

        lock (Lock)
        {
            if (_harmony is not null)
            {
                return _harmony;
            }

            // net8.0 build: .NET 8 and later (compiler, compiler server, VS Code, VS out-of-process).
            // net472 build: Visual Studio's own .NET Framework process.
            bool framework = RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.Ordinal);
            string resource = framework ? "Harmony.netfx.dll" : "Harmony.netcore.dll";
            using Stream? stream = typeof(HarmonyLoader).Assembly.GetManifestResourceStream(resource);
            if (stream is null)
            {
                return null;
            }

            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            _harmony = Assembly.Load(buffer.ToArray());
            return _harmony;
        }
    }
}
