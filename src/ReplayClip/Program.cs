using System.Diagnostics;
using ReplayClip.Core;

namespace ReplayClip;

internal static class Program
{
    /// <summary>Passed by autostart, so that no window pops up at every logon.</summary>
    private const string BackgroundArgument = "--background";

    [STAThread]
    private static void Main(string[] args)
    {
        // A failing menu item is no reason to stop recording.
        Application.ThreadException += (_, e) =>
        {
            CrashLog.Write(e.Exception);
            MessageBox.Show($"{e.Exception.Message}\n\nDetails: {CrashLog.FilePath}",
                "ReplayClip: Unexpected error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject);
        ApplicationConfiguration.Initialize();

        if (!args.Contains(BackgroundArgument)) OpenWindow();

        using var mutex = new Mutex(initiallyOwned: true, @"Local\ReplayClip", out bool isFirstInstance);
        if (!isFirstInstance) return;

        string ffmpegPath = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (!File.Exists(ffmpegPath))
        {
            MessageBox.Show($"ffmpeg.exe is missing. Expected at:\n{ffmpegPath}\n\nRun build.ps1 to create a complete build.",
                "ReplayClip", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
        string path = Path.Combine(AppContext.BaseDirectory, "ReplayClip.UI.exe");
        try
        {
            Process.Start(path, clip is null ? [] : [clip]).Dispose();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            MessageBox.Show($"The window could not be opened:\n{path}\n\n{e.Message}",
                "ReplayClip", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
