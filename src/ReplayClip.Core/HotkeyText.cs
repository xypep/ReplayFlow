namespace ReplayClip.Core;

/// <summary>Readable names for the key values stored in <see cref="HotkeySetting"/>.</summary>
public static class HotkeyText
{
    public const int Shift = 0x10000, Control = 0x20000, Alt = 0x40000;
    public const int KeyMask = 0xFFFF;

    private static readonly Dictionary<int, string> Names = new()
    {
        [0x13] = "Pause", [0x20] = "Space", [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home",
        [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down", [0x2C] = "PrintScreen", [0x2D] = "Insert",
        [0x6A] = "Num *", [0x6B] = "Num +", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /", [0x91] = "ScrollLock",
    };

    public static string Format(int keys)
    {
        if (keys == 0) return "None";
        var parts = new List<string>();
        if ((keys & Control) != 0) parts.Add("Ctrl");
        if ((keys & Alt) != 0) parts.Add("Alt");
        if ((keys & Shift) != 0) parts.Add("Shift");
        parts.Add((keys & KeyMask) switch
        {
            >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)(keys & KeyMask)).ToString(),
            >= 0x60 and <= 0x69 => $"Num {(keys & KeyMask) - 0x60}",
            >= 0x70 and <= 0x87 => $"F{(keys & KeyMask) - 0x6F}",
            int key => Names.GetValueOrDefault(key, $"Key {key}"),
        });
        return string.Join(" + ", parts);
    }

    /// <summary>A bare letter as a global hotkey would make that key unusable everywhere else.</summary>
    public static bool IsAllowed(int keys) =>
        (keys & KeyMask) is >= 0x70 and <= 0x87 || (keys & (Control | Alt)) != 0;

    public static string FormatDuration(int seconds) => seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds} s";
}
