using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualBasic.FileIO;
using Replayflow.Core;

namespace Replayflow.UI.Views;

public partial class ClipsView : UserControl, IDisposable
{
    private readonly IShell _shell;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly ObservableCollection<ClipItem> _clips = [];
    private CancellationTokenSource _loading = new();

    public ClipsView(IShell shell)
    {
        InitializeComponent();
        _shell = shell;
        List.ItemsSource = _clips;
        Loaded += (_, _) =>
        {
            Reload();
            Window.GetWindow(this)!.Activated += OnWindowActivated;
        };
        Unloaded += (_, _) =>
        {
            _loading.Cancel();
            Application.Current.MainWindow!.Activated -= OnWindowActivated;
        };
    }

    public void Dispose() => _loading.Cancel();

    /// <summary>Hotkeys add clips while a game is in front; show them on return, but keep the scroll position if nothing changed.</summary>
    private void OnWindowActivated(object? sender, EventArgs e)
    {
        if (!FindClips().Select(f => f.FullName).SequenceEqual(_clips.Select(c => c.Path))) Reload();
    }

    private List<FileInfo> FindClips()
    {
        try
        {
            var folder = new DirectoryInfo(_shell.Settings.ClipFolder);
            return folder.Exists ? [.. folder.EnumerateFiles("*.mp4").OrderByDescending(f => f.LastWriteTime)] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _shell.Announce($"Clip folder cannot be read: {e.Message}");
            return [];
        }
    }

    private void Reload()
    {
        _loading.Cancel();
        _loading = new CancellationTokenSource();
        _clips.Clear();
        foreach (FileInfo file in FindClips())
            _clips.Add(new ClipItem(file, _shell.Editor, _oneAtATime, _loading.Token));
        ShowSummary();
    }

    private void ShowSummary()
    {
        Summary.Text = _clips.Count == 0
            ? ""
            : $"{_clips.Count} {(_clips.Count == 1 ? "clip" : "clips")}, {Format.Size(_clips.Sum(c => c.Size))}";
        Empty.Visibility = _clips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ClipItem ClipOf(object sender) => (ClipItem)((FrameworkElement)sender).DataContext;

    private void OnEdit(object sender, RoutedEventArgs e) => _shell.OpenEditor(ClipOf(sender).Path);

    private async void OnPlay(object sender, RoutedEventArgs e) => await StartAsync(ClipOf(sender).Path);

    private async void OnShowInFolder(object sender, RoutedEventArgs e) =>
        await StartAsync("explorer.exe", $"/select,\"{ClipOf(sender).Path}\"");

    private async void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_shell.Settings.ClipFolder);
        await StartAsync(_shell.Settings.ClipFolder);
    }

    private async void OnRename(object sender, RoutedEventArgs e)
    {
        ClipItem clip = ClipOf(sender);
        if (await _shell.AskAsync("Rename clip", "New name:", clip.Name, "Rename") is not { } name) return;
        try
        {
            await WithoutThumbnailsAsync(() => clip.Rename(name));
        }
        catch (Exception error) when (error is ClipException or IOException or UnauthorizedAccessException)
        {
            await _shell.ShowErrorAsync("Clip could not be renamed", error.Message);
        }
    }

    /// <summary>A file cannot be moved while FFmpeg is reading a picture from it.</summary>
    private async Task WithoutThumbnailsAsync(Action action)
    {
        await _oneAtATime.WaitAsync();
        try
        {
            action();
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        ClipItem clip = ClipOf(sender);
        if (!await _shell.ConfirmAsync("Delete clip?", $"{clip.Name}\n\nIt is moved to the recycle bin.", "Delete")) return;
        try
        {
            await WithoutThumbnailsAsync(() =>
                FileSystem.DeleteFile(clip.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin));
            _clips.Remove(clip);
            ShowSummary();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            await _shell.ShowErrorAsync("Clip could not be deleted", error.Message);
        }
    }

    private async Task StartAsync(string path, string arguments = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception e)
        {
            await _shell.ShowErrorAsync("Cannot be opened", $"{path}\n\n{e.Message}");
        }
    }
}
