using System.ComponentModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Replayflow.Core;

namespace Replayflow.UI;

/// <summary>
/// One row of the clip list. The picture is only created once the row becomes visible, because every one
/// of them costs an FFmpeg start.
/// </summary>
public sealed class ClipItem(FileInfo file, ClipEditor editor, SemaphoreSlim oneAtATime, CancellationToken cancellation)
    : INotifyPropertyChanged
{
    private const int ThumbnailWidth = 256;

    private ImageSource? _thumbnail;
    private string _duration = "";
    private bool _isRequested;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path => file.FullName;
    public string Name => System.IO.Path.GetFileNameWithoutExtension(file.Name);
    public long Size => file.Length;
    public string Info => $"{file.LastWriteTime:g}   |   {Format.Size(Size)}{_duration}";

    public ImageSource? Thumbnail
    {
        get
        {
            if (!_isRequested)
            {
                _isRequested = true;
                _ = LoadAsync();
            }
            return _thumbnail;
        }
    }

    public static BitmapImage ToImage(byte[] jpeg)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad; // Does not keep the stream.
        image.StreamSource = new MemoryStream(jpeg);
        image.EndInit();
        image.Freeze();
        return image;
    }

    public void Rename(string name)
    {
        file = new FileInfo(ClipFiles.Rename(Path, name));
        PropertyChanged?.Invoke(this, new(nameof(Name)));
    }

    private async Task LoadAsync()
    {
        try
        {
            await oneAtATime.WaitAsync(cancellation);
            try
            {
                TimeSpan duration = await editor.GetDurationAsync(Path, cancellation);
                _duration = $"   |   {Format.Time(duration)}";
                PropertyChanged?.Invoke(this, new(nameof(Info)));
                if (await editor.GetFrameAsync(Path, duration / 2, ThumbnailWidth, cancellation) is not { } jpeg) return;
                _thumbnail = ToImage(jpeg);
                PropertyChanged?.Invoke(this, new(nameof(Thumbnail)));
            }
            finally
            {
                oneAtATime.Release();
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ClipException or IOException or Win32Exception
                                      or NotSupportedException)
        {
            // List closed, or not a readable video. The row works without a picture.
        }
    }
}
