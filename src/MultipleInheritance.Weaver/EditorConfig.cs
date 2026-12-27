using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace MultipleInheritance.Weaver;

/// <summary>
/// The settings of the user's <c>.editorconfig</c> files for the rewritten copies. The compiler finds the settings of a file
/// by its path, and the copies are in the obj folder.
/// </summary>
internal static class EditorConfig
{
    public static AnalyzerConfigSet Read(IEnumerable<string> configFiles) =>
        AnalyzerConfigSet.Create(configFiles.Where(File.Exists).Select(path => AnalyzerConfig.Parse(File.ReadAllText(path), path)).ToList());

    /// <summary>An <c>.editorconfig</c> for the folder above the copies, with what applies to the original of each.</summary>
    /// <param name="files">The folder of each copy, and the path of its original.</param>
    public static string ForCopies(AnalyzerConfigSet configs, IEnumerable<(string Folder, string Original)> files)
    {
        var text = new StringBuilder("root = true\n");
        foreach ((string folder, string original) in files)
        {
            AnalyzerConfigOptionsResult options = configs.GetOptionsForSourcePath(original);
            text.Append($"\n[{folder}/*]\n");
            foreach ((string id, ReportDiagnostic severity) in options.TreeOptions.OrderBy(o => o.Key, System.StringComparer.Ordinal))
            {
                text.Append($"dotnet_diagnostic.{id}.severity = {Name(severity)}\n");
            }

            // The global ones apply to the copies anyway.
            foreach ((string key, string value) in options.AnalyzerOptions.Except(configs.GlobalConfigOptions.AnalyzerOptions).OrderBy(o => o.Key, System.StringComparer.Ordinal))
            {
                text.Append($"{key} = {value}\n");
            }
        }

        return text.ToString();
    }

    private static string Name(ReportDiagnostic severity) => severity switch
    {
        ReportDiagnostic.Error => "error",
        ReportDiagnostic.Warn => "warning",
        ReportDiagnostic.Info => "suggestion",
        ReportDiagnostic.Hidden => "silent",
        ReportDiagnostic.Suppress => "none",
        _ => "default",
    };
}
