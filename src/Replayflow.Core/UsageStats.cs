using System.Text.Json;
using System.Text.Json.Serialization;

namespace Replayflow.Core;

/// <param name="BufferBytes">Written for the rolling buffer, almost all of it deleted again.</param>
/// <param name="ClipBytes">Written for clips.</param>
/// <param name="FreedBytes">Given back by replacing clips with a shorter version.</param>
public sealed record DayStats(
    DateOnly Day, double RecordedSeconds = 0, long BufferBytes = 0, int Clips = 0, long ClipBytes = 0, long FreedBytes = 0)
{
    [JsonIgnore]
    public long WrittenBytes => BufferBytes + ClipBytes;
}

/// <summary>
/// Counts what the recorder does, as one entry per day. That stays below 50 KB per year, and counting is
/// only an addition. Thread-safe.
/// </summary>
public sealed class UsageStats
{
    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly Func<DateOnly> _today;
    private readonly List<DayStats> _days;
    private bool _hasChanges;

    private UsageStats(string path, List<DayStats> days, Func<DateOnly>? today)
    {
        _path = path;
        _days = days;
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
    }

    public static string DefaultPath =>
        Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "stats.json");

    /// <summary>Oldest first. Days without any activity are missing.</summary>
    public IReadOnlyList<DayStats> Days
    {
        get { lock (_gate) return [.. _days]; }
    }

    /// <param name="today">Replaces the clock in tests.</param>
    public static UsageStats Load(string path, Func<DateOnly>? today = null)
    {
        List<DayStats> days = [];
        try
        {
            if (File.Exists(path)) days = JsonSerializer.Deserialize<List<DayStats>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            SetAside(path);
        }
        return new(path, days, today);
    }

    public void AddRecording(TimeSpan length, long bytes) => Update(day => day with
    {
        RecordedSeconds = day.RecordedSeconds + length.TotalSeconds,
        BufferBytes = day.BufferBytes + bytes,
    });

    public void AddClip(long bytes) => Update(day => day with
    {
        Clips = day.Clips + 1,
        ClipBytes = day.ClipBytes + bytes,
    });

    public void AddTrim(long writtenBytes, long freedBytes) => Update(day => day with
    {
        ClipBytes = day.ClipBytes + writtenBytes,
        FreedBytes = day.FreedBytes + freedBytes,
    });

    /// <summary>Does nothing if nothing has changed. Statistics are never worth an error message.</summary>
    public void Save()
    {
        lock (_gate)
        {
            if (!_hasChanges) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                // Written next to the old file first, so that a power cut cannot destroy the history.
                string partial = _path + ".partial";
                File.WriteAllText(partial, JsonSerializer.Serialize(_days));
                File.Move(partial, _path, overwrite: true);
                _hasChanges = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Retried with the next save.
            }
        }
    }

    private void Update(Func<DayStats, DayStats> change)
    {
        lock (_gate)
        {
            DateOnly today = _today();
            int index = _days.FindLastIndex(d => d.Day == today);
            if (index < 0)
            {
                _days.Add(new(today));
                index = _days.Count - 1;
            }
            _days[index] = change(_days[index]);
            _hasChanges = true;
        }
    }

    /// <summary>Keeps an unreadable file instead of overwriting it with the next save.</summary>
    private static void SetAside(string path)
    {
        try
        {
            File.Move(path, path + ".bad", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing more can be done for it.
        }
    }
}
