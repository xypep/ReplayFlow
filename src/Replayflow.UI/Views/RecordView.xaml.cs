using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Replayflow.Core;

namespace Replayflow.UI.Views;

public partial class RecordView : UserControl
{
    private readonly IShell _shell;
    private bool _isSaving;

    public RecordView(IShell shell)
    {
        InitializeComponent();
        _shell = shell;
        _shell.Recorder.Changed += ShowState;
        ShowSettings();
        ShowState();
    }

    private sealed record SaveChoice(int Seconds, string Title, string Hotkey);
    private sealed record SetupItem(string Name, string Value);

    public void ShowSettings()
    {
        AppSettings settings = _shell.Settings;
        SaveButtons.ItemsSource = settings.Hotkeys.Select(h => new SaveChoice(h.Seconds,
            HotkeyText.FormatDuration(h.Seconds), h.Keys == 0 ? "No hotkey" : HotkeyText.Format(h.Keys))).ToList();
        Setup.ItemsSource = new SetupItem[]
        {
            new("Video", $"{(settings.MaxHeight == 0 ? "Native" : $"{settings.MaxHeight}p")}, {settings.Fps} FPS"),
            new("Bitrate", $"{(settings.ConstantQuality ? "up to " : "")}{settings.BitrateMbps} Mbit/s"),
            new("Audio", (settings.RecordSystemAudio, settings.RecordMicrophone) switch
            {
                (true, true) => "System + microphone",
                (true, false) => "System",
                (false, true) => "Microphone",
                _ => "Off",
            }),
            new(settings.BufferInRam ? "Buffer in RAM" : "Buffer on disk", $"up to {Format.Size(settings.EstimatedBufferBytes)}"),
        };
    }

    private void ShowState()
    {
        RecorderSnapshot? status = _shell.Recorder.Status;
        Headline.Text = status?.State switch
        {
            null => "Not running",
            RecorderState.Recording => "Recording",
            RecorderState.Starting => "Starting...",
            RecorderState.Failed => "Capture unavailable",
            _ => "Paused",
        };
        Detail.Text = status switch
        {
            null => "Start the recorder to keep the last minutes at hand.",
            { State: RecorderState.Recording } => $"Encoder: {status.Detail}",
            { State: RecorderState.Failed } => status.Detail,
            { State: RecorderState.Stopped } => "What is already buffered can still be saved.",
            _ => "Looking for the best encoder of this PC.",
        };
        MainAction.Content = status?.State switch
        {
            null => "Start",
            RecorderState.Stopped => "Resume",
            _ => "Pause",
        };
        MainAction.Style = (Style)FindResource(status is null or { State: RecorderState.Stopped } ? "AccentButton" : "Button");

        TimeSpan buffered = TimeSpan.FromSeconds(status?.BufferedSeconds ?? 0);
        TimeSpan length = TimeSpan.FromMinutes(status?.BufferMinutes ?? _shell.Settings.BufferMinutes);
        BufferBar.Value = Math.Min(1, buffered / length);
        BufferText.Text = $"{Format.Time(buffered < length ? buffered : length)} of {Format.Time(length)} buffered";

        SaveButtons.IsEnabled = buffered > TimeSpan.Zero && !_isSaving;
        SaveHint.Text = _isSaving ? "Saving..." : "";
    }

    private async void OnMainAction(object sender, RoutedEventArgs e)
    {
        if (_shell.Recorder.Status is not { } status)
        {
            try
            {
                RecorderClient.StartRecorder();
            }
            catch (Win32Exception error)
            {
                await _shell.ShowErrorAsync("Recorder could not be started", $"{RecorderClient.RecorderPath}\n\n{error.Message}");
            }
            return;
        }

        MainAction.IsEnabled = false; // Stopping cleanly takes a moment.
        await _shell.Recorder.SendAsync(new(ControlCommand.SetPaused, Paused: status.State != RecorderState.Stopped));
        MainAction.IsEnabled = true;
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        _isSaving = true;
        ShowState();
        ControlResponse? response = await _shell.Recorder.SendAsync(
            new(ControlCommand.SaveClip, Seconds: (int)((Button)sender).Tag));
        _isSaving = false;
        ShowState();

        if (response?.ClipPath is { } clip) _shell.Announce($"Saved: {Path.GetFileName(clip)}");
        else await _shell.ShowErrorAsync("Clip could not be saved", response?.Error ?? "The recorder is not running.");
    }
}
