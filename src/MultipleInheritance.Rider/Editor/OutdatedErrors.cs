using System;
using System.Linq;
using JetBrains.Application.Parts;
using JetBrains.Application.PersistentMap;
using JetBrains.Application.Threading;
using JetBrains.DataFlow;
using JetBrains.Lifetimes;
using JetBrains.ProjectModel;
using JetBrains.ProjectModel.Caches;
using JetBrains.ReSharper.Daemon;
using JetBrains.ReSharper.Psi.Modules;
using JetBrains.Threading;
using JetBrains.Util;
using JetBrains.Util.PersistentMap;

namespace MultipleInheritance.Rider.Editor;

/// <summary>
/// Rider keeps the errors that it found in a solution when it closes, also those from before the plugin was added or
/// updated. So the first time that a version of the plugin sees a solution which uses the package, all files are analyzed again,
/// as with <c>Reanalyze All</c> in the window Problems.
/// </summary>
[SolutionComponent(Instantiation.ContainerAsyncAnyThreadSafe)]
public sealed class OutdatedErrors
{
    private const string Key = "PluginVersion";

    private static readonly ILogger Logger = JetBrains.Util.Logging.Logger.GetLogger(typeof(OutdatedErrors));

    public OutdatedErrors(
        Lifetime lifetime, IShellLocks locks, ISolutionCaches caches, IPsiModules modules, SolutionAnalysisConfiguration configuration, SolutionAnalysisService analysis)
    {
        // The old errors are there once Rider has loaded them. It never does if the analysis of the solution is off.
        configuration.Loaded.WhenTrue(lifetime, _ => locks.ExecuteOrQueueReadLockEx(lifetime, "MultipleInheritance.OutdatedErrors", () =>
        {
            try
            {
                IPersistentSortedMap<string, string> state = caches.Db.GetMap(
                    "MultipleInheritance", UnsafeMarshallers.UnicodeStringMarshaller, UnsafeMarshallers.UnicodeStringMarshaller);
                if (!modules.GetSourceModules().Any(Package.IsUsedBy) || state.TryGetValue(Key, out string? seen) && seen == Plugin.Version)
                {
                    return;
                }

                analysis.ReanalyzeAll();
                state[Key] = Plugin.Version;
                Logger.Info("Analyzing the solution again: version {0} of the plugin is new to it", Plugin.Version);
            }
            catch (Exception e) when (!e.IsOperationCanceled())
            {
                Logger.Error(e);
            }
        }));
    }
}
