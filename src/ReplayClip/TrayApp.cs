using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Media;
using Microsoft.Win32;
using ReplayClip.Core;

namespace ReplayClip;

/// <summary>Tray icon, menu and hotkeys. Everything in here runs on the UI thread unless noted.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int MaxTooltipLength = 127; // Limit of NotifyIcon.Text

    private readonly string _ffmpegPath;
    private readonly string _settingsPath;
    private readonly SynchronizationContext _ui;
    private readonly HotkeyManager _hotkeys = new();
    private readonly Icon _activeIcon = CreateIcon(Color.Crimson);
    private readonly Icon _idleIcon = CreateIcon(Color.Gray);
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _statusItem = new("Starting...") { Enabled = false };
    private readonly ToolStripMenuItem _saveMenu = new("Save clip");
    private readonly ToolStripMenuItem _pauseItem = new("Pause recording");
    private readonly ToolStripMenuItem _settingsItem = new("Settings...");

    private AppSettings _settings;
    private ReplayBuffer? _buffer;
    private string? _notifiedClip; // Clip the visible balloon is about, if any.
    private bool _paused;
    private bool _hasRecorded;
    private bool _isTransitioning;
    private bool _isExiting;

    public TrayApp(string ffmpegPath, string settingsPath)
    {
        _ffmpegPath = ffmpegPath;
        _settingsPath = settingsPath;
        _settings = AppSettings.Load(settingsPath);

        var menu = new ContextMenuStrip(); // Creating a control installs the WinForms SynchronizationContext.
        _ui = SynchronizationContext.Current!;
        _pauseItem.Click += async (_, _) => await TogglePauseAsync();
        _settingsItem.Click += async (_, _) => await EditSettingsAsync();
        menu.Items.AddRange([
            _statusItem, new ToolStripSeparator(),
            _saveMenu, _pauseItem,
            new ToolStripMenuItem("Edit clip...", null, (_, _) => Program.StartEditor(null)),
            new ToolStripMenuItem("Open clip folder", null, (_, _) => OpenClipFolder()),
            _settingsItem, new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, async (_, _) => await ExitAsync()),
        ]);

        _tray = new NotifyIcon { Icon = _idleIcon, Text = "ReplayClip", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => OpenClipFolder();
        _tray.BalloonTipClicked += (_, _) => EditNotifiedClip();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        ApplyHotkeys();
        StartBuffer();
    }

    private void StartBuffer()
    {
        _hasRecorded = false;
        try
        {
            _buffer = new ReplayBuffer(_settings, _ffmpegPath,
                // Reads the settings on every start, so a new microphone only needs a restart of the sources.
                (kind, track) => new WasapiSource(kind, track,
                    kind == AudioSourceKind.Microphone ? _settings.MicrophoneId : null),
                ChildProcessJob.Add);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowStatus(new(RecorderState.Failed, e.Message));
            return;
        }

        _buffer.StatusChanged += status => _ui.Post(_ => ShowStatus(status), null);
        WarnIfDiskIsTooSmall();
        if (!_paused) _buffer.Start();
    }

    private void ShowStatus(RecorderStatus status)
    {
        if (_isExiting) return; // Posted by the recorder while shutting down; the tray icon may be gone.

        string text = status.State switch
        {
            RecorderState.Recording => $"Recording last {_settings.BufferMinutes} min ({status.Detail})",
            RecorderState.Starting => "Starting...",
            RecorderState.Failed => "Capture unavailable, retrying...",
            _ => "Paused",
        };
        _statusItem.Text = text;
        _tray.Icon = status.State == RecorderState.Recording ? _activeIcon : _idleIcon;
        string tooltip = $"ReplayClip: {text}";
        _tray.Text = tooltip.Length <= MaxTooltipLength ? tooltip : tooltip[..MaxTooltipLength];

        if (status.State == RecorderState.Recording) _hasRecorded = true;

        // Interruptions such as the lock screen are normal. Only a capture that never worked needs attention.
        if (status.State == RecorderState.Failed && !_hasRecorded)
            Notify("Recording does not start", status.Detail, ToolTipIcon.Error);
    }

    private async Task SaveClipAsync(int seconds)
    {
        if (_buffer is not { } buffer) return;
        SystemSounds.Asterisk.Play(); // Immediate feedback, balloons are hidden while a game is in fullscreen.
        try
        {
            string clip = await buffer.SaveClipAsync(
                TimeSpan.FromSeconds(seconds), _settings.ClipFolder, _settings.SeparateAudioTracks);
            Notify("Clip saved", $"{Path.GetFileName(clip)}\nClick to trim it.", ToolTipIcon.Info, clip);
        }
        catch (Exception e) when (e is ClipException or IOException or UnauthorizedAccessException
                                      or System.ComponentModel.Win32Exception)
        {
            SystemSounds.Hand.Play();
            Notify("Clip could not be saved", e.Message, ToolTipIcon.Error);
        }
    }

    private void ApplyHotkeys()
    {
        _hotkeys.Clear();
        _saveMenu.DropDownItems.Clear();
        var taken = new List<string>();
        foreach (HotkeySetting hotkey in _settings.Hotkeys.Where(h => h.Keys != 0))
        {
            var keys = (Keys)hotkey.Keys;
            async void Save() => await SaveClipAsync(hotkey.Seconds);
            if (!_hotkeys.TryRegister(keys, Save)) taken.Add(HotkeyBox.Format(keys));

            _saveMenu.DropDownItems.Add(new ToolStripMenuItem($"Last {FormatDuration(hotkey.Seconds)}", null, (_, _) => Save())
            {
                ShortcutKeyDisplayString = HotkeyBox.Format(keys),
            });
        }
        _saveMenu.Enabled = _saveMenu.DropDownItems.Count > 0;

        if (taken.Count > 0)
            Notify("Hotkey already in use", $"{string.Join(", ", taken)} belongs to another app. Choose a different one in Settings.",
                ToolTipIcon.Warning);
    }

    private Task TogglePauseAsync() => RunTransitionAsync(async () =>
    {
        _paused = !_paused;
        _pauseItem.Text = _paused ? "Resume recording" : "Pause recording";
        if (_buffer is null) return;
        if (_paused) await _buffer.StopAsync();
        else _buffer.Start();
    });

    private Task EditSettingsAsync() => RunTransitionAsync(async () =>
    {
        // Otherwise the dialog could not record a combination that is currently active.
        _hotkeys.Clear();
        using var form = new SettingsForm(_settings);
        if (form.ShowDialog() != DialogResult.OK)
        {
            ApplyHotkeys();
            return;
        }

        bool needsNewBuffer = _settings.RequiresNewBuffer(form.Result) || _buffer is null;
        bool microphoneChanged = _settings.MicrophoneId != form.Result.MicrophoneId;
        _settings = form.Result;
        ApplyHotkeys();
        try
        {
            _settings.Save(_settingsPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notify("Settings could not be saved", e.Message, ToolTipIcon.Error);
        }

        if (needsNewBuffer)
        {
            if (_buffer is not null) await _buffer.DisposeAsync();
            _buffer = null;
            StartBuffer();
        }
        else if (microphoneChanged && !_paused)
        {
            await _buffer!.StopAsync(); // Keeps what is buffered.
            _buffer.Start();
        }
    });

    /// <summary>Stopping the capture takes a moment. Prevents a second change from starting meanwhile.</summary>
    private async Task RunTransitionAsync(Func<Task> action)
    {
        if (_isTransitioning) return;
        _isTransitioning = true;
        _pauseItem.Enabled = _settingsItem.Enabled = false;
        try
        {
            await action();
        }
        finally
        {
            _isTransitioning = false;
            _pauseItem.Enabled = _settingsItem.Enabled = true;
        }
    }

    // May be raised on a different thread.
    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => _ui.Post(async _ =>
    {
        if (_buffer is null || _paused || _isTransitioning) return;
        if (e.Mode == PowerModes.Suspend) await _buffer.StopAsync();
        else if (e.Mode == PowerModes.Resume) _buffer.Start();
    }, null);

    private async Task ExitAsync()
    {
        if (_isTransitioning) return;
        _isTransitioning = _isExiting = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _hotkeys.Dispose();
        _statusItem.Text = _tray.Text = "ReplayClip: Exiting...";
        if (_buffer is not null) await _buffer.DisposeAsync();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }

    private void WarnIfDiskIsTooSmall()
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(_settings.BufferFolder))!;
            long free = new DriveInfo(root).AvailableFreeSpace;
            if (free < _settings.EstimatedBufferBytes)
                Notify("Low disk space",
                    $"The buffer needs up to {_settings.EstimatedBufferBytes / 1e9:F1} GB, but {root} has only {free / 1e9:F1} GB left.",
                    ToolTipIcon.Warning);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Network share or similar: no figure available, so nothing to warn about.
        }
    }

    private void OpenClipFolder()
    {
        Directory.CreateDirectory(_settings.ClipFolder);
        Process.Start(new ProcessStartInfo(_settings.ClipFolder) { UseShellExecute = true })?.Dispose();
    }

    private void EditNotifiedClip()
    {
        if (File.Exists(_notifiedClip)) Program.StartEditor(_notifiedClip);
    }

    private void Notify(string title, string text, ToolTipIcon icon, string? clip = null)
    {
        _notifiedClip = clip;
        _tray.ShowBalloonTip(5000, title, string.IsNullOrWhiteSpace(text) ? title : text, icon);
    }

    private static string FormatDuration(int seconds) =>
        seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds} s";

    private static Icon CreateIcon(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        using (var brush = new SolidBrush(color))
        using (var pen = new Pen(Color.White, 3))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.DrawEllipse(pen, 3, 3, 26, 26);
            graphics.FillEllipse(brush, 8, 8, 16, 16);
        }
        return Icon.FromHandle(bitmap.GetHicon()); // Lives as long as the app, so the handle is never leaked repeatedly.
    }
}
