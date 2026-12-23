using System.Diagnostics;
using ReplayClip.Core;

namespace ReplayClip;

internal static class Program
{
    private const string EditArgument = "--edit";

    [STAThread]
    private static void Main(string[] args)
    {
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
}
