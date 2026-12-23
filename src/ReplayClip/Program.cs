using ReplayClip.Core;

namespace ReplayClip;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, @"Local\ReplayClip", out bool isFirstInstance);
        if (!isFirstInstance) return;

        ApplicationConfiguration.Initialize();

        string ffmpegPath = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (!File.Exists(ffmpegPath))
        {
            MessageBox.Show($"ffmpeg.exe is missing. Expected at:\n{ffmpegPath}\n\nRun build.ps1 to create a complete build.",
                "ReplayClip", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        Application.Run(new TrayApp(ffmpegPath, AppSettings.DefaultPath));
    }
}
