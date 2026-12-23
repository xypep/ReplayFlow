namespace ReplayClip;

/// <summary>Text box that records a key combination. Delete or Backspace clears it.</summary>
internal sealed class HotkeyBox : TextBox
{
    private Keys _keys;

    public HotkeyBox()
    {
        ReadOnly = true;
        BackColor = SystemColors.Window;
        Hotkey = Keys.None;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Keys Hotkey
    {
        get => _keys;
        set
        {
            _keys = value;
            Text = Format(value);
        }
    }

    public static string Format(Keys keys)
    {
        if (keys == Keys.None) return "None";
        var parts = new List<string>();
        if (keys.HasFlag(Keys.Control)) parts.Add("Ctrl");
        if (keys.HasFlag(Keys.Alt)) parts.Add("Alt");
        if (keys.HasFlag(Keys.Shift)) parts.Add("Shift");
        Keys key = keys & Keys.KeyCode;
        parts.Add(key is >= Keys.D0 and <= Keys.D9 ? ((char)key).ToString() : key.ToString());
        return string.Join("+", parts);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (keyData is Keys.Tab or (Keys.Shift | Keys.Tab) or Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData is Keys.Delete or Keys.Back)
        {
            Hotkey = Keys.None;
            return true;
        }

        bool isModifierOnly = key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin;
        bool isFunctionKey = key is >= Keys.F1 and <= Keys.F24;
        bool hasModifier = (keyData & (Keys.Control | Keys.Alt)) != 0;

        // A bare letter as a global hotkey would make that key unusable everywhere else.
        if (!isModifierOnly && (isFunctionKey || hasModifier)) Hotkey = keyData;
        return true;
    }
}
