using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ReplayClip.Core;

namespace ReplayClip.UI.Controls;

/// <summary>One bar per day or week. What the bars mean is up to the view, which also describes the hovered one.</summary>
public sealed class BarChart : FrameworkElement
{
    private const double MaxBarWidth = 34;
    private const double MinBarHeight = 3; // Keeps small values visible next to large ones.

    private IReadOnlyList<UsageBucket> _buckets = [];
    private int _hovered = -1;

    /// <summary>Null when the mouse leaves the chart.</summary>
    public event Action<UsageBucket?>? HoverChanged;

    public UsageBucket? Hovered => _hovered >= 0 && _hovered < _buckets.Count ? _buckets[_hovered] : null;

    public void Show(IReadOnlyList<UsageBucket> buckets)
    {
        _buckets = buckets;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        // Transparent, but makes the space between the bars react to the mouse.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var line = (Brush)FindResource("Line");
        for (int i = 0; i <= 3; i++)
            context.DrawRectangle(line, null, new Rect(0, Math.Round((ActualHeight - 1) * i / 3), ActualWidth, 1));
        if (_buckets.Count == 0) return;

        double max = _buckets.Max(b => b.Value);
        if (max <= 0) return;

        double slot = ActualWidth / _buckets.Count;
        double width = Math.Clamp(slot * 0.7, 1, MaxBarWidth);
        double radius = Math.Min(3, width / 3);
        for (int i = 0; i < _buckets.Count; i++)
        {
            if (_buckets[i].Value <= 0) continue;
            double height = Math.Max(MinBarHeight, ActualHeight * _buckets[i].Value / max);
            var brush = (Brush)FindResource(i == _hovered ? "AccentBright" : "Accent");
            context.DrawRoundedRectangle(brush, null,
                new Rect(slot * i + (slot - width) / 2, ActualHeight - height, width, height), radius, radius);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_buckets.Count > 0)
            Hover(Math.Clamp((int)(e.GetPosition(this).X / ActualWidth * _buckets.Count), 0, _buckets.Count - 1));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Hover(-1);
    }

    private void Hover(int index)
    {
        if (index == _hovered) return;
        _hovered = index;
        InvalidateVisual();
        HoverChanged?.Invoke(Hovered);
    }
}
