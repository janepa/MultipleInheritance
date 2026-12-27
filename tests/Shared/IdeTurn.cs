using System;
using System.IO;
using System.Threading;

namespace MultipleInheritance.Tests.Shared;

/// <summary>
/// Limits how many IDEs run at once, in all test projects together: Visual Studio runs the projects at the same time, and
/// each IDE takes a few gigabytes of memory.
/// </summary>
internal static class IdeTurn
{
    /// <summary>One for each 8 GB of memory, but no more than four.</summary>
    private static readonly int Limit = (int)Math.Clamp(Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (8.0 * (1 << 30))), 1, 4);

    /// <summary>Waits until another IDE may start. Its turn ends when the result is disposed.</summary>
    /// <remarks>Files, because Windows closes them when a test run is stopped, so that its turns end too.</remarks>
    public static IDisposable Wait()
    {
        string folder = Path.Combine(SampleSolution.Repository, "artifacts", "ide-tests");
        Directory.CreateDirectory(folder);
        for (int i = 0; ; i = (i + 1) % Limit)
        {
            try
            {
                return new FileStream(Path.Combine(folder, $"turn{i + 1}.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (i < Limit - 1)
            {
                // taken: try the next one
            }
            catch (IOException)
            {
                Thread.Sleep(200);
            }
        }
    }
}
