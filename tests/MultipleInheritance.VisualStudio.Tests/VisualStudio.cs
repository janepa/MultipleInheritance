using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using EnvDTE80;
using Microsoft.Win32;
using MultipleInheritance.Tests.Shared;
using Xunit;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

namespace MultipleInheritance.VisualStudio.Tests;

/// <summary>The installed Visual Studio, in an instance of its own on a hidden desktop, with the sample solution open.</summary>
/// <remarks>Each class of tests has one. The classes run at the same time, and the tests in a class one after the other.</remarks>
public sealed class VisualStudio : IDisposable
{
    private const string ProgId = "VisualStudio.DTE.18.0";

    /// <summary>
    /// How often to look whether something has happened. Visual Studio doesn't tell other programs when the Error List
    /// changes or a word is completed. Asking takes about a millisecond.
    /// </summary>
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

    private static int s_count;

    private readonly DTE2 _dte;
    private readonly Process _process;
    private readonly nint _window;
    private readonly IDisposable _turn = IdeTurn.Wait();

    public VisualStudio()
    {
        try
        {
            int number = Interlocked.Increment(ref s_count);
            Solution = new SampleSolution("compiler", Path.Combine(SampleSolution.Repository, "artifacts", "visual-studio-tests", $"{number}"));

            // COM would start it on the user's desktop.
            _process = HiddenDesktop.Start(Find(), "/NoSplash -Embedding");
            DTE2? dte = null;
            HiddenDesktop.Run(() => dte = Connect(_process));
            _dte = dte!;
            _window = Ask(() => _dte.MainWindow.HWnd);
            Ask(() => _dte.MainWindow.Visible = true); // without a window, it doesn't check for quick actions
            Ask(() => _dte.Solution.Open(Solution.FullName));
            foreach (string file in Solution.SourceFiles)
            {
                Ask(() => _dte.ItemOperations.OpenFile(file));
            }

            Ask(() => _dte.ToolWindows.ErrorList.ShowErrors = _dte.ToolWindows.ErrorList.ShowWarnings = true);
        }
        catch
        {
            _process?.Kill(entireProcessTree: true);
            _turn.Dispose();
            throw;
        }
    }

    /// <summary>The program that COM would start.</summary>
    private static string Find()
    {
        using RegistryKey? id = Registry.ClassesRoot.OpenSubKey(ProgId + @"\CLSID");
        using RegistryKey? server = Registry.ClassesRoot.OpenSubKey($@"CLSID\{id?.GetValue(null)}\LocalServer32");
        return (server?.GetValue(null) as string)?.Trim('"') ?? throw new InvalidOperationException("These tests need Visual Studio 2026.");
    }

    /// <summary>Waits until the process offers its automation interface.</summary>
    /// <remarks>
    /// Windows has a table of such objects for each desktop, and this process keeps using the one of the desktop where it
    /// first asked. So nothing here may use the table, or start a COM server, before this method runs on the hidden desktop.
    /// </remarks>
    private static DTE2 Connect(Process process)
    {
        Marshal.ThrowExceptionForHR(CreateBindCtx(0, out IBindCtx context));
        context.GetRunningObjectTable(out IRunningObjectTable? table);
        string name = $"!{ProgId}:{process.Id}";
        for (var total = Stopwatch.StartNew(); total.Elapsed < TimeSpan.FromMinutes(2) && !process.HasExited; Thread.Sleep(Poll))
        {
            table!.EnumRunning(out IEnumMoniker monikers);
            var moniker = new IMoniker[1];
            while (monikers.Next(1, moniker, 0) == 0)
            {
                moniker[0].GetDisplayName(context, null!, out string found);
                if (found == name && table.GetObject(moniker[0], out object dte) == 0)
                {
                    return (DTE2)dte;
                }
            }
        }

        throw new InvalidOperationException("Visual Studio didn't start.");
    }

    internal SampleSolution Solution { get; }

    /// <summary>
    /// Waits until Visual Studio's own process has loaded the package's components, which it does in the background. It
    /// doesn't check for quick actions while another window has the keyboard focus, but completion loads them too.
    /// </summary>
    internal void WaitForPackage()
    {
        string file = Solution.PathOf(SampleSolution.Edited, "Edited.cs");
        try
        {
            if (!Complete(file, "// more", "public override Anc", "Anchor()").Contains("Anchor()"))
            {
                throw new InvalidOperationException("Visual Studio hasn't loaded the package's components.");
            }
        }
        finally
        {
            Undo(file);
        }
    }

    /// <summary>
    /// Waits until the Error List shows what is expected and stays that way for a while, then returns what it shows. After
    /// two minutes it returns what is there.
    /// </summary>
    /// <param name="stableSeconds">How long it must stay that way. Not at all if something is expected that wasn't there before.</param>
    /// <param name="checkForQuickActions">
    /// Has Visual Studio check for quick actions meanwhile. It does so by itself after each edit and movement of the cursor, but
    /// may leave out a check while another window has the keyboard focus.
    /// </param>
    internal List<Problem> WaitForErrorList(Func<IReadOnlyCollection<Problem>, bool> expected, bool checkForQuickActions = false, double stableSeconds = 2)
    {
        var checkedLast = Stopwatch.StartNew();
        var total = Stopwatch.StartNew();
        var since = Stopwatch.StartNew();
        while (true)
        {
            List<Problem> problems = Ask(ErrorList);
            if (!expected(problems))
            {
                since.Restart();
                if (checkForQuickActions && checkedLast.Elapsed > TimeSpan.FromSeconds(5))
                {
                    CheckForQuickActions();
                    checkedLast.Restart();
                }
            }

            else if (since.Elapsed.TotalSeconds >= stableSeconds)
            {
                return problems;
            }

            if (total.Elapsed > TimeSpan.FromMinutes(2))
            {
                return problems;
            }

            Thread.Sleep(Poll);
        }
    }

    /// <summary>Types text in place of other text in an open file, without saving. Returns the line number of the new text.</summary>
    internal int Replace(string file, string replaced, string text)
    {
        int line = Ask(() =>
        {
            EnvDTE.TextSelection selection = Select(file, replaced);
            int line = selection.TopLine;
            selection.Insert(text);
            return line;
        });
        CheckForQuickActions();
        return line;
    }

    /// <summary>
    /// Types text in place of other text, and then <b>Complete Word</b>, until the file has the expected text. Returns the
    /// text of the file then, or after two minutes.
    /// </summary>
    internal string Complete(string file, string replaced, string text, string expected)
    {
        Replace(file, replaced, text);
        string typed = Ask(Text);
        var total = Stopwatch.StartNew();
        for (int seconds = 1; ; seconds++)
        {
            // Again each time: Visual Studio may not have looked at the code yet. A busy computer needs longer, so it gets more time.
            Ask(() => _dte.ExecuteCommand("Edit.CompleteWord"));
            WaitUntil(() => Ask(Text) != typed, seconds);
            string completed = Ask(Text);
            if (completed.Contains(expected) || total.Elapsed > TimeSpan.FromMinutes(2))
            {
                return completed;
            }

            // An open list doesn't change any more, so the next try needs a new one.
            Ask(() => _dte.ExecuteCommand("Edit.SelectionCancel"));
            if (completed != typed)
            {
                Undo(file); // it completed another word
                Replace(file, replaced, text);
            }
        }

        string Text()
        {
            var document = (EnvDTE.TextDocument)_dte.ActiveDocument.Object("TextDocument");
            return document.StartPoint.CreateEditPoint().GetText(document.EndPoint);
        }
    }

    /// <summary>
    /// Starts a project with a breakpoint on the line with some text, as <b>Start Debugging</b> does, and steps over lines
    /// until it is at the line with other text. The action runs at the breakpoint. Returns the lines on the way, and the values of expressions there.
    /// </summary>
    internal (List<string> Lines, List<string> Values) Debug(string project, string file, string from, string to, string[] expressions, Action? atTheStart = null)
    {
        string[] source = File.ReadAllLines(file);
        Ask(() => _dte.Solution.SolutionBuild.StartupProjects = _dte.Solution.Projects.Cast<EnvDTE.Project>().Single(p => p.Name == project).UniqueName);
        Ask(() => _dte.Debugger.Breakpoints.Add(File: file, Line: Array.FindIndex(source, line => line.Contains(from)) + 1));
        try
        {
            Ask(() => _dte.Debugger.Go(WaitForBreakOrEnd: false)); // it builds first
            var lines = new List<string>();
            while (true)
            {
                Assert.True(
                    WaitUntil(() => Ask(() => _dte.Debugger.CurrentMode) == EnvDTE.dbgDebugMode.dbgBreakMode, seconds: 60),
                    "The program didn't stop at the breakpoint.");
                var frame = Ask(() => (EnvDTE90a.StackFrame2)_dte.Debugger.CurrentStackFrame);
                string line = Ask(() => frame.FileName) == file ? source[Ask(() => (int)frame.LineNumber) - 1].Trim() : Ask(() => frame.FileName + ": " + frame.FunctionName);
                lines.Add(line);
                if (lines.Count == 1)
                {
                    atTheStart?.Invoke();
                }

                if (line.Contains(to) || lines.Count == 20)
                {
                    return (lines, expressions.Select(e => Ask(() => _dte.Debugger.GetExpression(e).Value)).ToList());
                }

                Ask(() => _dte.Debugger.StepOver(WaitForBreakOrEnd: true));
            }
        }
        finally
        {
            Ask(() =>
            {
                _dte.Debugger.Stop(WaitForDesignMode: true);
                foreach (EnvDTE.Breakpoint breakpoint in _dte.Debugger.Breakpoints)
                {
                    breakpoint.Delete();
                }
            });
        }
    }

    /// <summary>Returns as soon as something is true, or false after some time.</summary>
    private static bool WaitUntil(Func<bool> condition, double seconds)
    {
        for (var total = Stopwatch.StartNew(); !condition(); Thread.Sleep(Poll))
        {
            if (total.Elapsed.TotalSeconds > seconds)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Takes back what <see cref="Replace"/> did.</summary>
    internal void Undo(string file) => Ask(() =>
    {
        EnvDTE.Document document = _dte.ItemOperations.OpenFile(file).Document;
        while (!document.Saved && document.Undo())
        {
        }
    });

    /// <summary>
    /// Runs <b>Go to Definition</b> on the last word of some text in a file, until the cursor is where it is expected. Returns
    /// the name of the file and the line where the cursor is then, or after a minute.
    /// </summary>
    internal (string File, string Line) GoToDefinition(string file, string text, (string File, string Line) expected)
    {
        (string, int) start = Ask(() =>
        {
            EnvDTE.TextSelection selection = Select(file, text);
            selection.CharRight();
            selection.CharLeft();
            return Position();
        });
        CheckForQuickActions();
        for (var total = Stopwatch.StartNew(); ;)
        {
            try
            {
                // Again each time: Visual Studio may not have looked at the code yet.
                Ask(() => _dte.ExecuteCommand("Edit.GoToDefinition"));
                WaitUntil(() => Ask(Position, seconds: 5) != start, seconds: 2);
            }
            catch (COMException)
            {
                // It says that it cannot go there, in a message box that blocks everything else.
                HiddenDesktop.Run(() => PostMessage(GetLastActivePopup(_window), WmClose, 0, 0));
            }

            // It opens the file first, and moves the cursor after that.
            bool moved = Ask(Position) != start;
            if (moved && WaitUntil(() => Ask(Target) == expected, seconds: 5) || moved || total.Elapsed > TimeSpan.FromMinutes(1))
            {
                return Ask(Target);
            }
        }

        (string, string) Target()
        {
            var selection = (EnvDTE.TextSelection)_dte.ActiveDocument.Selection;
            return (_dte.ActiveDocument.Name, TextAt(selection.ActivePoint));
        }
    }

    /// <summary>Builds as <b>Build Solution</b> does, but only one project. Returns the number of projects that failed.</summary>
    internal int Build(string project)
    {
        string uniqueName = Ask(() => _dte.Solution.Projects.Cast<EnvDTE.Project>().Single(p => p.Name == project).UniqueName);
        Ask(() => _dte.Solution.SolutionBuild.BuildProject("Debug", uniqueName, WaitForBuildToFinish: true));
        return Ask(() => _dte.Solution.SolutionBuild.LastBuildInfo);
    }

    public void Dispose()
    {
        try
        {
            Ask(() => _dte.Solution.Close(), seconds: 20);
            Ask(_dte.Quit, seconds: 20);
        }
        catch (COMException)
        {
            // it is stopped below
        }

        if (!_process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            _process.Kill(entireProcessTree: true);
        }

        _process.Dispose();
        _turn.Dispose();
    }

    /// <summary>
    /// Visual Studio does this by itself when a file is opened or edited, but only in the window with the keyboard focus,
    /// which these tests leave to the user. The package relies on it (see <c>CompilerExtensionActivator</c>).
    /// </summary>
    private void CheckForQuickActions() => Ask(() => _dte.ExecuteCommand("View.QuickActions"));

    /// <summary>The text of the line.</summary>
    private static string TextAt(EnvDTE.TextPoint position)
    {
        EnvDTE.EditPoint point = position.CreateEditPoint();
        point.StartOfLine();
        return point.GetText(point.LineLength).Trim();
    }

    private (string, int) Position() => (_dte.ActiveDocument.FullName, ((EnvDTE.TextSelection)_dte.ActiveDocument.Selection).ActivePoint.AbsoluteCharOffset);

    private EnvDTE.TextSelection Select(string file, string text)
    {
        EnvDTE.Window window = _dte.ItemOperations.OpenFile(file);
        window.Activate();
        var selection = (EnvDTE.TextSelection)window.Document.Selection;
        selection.StartOfDocument();
        return selection.FindText(text, (int)EnvDTE.vsFindOptions.vsFindOptionsMatchCase)
            ? selection
            : throw new InvalidOperationException($"'{text}' is not in '{file}'.");
    }

    private List<Problem> ErrorList()
    {
        var problems = new List<Problem>();
        ErrorItems items = _dte.ToolWindows.ErrorList.ErrorItems;
        for (int i = 1; i <= items.Count; i++)
        {
            ErrorItem item = items.Item(i);
            if (Problem.Create(
                Path.GetFileNameWithoutExtension(item.Project),
                Path.GetFileName(item.FileName),
                item.Line,
                item.ErrorLevel == vsBuildErrorLevel.vsBuildErrorLevelHigh,
                item.Description) is { } problem)
            {
                problems.Add(problem);
            }
        }

        return problems.Distinct().ToList();
    }

    private static void Ask(Action action, int seconds = 120) => Ask<object?>(
        () =>
        {
            action();
            return null;
        },
        seconds);

    /// <summary>Visual Studio refuses calls while it is busy: tries again for some time.</summary>
    private static T Ask<T>(Func<T> question, int seconds = 120)
    {
        const int CallRejected = unchecked((int)0x80010001), RetryLater = unchecked((int)0x8001010A);
        for (var total = Stopwatch.StartNew(); ;)
        {
            try
            {
                return question();
            }
            catch (COMException e) when (e.HResult is CallRejected or RetryLater && total.Elapsed.TotalSeconds < seconds)
            {
                Thread.Sleep(Poll);
            }
        }
    }

    private const uint WmClose = 0x10;

    [DllImport("user32.dll")]
    private static extern nint GetLastActivePopup(nint window);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(int reserved, out IBindCtx context);
}
