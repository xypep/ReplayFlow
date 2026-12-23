namespace ReplayClip;

/// <summary>
/// System-wide hotkeys through RegisterHotKey. Unlike a keyboard hook this costs nothing while idle,
/// adds no input latency and does not look suspicious to anti-cheat software.
/// </summary>
internal sealed class HotkeyManager : NativeWindow, IDisposable
{
    private readonly Dictionary<int, Action> _actions = [];

    public HotkeyManager() => CreateHandle(new CreateParams());

    /// <returns>False if another application already owns the combination.</returns>
    public bool TryRegister(Keys keys, Action action)
    {
        uint modifiers = NativeMethods.ModNoRepeat;
        if (keys.HasFlag(Keys.Alt)) modifiers |= NativeMethods.ModAlt;
        if (keys.HasFlag(Keys.Control)) modifiers |= NativeMethods.ModControl;
        if (keys.HasFlag(Keys.Shift)) modifiers |= NativeMethods.ModShift;

        int id = _actions.Count + 1;
        if (!NativeMethods.RegisterHotKey(Handle, id, modifiers, (uint)(keys & Keys.KeyCode))) return false;
        _actions[id] = action;
        return true;
    }

    public void Clear()
    {
        foreach (int id in _actions.Keys) NativeMethods.UnregisterHotKey(Handle, id);
        _actions.Clear();
    }

    public void Dispose()
    {
        Clear();
        DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WmHotkey && _actions.TryGetValue((int)m.WParam, out Action? action)) action();
        base.WndProc(ref m);
    }
}
