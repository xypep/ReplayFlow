using System.Diagnostics;
using ReplayClip.Core;

namespace ReplayClip;

internal static class Program
{
    private const string EditArgument = "--edit";

    [STAThread]
    private static void Main(string[] args)
    {
        // A failing button or menu item is no reason to stop recording.
        Application.ThreadException += (_, e) =>
        {
            WriteCrashLog(e.Exception);
            MessageBox.Show($"{e.Exception.Message}\n\nDetails are in crash.log next to the settings file.",
                "ReplayClip: Unexpected error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrashLog(e.ExceptionObject);
        ApplicationConfiguration.Initialize();

        string ffmpegPath = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (!File.Exists(ffmpegPath))
        {
            MessageBox.Show($"ffmpeg.exe is missing. Expected at:\n{ffmpegPath}\n\nRun build.ps1 to create a complete build.",
                "ReplayClip", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (args is [EditArgument, ..])
        {
            EditorForm.Run(ffmpegPath, args.ElementAtOrDefault(1));
            return;
        }

        using var mutex = new Mutex(initiallyOwned: true, @"Local\ReplayClip", out bool isFirstInstance);
        if (!isFirstInstance) return;

        Application.Run(new TrayApp(ffmpegPath, AppSettings.DefaultPath));
    }

    /// <summary>
    /// Runs the editor as a separate process. While only recording, nothing of it is loaded; closing it
    /// returns all of its memory, and a crash in there cannot interrupt the recording.
    /// </summary>
    /// <param name="clip">Null lets the user pick one.</param>
    public static void StartEditor(string? clip)
    {
        string[] arguments = clip is null ? [EditArgument] : [EditArgument, clip];
        Process.Start(Environment.ProcessPath!, arguments).Dispose();
    }

    /// <summary>A tray app has no console, so without this file a crash would leave no trace.</summary>
    private static void WriteCrashLog(object exception)
    {
        try
        {
            string folder = Path.GetDirectoryName(AppSettings.DefaultPath)!;
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "crash.log"), $"{DateTime.Now:s}\n{exception}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing sensible left to do.
        }
    }
}
