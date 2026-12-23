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
        stats.AddRecording("NVMe", TimeSpan.FromSeconds(2), 5000);
        stats.AddRecording("NVMe", TimeSpan.FromSeconds(2), 5000);
        stats.AddClip("SATA", 700);
        stats.Save();

        _now = Today.AddDays(1);
        stats = UsageStats.Load(StatsPath, () => _now);
        stats.AddTrim("SATA", writtenBytes: 100, freedBytes: 600);
        stats.Save();

        Assert.Equal(
            [
                new(Today, 4, 10_000, Drive: "NVMe"),
                new(Today, Clips: 1, ClipBytes: 700, Drive: "SATA"),
                new(Today.AddDays(1), ClipBytes: 100, FreedBytes: 600, Drive: "SATA"),
            ],
            UsageStats.Load(StatsPath).Days);
        Assert.Equal(
            [new(Today, 4, 10_000, 1, 700), new(Today.AddDays(1), ClipBytes: 100, FreedBytes: 600)],
            UsageHistory.MergeDrives(stats.Days));
    }

    [Fact]
    public void EntriesOfOlderVersions_AreAttributedOnce()
    {
        File.WriteAllText(StatsPath,
            """[{"Day":"2026-12-22","RecordedSeconds":4,"BufferBytes":10000,"Clips":1,"ClipBytes":700,"FreedBytes":5}]""");

        UsageStats stats = UsageStats.Load(StatsPath);
        stats.AssignDrives("", "NVMe"); // Not recognised: better later than wrong.
        stats.AssignDrives("SATA", "NVMe");
        stats.AssignDrives("Other", "Other"); // The folders may move later, the history must not.
        stats.Save();

        DateOnly day = Today.AddDays(-1);
        Assert.Equal(
            [new(day, 4, 10_000, Drive: "SATA"), new(day, Clips: 1, ClipBytes: 700, FreedBytes: 5, Drive: "NVMe")],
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
        stats.AddClip("SSD", 1);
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
            stats.AddRecording("253552000000", TimeSpan.FromHours(4.123456), 41_234_567_890);
            stats.AddClip("CN45BTC0000000", 1_234_567_890);
        }
        stats.Save();

        Assert.InRange(new FileInfo(StatsPath).Length, 1, 70_000);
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

    private static DayStats Clips(DateOnly day, int count) => new(day, Clips: count);
}
