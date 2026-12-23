using System.Runtime.InteropServices;

namespace Replayflow;

internal static partial class NativeMethods
{
    public const int WmHotkey = 0x0312;
    public const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModNoRepeat = 0x4000;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint window, int id);

    /// <summary>Windows 11 rounds menus and borderless windows only on request. Windows 10 ignores this.</summary>
    public static void RoundCorners(nint window)
    {
        const int cornerPreference = 33;
        int round = 2;
        _ = DwmSetWindowAttribute(window, cornerPreference, in round, sizeof(int));
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
}
