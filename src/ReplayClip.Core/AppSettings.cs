using System.Text.Json;

namespace ReplayClip.Core;

/// <param name="Keys">System.Windows.Forms.Keys value incl. modifiers; 0 = disabled.</param>
public sealed record HotkeySetting(int Keys, int Seconds);

public sealed record AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public int BufferMinutes { get; init; } = 30;
    public int Fps { get; init; } = 60;
    public int BitrateMbps { get; init; } = 20;
    public int MonitorIndex { get; init; }
    public bool RecordSystemAudio { get; init; } = true;
    public bool RecordMicrophone { get; init; } = true;

    /// <summary>False mixes both sources into one track (players like Discord only play the first).</summary>
    public bool SeparateAudioTracks { get; init; } = true;

    public string ClipFolder { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ReplayClip");

    /// <summary>Parent of the rolling buffer. The app only ever touches its own subfolder in here.</summary>
    public string BufferFolder { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReplayClip");

    // Ctrl+Shift+F8 / F9 / F10. Ctrl+Alt is avoided because it equals AltGr on German keyboards.
    public IReadOnlyList<HotkeySetting> Hotkeys { get; init; } =
        [new(0x30077, 30), new(0x30078, 300), new(0x30079, 1800)];

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ReplayClip", "settings.json");

    /// <summary>Changing any of these requires restarting the capture, which empties the buffer.</summary>
    public bool RequiresNewBuffer(AppSettings other) =>
        (BufferMinutes, Fps, BitrateMbps, MonitorIndex, RecordSystemAudio, RecordMicrophone, BufferFolder) !=
        (other.BufferMinutes, other.Fps, other.BitrateMbps, other.MonitorIndex, other.RecordSystemAudio,
            other.RecordMicrophone, other.BufferFolder);

    /// <summary>Approximate disk usage of a full buffer (video plus uncompressed audio).</summary>
    public long EstimatedBufferBytes
    {
        get
        {
            int tracks = (RecordSystemAudio ? 1 : 0) + (RecordMicrophone ? 1 : 0);
            long bytesPerSecond = BitrateMbps * 1_000_000L / 8 + tracks * (long)AudioTrack.BytesPerSecond;
            return bytesPerSecond * BufferMinutes * 60;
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
            ClipFolder = string.IsNullOrWhiteSpace(ClipFolder) ? defaults.ClipFolder : ClipFolder,
            BufferFolder = string.IsNullOrWhiteSpace(BufferFolder) ? defaults.BufferFolder : BufferFolder,
            Hotkeys = Hotkeys?.Where(h => h is { Seconds: > 0 }).ToList() ?? defaults.Hotkeys,
        };
    }
}
