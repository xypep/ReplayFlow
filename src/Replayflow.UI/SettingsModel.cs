using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Replayflow.Core;

namespace Replayflow.UI;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new(property));
    }
}

public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

public sealed class HotkeyModel(int number, HotkeySetting hotkey) : Observable
{
    private int _keys = hotkey.Keys;
    private int _seconds = hotkey.Seconds;

    public string Label { get; } = $"Clip {number}";
    public int Keys { get => _keys; set => Set(ref _keys, value); }
    public int Seconds { get => _seconds; set => Set(ref _seconds, value); }
}

public sealed class DriveModel(PhysicalDrive drive, DriveSetting setting) : Observable
{
    private int _ratingTb = setting.RatingTb;
    private int _writtenTb = setting.WrittenTb;

    public string Id => drive.Id;
    public string Name => drive.Name;
    public int RatingTb { get => _ratingTb; set => Set(ref _ratingTb, value); }
    public int WrittenTb { get => _writtenTb; set => Set(ref _writtenTb, value); }

    public DriveSetting ToSetting()
    {
        DriveSetting changed = setting with { RatingTb = RatingTb };
        if (WrittenTb == setting.WrittenTb) return changed;
        return changed with
        {
            WrittenTb = WrittenTb,
            WrittenOn = WrittenTb == 0 ? null : DateOnly.FromDateTime(DateTime.Now),
        };
    }

    /// <returns>Empty if the buffer is fine where it is.</returns>
    public static string DescribeBetterBuffer(AppSettings settings, IReadOnlyList<PhysicalDrive> drives) =>
        !settings.BufferInRam && PhysicalDrive.FindBetterForBuffer(settings.BufferFolder, drives) is { } better
            ? $"{better.Letters} is an NVMe SSD and usually the better place for the buffer."
            : "";
}

/// <summary>Editable copy of the settings, nothing takes effect before <see cref="ToSettings"/> is applied.</summary>
public sealed class SettingsModel : Observable
{
    private const int HotkeySlots = 3;
    private static readonly int[] DefaultHeights = [0, 1440, 1080, 720, 480];

    private readonly AppSettings _original;
    private int _bufferMinutes, _fps, _bitrateMbps, _monitor;
    private Choice<int> _height;
    private Choice<string?> _microphone;
    private Choice<NotificationSound> _sound;
    private bool _constantQuality, _bufferInRam, _recordSystemAudio, _recordMicrophone, _separateAudioTracks, _showSavedMessage, _autostart;
    private string _clipFolder, _bufferFolder, _updateSource;

    public SettingsModel(AppSettings settings, IReadOnlyList<(string Id, string Name)> microphones,
        IReadOnlyList<PhysicalDrive> drives, bool autostart)
    {
        _original = settings;
        _bufferMinutes = settings.BufferMinutes;
        _fps = settings.Fps;
        _bitrateMbps = settings.BitrateMbps;
        _constantQuality = settings.ConstantQuality;
        _bufferInRam = settings.BufferInRam;
        _monitor = settings.MonitorIndex + 1;
        _recordSystemAudio = settings.RecordSystemAudio;
        _recordMicrophone = settings.RecordMicrophone;
        _separateAudioTracks = settings.SeparateAudioTracks;
        _showSavedMessage = settings.ShowSavedMessage;
        _sound = Sounds.First(s => s.Value == settings.Sound);
        _clipFolder = settings.ClipFolder;
        _bufferFolder = settings.BufferFolder;
        _updateSource = settings.UpdateSource;
        _autostart = autostart;

        // A value edited into the file by hand is kept as an additional choice.
        Heights = [.. DefaultHeights.Union([settings.MaxHeight])
            .Select(h => new Choice<int>(h, h == 0 ? "Native (monitor)" : $"{h}p"))];
        _height = Heights.First(h => h.Value == settings.MaxHeight);

        List<Choice<string?>> devices =
            [new(null, "Windows default"), .. microphones.Select(m => new Choice<string?>(m.Id, m.Name))];
        // Keep the choice while the device is unplugged instead of silently falling back.
        if (devices.All(d => d.Value != settings.MicrophoneId))
            devices.Add(new(settings.MicrophoneId, "Selected microphone (not connected)"));
        MicrophoneChoices = devices;
        _microphone = devices.First(d => d.Value == settings.MicrophoneId);

        Drives = [.. drives.Where(d => !d.IsHardDisk).Select(d => new DriveModel(d, settings.GetDrive(d.Id)))];
        Hotkeys = [.. Enumerable.Range(0, HotkeySlots).Select(i =>
            new HotkeyModel(i + 1, i < settings.Hotkeys.Count ? settings.Hotkeys[i] : new(0, 60)))];
    }

    public IReadOnlyList<Choice<int>> Heights { get; }
    public IReadOnlyList<Choice<NotificationSound>> Sounds { get; } =
        [new(NotificationSound.Off, "Off"), new(NotificationSound.Soft, "Soft"), new(NotificationSound.Windows, "Windows sound")];
    public IReadOnlyList<Choice<string?>> MicrophoneChoices { get; }
    public IReadOnlyList<HotkeyModel> Hotkeys { get; }
    public IReadOnlyList<DriveModel> Drives { get; }

    public int BufferMinutes { get => _bufferMinutes; set => Set(ref _bufferMinutes, value); }
    public int Fps { get => _fps; set => Set(ref _fps, value); }
    public int BitrateMbps { get => _bitrateMbps; set => Set(ref _bitrateMbps, value); }
    public bool ConstantQuality { get => _constantQuality; set => Set(ref _constantQuality, value); }
    public bool BufferInRam { get => _bufferInRam; set => Set(ref _bufferInRam, value); }
    public int Monitor { get => _monitor; set => Set(ref _monitor, value); }
    public Choice<int> Height { get => _height; set => Set(ref _height, value); }
    public Choice<string?> Microphone { get => _microphone; set => Set(ref _microphone, value); }
    public bool RecordSystemAudio { get => _recordSystemAudio; set => Set(ref _recordSystemAudio, value); }
    public bool RecordMicrophone { get => _recordMicrophone; set => Set(ref _recordMicrophone, value); }
    public bool SeparateAudioTracks { get => _separateAudioTracks; set => Set(ref _separateAudioTracks, value); }
    public Choice<NotificationSound> Sound { get => _sound; set => Set(ref _sound, value); }
    public bool ShowSavedMessage { get => _showSavedMessage; set => Set(ref _showSavedMessage, value); }
    public bool Autostart { get => _autostart; set => Set(ref _autostart, value); }
    public string ClipFolder { get => _clipFolder; set => Set(ref _clipFolder, value); }
    public string BufferFolder { get => _bufferFolder; set => Set(ref _bufferFolder, value); }

    public string UpdateSource { get => _updateSource; set => Set(ref _updateSource, value); }

    public AppSettings ToSettings() => _original with
    {
        BufferMinutes = BufferMinutes,
        Fps = Fps,
        BitrateMbps = BitrateMbps,
        ConstantQuality = ConstantQuality,
        BufferInRam = BufferInRam,
        MonitorIndex = Monitor - 1,
        MaxHeight = Height.Value,
        // Sorted, so that plugging in a drive does not look like a change. Drives that are not connected keep theirs.
        Drives = [.. _original.Drives.Where(d => Drives.All(m => m.Id != d.Id))
            .Concat(Drives.Select(m => m.ToSetting()).Where(d => d != new DriveSetting(d.Id)))
            .OrderBy(d => d.Id, StringComparer.Ordinal)],
        RecordSystemAudio = RecordSystemAudio,
        RecordMicrophone = RecordMicrophone,
        MicrophoneId = Microphone.Value,
        SeparateAudioTracks = SeparateAudioTracks,
        Sound = Sound.Value,
        ShowSavedMessage = ShowSavedMessage,
        ClipFolder = ClipFolder.Trim(),
        BufferFolder = BufferFolder.Trim(),
        UpdateSource = UpdateSource.Trim(),
        Hotkeys = [.. Hotkeys.Select(h => new HotkeySetting(h.Keys, h.Seconds))],
    };

    /// <summary>Compares contents; records compare the hotkey list by reference only.</summary>
    public static bool AreEqual(AppSettings a, AppSettings b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);
}
