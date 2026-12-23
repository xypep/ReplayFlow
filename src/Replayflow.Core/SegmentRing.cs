namespace Replayflow.Core;

/// <param name="Name">Of the chunk in the <see cref="IChunkStore"/>.</param>
/// <param name="Format">Codec and resolution. Only segments of equal format can be joined without re-encoding.</param>
public sealed record VideoSegment(string Name, TimeSpan Start, TimeSpan End, string Format);

/// <summary>Ordered list of finished video segments. Not thread-safe; <see cref="ReplayBuffer"/> guards it.</summary>
public sealed class SegmentRing(IChunkStore store)
{
    /// <summary>
    /// A capture restart (e.g. a game switching to fullscreen) leaves a short gap that is bridged by a
    /// still frame. Longer gaps, such as a manual pause, are never part of a clip.
    /// </summary>
    public static readonly TimeSpan MaxJoinableGap = TimeSpan.FromSeconds(10);

    private readonly List<VideoSegment> _segments = [];

    public TimeSpan? FirstStart => _segments.Count == 0 ? null : _segments[0].Start;
    public TimeSpan? LastEnd => _segments.Count == 0 ? null : _segments[^1].End;

    public void Add(VideoSegment segment) => _segments.Add(segment);

    /// <summary>Newest joinable run of segments that overlaps the given range.</summary>
    public List<VideoSegment> Select(TimeSpan from, TimeSpan to)
    {
        var result = new List<VideoSegment>();
        for (int i = _segments.Count - 1; i >= 0; i--)
        {
            VideoSegment segment = _segments[i];
            if (segment.Start >= to) continue;
            if (segment.End <= from) break;
            if (result.Count > 0 &&
                (segment.Format != result[^1].Format || result[^1].Start - segment.End > MaxJoinableGap)) break;
            result.Add(segment);
        }
        result.Reverse();
        return result;
    }

    public void Prune(TimeSpan olderThan)
    {
        int expired = 0;
        while (expired < _segments.Count && _segments[expired].End < olderThan)
        {
            try
            {
                store.Delete(_segments[expired].Name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                break; // Locked, e.g. by a virus scanner. Retried on the next run.
            }
            expired++;
        }
        _segments.RemoveRange(0, expired);
    }
}
