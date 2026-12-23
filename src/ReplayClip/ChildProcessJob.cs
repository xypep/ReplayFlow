using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace ReplayClip;

/// <summary>
/// Windows closes the job when this process ends for any reason, which also ends every FFmpeg in it.
/// Without this, a crash would leave a recorder behind that fills the disk.
/// </summary>
internal static class ChildProcessJob
{
    private static readonly nint Job = Create();

    public static void Add(Process process)
    {
        // Failure is harmless in normal operation, so it must not prevent recording.
        try
        {
            if (Job != 0) NativeMethods.AssignProcessToJobObject(Job, process.Handle);
        }
        catch (InvalidOperationException)
        {
            // Process has already exited.
        }
    }

    private static nint Create()
    {
        nint job = NativeMethods.CreateJobObject(0, 0);
        var info = new NativeMethods.ExtendedLimitInformation { LimitFlags = NativeMethods.JobObjectLimitKillOnJobClose };
        NativeMethods.SetInformationJobObject(job, NativeMethods.JobObjectExtendedLimitInformation,
            info, Unsafe.SizeOf<NativeMethods.ExtendedLimitInformation>());
        return job;
    }
}
