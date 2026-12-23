using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Replayflow.Core;
using Replayflow.UI.Controls;

namespace Replayflow.UI.Views;

/// <summary>Cuts the good part out of a clip.</summary>
public partial class EditorView : UserControl, IDisposable
{
    private const int ThumbnailWidth = 200;
    private const int PreviewWidth = 1280;

    private readonly IShell _shell;
    private readonly string _clip;
    private readonly CancellationTokenSource _closing = new();
    private TimeSpan _duration;
    private long _fileSize;
    private bool _isPreviewRunning;

    public EditorView(IShell shell, string clip)
    {
        InitializeComponent();
        _shell = shell;
        _clip = clip;
        ClipName.Text = Path.GetFileNameWithoutExtension(clip);
        Timeline.PositionChanged += OnPositionChanged;
        ShowState();
    }

    public bool IsSaving { get; private set; }

    private long EstimatedSize => _duration > TimeSpan.Zero
        ? (long)(_fileSize * ((Timeline.End - Timeline.Start) / _duration))
        : 0;

    public void Dispose() => _closing.Cancel();

    public async Task LoadAsync()
    {
        try
        {
            _duration = await _shell.Editor.GetDurationAsync(_clip, _closing.Token);
            _fileSize = new FileInfo(_clip).Length;
            Timeline.Reset(_duration);
            OnPositionChanged();

            for (int i = 0; i < TimelineBar.ThumbnailCount; i++)
            {
                TimeSpan middle = _duration * ((i + 0.5) / TimelineBar.ThumbnailCount);
                if (await _shell.Editor.GetFrameAsync(_clip, middle, ThumbnailWidth, _closing.Token) is { } jpeg)
                    Timeline.SetThumbnail(i, ClipItem.ToImage(jpeg));
            }
        }
        catch (OperationCanceledException)
        {
            // Editor closed.
        }
        catch (Exception e) when (IsExpected(e))
        {
            await _shell.ShowErrorAsync("Clip cannot be opened", e.Message);
            _shell.CloseEditor();
        }
    }

    /// <returns>True if the key belongs to the editor.</returns>
    public bool HandleKey(Key key)
    {
        if (IsSaving || _duration <= TimeSpan.Zero) return false;
        TimeSpan step = Keyboard.Modifiers == ModifierKeys.Shift ? TimeSpan.FromMinutes(1) : TimeSpan.FromSeconds(5);
        switch (key)
        {
            case Key.Left: Timeline.MovePosition(Timeline.Position - step); return true;
            case Key.Right: Timeline.MovePosition(Timeline.Position + step); return true;
            case Key.I: Timeline.MoveStart(Timeline.Position); return true;
            case Key.O: Timeline.MoveEnd(Timeline.Position); return true;
            default: return false;
        }
    }

    private async void OnPositionChanged()
    {
        ShowState();
        if (_isPreviewRunning) return; // The running loop picks up the newest position when it is done.
        _isPreviewRunning = true;
        try
        {
            TimeSpan shown;
            do
            {
                shown = Timeline.Position;
                if (await _shell.Editor.GetFrameAsync(_clip, shown, PreviewWidth, _closing.Token) is { } jpeg)
                    Preview.Source = ClipItem.ToImage(jpeg);
            }
            while (shown != Timeline.Position);
        }
        catch (OperationCanceledException)
        {
            // Editor closed.
        }
        catch (Exception e) when (IsExpected(e))
        {
            _shell.Announce($"No preview: {e.Message}");
        }
        finally
        {
            _isPreviewRunning = false;
        }
    }

    private async Task SaveAsync(bool replaceOriginal)
    {
        TimeSpan start = Timeline.Start, end = Timeline.End;
        if (replaceOriginal && !await _shell.ConfirmAsync("Replace original?",
                $"Keeps {Format.Time(end - start)} of {Format.Time(_duration)} and permanently deletes the rest.\n\n" +
                $"This frees about {Format.Size(_fileSize - EstimatedSize)}.", "Replace")) return;

        IsSaving = true;
        ShowState();
        _shell.Announce("Saving...");
        try
        {
            string saved = await _shell.Editor.TrimAsync(_clip, start, end, replaceOriginal, _closing.Token);
            long size = new FileInfo(saved).Length;
            await _shell.Recorder.ReportTrimAsync(_shell.Settings.ClipFolder, size, replaceOriginal ? _fileSize - size : 0);
            _shell.Announce($"Saved: {Path.GetFileName(saved)} ({Format.Size(size)})");
        }
        catch (Exception e) when (IsExpected(e))
        {
            await _shell.ShowErrorAsync("Clip could not be saved", e.Message);
            return;
        }
        finally
        {
            IsSaving = false;
            ShowState();
        }

        if (replaceOriginal) await LoadAsync(); // The file on disk is a different one now.
    }

    private void ShowState()
    {
        bool isLoaded = _duration > TimeSpan.Zero;
        bool isCut = isLoaded && Timeline.End - Timeline.Start < _duration;
        Timeline.IsEnabled = SetStart.IsEnabled = SetEnd.IsEnabled = isLoaded && !IsSaving;
        SaveNew.IsEnabled = Replace.IsEnabled = isCut && !IsSaving;
        Position.Text = isLoaded ? $"Position {Format.Time(Timeline.Position)}" : "";
        Selection.Text = isLoaded
            ? $"Keep {Format.Time(Timeline.Start)} - {Format.Time(Timeline.End)}   ({Format.Time(Timeline.End - Timeline.Start)}, " +
              $"about {Format.Size(EstimatedSize)} of {Format.Size(_fileSize)})"
            : "Loading...";
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (!IsSaving) _shell.CloseEditor();
    }

    private async void OnPlay(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_clip) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception error)
        {
            await _shell.ShowErrorAsync("Cannot be opened", error.Message);
        }
    }

    private void OnSetStart(object sender, RoutedEventArgs e) => Timeline.MoveStart(Timeline.Position);

    private void OnSetEnd(object sender, RoutedEventArgs e) => Timeline.MoveEnd(Timeline.Position);

    private async void OnSaveNew(object sender, RoutedEventArgs e) => await SaveAsync(replaceOriginal: false);

    private async void OnReplace(object sender, RoutedEventArgs e) => await SaveAsync(replaceOriginal: true);

    private static bool IsExpected(Exception e) =>
        e is ClipException or IOException or UnauthorizedAccessException or Win32Exception;
}
