using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class UsageStatsTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    private readonly TempFolder _folder = new();
    private DateOnly _now = Today;

    private string StatsPath => _folder.File("stats.json");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Counts_PerDay_AndSurviveARestart()
    {
        UsageStats stats = UsageStats.Load(StatsPath, () => _now);
        stats.AddRecording(TimeSpan.FromSeconds(2), 5000);
        stats.AddRecording(TimeSpan.FromSeconds(2), 5000);
        stats.AddClip(700);
        stats.Save();

        _now = Today.AddDays(1);
        stats = UsageStats.Load(StatsPath, () => _now);
        stats.AddTrim(writtenBytes: 100, freedBytes: 600);
        stats.Save();

        Assert.Equal(
            [new(Today, 4, 10_000, 1, 700, 0), new(Today.AddDays(1), 0, 0, 0, 100, 600)],
            UsageStats.Load(StatsPath).Days);
    }

    [Fact]
    public void Save_WithoutChanges_WritesNothing()
    {
        UsageStats.Load(StatsPath).Save();

        Assert.False(File.Exists(StatsPath));
    }

    [Fact]
    public void DamagedFile_IsKeptForRescue()
    {
        File.WriteAllText(StatsPath, "[{ broken");

        UsageStats stats = UsageStats.Load(StatsPath);
        stats.AddClip(1);
        stats.Save();

        Assert.Single(stats.Days);
        Assert.Equal("[{ broken", File.ReadAllText(StatsPath + ".bad"));
    }

    [Fact]
    public void AYearOfDailyUse_StaysSmall()
    {
        UsageStats stats = UsageStats.Load(StatsPath, () => _now);
        for (int i = 0; i < 365; i++, _now = _now.AddDays(1))
        {
            stats.AddRecording(TimeSpan.FromHours(4.123456), 41_234_567_890);
            stats.AddClip(1_234_567_890);
        }
        stats.Save();

        Assert.InRange(new FileInfo(StatsPath).Length, 1, 60_000);
    }

    [Fact]
    public void ShortRange_HasOneBucketPerDay()
    {
        DayStats[] days = [Clips(Today.AddDays(-7), 9), Clips(Today.AddDays(-6), 2), Clips(Today, 3)];

        IReadOnlyList<UsageBucket> buckets = UsageHistory.Bucket(days, Today, 7, d => d.Clips);

        Assert.Equal([2, 0, 0, 0, 0, 0, 3], buckets.Select(b => b.Value));
        Assert.Equal(new(Today, Today, 3), buckets[^1]);
    }

    [Fact]
    public void LongRange_IsSummedByWeek_WithoutLosingADay()
    {
        DayStats[] days = [.. Enumerable.Range(0, 100).Select(i => Clips(Today.AddDays(-i), 1))];

        IReadOnlyList<UsageBucket> buckets = UsageHistory.Bucket(days, Today, null, d => d.Clips);

        Assert.Equal(100, buckets.Sum(b => b.Value));
        Assert.Equal(new(Today.AddDays(-6), Today, 7), buckets[^1]);
    }

    [Fact]
    public void YearsUntil_FollowsThePaceOfTheLastMonth()
    {
        const long gigabyte = 1_000_000_000;
        DayStats[] days = [.. Enumerable.Range(0, 60).Select(i =>
            new DayStats(Today.AddDays(-i), BufferBytes: i < 30 ? 40 * gigabyte : 1000 * gigabyte))];
        long left = 600_000 * gigabyte - (30 * 40 + 30 * 1000) * gigabyte;

        Assert.Equal(left / (40.0 * gigabyte) / 365.25, UsageHistory.YearsUntil(600_000 * gigabyte, days, Today)!.Value, 6);
    }

    [Fact]
    public void YearsUntil_NeedsAWeek()
    {
        DayStats[] days = [new(Today.AddDays(-5), BufferBytes: 1), new(Today, BufferBytes: 1)];

        Assert.Null(UsageHistory.YearsUntil(1000, days, Today));
        Assert.Null(UsageHistory.YearsUntil(1000, [], Today));
    }

    private static DayStats Clips(DateOnly day, int count) => new(day, Clips: count);
}
