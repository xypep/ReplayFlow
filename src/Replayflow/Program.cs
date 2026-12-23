using System.Diagnostics;
using Replayflow.Core;

namespace Replayflow;

internal static class Program
{
    public const string MutexName = @"Local\Replayflow";

    /// <summary>Passed by autostart, so that no window pops up at every logon.</summary>
    private const string BackgroundArgument = "--background";

    [STAThread]
    private static void Main(string[] args)
    {
        // A failing menu item is no reason to stop recording.
        Application.ThreadException += (_, e) =>
        {
            CrashLog.Write(e.Exception);
            ErrorDialog.Show("Unexpected error", $"{e.Exception.Message}\n\nDetails: {CrashLog.FilePath}");
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject);
        ApplicationConfiguration.Initialize();

        if (args is [UpdateInstaller.Argument, var target])
        {
            UpdateInstaller.Run(target);
            return;
        }

        if (FormerName.IsRunning)
        {
            ErrorDialog.Show($"{FormerName.Name} is still running",
                $"Replayflow is the new name of {FormerName.Name}. Exit the old version in its tray menu, then start Replayflow again.");
            return;
        }
        FormerName.TakeOver();

        if (!args.Contains(BackgroundArgument)) OpenWindow();

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance) return;

        string ffmpegPath = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (!File.Exists(ffmpegPath))
        {
            ErrorDialog.Show("ffmpeg.exe is missing",
                $"Expected at:\n{ffmpegPath}\n\nThis copy is incomplete. Start Replayflow with \"Start Replayflow.cmd\" in the project folder.");
            return;
        }

        Application.Run(new TrayApp(ffmpegPath, AppSettings.DefaultPath));
    }

    /// <summary>
    /// The window is a program of its own. While only recording, nothing of it is loaded; closing it returns
    /// all of its memory, and a crash in there cannot interrupt the recording.
    /// </summary>
    /// <param name="clip">Clip to open in the editor.</param>
    public static void OpenWindow(string? clip = null)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Replayflow.UI.exe");
        try
        {
            Process.Start(path, clip is null ? [] : [clip]).Dispose();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            ErrorDialog.Show("The window could not be opened", $"{path}\n\n{e.Message}");
        }
    }
}
