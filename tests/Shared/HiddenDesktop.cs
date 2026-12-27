using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MultipleInheritance.Tests.Shared;

/// <summary>
/// A Windows desktop that nobody sees. The windows of a program there don't appear on the user's screen or taskbar, and
/// never take the keyboard focus away.
/// </summary>
internal static class HiddenDesktop
{
    private const string Name = "MultipleInheritance.Tests";

    /// <summary>Open until this process ends.</summary>
    private static readonly nint Desktop = Check(CreateDesktop(Name, null, 0, 0, 0x10000000 /* GENERIC_ALL */, 0));

    private static readonly nint Job = CreateJob();

    /// <summary>Starts a program there. It is stopped when this process ends, however that happens: nobody would see it.</summary>
    public static Process Start(string program, string arguments)
    {
        _ = Desktop;
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = Name };
        const uint CreateSuspended = 4;
        Check(CreateProcess(null, new StringBuilder($"\"{program}\" {arguments}"), 0, 0, false, CreateSuspended, 0, null, ref startup, out ProcessInformation information));
        try
        {
            Check(AssignProcessToJobObject(Job, information.Process));
            return Process.GetProcessById(information.ProcessId);
        }
        finally
        {
            _ = ResumeThread(information.Thread);
            CloseHandle(information.Thread);
            CloseHandle(information.Process);
        }
    }

    /// <summary>Runs an action in a thread of that desktop: only those can send messages to its windows.</summary>
    public static void Run(Action action)
    {
        ExceptionDispatchInfo? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                Check(SetThreadDesktop(Desktop));
                action();
            }
            catch (Exception e)
            {
                exception = ExceptionDispatchInfo.Capture(e);
            }
        });
        thread.Start();
        thread.Join();
        exception?.Throw();
    }

    /// <summary>Windows stops the programs in this job when this process ends, but not those that they started, such as compiler servers.</summary>
    private static nint CreateJob()
    {
        nint job = Check(CreateJobObject(0, null));
        var limits = new ExtendedLimits { Flags = 0x2000 /* KILL_ON_JOB_CLOSE */ | 0x1000 /* SILENT_BREAKAWAY_OK */ };
        Check(SetInformationJobObject(job, 9 /* JobObjectExtendedLimitInformation */, ref limits, Marshal.SizeOf<ExtendedLimits>()));
        return job;
    }

    private static nint Check(nint handle) => handle != 0 ? handle : throw new Win32Exception();

    private static void Check(bool success)
    {
        if (!success)
        {
            throw new Win32Exception();
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short ShowWindow, ReservedSize;
        public nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WrittenBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktop(string name, string? device, nint mode, int flags, uint access, nint security);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(nint desktop);

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(
        string? application, StringBuilder commandLine, nint process, nint thread, bool inherit, uint flags, nint environment,
        string? folder, ref StartupInfo startup, out ProcessInformation information);

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateJobObject(nint security, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(nint job, int kind, ref ExtendedLimits limits, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll")]
    private static extern uint ResumeThread(nint thread);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
