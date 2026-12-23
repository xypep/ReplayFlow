using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Replayflow.Core;

namespace Replayflow.UI.Views;

public partial class SettingsView : UserControl
{
    /// <summary>Usually enough for 720p at 60 FPS.</summary>
    private const int SmallVideoBitrate = 8;

    /// <summary>What should at least remain free for a game that is started later.</summary>
    private const long MemoryForGame = 8_000_000_000;

    private readonly IShell _shell;
    private readonly IReadOnlyList<PhysicalDrive> _drives = PhysicalDrive.List();
    private SettingsModel _model = null!; // Set by Reset in the constructor.
    private bool _isApplying;

    public SettingsView(IShell shell)
    {
        InitializeComponent();
        _shell = shell;
        Reset();
    }

    private bool IsDirty =>
        _model.Autostart != Autostart.IsEnabled || !SettingsModel.AreEqual(_model.ToSettings(), _shell.Settings);

    private void Reset()
    {
        _model = new SettingsModel(_shell.Settings, Microphones.List(), _drives, Autostart.IsEnabled);
        _model.PropertyChanged += (_, _) => ShowState();
        foreach (HotkeyModel hotkey in _model.Hotkeys) hotkey.PropertyChanged += (_, _) => ShowState();
        foreach (DriveModel drive in _model.Drives) drive.PropertyChanged += (_, _) => ShowState();
        DriveCard.Visibility = _model.Drives.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DataContext = _model;
        Mixed.IsChecked = !_model.SeparateAudioTracks;
        OnDisk.IsChecked = !_model.BufferInRam;
        ShowState();
    }

    private void ShowState()
    {
        AppSettings settings = _model.ToSettings();
        string upTo = settings.ConstantQuality ? "up to" : "about";
        Estimate.Text = settings.BufferInRam
            ? $"Uses up to {Format.Size(settings.EstimatedBufferBytes)} of RAM. Only saved clips are written to the disk."
            : $"Uses up to {Format.Size(settings.EstimatedBufferBytes)} of disk space and writes {upTo} " +
              $"{Format.Size(settings.EstimatedBytesPerHour)} per hour.";
        ShowMemory(settings);
        BitrateLabel.Text = settings.ConstantQuality ? "Bitrate limit (Mbit/s)" : "Bitrate (Mbit/s)";
        BitrateHint.Visibility = settings.MaxHeight is > 0 and <= 720 && settings.BitrateMbps > SmallVideoBitrate
            ? Visibility.Visible
            : Visibility.Collapsed;
        BitrateHint.Text = $"{SmallVideoBitrate} Mbit/s are usually enough for {settings.MaxHeight}p and write far less.";
        BufferHint.Text = DriveModel.DescribeBetterBuffer(settings, _drives);
        BufferHint.Visibility = BufferHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyBar.Visibility = IsDirty ? Visibility.Visible : Visibility.Collapsed;
        ApplyBar.IsEnabled = !_isApplying;
        ApplyHint.Text = _isApplying ? "Applying..."
            : _shell.Settings.RequiresNewBuffer(settings) ? "Applying these changes clears the current buffer."
            : "Unsaved changes. The buffer is kept.";
    }

    /// <summary>Only before the change: afterwards the buffer itself is part of the memory in use.</summary>
    private void ShowMemory(AppSettings settings)
    {
        bool isNew = settings.BufferInRam && !_shell.Settings.BufferInRam;
        MemoryHint.Visibility = isNew ? Visibility.Visible : Visibility.Collapsed;
        if (!isNew) return;

        long available = SystemMemory.GetAvailableBytes();
        bool isEnough = available - settings.EstimatedBufferBytes > MemoryForGame;
        MemoryHint.Text = $"{Format.Size(available)} of RAM are free now. " + (isEnough
            ? "If it gets short, the buffer gives up its oldest part."
            : "That is little next to a game. A shorter buffer or a lower bitrate needs less.");
        MemoryHint.Foreground = (Brush)FindResource(isEnough ? "TextDim" : "Warning");
    }

    private void OnDiscard(object sender, RoutedEventArgs e) => Reset();

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        AppSettings settings = _model.ToSettings();
        try
        {
            // Fails here, visibly, instead of later in the background.
            Directory.CreateDirectory(Path.GetFullPath(settings.ClipFolder));
            Directory.CreateDirectory(Path.GetFullPath(settings.BufferFolder));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await _shell.ShowErrorAsync("Folder cannot be used", error.Message);
            return;
        }

        _isApplying = true;
        ShowState();
        Autostart.IsEnabled = _model.Autostart;
        string? problem = await _shell.ApplySettingsAsync(settings);
        _isApplying = false;
        Reset();
        if (problem is null) _shell.Announce("Settings applied");
        else await _shell.ShowErrorAsync("Settings could not be applied", problem);
    }

    private void OnPlaySound(object sender, RoutedEventArgs e) => Chime.Play(_model.Sound.Value, isSuccess: true);

    private async void OnCheckForUpdate(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        try
        {
            await CheckForUpdateAsync();
        }
        catch (UpdateException error)
        {
            UpdateStatus.Text = error.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            UpdateStatus.Text = $"The update could not be prepared. {error.Message}";
        }
        finally
        {
            UpdateButton.IsEnabled = true;
        }
    }

    private async Task CheckForUpdateAsync()
    {
        Version current = GetType().Assembly.GetName().Version!;
        current = new Version(current.Major, current.Minor, current.Build); // Release tags have three parts.
        string source = _model.UpdateSource;
        using var updater = new Updater(source);

        UpdateStatus.Text = "Looking for an update...";
        if (await updater.FindAsync(current) is not { } update)
        {
            UpdateStatus.Text = $"You have the newest version ({current}).";
            return;
        }

        UpdateStatus.Text = $"Version {update.Version} is available.";
        if (!await _shell.ConfirmAsync($"Update to {update.Version}?", DescribeUpdate(update, current), "Update")) return;

        string folder = Path.Combine(Path.GetTempPath(), "Replayflow-Update");
        await updater.DownloadAsync(update, folder, new Progress<double>(p => UpdateStatus.Text = $"Downloading... {p:P0}"));

        UpdateStatus.Text = "Installing, Replayflow restarts in a moment...";
        // The new version closes this window. Getting past here means that it gave up, and has said why.
        using Process installer = Process.Start(Path.Combine(folder, "Replayflow.exe"),
            ["--install", Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)]);
        await installer.WaitForExitAsync();
        UpdateStatus.Text = "The update was not installed.";
    }

    private static string DescribeUpdate(UpdateInfo update, Version current)
    {
        string text = $"You have version {current}. The download is {Format.Size(update.Size)}.\n\n" +
                      "Replayflow restarts, and what is in the buffer is lost. Settings, stats and clips stay.";
        if (update.Download.Scheme == "http") text += $"\n\nThe connection to {update.Download.Host} is not encrypted.";
        return update.Notes.Length == 0 ? text : $"{text}\n\n{update.Notes}";
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        bool isClipFolder = (string)((Button)sender).Tag == nameof(SettingsModel.ClipFolder);
        var dialog = new OpenFolderDialog { InitialDirectory = isClipFolder ? _model.ClipFolder : _model.BufferFolder };
        if (dialog.ShowDialog() != true) return;
        if (isClipFolder) _model.ClipFolder = dialog.FolderName;
        else _model.BufferFolder = dialog.FolderName;
    }

    private async void OnHotkeyFocused(object sender, KeyboardFocusChangedEventArgs e) =>
        await _shell.Recorder.SendAsync(new(ControlCommand.SuspendHotkeys));

    private async void OnHotkeyLeft(object sender, KeyboardFocusChangedEventArgs e) =>
        await _shell.Recorder.SendAsync(new(ControlCommand.ResumeHotkeys));
}
