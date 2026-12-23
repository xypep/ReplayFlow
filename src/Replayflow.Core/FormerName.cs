namespace Replayflow.Core;

/// <summary>
/// Up to version 2.1 the app was called ReplayClip. This takes over what that version left on the PC, once.
/// </summary>
public static class FormerName
{
    public const string Name = "ReplayClip";

    /// <summary>Two recorders at once would double the load and fight over the hotkeys.</summary>
    public static bool IsRunning
    {
        get
        {
            if (!Mutex.TryOpenExisting($@"Local\{Name}", out Mutex? mutex)) return false;
            mutex.Dispose();
            return true;
        }
    }

    /// <summary>Call before anything reads the settings. Does nothing while the old version is still running.</summary>
    public static void TakeOver()
    {
        if (IsRunning) return;
        var defaults = new AppSettings();
        TakeOver(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Name),
            Path.GetDirectoryName(AppSettings.DefaultPath)!,
            Path.Combine(Path.GetDirectoryName(defaults.ClipFolder)!, Name),
            Path.Combine(Path.GetDirectoryName(defaults.BufferFolder)!, Name));
    }

    /// <param name="oldData">Settings, statistics and crash log of the old version.</param>
    /// <param name="newData">Where they belong now. Nothing happens if this folder exists already.</param>
    /// <param name="oldClips">Former default folder for clips. They stay there and it stays in use.</param>
    /// <param name="oldBuffer">Former default folder for the buffer.</param>
    public static void TakeOver(string oldData, string newData, string oldClips, string oldBuffer)
    {
        if (Directory.Exists(newData) || (!Directory.Exists(oldData) && !Directory.Exists(oldClips))) return;
        try
        {
            if (Directory.Exists(oldData)) Directory.Move(oldData, newData);

            string settingsPath = Path.Combine(newData, Path.GetFileName(AppSettings.DefaultPath));
            // Without a file, the old version was using its own default folders.
            AppSettings settings = File.Exists(settingsPath)
                ? AppSettings.Load(settingsPath)
                : new AppSettings { BufferFolder = oldBuffer };
            if (!File.Exists(settingsPath) && Directory.Exists(oldClips)) settings = settings with { ClipFolder = oldClips };

            DeleteBuffer(settings.BufferFolder);
            if (string.Equals(settings.BufferFolder, oldBuffer, StringComparison.OrdinalIgnoreCase))
            {
                settings = settings with { BufferFolder = new AppSettings().BufferFolder };
                DeleteIfEmpty(oldBuffer);
            }
            settings.Save(settingsPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CrashLog.Write(e); // The app works without, only with default settings.
        }
    }

    /// <summary>After a crash or shutdown, several GB can be left that no one else would ever delete.</summary>
    private static void DeleteBuffer(string parent)
    {
        string folder = Path.Combine(parent, $"{Name}Buffer");
        if (!Directory.Exists(folder)) return;
        ReplayBuffer.DeleteLeftovers(folder);
        DeleteIfEmpty(folder);
    }

    private static void DeleteIfEmpty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
}
