using System.Text.Json;
using System.Text.Json.Serialization;

namespace Replayflow.Core;

/// <summary>What was written to one drive on one day.</summary>
/// <param name="BufferBytes">Written for the rolling buffer, almost all of it deleted again.</param>
/// <param name="ClipBytes">Written for clips.</param>
/// <param name="FreedBytes">Given back by replacing clips with a shorter version.</param>
/// <param name="Drive">See <see cref="PhysicalDrive.IdOf"/>; null in entries from before version 2.4.</param>
public sealed record DayStats(
    DateOnly Day, double RecordedSeconds = 0, long BufferBytes = 0, int Clips = 0, long ClipBytes = 0, long FreedBytes = 0,
    string? Drive = null)
{
    [JsonIgnore]
    public long WrittenBytes => BufferBytes + ClipBytes;
}

/// <summary>
/// Counts what the recorder does, as one entry per day and drive. That stays below 70 KB per year, and
/// counting is only an addition. Thread-safe.
/// </summary>
public sealed class UsageStats
{
    // Leaving out zeros halves the file.
    private static readonly JsonSerializerOptions JsonOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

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

    /// <summary>Entries of older versions name no drive. They are attributed to the ones in use now.</summary>
    public void AssignDrives(string bufferDrive, string clipDrive)
    {
        if (bufferDrive.Length == 0) return; // Not recognised. Maybe at the next start.
        lock (_gate)
        {
            if (_days.All(d => d.Drive is not null)) return;
            DayStats[] days = [.. _days.SelectMany(d => d.Drive is not null ? [d] : Split(d, bufferDrive, clipDrive))];
            _days.Clear();
            _days.AddRange(days);
            _hasChanges = true;
        }
    }

    private static DayStats[] Split(DayStats day, string bufferDrive, string clipDrive) =>
        bufferDrive == clipDrive
            ? [day with { Drive = bufferDrive }]
            :
            [
                new(day.Day, day.RecordedSeconds, day.BufferBytes, Drive: bufferDrive),
                day with { RecordedSeconds = 0, BufferBytes = 0, Drive = clipDrive },
            ];

    public void AddRecording(string drive, TimeSpan length, long bytes) => Update(drive, day => day with
    {
        RecordedSeconds = day.RecordedSeconds + length.TotalSeconds,
        BufferBytes = day.BufferBytes + bytes,
    });

    public void AddClip(string drive, long bytes) => Update(drive, day => day with
    {
        Clips = day.Clips + 1,
        ClipBytes = day.ClipBytes + bytes,
    });

    public void AddTrim(string drive, long writtenBytes, long freedBytes) => Update(drive, day => day with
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
                File.WriteAllText(partial, JsonSerializer.Serialize(_days, JsonOptions));
                File.Move(partial, _path, overwrite: true);
                _hasChanges = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Retried with the next save.
            }
        }
    }

    private void Update(string drive, Func<DayStats, DayStats> change)
    {
        lock (_gate)
        {
            DateOnly today = _today();
            int index = _days.FindLastIndex(d => d.Day == today && d.Drive == drive);
            if (index < 0)
            {
                _days.Add(new(today, Drive: drive));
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
