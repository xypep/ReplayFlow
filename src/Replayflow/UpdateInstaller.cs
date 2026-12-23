using System.Diagnostics;
using Replayflow.Core;

namespace Replayflow;

/// <summary>
/// Runs in the freshly downloaded copy of Replayflow, because the installed one cannot replace itself: ends
/// it, puts the new files in its place and starts it again.
/// </summary>
internal static class UpdateInstaller
{
    public const string Argument = "--install";

    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(60); // A long clip may still be written.
    private static readonly TimeSpan UnlockTimeout = TimeSpan.FromSeconds(15);

    /// <param name="target">Folder of the installed version.</param>
    public static void Run(string target)
    {
        try
        {
            // The window first: it refuses while the editor is saving, and then nothing has been interrupted yet.
            End(ControlChannel.WindowPipe, ControlCommand.Close, @"Local\Replayflow.UI");
            End(ControlChannel.RecorderPipe, ControlCommand.Exit, Program.MutexName);
            Install(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException)
        {
            ErrorDialog.Show("The update could not be installed", $"{e.Message}\n\nYour previous version is still in place.");
        }
        Process.Start(Path.Combine(target, "Replayflow.exe")).Dispose(); // Only opens the window if it still runs.
    }

    private static void End(string pipe, ControlCommand command, string mutexName)
    {
        var waited = Stopwatch.StartNew();
        while (Mutex.TryOpenExisting(mutexName, out Mutex? mutex))
        {
            mutex.Dispose();
            if (waited.Elapsed > ExitTimeout) throw new TimeoutException("Replayflow is still busy. Try again in a moment.");
            ControlChannel.SendAsync(pipe, new(command), TimeSpan.FromMilliseconds(500)).Wait();
            Thread.Sleep(500);
        }
    }

    /// <summary>Windows keeps the files of a program locked for a moment after its end.</summary>
    private static void Install(string target)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                Updater.Install(AppContext.BaseDirectory, target);
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && waited.Elapsed < UnlockTimeout)
            {
                Thread.Sleep(500);
            }
        }
    }
}
