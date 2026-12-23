using System.Text.Json;
using System.Text.Json.Serialization;

namespace Replayflow.Core;

/// <param name="Keys">System.Windows.Forms.Keys value incl. modifiers; 0 = disabled.</param>
public sealed record HotkeySetting(int Keys, int Seconds);

public sealed record AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public int BufferMinutes { get; init; } = 30;
    public int Fps { get; init; } = 60;
    public int BitrateMbps { get; init; } = 20;

    /// <summary>Calm scenes take less space, and the bitrate is only the upper limit. Otherwise it is the average.</summary>
    public bool ConstantQuality { get; init; } = true;

    /// <summary>Spares the SSD, but needs as much memory as the buffer would need on the disk.</summary>
    public bool BufferInRam { get; init; }

    public int MonitorIndex { get; init; }

    /// <summary>Larger screens are scaled down to this height, smaller ones stay as they are. 0 = never scale.</summary>
    public int MaxHeight { get; init; }

    public bool RecordSystemAudio { get; init; } = true;
    public bool RecordMicrophone { get; init; } = true;

    /// <summary>WASAPI device ID; null follows the Windows default.</summary>
    public string? MicrophoneId { get; init; }

    /// <summary>False mixes both sources into one track (players like Discord only play the first).</summary>
    public bool SeparateAudioTracks { get; init; } = true;

    public string ClipFolder { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Replayflow");

    /// <summary>Parent of the rolling buffer. The app only ever touches its own subfolder in here.</summary>
    public string BufferFolder { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Replayflow");

    /// <summary>Only used by the statistics. SSDs without an entry have the default values.</summary>
    public IReadOnlyList<DriveSetting> Drives { get; init; } = [];

    [JsonConverter(typeof(JsonStringEnumConverter<NotificationSound>))]
    public NotificationSound Sound { get; init; } = NotificationSound.Soft;

    /// <summary>Errors are always shown.</summary>
    public bool ShowSavedMessage { get; init; } = true;

    /// <summary>Repository on GitHub or a Forgejo server. Only contacted when the user looks for an update.</summary>
    public string UpdateSource { get; init; } = "https://github.com/xypep/ReplayFlow";

    // Ctrl+Shift+F8 / F9 / F10. Ctrl+Alt is avoided because it equals AltGr on German keyboards.
    public IReadOnlyList<HotkeySetting> Hotkeys { get; init; } =
        [new(0x30077, 30), new(0x30078, 300), new(0x30079, 1800)];

    public DriveSetting GetDrive(string id) => Drives.FirstOrDefault(d => d.Id == id) ?? new(id);

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Replayflow", "settings.json");

    /// <summary>
    /// Whether switching to <paramref name="other"/> empties the buffer. The microphone is not part of this,
    /// because its track simply continues with a different device.
    /// </summary>
    public bool RequiresNewBuffer(AppSettings other) =>
        (BufferMinutes, Fps, BitrateMbps, ConstantQuality, MonitorIndex, MaxHeight, RecordSystemAudio, RecordMicrophone,
            BufferInRam, BufferFolder) !=
        (other.BufferMinutes, other.Fps, other.BitrateMbps, other.ConstantQuality, other.MonitorIndex, other.MaxHeight,
            other.RecordSystemAudio, other.RecordMicrophone, other.BufferInRam, other.BufferFolder);

    /// <summary>Approximate size of a full buffer, in memory or on the disk (video plus uncompressed audio).</summary>
    [JsonIgnore]
    public long EstimatedBufferBytes => EstimatedBytesPerHour * BufferMinutes / 60;

    /// <summary>Approximate amount recorded. Does not depend on the length of the buffer.</summary>
    [JsonIgnore]
    public long EstimatedBytesPerHour
    {
        get
        {
            int tracks = (RecordSystemAudio ? 1 : 0) + (RecordMicrophone ? 1 : 0);
            return 3600 * (BitrateMbps * 1_000_000L / 8 + tracks * (long)AudioTrack.BytesPerSecond);
        }
    }

    public static AppSettings Load(string path)
    {
        try
        {
            return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new()).Sanitized();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(); // Missing or hand-edited into something invalid: start with defaults.
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    }

    private AppSettings Sanitized()
    {
        var defaults = new AppSettings();
        return this with
        {
            BufferMinutes = Math.Clamp(BufferMinutes, 1, 120),
            Fps = Math.Clamp(Fps, 15, 240),
            BitrateMbps = Math.Clamp(BitrateMbps, 2, 150),
            MonitorIndex = Math.Clamp(MonitorIndex, 0, 15),
            MaxHeight = MaxHeight <= 0 ? 0 : Math.Clamp(MaxHeight / 2 * 2, 240, 4320), // Encoders need even sizes.
            MicrophoneId = string.IsNullOrWhiteSpace(MicrophoneId) ? null : MicrophoneId,
            Drives = Drives?.Where(d => d?.Id is not null)
                .Select(d => d with { RatingTb = Math.Clamp(d.RatingTb, 1, 99_999), WrittenTb = Math.Clamp(d.WrittenTb, 0, 99_999) })
                .ToList() ?? defaults.Drives,
            ClipFolder = string.IsNullOrWhiteSpace(ClipFolder) ? defaults.ClipFolder : ClipFolder,
            BufferFolder = string.IsNullOrWhiteSpace(BufferFolder) ? defaults.BufferFolder : BufferFolder,
            UpdateSource = string.IsNullOrWhiteSpace(UpdateSource) ? defaults.UpdateSource : UpdateSource,
            Hotkeys = Hotkeys?.Where(h => h is { Seconds: > 0 }).ToList() ?? defaults.Hotkeys,
        };
    }
}
