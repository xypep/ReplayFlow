using System.ComponentModel;

namespace ReplayClip;

/// <summary>Film strip with a draggable start and end, plus a position marker for the preview.</summary>
internal sealed class TimelineBar : Control
{
    private static readonly TimeSpan MinSelection = TimeSpan.FromSeconds(2);

    private enum DragTarget { None, Start, End, Position }

    private readonly Image?[] _thumbnails;
    private DragTarget _drag;
    private TimeSpan _duration;

    public TimelineBar(int thumbnailCount)
    {
        _thumbnails = new Image?[thumbnailCount];
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(32, 32, 32);
    }

    /// <summary>The user moved the marker or one of the handles.</summary>
    public event Action? PositionChanged;

    public TimeSpan Start { get; private set; }
    public TimeSpan End { get; private set; }
    public TimeSpan Position { get; private set; }

    private int HandleWidth => LogicalToDeviceUnits(8);
    private int TrackWidth => Math.Max(1, Width - 2 * HandleWidth);

    /// <summary>Starts over with everything selected.</summary>
    public void Reset(TimeSpan duration)
    {
        _duration = End = duration;
        Start = Position = TimeSpan.Zero;
        ClearThumbnails();
        Invalidate();
    }

    public void SetThumbnail(int index, Image image)
    {
        _thumbnails[index]?.Dispose();
        _thumbnails[index] = image;
        Invalidate();
    }

    public void MovePosition(TimeSpan time)
    {
        Position = Clamp(time, TimeSpan.Zero, _duration);
        Invalidate();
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

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _duration <= TimeSpan.Zero) return;
        _drag = HitTest(e.X);
        DragTo(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag == DragTarget.None)
            Cursor = HitTest(e.X) is DragTarget.Start or DragTarget.End ? Cursors.SizeWE : Cursors.Hand;
        else
            DragTo(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _drag = DragTarget.None;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        for (int i = 0; i < _thumbnails.Length; i++)
        {
            int left = HandleWidth + TrackWidth * i / _thumbnails.Length;
            int right = HandleWidth + TrackWidth * (i + 1) / _thumbnails.Length;
            if (_thumbnails[i] is { } image) g.DrawImage(image, left, 0, right - left, Height);
        }
        if (_duration <= TimeSpan.Zero) return;

        int start = ToX(Start), end = ToX(End), position = ToX(Position);
        using var discarded = new SolidBrush(Color.FromArgb(190, 20, 20, 20));
        g.FillRectangle(discarded, 0, 0, start, Height);
        g.FillRectangle(discarded, end, 0, Width - end, Height);

        // The handles sit outside the selection, so they never cover what is kept.
        g.FillRectangle(Brushes.Gold, start - HandleWidth, 0, HandleWidth, Height);
        g.FillRectangle(Brushes.Gold, end, 0, HandleWidth, Height);
        g.FillRectangle(Brushes.Gold, start, 0, end - start, 2);
        g.FillRectangle(Brushes.Gold, start, Height - 2, end - start, 2);
        g.FillRectangle(Brushes.White, position - 1, 0, 2, Height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ClearThumbnails();
        base.Dispose(disposing);
    }

    private DragTarget HitTest(int x)
    {
        int tolerance = HandleWidth / 2;
        if (x >= ToX(End) - tolerance && x <= ToX(End) + HandleWidth + tolerance) return DragTarget.End;
        if (x >= ToX(Start) - HandleWidth - tolerance && x <= ToX(Start) + tolerance) return DragTarget.Start;
        return DragTarget.Position;
    }

    private void DragTo(int x)
    {
        TimeSpan time = _duration * ((x - HandleWidth) / (double)TrackWidth);
        if (_drag == DragTarget.Start) MoveStart(time);
        else if (_drag == DragTarget.End) MoveEnd(time);
        else if (_drag == DragTarget.Position) MovePosition(time);
    }

    private int ToX(TimeSpan time) => HandleWidth + (int)(TrackWidth * (time / _duration));

    private void ClearThumbnails()
    {
        for (int i = 0; i < _thumbnails.Length; i++)
        {
            _thumbnails[i]?.Dispose();
            _thumbnails[i] = null;
        }
    }

    // Tolerates max < min, which happens for clips shorter than the minimum selection.
    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) =>
        value > max ? (max > TimeSpan.Zero ? max : TimeSpan.Zero) : value < min ? min : value;
}
