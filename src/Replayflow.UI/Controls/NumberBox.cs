using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Replayflow.UI.Controls;

/// <summary>Whole number within a range. Mouse wheel and arrow keys change it while focused.</summary>
public sealed class NumberBox : TextBox
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(int), typeof(NumberBox),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (box, _) => ((NumberBox)box).ShowValue()) { DefaultUpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });

    // A bound 0 is no change and would leave the field empty. Not before loading, because setting the text
    // earlier would win against the binding of a list entry.
    public NumberBox() => Loaded += (_, _) => ShowValue();

    public int Value
    {
        get => (int)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public int Minimum { get; set; }
    public int Maximum { get; set; } = int.MaxValue;
    public int Step { get; set; } = 1;

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        e.Handled = !e.Text.All(char.IsAsciiDigit);
        base.OnPreviewTextInput(e);
    }

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        base.OnTextChanged(e);
        // Values outside the range are only corrected on leaving, otherwise "30" could not be typed if 5 is the minimum.
        if (int.TryParse(Text, out int value) && value >= Minimum && value <= Maximum) Value = value;
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (int.TryParse(Text, out int value)) Value = Math.Clamp(value, Minimum, Maximum);
        ShowValue();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down)
        {
            Change(e.Key == Key.Up ? Step : -Step);
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (IsKeyboardFocused) // Otherwise scrolling the page would change numbers by accident.
        {
            Change(e.Delta > 0 ? Step : -Step);
            e.Handled = true;
        }
        base.OnPreviewMouseWheel(e);
    }

    private void Change(int by) => Value = Math.Clamp(Value + by, Minimum, Maximum);

    private void ShowValue()
    {
        if (Text != Value.ToString()) Text = Value.ToString();
    }
}
