namespace ReplayClip.Core;

/// <summary>Neither the tray app nor the window has a console, so without this a crash would leave no trace.</summary>
public static class CrashLog
{
    public static string FilePath { get; } = Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "crash.log");

    public static void Write(object exception)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, $"{DateTime.Now:s}\n{exception}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing sensible left to do.
        }
    }
}
