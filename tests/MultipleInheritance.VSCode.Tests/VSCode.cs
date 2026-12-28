using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MultipleInheritance.Tests.Shared;
using Xunit;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

namespace MultipleInheritance.VSCode.Tests;

/// <summary>
/// The installed Visual Studio Code on a hidden desktop, with the sample solution open. It has settings of its own, and only
/// a copy of the installed C# extension, so it neither sees nor changes those of the user. <c>Driver/driver.js</c> runs
/// inside it and carries out what the tests ask for.
/// </summary>
/// <remarks>Each class of tests has one. The classes run at the same time, and the tests in a class one after the other.</remarks>
public sealed class VSCode : IAsyncLifetime
{
    /// <summary>The C# extension, and the one that it depends on.</summary>
    private static readonly string[] Extensions = ["ms-dotnettools.csharp", "ms-dotnettools.vscode-dotnet-runtime"];

    private static readonly string Work = Path.Combine(SampleSolution.Repository, "artifacts", "vscode-tests");
    private static readonly Lazy<string> ProgramFile = new(Find); // once, because ForgetOtherInstances clears VSCODE_FOLDER
    private static readonly Lazy<string> ExtensionsFolder = new(CopyExtensions);
    private static int s_count;

    private readonly string _pipeName = $"MultipleInheritance.Tests.{Guid.NewGuid():N}";
    private readonly Dictionary<int, TaskCompletionSource<JsonNode?>> _asked = [];
    private readonly Lock _lock = new();
    private NamedPipeServerStream _pipe = null!;
    private Process? _process;
    private IDisposable? _turn;
    private int _questions;
    private List<Problem> _problems = [];
    private TaskCompletionSource _changed = new();

    internal SampleSolution Solution { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        _turn = IdeTurn.Wait();
        string work = Path.Combine(Work, $"{Interlocked.Increment(ref s_count)}");
        Solution = new SampleSolution("compiler", work);

        string settings = Path.Combine(work, "user", "User");
        Directory.CreateDirectory(settings);
        File.WriteAllText(Path.Combine(settings, "settings.json"), $$"""
            {
              "dotnet.defaultSolution": "{{Path.GetFileName(Solution.FullName)}}",
              "dotnet.backgroundAnalysis.compilerDiagnosticsScope": "fullSolution",
              "dotnet.backgroundAnalysis.analyzerDiagnosticsScope": "fullSolution",
              "extensions.autoCheckUpdates": false,
              "extensions.autoUpdate": false,
              "telemetry.telemetryLevel": "off",
              "update.mode": "none",
              "workbench.startupEditor": "none"
            }
            """);

        string driver = Path.Combine(work, "driver");
        Directory.CreateDirectory(driver);
        foreach (string file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Driver")))
        {
            File.Copy(file, Path.Combine(driver, Path.GetFileName(file)));
        }

        File.WriteAllText(Path.Combine(driver, "pipe.txt"), $@"\\.\pipe\{_pipeName}");
        _pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        string program = ProgramFile.Value;
        ForgetOtherInstances();
        _process = HiddenDesktop.Start(program, string.Join(" ",
            $"\"--user-data-dir={Path.Combine(work, "user")}\"",
            $"\"--extensions-dir={ExtensionsFolder.Value}\"",
            $"\"--extensionDevelopmentPath={driver}\"",
            $"\"--extensionTestsPath={Path.Combine(driver, "driver.js")}\"",
            "--disable-workspace-trust --skip-welcome --skip-release-notes",
            $"\"{Path.GetDirectoryName(Solution.FullName)}\""));

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await _pipe.WaitForConnectionAsync(timeout.Token);
        _ = Listen();
        Console.WriteLine(await Ask("start"));
    }

    /// <summary>
    /// Waits until the Problems panel shows what is expected and stays that way for a while, then returns what it shows. After
    /// two minutes it returns what is there.
    /// </summary>
    /// <param name="stableSeconds">How long it must stay that way. Not at all if something is expected that wasn't there before.</param>
    internal async Task<List<Problem>> WaitForProblems(Func<IReadOnlyCollection<Problem>, bool> expected, double stableSeconds = 2)
    {
        for (var total = Stopwatch.StartNew(); ;)
        {
            List<Problem> problems;
            Task changed;
            lock (_lock)
            {
                (problems, changed) = (_problems, _changed.Task);
            }

            TimeSpan left = TimeSpan.FromMinutes(2) - total.Elapsed;
            TimeSpan wait = expected(problems) ? TimeSpan.FromSeconds(stableSeconds) : left;
            if (left <= TimeSpan.Zero || await Task.WhenAny(changed, Task.Delay(wait)) != changed)
            {
                return problems;
            }
        }
    }

    /// <summary>Types text in place of other text in a file, without saving. Returns the line number of the new text.</summary>
    internal async Task<int> Replace(string file, string replaced, string text) => (int)(await Ask("replace", file, replaced, text))!;

    /// <summary>Types text in place of other text, and returns the completion list there: as soon as it has the item, or after a minute.</summary>
    internal async Task<string[]> Complete(string file, string replaced, string text, string item) =>
        (await Ask("complete", file, replaced, text, item)).Deserialize<string[]>()!;

    /// <summary>Where <b>Go to Definition</b> goes from the last word of some text: the names of the files, and the lines.</summary>
    internal async Task<(string File, string Line)[]> GoToDefinition(string file, string text) =>
        [.. (await Ask("goToDefinition", file, text)).Deserialize<string[][]>()!.Select(place => (place[0], place[1]))];

    /// <summary>Takes back what <see cref="Replace"/> and <see cref="Complete"/> did.</summary>
    internal Task Revert(string file) => Ask("revert", file);

    public async ValueTask DisposeAsync()
    {
        if (_pipe is not null)
        {
            await _pipe.DisposeAsync(); // Visual Studio Code ends then
        }

        if (_process is not null)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await _process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                _process.Kill(entireProcessTree: true);
            }

            _process.Dispose();
        }

        _turn?.Dispose();
    }

    private async Task<JsonNode?> Ask(string method, params string[] arguments)
    {
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] question;
        lock (_lock)
        {
            _asked.Add(++_questions, answer);
            question = [.. JsonSerializer.SerializeToUtf8Bytes(new { id = _questions, method, args = arguments }), (byte)'\n'];
        }

        await _pipe.WriteAsync(question);
        return await answer.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }

    /// <summary>Takes answers and changes of the Problems panel as they arrive.</summary>
    private async Task Listen()
    {
        Exception end = new EndOfStreamException("Visual Studio Code has ended.");
        try
        {
            using var reader = new StreamReader(_pipe, leaveOpen: true);
            while (await reader.ReadLineAsync() is { } line)
            {
                JsonNode message = JsonNode.Parse(line)!;
                if (message["problems"] is JsonArray problems)
                {
                    TaskCompletionSource changed;
                    lock (_lock)
                    {
                        _problems = problems.Select(p => CreateProblem(p!)).OfType<Problem>().Distinct().ToList();
                        (changed, _changed) = (_changed, new TaskCompletionSource());
                    }

                    changed.SetResult();
                    continue;
                }

                TaskCompletionSource<JsonNode?>? answer;
                lock (_lock)
                {
                    _asked.Remove((int)message["id"]!, out answer);
                }

                if (message["error"] is { } error)
                {
                    answer!.SetException(new InvalidOperationException((string?)error));
                }
                else
                {
                    answer!.SetResult(message["result"]);
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            end = e;
        }

        lock (_lock)
        {
            foreach (TaskCompletionSource<JsonNode?> answer in _asked.Values)
            {
                answer.TrySetException(end);
            }
        }
    }

    private Problem? CreateProblem(JsonNode problem)
    {
        string file = (string)problem["file"]!;
        return Problem.CreateById(
            Solution.ProjectOf(file), Path.GetFileName(file), (int)problem["line"]!, (bool)problem["isError"]!, (string)problem["id"]!);
    }

    private static string Find()
    {
        string?[] folders =
        [
            Environment.GetEnvironmentVariable("VSCODE_FOLDER"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft VS Code"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft VS Code"),
        ];
        return folders.Where(folder => folder is not null).Select(folder => Path.Combine(folder!, "Code.exe")).FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException("These tests need Visual Studio Code. If it isn't in its usual folder, set VSCODE_FOLDER.");
    }

    /// <summary>
    /// Copies the newest installed version of each extension, unless an earlier run did. Not the user's own folder:
    /// Visual Studio Code tidies up its extensions folder when it starts.
    /// </summary>
    private static string CopyExtensions()
    {
        string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vscode", "extensions");
        string copies = Path.Combine(Work, "extensions");
        foreach (string extension in Extensions)
        {
            DirectoryInfo newest = new DirectoryInfo(installed).EnumerateDirectories(extension + "-*").MaxBy(VersionOf)
                ?? throw new InvalidOperationException($"These tests need the extension {extension} in Visual Studio Code.");
            string copy = Path.Combine(copies, newest.Name);
            if (File.Exists(Path.Combine(copy, "package.json")))
            {
                continue;
            }

            if (Directory.Exists(copies))
            {
                foreach (string older in Directory.GetDirectories(copies, extension + "-*"))
                {
                    Directory.Delete(older, recursive: true);
                }
            }

            // The manifest comes last, so that a copy with one is complete.
            foreach (FileInfo file in newest.EnumerateFiles("*", SearchOption.AllDirectories)
                .OrderBy(file => file.FullName == Path.Combine(newest.FullName, "package.json")))
            {
                string target = Path.Combine(copy, Path.GetRelativePath(newest.FullName, file.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                file.CopyTo(target, overwrite: true);
            }
        }

        return copies;

        Version VersionOf(DirectoryInfo folder) => folder.Name.Split('-') is var parts
            && parts.Select(part => Version.TryParse(part, out Version? version) ? version : null).LastOrDefault(v => v is not null) is { } found
                ? found
                : new Version(0, 0);
    }

    /// <summary>In a terminal of Visual Studio Code, or in an extension, these variables would connect the new instance to that one.</summary>
    private static void ForgetOtherInstances()
    {
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            string name = (string)variable.Key;
            if (name.StartsWith("VSCODE_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ELECTRON_", StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }
    }
}
