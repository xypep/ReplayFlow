using Microsoft.Win32;
using Replayflow.Core;

namespace Replayflow.UI;

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Replayflow";

    private static string Command => $"\"{RecorderClient.RecorderPath}\" --background";

    public static bool IsEnabled
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is not null;
        }
        set
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>Brings entries up to date that an older version wrote or that point to a previous folder.</summary>
    public static void Refresh()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key?.GetValue(FormerName.Name) is not null)
        {
            key.DeleteValue(FormerName.Name);
            IsEnabled = true;
        }
        if (IsEnabled) IsEnabled = true;
    }
}
