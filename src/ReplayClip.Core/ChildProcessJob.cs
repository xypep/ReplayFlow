using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ReplayClip.Core;

/// <summary>
/// Windows closes the job when this process ends for any reason, which also ends every FFmpeg in it.
/// Without this, a crash would leave a recorder behind that fills the disk.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class ChildProcessJob
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    private static readonly nint Job = Create();

    public static void Add(Process process)
    {
        // Failure is harmless in normal operation, so it must not prevent recording.
        try
        {
            if (Job != 0) AssignProcessToJobObject(Job, process.Handle);
        }
        catch (InvalidOperationException)
        {
            // Process has already exited.
        }
    }

    private static nint Create()
    {
        nint job = CreateJobObject(0, 0);
        var info = new ExtendedLimitInformation { LimitFlags = JobObjectLimitKillOnJobClose };
        SetInformationJobObject(job, JobObjectExtendedLimitInformation,
            info, Unsafe.SizeOf<ExtendedLimitInformation>());
        return job;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    private static partial nint CreateJobObject(nint attributes, nint name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(
        nint job, int infoClass, in ExtendedLimitInformation info, int length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint job, nint process);

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION, flattened.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }
}
