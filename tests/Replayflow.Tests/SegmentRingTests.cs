using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class SegmentRingTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly SegmentRing _ring;

    public SegmentRingTests() => _ring = new SegmentRing(new FileStore(_folder.Path));

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Select_ReturnsOverlappingSegmentsInOrder()
    {
        for (int i = 0; i < 10; i++) Add(i * 2, i * 2 + 2);

        Assert.Equal([4, 6, 8, 10], Select(5, 11));
    }

    [Fact]
    public void Select_BridgesShortGapButStopsAtLongOne()
    {
        Add(0, 2);
        Add(60, 62);
        Add(65, 67);

        Assert.Equal([60, 65], Select(0, 67));
    }

    [Fact]
    public void Select_StopsWhenFormatChanges()
    {
        Add(0, 2, "h264 1920x1080");
        Add(2, 4, "h264 1280x720");
        Add(4, 6, "h264 1280x720");

        Assert.Equal([2, 4], Select(0, 6));
    }

    [Fact]
    public void Prune_DeletesExpiredFiles()
    {
        string old = _folder.File("old.ts"), current = _folder.File("new.ts");
        File.WriteAllText(old, "");
        File.WriteAllText(current, "");
        _ring.Add(new("old.ts", Seconds(0), Seconds(2), "f"));
        _ring.Add(new("new.ts", Seconds(2), Seconds(4), "f"));

        _ring.Prune(Seconds(3));

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(current));
        Assert.Equal([2], Select(0, 4));
    }

    private static TimeSpan Seconds(double s) => TimeSpan.FromSeconds(s);

    private void Add(double start, double end, string format = "f") =>
        _ring.Add(new($"{start}.ts", Seconds(start), Seconds(end), format));

    private IEnumerable<double> Select(double from, double to) =>
        _ring.Select(Seconds(from), Seconds(to)).Select(s => s.Start.TotalSeconds);
}
