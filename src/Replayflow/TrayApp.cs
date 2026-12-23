using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;
using Replayflow.Core;

namespace Replayflow;

/// <summary>
/// Owns the recording: tray icon, menu, hotkeys, and the requests of the window. Everything in here runs on
/// the UI thread unless noted.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int MaxTooltipLength = 127; // Limit of NotifyIcon.Text

    private readonly string _ffmpegPath;
    private readonly string _settingsPath;
    private readonly SynchronizationContext _ui;
    private readonly HotkeyManager _hotkeys = new();
    private readonly ControlServer _control;
    private readonly SemaphoreSlim _transition = new(1, 1); // Stopping takes a moment; changes must not overlap.
    private readonly System.Windows.Forms.Timer _hotkeyResumeTimer = new() { Interval = 20_000 };
    // Seldom, because every save writes the whole file. A crash costs at most these minutes of statistics.
    private readonly System.Windows.Forms.Timer _statsTimer = new() { Interval = 5 * 60_000 };
    private readonly UsageStats _stats = UsageStats.Load(UsageStats.DefaultPath);
    private readonly Icon _activeIcon = CreateIcon(DarkMenuRenderer.Accent);
    private readonly Icon _idleIcon = CreateIcon(Color.Gray);
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _statusItem = new("Starting...") { Enabled = false };
    private readonly ToolStripMenuItem _saveMenu = new("Save clip");
    private readonly ToolStripMenuItem _pauseItem = new("Pause recording");

    private AppSettings _settings;
    private ReplayBuffer? _buffer;
    private RecorderStatus _status = new(RecorderState.Starting);
    private string? _hotkeyProblem;
    private string? _notifiedClip; // Clip the visible balloon is about, if any.
    private bool _paused;
    private bool _hasRecorded;
    private bool _isExiting;

    public TrayApp(string ffmpegPath, string settingsPath)
    {
        _ffmpegPath = ffmpegPath;
        _settingsPath = settingsPath;
        _settings = AppSettings.Load(settingsPath);
        _stats.AssignDrives(PhysicalDrive.IdOf(_settings.BufferFolder), PhysicalDrive.IdOf(_settings.ClipFolder));

        var menu = new ContextMenuStrip(); // Creating a control installs the WinForms SynchronizationContext.
        _ui = SynchronizationContext.Current!;
        _pauseItem.Click += async (_, _) => await SetPausedAsync(!_paused);
        menu.Items.AddRange([
            _statusItem, new ToolStripSeparator(),
            new ToolStripMenuItem("Open Replayflow", null, (_, _) => Program.OpenWindow()),
            _saveMenu, _pauseItem,
            new ToolStripMenuItem("Open clip folder", null, (_, _) => OpenClipFolder()),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, async (_, _) => await ExitAsync()),
        ]);
        DarkMenuRenderer.Apply(menu);
        DarkMenuRenderer.Apply((ToolStripDropDownMenu)_saveMenu.DropDown);

        _tray = new NotifyIcon { Icon = _idleIcon, Text = "Replayflow", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => Program.OpenWindow();
        _tray.BalloonTipClicked += (_, _) => EditNotifiedClip();
        _hotkeyResumeTimer.Tick += (_, _) => ApplyHotkeys();
        _statsTimer.Tick += (_, _) => _stats.Save();
        _statsTimer.Start();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        ApplyHotkeys();
        StartBuffer();
        _control = new ControlServer(ControlChannel.RecorderPipe, request => OnUiThreadAsync(() => HandleAsync(request)));
    }

    private async Task<ControlResponse> HandleAsync(ControlRequest request)
    {
        try
        {
            switch (request.Command)
            {
                case ControlCommand.SaveClip:
                    return new(ClipPath: await SaveClipAsync(request.Seconds), Status: CreateSnapshot());
                case ControlCommand.SetPaused:
                    await SetPausedAsync(request.Paused);
                    break;
                case ControlCommand.ReloadSettings:
                    await ApplySettingsAsync(AppSettings.Load(_settingsPath));
                    break;
                case ControlCommand.SuspendHotkeys:
                    // Otherwise the window could not record a combination that is currently active. The timer
                    // brings them back should the window never do so.
                    _hotkeys.Clear();
                    _hotkeyResumeTimer.Start();
                    break;
                case ControlCommand.ResumeHotkeys:
                    ApplyHotkeys();
                    break;
                case ControlCommand.GetStats:
                    return new(Status: CreateSnapshot(), Stats: _stats.Days);
                case ControlCommand.Exit:
                    _ = ExitAsync(); // Not awaited, because it also ends the connection this answer needs.
                    break;
                case ControlCommand.ReportTrim:
                    _stats.AddTrim(PhysicalDrive.IdOf(_settings.ClipFolder), request.WrittenBytes, request.FreedBytes);
                    break;
            }
            return new(Status: CreateSnapshot());
        }
        catch (Exception e) when (IsExpected(e))
        {
            return new(Error: e.Message, Status: CreateSnapshot());
        }
    }

    private RecorderSnapshot CreateSnapshot() => new(
        _status.State, _status.Detail, _buffer?.BufferedLength.TotalSeconds ?? 0, _settings.BufferMinutes, _hotkeyProblem);

    private void StartBuffer()
    {
        _hasRecorded = false;
        try
        {
            _buffer = new ReplayBuffer(_settings, _ffmpegPath,
                // Reads the settings on every start, so a new microphone only needs a restart of the sources.
                (kind, track) => new WasapiSource(kind, track,
                    kind == AudioSourceKind.Microphone ? _settings.MicrophoneId : null),
                ChildProcessJob.Add,
                availableMemory: SystemMemory.GetAvailableBytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowStatus(new(RecorderState.Failed, e.Message));
            return;
        }

        string drive = PhysicalDrive.IdOf(_settings.BufferFolder);
        _buffer.Written += (length, bytes) => _stats.AddRecording(drive, length, bytes);
        _buffer.StatusChanged += status => _ui.Post(_ => ShowStatus(status), null);
        WarnIfDiskIsTooSmall();
        if (!_paused) _buffer.Start();
    }

    private void ShowStatus(RecorderStatus status)
    {
        if (_isExiting) return; // Posted by the recorder while shutting down; the tray icon may be gone.

        _status = status;
        string text = status.State switch
        {
            RecorderState.Recording => $"Recording last {_settings.BufferMinutes} min ({status.Detail})",
            RecorderState.Starting => "Starting...",
            RecorderState.Failed => "Capture unavailable, retrying...",
            _ => "Paused",
        };
        _statusItem.Text = text;
        _tray.Icon = status.State == RecorderState.Recording ? _activeIcon : _idleIcon;
        string tooltip = $"Replayflow: {text}";
        _tray.Text = tooltip.Length <= MaxTooltipLength ? tooltip : tooltip[..MaxTooltipLength];

        if (status.State == RecorderState.Recording) _hasRecorded = true;

        // Interruptions such as the lock screen are normal. Only a capture that never worked needs attention.
        if (status.State == RecorderState.Failed && !_hasRecorded)
            Notify("Recording does not start", status.Detail, ToolTipIcon.Error);
    }

    private async Task<string> SaveClipAsync(int seconds)
    {
        if (_buffer is null) throw new ClipException("Nothing has been buffered yet.");
        string clip = await _buffer.SaveClipAsync(
            TimeSpan.FromSeconds(seconds), _settings.ClipFolder, _settings.SeparateAudioTracks);
        _stats.AddClip(PhysicalDrive.IdOf(clip), new FileInfo(clip).Length);
        return clip;
    }

    private async Task SaveClipAndNotifyAsync(int seconds)
    {
        Chime.Play(_settings.Sound, isSuccess: true); // Immediate feedback, messages are hidden while a game is in fullscreen.
        try
        {
            string clip = await SaveClipAsync(seconds);
            if (_settings.ShowSavedMessage)
                Notify("Clip saved", $"{Path.GetFileName(clip)}\nClick to trim it.", ToolTipIcon.Info, clip);
        }
        catch (Exception e) when (IsExpected(e))
        {
            Chime.Play(_settings.Sound, isSuccess: false);
            Notify("Clip could not be saved", e.Message, ToolTipIcon.Error);
        }
    }

    private void ApplyHotkeys()
    {
        _hotkeyResumeTimer.Stop();
        _hotkeys.Clear();
        _saveMenu.DropDownItems.Clear();
        var taken = new List<string>();
        foreach (HotkeySetting hotkey in _settings.Hotkeys.Where(h => h.Keys != 0))
        {
            async void Save() => await SaveClipAndNotifyAsync(hotkey.Seconds);
            string name = HotkeyText.Format(hotkey.Keys);
            if (!_hotkeys.TryRegister((Keys)hotkey.Keys, Save)) taken.Add(name);

            _saveMenu.DropDownItems.Add(
                new ToolStripMenuItem($"Last {HotkeyText.FormatDuration(hotkey.Seconds)}", null, (_, _) => Save())
                {
                    ShortcutKeyDisplayString = name,
                });
        }
        _saveMenu.Enabled = _saveMenu.DropDownItems.Count > 0;

        string? problem = taken.Count == 0 ? null : $"{string.Join(", ", taken)} belongs to another app.";
        if (problem is not null && problem != _hotkeyProblem)
            Notify("Hotkey already in use", $"{problem} Choose a different one in the settings.", ToolTipIcon.Warning);
        _hotkeyProblem = problem;
    }

    private Task SetPausedAsync(bool paused) => RunTransitionAsync(async () =>
    {
        if (paused == _paused) return;
        _paused = paused;
        _pauseItem.Text = paused ? "Resume recording" : "Pause recording";
        if (_buffer is null) return;
        if (paused) await _buffer.StopAsync();
        else _buffer.Start();
    });

    private Task ApplySettingsAsync(AppSettings settings) => RunTransitionAsync(async () =>
    {
        bool needsNewBuffer = _settings.RequiresNewBuffer(settings) || _buffer is null;
        bool microphoneChanged = _settings.MicrophoneId != settings.MicrophoneId;
        _settings = settings;
        ApplyHotkeys();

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

    private async Task RunTransitionAsync(Func<Task> action)
    {
        await _transition.WaitAsync();
        try
        {
            if (!_isExiting) await action();
        }
        finally
        {
            _transition.Release();
        }
    }

    // May be raised on a different thread.
    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => _ui.Post(async _ =>
        await RunTransitionAsync(async () =>
        {
            if (_buffer is null || _paused) return;
            if (e.Mode == PowerModes.Suspend) await _buffer.StopAsync();
            else if (e.Mode == PowerModes.Resume) _buffer.Start();
        }), null);

    private async Task ExitAsync()
    {
        await _transition.WaitAsync(); // Never released: nothing may start from here on.
        if (_isExiting) return;
        _isExiting = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _hotkeyResumeTimer.Dispose();
        _hotkeys.Dispose();
        _statusItem.Text = _tray.Text = "Replayflow: Exiting...";
        // Short, because usually no window is open.
        await ControlChannel.SendAsync(ControlChannel.WindowPipe, new(ControlCommand.Close), TimeSpan.FromMilliseconds(500));
        await _control.DisposeAsync();
        if (_buffer is not null) await _buffer.DisposeAsync();
        _statsTimer.Dispose();
        _stats.Save();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }

    private Task<T> OnUiThreadAsync<T>(Func<Task<T>> action)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(async _ =>
        {
            try
            {
                result.SetResult(await action());
            }
            catch (Exception e)
            {
                result.SetException(e);
            }
        }, null);
        return result.Task;
    }

    private void WarnIfDiskIsTooSmall()
    {
        if (_settings.BufferInRam) return;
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
        if (File.Exists(_notifiedClip)) Program.OpenWindow(_notifiedClip);
    }

    private void Notify(string title, string text, ToolTipIcon icon, string? clip = null)
    {
        _notifiedClip = clip;
        SilentBalloon.Show(_tray, title, string.IsNullOrWhiteSpace(text) ? title : text, icon);
    }

    private static bool IsExpected(Exception e) =>
        e is ClipException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception;

    private static Icon CreateIcon(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        using (var brush = new SolidBrush(color))
        using (var pen = new Pen(color, 4))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.DrawEllipse(pen, 3, 3, 25, 25);
            graphics.FillEllipse(brush, 10, 10, 11, 11);
        }
        return Icon.FromHandle(bitmap.GetHicon()); // Lives as long as the app, so the handle is never leaked repeatedly.
    }
}
