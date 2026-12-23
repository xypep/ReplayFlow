using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ReplayClip.UI.Controls;

/// <summary>Film strip with a draggable start and end, plus a position marker for the preview.</summary>
public sealed class TimelineBar : FrameworkElement
{
    public const int ThumbnailCount = 12;
    private const double HandleWidth = 9;

    private static readonly TimeSpan MinSelection = TimeSpan.FromSeconds(2);
    private static readonly Brush Discarded = Frozen(Color.FromArgb(200, 12, 12, 14));
    private static readonly Brush Track = Frozen(Color.FromRgb(38, 38, 40));
    private static readonly Brush Handle = Frozen(Color.FromRgb(31, 166, 74));

    private enum DragTarget { None, Start, End, Position }

    private readonly ImageSource?[] _thumbnails = new ImageSource?[ThumbnailCount];
    private DragTarget _drag;
    private TimeSpan _duration;

    /// <summary>The user moved the marker or one of the handles.</summary>
    public event Action? PositionChanged;

    public TimeSpan Start { get; private set; }
    public TimeSpan End { get; private set; }
    public TimeSpan Position { get; private set; }

    private double TrackWidth => Math.Max(1, ActualWidth - 2 * HandleWidth);

    /// <summary>Starts over with everything selected.</summary>
    public void Reset(TimeSpan duration)
    {
        _duration = End = duration;
        Start = Position = TimeSpan.Zero;
        Array.Clear(_thumbnails);
        InvalidateVisual();
    }

    public void SetThumbnail(int index, ImageSource image)
    {
        _thumbnails[index] = image;
        InvalidateVisual();
    }

    public void MovePosition(TimeSpan time)
    {
        Position = Clamp(time, TimeSpan.Zero, _duration);
        InvalidateVisual();
        PositionChanged?.Invoke();
    }

    public void MoveStart(TimeSpan time)
    {
        Start = Clamp(time, TimeSpan.Zero, End - MinSelection);
        MovePosition(Start);
    }

    public void MoveEnd(TimeSpan time)
    {
        End = Clamp(time, Start + MinSelection, _duration);
        MovePosition(End);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_duration <= TimeSpan.Zero) return;
        double x = e.GetPosition(this).X;
        _drag = HitTest(x);
        CaptureMouse();
        DragTo(x);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        double x = e.GetPosition(this).X;
        if (_drag == DragTarget.None)
            Cursor = HitTest(x) is DragTarget.Start or DragTarget.End ? Cursors.SizeWE : Cursors.Hand;
        else
            DragTo(x);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _drag = DragTarget.None;
        ReleaseMouseCapture();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double height = ActualHeight;
        var bounds = new Rect(0, 0, ActualWidth, height);
        dc.PushClip(new RectangleGeometry(bounds, 6, 6));
        dc.DrawRectangle(Track, null, bounds);

        double width = TrackWidth / ThumbnailCount;
        for (int i = 0; i < ThumbnailCount; i++)
        {
            if (_thumbnails[i] is not { } image) continue;
            // Fill the cell and crop the sides, a squeezed picture is hard to recognise.
            var cell = new Rect(HandleWidth + i * width, 0, width, height);
            double imageWidth = Math.Max(width, height * image.Width / image.Height);
            dc.PushClip(new RectangleGeometry(cell));
            dc.DrawImage(image, new Rect(cell.X - (imageWidth - width) / 2, 0, imageWidth, height));
            dc.Pop();
        }

        if (_duration > TimeSpan.Zero)
        {
            double start = ToX(Start), end = ToX(End);
            dc.DrawRectangle(Discarded, null, new Rect(0, 0, start, height));
            dc.DrawRectangle(Discarded, null, new Rect(end, 0, ActualWidth - end, height));

            // The handles sit outside the selection, so they never cover what is kept.
            dc.DrawRectangle(Handle, null, new Rect(start - HandleWidth, 0, HandleWidth, height));
            dc.DrawRectangle(Handle, null, new Rect(end, 0, HandleWidth, height));
            dc.DrawRectangle(Handle, null, new Rect(start, 0, end - start, 2));
            dc.DrawRectangle(Handle, null, new Rect(start, height - 2, end - start, 2));
            foreach (double x in (double[])[start - HandleWidth / 2, end + HandleWidth / 2])
                dc.DrawRectangle(Brushes.White, null, new Rect(x - 1, height / 2 - 8, 2, 16));
            dc.DrawRectangle(Brushes.White, null, new Rect(ToX(Position) - 1, 0, 2, height));
        }
        dc.Pop();
    }

    private DragTarget HitTest(double x)
    {
        const double tolerance = HandleWidth / 2;
        if (x >= ToX(End) - tolerance && x <= ToX(End) + HandleWidth + tolerance) return DragTarget.End;
        if (x >= ToX(Start) - HandleWidth - tolerance && x <= ToX(Start) + tolerance) return DragTarget.Start;
        return DragTarget.Position;
    }

    private void DragTo(double x)
    {
        TimeSpan time = _duration * ((x - HandleWidth) / TrackWidth);
        if (_drag == DragTarget.Start) MoveStart(time);
        else if (_drag == DragTarget.End) MoveEnd(time);
        else if (_drag == DragTarget.Position) MovePosition(time);
    }

    private double ToX(TimeSpan time) =>
        HandleWidth + (_duration > TimeSpan.Zero ? TrackWidth * (time / _duration) : 0);

    // Tolerates max < min, which happens for clips shorter than the minimum selection.
    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) =>
        value > max ? (max > TimeSpan.Zero ? max : TimeSpan.Zero) : value < min ? min : value;

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
