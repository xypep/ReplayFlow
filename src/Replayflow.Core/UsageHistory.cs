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

    /// <summary>Years until the SSD reaches its rating if the last month's pace continues.</summary>
    /// <returns>Null as long as there is less than a week to judge by.</returns>
    public static double? YearsUntil(long ratingBytes, IReadOnlyList<DayStats> days, DateOnly today)
    {
        int length = Math.Min(PaceDays, DaysSinceStart(days, today));
        if (length < MinDays) return null;

        long recent = days.Where(d => d.Day > today.AddDays(-length)).Sum(d => d.WrittenBytes);
        if (recent == 0) return null;
        long left = Math.Max(0, ratingBytes - days.Sum(d => d.WrittenBytes));
        return left / ((double)recent / length) / DaysPerYear;
    }

    private static int DaysSinceStart(IReadOnlyList<DayStats> days, DateOnly today) =>
        days.Count == 0 ? 0 : today.DayNumber - days.Min(d => d.Day).DayNumber + 1;
}
