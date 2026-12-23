namespace Replayflow.Core;

/// <summary>A bar of the chart: one day, or one week in long ranges. Both dates are inclusive.</summary>
public sealed record UsageBucket(DateOnly First, DateOnly Last, double Value);

/// <summary>Prepares the entries of <see cref="UsageStats"/> for display.</summary>
public static class UsageHistory
{
    /// <summary>More daily bars than this would be too thin to read.</summary>
    private const int MaxDailyBuckets = 90;

    private const int MinDays = 7;
    private const int PaceDays = 30;
    private const double DaysPerYear = 365.25;

    /// <param name="length">Number of days up to today; null for everything.</param>
    public static IReadOnlyList<UsageBucket> Bucket(
        IReadOnlyList<DayStats> days, DateOnly today, int? length, Func<DayStats, double> value)
    {
        int count = length ?? Math.Max(MinDays, DaysSinceStart(days, today));
        int size = count > MaxDailyBuckets ? 7 : 1;
        Dictionary<DateOnly, double> values = days.ToDictionary(d => d.Day, value);

        var buckets = new List<UsageBucket>();
        // Backwards from today, so that only the oldest week can reach beyond the range.
        for (DateOnly last = today; last > today.AddDays(-count); last = last.AddDays(-size))
        {
            DateOnly first = last.AddDays(1 - size);
            double sum = Enumerable.Range(0, size).Sum(i => values.GetValueOrDefault(first.AddDays(i)));
            buckets.Add(new(first, last, sum));
        }
        buckets.Reverse();
        return buckets;
    }

    /// <summary>Adds up the drives.</summary>
    /// <returns>One entry per day, oldest first.</returns>
    public static IReadOnlyList<DayStats> MergeDrives(IReadOnlyList<DayStats> entries) =>
    [
        .. entries.GroupBy(e => e.Day).OrderBy(g => g.Key).Select(g => new DayStats(
            g.Key, g.Sum(e => e.RecordedSeconds), g.Sum(e => e.BufferBytes), g.Sum(e => e.Clips),
            g.Sum(e => e.ClipBytes), g.Sum(e => e.FreedBytes))),
    ];

    /// <summary>What a year amounts to at the pace of the last month.</summary>
    /// <returns>Null as long as there is less than a week to judge by.</returns>
    public static double? BytesPerYear(IReadOnlyList<DayStats> days, DateOnly today)
    {
        int length = Math.Min(PaceDays, DaysSinceStart(days, today));
        if (length < MinDays) return null;
        return (double)days.Where(d => d.Day > today.AddDays(-length)).Sum(d => d.WrittenBytes) / length * DaysPerYear;
    }

    private static int DaysSinceStart(IReadOnlyList<DayStats> days, DateOnly today) =>
        days.Count == 0 ? 0 : today.DayNumber - days.Min(d => d.Day).DayNumber + 1;
}
