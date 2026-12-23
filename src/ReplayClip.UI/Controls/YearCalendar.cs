using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ReplayClip.Core;

namespace ReplayClip.UI.Controls;

/// <summary>The last twelve months with one cell per day: weeks as columns, Monday on top.</summary>
public sealed class YearCalendar : FrameworkElement
{
    private const int Weeks = 53;
    private const int DaysPerWeek = 7;
    private const double LabelWidth = 32;
    private const double MonthHeight = 18;
    private const double Gap = 3;

    private static readonly string[] Levels = ["Elevated", "Level1", "Level2", "Level3", "Level4"];

    private Dictionary<DateOnly, double> _values = [];
    private DateOnly _today = DateOnly.FromDateTime(DateTime.Now); // Drawn once before the numbers arrive.
    private double _max;
    private DateOnly? _hovered;

    /// <summary>Null when the mouse leaves the days.</summary>
    public event Action<UsageBucket?>? HoverChanged;

    public UsageBucket? Hovered => _hovered is { } day ? new(day, day, _values.GetValueOrDefault(day)) : null;

    private DateOnly FirstMonday => _today.AddDays(-((int)_today.DayOfWeek + 6) % DaysPerWeek - (Weeks - 1) * DaysPerWeek);

    private double Slot => (ActualWidth - LabelWidth) / Weeks;

    public void Show(IReadOnlyList<DayStats> days, DateOnly today, Func<DayStats, double> value)
    {
        _today = today;
        _values = days.ToDictionary(d => d.Day, value);
        _max = _values.Count == 0 ? 0 : _values.Values.Max();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 800 : available.Width;
        return new(width, (width - LabelWidth) / Weeks * DaysPerWeek + MonthHeight);
    }

    protected override void OnRender(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Reacts to the mouse everywhere.
        double slot = Slot;
        foreach ((int row, string name) in new[] { (0, "Mon"), (2, "Wed"), (4, "Fri") })
            DrawLabel(context, name, 0, slot * row + (slot - Gap) / 2, center: true);

        var outline = new Pen((Brush)FindResource("Text"), 1.2);
        DateOnly first = FirstMonday;
        for (int i = 0; first.AddDays(i) <= _today; i++)
        {
            DateOnly day = first.AddDays(i);
            double x = LabelWidth + slot * (i / DaysPerWeek);
            var cell = new Rect(x, slot * (i % DaysPerWeek), slot - Gap, slot - Gap);
            context.DrawRoundedRectangle((Brush)FindResource(Levels[LevelOf(day)]), day == _hovered ? outline : null, cell, 2.5, 2.5);

            // Labels a month at its first full week. The last column has no room for one.
            if (i % DaysPerWeek == 0 && day.Day <= DaysPerWeek && i / DaysPerWeek < Weeks - 1)
                DrawLabel(context, day.ToString("MMM", CultureInfo.InvariantCulture), x, slot * DaysPerWeek + 1, center: false);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point mouse = e.GetPosition(this);
        int week = (int)Math.Floor((mouse.X - LabelWidth) / Slot), row = (int)(mouse.Y / Slot);
        DateOnly day = FirstMonday.AddDays(week * DaysPerWeek + row);
        Hover(week is >= 0 and < Weeks && row < DaysPerWeek && day <= _today ? day : null);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Hover(null);
    }

    private int LevelOf(DateOnly day)
    {
        double value = _values.GetValueOrDefault(day);
        return value <= 0 ? 0 : Math.Clamp((int)Math.Ceiling(value / _max * 4), 1, 4);
    }

    private void Hover(DateOnly? day)
    {
        if (day == _hovered) return;
        _hovered = day;
        InvalidateVisual();
        HoverChanged?.Invoke(Hovered);
    }

    private void DrawLabel(DrawingContext context, string text, double x, double y, bool center)
    {
        var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface((FontFamily)FindResource("UiFont"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            11, (Brush)FindResource("TextDim"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        context.DrawText(label, new Point(x, center ? y - label.Height / 2 : y));
    }
}
