using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using MultipleInheritance.Tests.Shared;
using Xunit;

namespace MultipleInheritance.RiderIde.Tests;

/// <summary>
/// The installed Rider on a hidden desktop, with the plugin as it is in this repository, and the sample solution open. It has settings, plugins
/// and caches of its own, so it neither sees nor changes those of the user. The tests ask it for the errors in a file
/// through its MCP server, which is off in Rider by default and only switched on in these settings. What the tests type is
/// in a script for the plugin that JetBrains tests its IDEs with, which comes with Rider.
/// </summary>
/// <remarks>
/// Settings of its own also means no licence, and Rider may ask for one in a window that nobody sees. So the tests copy
/// the <c>rider.key</c> in the settings folder of the user's Rider, or the file in the variable <c>RIDER_LICENSE_FILE</c>, and
/// delete the copy at the end.
/// </remarks>
public sealed class Rider : IAsyncLifetime
{
    private const string Version = "2026.3"; // as in MultipleInheritance.Rider.csproj

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(1) };
    private readonly string _work = Path.Combine(SampleSolution.Repository, "artifacts", "rider-ide-tests");
    private readonly string _license;
    private IDisposable? _turn;
    private Process? _process;
    private int _requests;

    public Rider() => _license = Path.Combine(_work, "config", "rider.key");

    internal SampleSolution Solution { get; private set; } = null!;

    /// <summary>Where Rider and its backend write their logs.</summary>
    internal string Logs => Path.Combine(_work, "log");

    /// <summary>The names in each completion list, in the order of <see cref="CompletionCase.All"/>.</summary>
    internal List<string[]> CompletionLists { get; } = [];

    public async ValueTask InitializeAsync()
    {
        string license = Environment.GetEnvironmentVariable("RIDER_LICENSE_FILE") is { Length: > 0 } file
            ? file
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JetBrains", "Rider" + Version, "rider.key");
        if (!File.Exists(license))
        {
            throw new InvalidOperationException($"These tests need the licence of your Rider, but '{license}' doesn't exist. Activate Rider, or set RIDER_LICENSE_FILE.");
        }

        _turn = IdeTurn.Wait();
        Solution = new SampleSolution("Rider", _work);
        string plugin = Path.Combine(_work, "plugin");
        string source = Path.Combine(SampleSolution.Repository, "src", "MultipleInheritance.Rider");
        SampleSolution.Run("dotnet", $"build \"{source}\" -c Release --artifacts-path \"{SampleSolution.BuildFolder}\" -t:BuildRiderPlugin"
            + $" -p:Version={Solution.Version} \"-p:RiderPluginOutput={plugin}/\" -v q -nologo");
        ZipFile.ExtractToDirectory(Directory.GetFiles(plugin, "*.zip").Single(), Path.Combine(_work, "plugins"));

        int port = FreePort();
        string options = Path.Combine(_work, "config", "options");
        Directory.CreateDirectory(options);
        File.WriteAllText(Path.Combine(options, "mcpServer.xml"), $"""
            <application>
              <component name="McpServerSettings">
                <option name="enableMcpServer" value="true" />
                <option name="consent" value="GRANTED" />
                <option name="mcpServerPort" value="{port}" />
              </component>
            </application>
            """);
        // During a trial, Rider asks for feedback, in a window that waits for an answer.
        File.WriteAllText(Path.Combine(options, "other.xml"), """
            <application>
              <component name="PropertyService"><![CDATA[{
              "keyToString": {
                "evaluation.feedback.enabled": "false"
              }
            }]]></component>
            </application>
            """);
        CompletionCase.WriteFiles(Solution);
        string script = Path.Combine(_work, "completion.txt");
        File.WriteAllLines(script, CompletionCase.Script);
        string properties = Path.Combine(_work, "idea.properties");
        string work = _work.Replace('\\', '/');
        File.WriteAllText(properties, $"""
            idea.config.path={work}/config
            idea.system.path={work}/system
            idea.plugins.path={work}/plugins
            idea.log.path={work}/log
            idea.initially.ask.config=never
            idea.trust.all.projects=true
            jb.privacy.policy.text=<!--999.999-->
            jb.consents.confirmation.enabled=false
            nosplash=true
            testscript.filename={script.Replace('\\', '/')}
            completion.command.report.dir={work}/completion
            """);

        File.Copy(license, _license);
        Environment.SetEnvironmentVariable("RIDER_PROPERTIES", properties);
        _process = HiddenDesktop.Start(Path.Combine(Find(), "bin", "rider64.exe"), $"\"{Solution.FullName}\"");
        await Connect(new Uri($"http://127.0.0.1:{port}/stream"));

        string[] files = Solution.SourceFiles.ToArray();
        for (var total = Stopwatch.StartNew(); await Problems(files[0]) is null; await Task.Delay(500))
        {
            Assert.True(
                total.Elapsed < TimeSpan.FromMinutes(2),
                "Rider didn't load the solution. If it shows a window, such as the one for the licence, it waits for an answer.");
        }

        await ReadCompletionLists(); // first: the script types in the file that Rider shows
        await Open(files);
    }

    /// <summary>Waits for the end of the script. A list that is missing makes its test fail, not all.</summary>
    private async Task ReadCompletionLists()
    {
        string folder = Path.Combine(_work, "completion");
        string last = CompletionCase.All[^1].PathIn(Solution);
        for (var total = Stopwatch.StartNew(); total.Elapsed < TimeSpan.FromMinutes(1) && !await IsEdited(); await Task.Delay(200))
        {
        }

        string[] reports = Directory.Exists(folder) ? Directory.GetFiles(folder) : [];
        foreach (string report in reports.Order())
        {
            CompletionLists.Add([.. JsonNode.Parse(await File.ReadAllTextAsync(report))!["items"]!.AsArray().Select(i => i!["name"]!.GetValue<string>())]);
        }

        async Task<bool> IsEdited()
        {
            try
            {
                return await File.ReadAllTextAsync(last) != CompletionCase.All[^1].Code;
            }
            catch (IOException)
            {
                return false; // Rider is saving it
            }
        }
    }

    /// <summary>
    /// Waits until Rider shows what is expected in the projects and stays that way for a while, then returns what it shows.
    /// After two minutes it returns what is there.
    /// </summary>
    /// <param name="stableSeconds">How long it must stay that way. Not at all if something is expected that wasn't there before.</param>
    internal async Task<List<Problem>> WaitForProblems(
        IEnumerable<string> projects, Func<IReadOnlyCollection<Problem>, bool> expected, double stableSeconds = 2)
    {
        string[] files = Solution.SourceFiles.Where(f => projects.Contains(Solution.ProjectOf(f))).ToArray();
        var total = Stopwatch.StartNew();
        var since = Stopwatch.StartNew();
        var shown = Stopwatch.StartNew();
        while (true)
        {
            var problems = new List<Problem>();
            bool complete = true;
            foreach (string file in files)
            {
                if (await Problems(file) is { } found)
                {
                    problems.AddRange(found);
                }
                else
                {
                    complete = false; // still loading
                }
            }

            bool isExpected = complete && expected(problems);
            if (!isExpected)
            {
                since.Restart();
            }

            if ((isExpected && since.Elapsed >= TimeSpan.FromSeconds(stableSeconds)) || total.Elapsed > TimeSpan.FromMinutes(2))
            {
                Assert.True(complete, "Rider didn't analyze all files. If it shows a window, such as the one for the licence, it waits for an answer.");
                return problems.Distinct().ToList();
            }

            // On a busy computer, Rider may have shown a file before the package was ready. It looks again when it shows it again.
            if (!isExpected && shown.Elapsed > TimeSpan.FromSeconds(10))
            {
                await Open(files);
                shown.Restart();
            }

            await Task.Delay(500);
        }
    }

    /// <summary>xunit also calls this after <see cref="InitializeAsync"/> has failed.</summary>
    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        if (_process is not null)
        {
            _process.Kill(entireProcessTree: true); // with its backend
            await _process.WaitForExitAsync();
            _process.Dispose();
        }

        if (File.Exists(_license))
        {
            File.Delete(_license);
        }

        _turn?.Dispose();
    }

    /// <summary>
    /// Shows files in the editor. In files that aren't open, Rider reports its own errors, but not those that come from the
    /// package.
    /// </summary>
    private async Task Open(IEnumerable<string> files)
    {
        string root = Path.GetDirectoryName(Solution.FullName)!;
        foreach (string file in files)
        {
            await Call("tools/call", new JsonObject
            {
                ["name"] = "open_file_in_editor",
                ["arguments"] = new JsonObject { ["rootFolder"] = root, ["filePath"] = Path.GetRelativePath(root, file).Replace('\\', '/') },
            });
        }
    }

    /// <summary>What Rider shows in one file, or null if it can't say yet.</summary>
    private async Task<List<Problem>?> Problems(string file)
    {
        string root = Path.GetDirectoryName(Solution.FullName)!;
        JsonNode? result;
        try
        {
            result = await Call("tools/call", new JsonObject
            {
                ["name"] = "get_file_problems",
                ["arguments"] = new JsonObject
                {
                    ["rootFolder"] = root,
                    ["filePath"] = Path.GetRelativePath(root, file).Replace('\\', '/'),
                    ["errorsOnly"] = false,
                    ["timeout"] = 30_000,
                },
            });
        }
        catch (TaskCanceledException)
        {
            return null;
        }

        if (result?["isError"]?.GetValue<bool>() == true || result?["structuredContent"]?["errors"] is not JsonArray errors
            || result["structuredContent"]!["timedOut"]?.GetValue<bool>() == true)
        {
            return null;
        }

        return errors.Select(e => Problem.Create(
            Solution.ProjectOf(file),
            Path.GetFileName(file),
            e!["line"]!.GetValue<int>(),
            e["severity"]!.GetValue<string>() == "ERROR",
            e["description"]!.GetValue<string>())).OfType<Problem>().ToList();
    }

    private async Task Connect(Uri address)
    {
        _http.BaseAddress = address;
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
        for (var total = Stopwatch.StartNew(); ; await Task.Delay(500))
        {
            try
            {
                await Call("initialize", new JsonObject
                {
                    ["protocolVersion"] = "2025-03-26",
                    ["capabilities"] = new JsonObject(),
                    ["clientInfo"] = new JsonObject { ["name"] = "MultipleInheritance tests", ["version"] = "1" },
                });
                return;
            }
            catch (HttpRequestException) when (total.Elapsed < TimeSpan.FromMinutes(2) && !_process!.HasExited)
            {
                // Rider is still starting
            }
        }
    }

    private async Task<JsonNode?> Call(string method, JsonObject parameters)
    {
        using HttpResponseMessage response = await _http.PostAsJsonAsync("", new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = ++_requests,
            ["method"] = method,
            ["params"] = parameters,
        });
        response.EnsureSuccessStatusCode();
        if (response.Headers.TryGetValues("mcp-session-id", out IEnumerable<string>? session))
        {
            _http.DefaultRequestHeaders.Remove("mcp-session-id");
            _http.DefaultRequestHeaders.Add("mcp-session-id", session);
        }

        return (await response.Content.ReadFromJsonAsync<JsonNode>())?["result"];
    }

    /// <summary>The folder in the variable <c>RIDER_HOME</c>, or the one the installer uses.</summary>
    internal static string Find()
    {
        string programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "JetBrains");
        return Environment.GetEnvironmentVariable("RIDER_HOME")
            ?? (Directory.Exists(programs) ? Directory.GetDirectories(programs, $"JetBrains Rider {Version}*").Order().LastOrDefault() : null)
            ?? throw new InvalidOperationException($"These tests need Rider {Version}. Set RIDER_HOME to its folder.");
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
