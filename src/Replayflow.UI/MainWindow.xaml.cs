using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Replayflow.Core;
using Replayflow.UI.Views;

namespace Replayflow.UI;

public partial class MainWindow : Window, IShell
{
    private readonly RecordView _recordView;
    private readonly ClipsView _clipsView;
    private readonly StatsView _statsView;
    private readonly SettingsView _settingsView;
    private readonly DispatcherTimer _announcementTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    private EditorView? _editorView;
    private TaskCompletionSource<bool>? _dialog;
    private IInputElement? _focusBeforeDialog;

    public MainWindow()
    {
        InitializeComponent();
        Settings = AppSettings.Load(AppSettings.DefaultPath);
        Editor = new ClipEditor(Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"), ChildProcessJob.Add);
        Version.Text = $"v{GetType().Assembly.GetName().Version?.ToString(3)}";

        _recordView = new RecordView(this);
        _clipsView = new ClipsView(this);
        _statsView = new StatsView(this);
        _settingsView = new SettingsView(this);

        Recorder.Changed += ShowState;
        _announcementTimer.Tick += (_, _) =>
        {
            _announcementTimer.Stop();
            ShowState();
        };
        StateChanged += (_, _) =>
        {
            Recorder.SetPolling(WindowState != WindowState.Minimized);
            // A maximized window without a system frame reaches beyond the screen by the width of that frame.
            Frame.Padding = WindowState == WindowState.Maximized ? new Thickness(7) : default;
        };
        SourceInitialized += (_, _) => RoundCorners();
        Loaded += async (_, _) => await StartAsync();

        RecordTab.IsChecked = true;
        ShowState();
    }

    public RecorderClient Recorder { get; } = new();
    public ClipEditor Editor { get; }
    public AppSettings Settings { get; private set; }

    /// <summary>Requests of a second instance or of the tray app.</summary>
    public void Handle(ControlRequest request)
    {
        if (request.Command == ControlCommand.Close)
        {
            Close();
            return;
        }
        if (request.Command != ControlCommand.Show) return;

        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Topmost = true; // Windows only lets the active program come to the front. This is the accepted detour.
        Activate();
        Topmost = false;
        if (request.ClipPath is not null) OpenEditor(request.ClipPath);
    }

    public async void OpenEditor(string clip)
    {
        if (_editorView is { IsSaving: true }) return;
        _editorView?.Dispose();
        _editorView = new EditorView(this, clip);
        ClipsTab.IsChecked = true;
        Page.Content = _editorView;
        await _editorView.LoadAsync();
    }

    public void CloseEditor()
    {
        _editorView?.Dispose();
        _editorView = null;
        if (ClipsTab.IsChecked == true) ShowPage();
    }

    public async Task<string?> ApplySettingsAsync(AppSettings settings)
    {
        try
        {
            settings.Save(AppSettings.DefaultPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
        Settings = settings;
        // Without a running recorder there is nobody to tell; it reads the file when it starts.
        ControlResponse? response = await Recorder.SendAsync(new(ControlCommand.ReloadSettings));
        _recordView.ShowSettings();
        return response?.Error;
    }

    public Task<bool> ConfirmAsync(string title, string text, string action) => ShowDialogAsync(title, text, action, canCancel: true);

    public async Task<string?> AskAsync(string title, string text, string value, string action)
    {
        Task<bool> answer = ShowDialogAsync(title, text, action, canCancel: true);
        DialogInput.Text = value;
        DialogInput.Visibility = Visibility.Visible;
        DialogInput.Focus();
        DialogInput.SelectAll();
        return await answer ? DialogInput.Text : null;
    }

    public Task ShowErrorAsync(string title, string text) => ShowDialogAsync(title, text, "OK", canCancel: false);

    public void Announce(string message)
    {
        StatusText.Text = message;
        StatusText.Foreground = (Brush)FindResource("Text");
        _announcementTimer.Stop();
        _announcementTimer.Start();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing by accident must not throw away a running save.
        if (_editorView is { IsSaving: true })
        {
            e.Cancel = true;
            Announce("Still saving, please wait a moment.");
        }
        else
        {
            _editorView?.Dispose();
            _clipsView.Dispose();
        }
        base.OnClosing(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (_dialog is not null)
        {
            bool isConfirmed = e.Key == Key.Enter && DialogInput.IsKeyboardFocused;
            if (e.Key != Key.Escape && !isConfirmed) return;
            CloseDialog(isConfirmed);
            e.Handled = true;
        }
        else if (Page.Content == _editorView)
        {
            e.Handled = _editorView?.HandleKey(e.Key) ?? false;
        }
    }

    private async Task StartAsync()
    {
        if (!RecorderClient.IsComplete)
        {
            await ShowErrorAsync("Wrong program",
                "This copy of Replayflow is only an intermediate result of the build and cannot work on its own.\n\n" +
                "Start Replayflow with \"Start Replayflow.cmd\" in the project folder.");
            Close();
            return;
        }

        Autostart.Refresh();
        await Recorder.StartPollingAsync();
        if (Recorder.Status is not null) return;
        try
        {
            RecorderClient.StartRecorder(); // Somebody started the window directly.
        }
        catch (Win32Exception)
        {
            // The Record tab says that nothing is running and offers to try again.
        }
    }

    private Task<bool> ShowDialogAsync(string title, string text, string action, bool canCancel)
    {
        CloseDialog(false);
        DialogTitle.Text = title;
        DialogText.Text = text;
        DialogAccept.Content = action;
        DialogCancel.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
        DialogInput.Visibility = Visibility.Collapsed;
        DialogLayer.Visibility = Visibility.Visible;
        Page.IsEnabled = false; // Keeps the keyboard out of the page behind.
        _focusBeforeDialog = Keyboard.FocusedElement;
        (canCancel ? DialogCancel : DialogAccept).Focus();
        _dialog = new TaskCompletionSource<bool>();
        return _dialog.Task;
    }

    private void CloseDialog(bool result)
    {
        if (_dialog is not { } dialog) return;
        _dialog = null;
        DialogLayer.Visibility = Visibility.Collapsed;
        Page.IsEnabled = true;
        _focusBeforeDialog?.Focus();
        dialog.SetResult(result);
    }

    private void ShowState()
    {
        (string text, string brush) = Recorder.Status switch
        {
            null => ("Recorder is not running", "Danger"),
            { State: RecorderState.Failed } => ("Capture unavailable, retrying...", "Danger"),
            { HotkeyProblem: { } problem } => ($"Hotkey problem: {problem}", "Warning"),
            { State: RecorderState.Recording } status => ($"Recording last {status.BufferMinutes} min", "Accent"),
            { State: RecorderState.Starting } => ("Starting...", "TextDim"),
            _ => ("Paused", "TextDim"),
        };
        StateLine.Background = StateDot.Fill = (Brush)FindResource(brush);
        if (_announcementTimer.IsEnabled) return;
        StatusText.Text = text;
        StatusText.Foreground = (Brush)FindResource("TextDim");
    }

    private void OnTabChecked(object sender, RoutedEventArgs e) => ShowPage();

    private void ShowPage()
    {
        if (SettingsTab.IsChecked == true) Page.Content = _settingsView;
        else if (StatsTab.IsChecked == true) Page.Content = _statsView;
        else if (ClipsTab.IsChecked == true) Page.Content = (object?)_editorView ?? _clipsView;
        else Page.Content = _recordView;
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnDialogAccept(object sender, RoutedEventArgs e) => CloseDialog(true);

    private void OnDialogCancel(object sender, RoutedEventArgs e) => CloseDialog(false);

    /// <summary>Windows 11 rounds borderless windows only on request. Windows 10 ignores this.</summary>
    private void RoundCorners()
    {
        const int cornerPreference = 33, round = 2;
        int value = round;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, cornerPreference, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
