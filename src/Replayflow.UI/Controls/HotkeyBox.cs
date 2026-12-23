using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Replayflow.Core;

namespace Replayflow.UI.Controls;

/// <summary>Records a key combination. Delete or Backspace clears it, Escape keeps the current one.</summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly DependencyProperty KeysProperty = DependencyProperty.Register(
        nameof(Keys), typeof(int), typeof(HotkeyBox),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (box, _) => ((HotkeyBox)box).ShowKeys()));

    public HotkeyBox() => ShowKeys();

    /// <summary>In the format of <see cref="HotkeySetting.Keys"/>.</summary>
    public int Keys
    {
        get => (int)GetValue(KeysProperty);
        set => SetValue(KeysProperty, value);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        Text = "Press keys...";
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        ShowKeys();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key; // Alt combinations and F10 arrive as "System".
        if (key == Key.Tab) return;
        e.Handled = true;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;

        if (key is Key.Delete or Key.Back)
        {
            Keys = 0;
        }
        else if (key != Key.Escape)
        {
            int keys = KeyInterop.VirtualKeyFromKey(key);
            ModifierKeys modifiers = Keyboard.Modifiers;
            if (modifiers.HasFlag(ModifierKeys.Control)) keys |= HotkeyText.Control;
            if (modifiers.HasFlag(ModifierKeys.Alt)) keys |= HotkeyText.Alt;
            if (modifiers.HasFlag(ModifierKeys.Shift)) keys |= HotkeyText.Shift;
            if (!HotkeyText.IsAllowed(keys)) return;
            Keys = keys;
        }
        Keyboard.ClearFocus();
    }

    private void ShowKeys() => Text = HotkeyText.Format(Keys);
}
