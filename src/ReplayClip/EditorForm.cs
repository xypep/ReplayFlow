using System.Diagnostics;
using ReplayClip.Core;

namespace ReplayClip;

/// <summary>Cuts the good part out of a clip. Runs in its own process, see <see cref="Program.StartEditor"/>.</summary>
internal sealed class EditorForm : Form
{
    private const int ThumbnailCount = 12;
    private const int ThumbnailWidth = 160;
    private const int PreviewWidth = 960;

    private readonly ClipEditor _editor;
    private readonly string _clip;
    private readonly CancellationTokenSource _closing = new();
    private readonly PictureBox _preview = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
    private readonly TimelineBar _timeline = new(ThumbnailCount) { Dock = DockStyle.Bottom, Height = 64 };
    private readonly Label _selection = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Label _status = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
    private readonly Button _setStart = ActionButton("Set start (I)");
    private readonly Button _setEnd = ActionButton("Set end (O)");
    private readonly Button _play = ActionButton("Open in player");
    private readonly Button _saveNew = ActionButton("Save as new clip");
    private readonly Button _replace = ActionButton("Replace original");

    private TimeSpan _duration;
    private long _fileSize;
    private bool _isPreviewRunning;
    private bool _isSaving;

    private EditorForm(ClipEditor editor, string clip)
    {
        _editor = editor;
        _clip = clip;
        Text = $"{Path.GetFileName(clip)} - ReplayClip Editor";
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(900, 640);
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterScreen;

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(4) };
        buttons.Controls.AddRange([_setStart, _setEnd, _play, _saveNew, _replace]);
        var labels = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(4) };
        labels.Controls.AddRange([_selection, _status]);
        var bottom = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Bottom };
        bottom.Controls.Add(labels);
        bottom.Controls.Add(buttons);

        // Docking is applied from the last control to the first.
        Controls.AddRange([_preview, _timeline, bottom]);

        _timeline.PositionChanged += OnPositionChanged;
        _setStart.Click += (_, _) => _timeline.MoveStart(_timeline.Position);
        _setEnd.Click += (_, _) => _timeline.MoveEnd(_timeline.Position);
        _play.Click += (_, _) => Process.Start(new ProcessStartInfo(_clip) { UseShellExecute = true })?.Dispose();
        _saveNew.Click += async (_, _) => await SaveAsync(replaceOriginal: false);
        _replace.Click += async (_, _) => await SaveAsync(replaceOriginal: true);
        Shown += async (_, _) => await LoadAsync();
        UpdateState();
    }

    /// <param name="clip">Null asks the user for a file first.</param>
    public static void Run(string ffmpegPath, string? clip)
    {
        clip ??= AskForClip();
        if (clip is null) return;
        using var form = new EditorForm(new ClipEditor(ffmpegPath, ChildProcessJob.Add), clip);
        Application.Run(form);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Closing by accident must not throw away a running save. Shutting down Windows is not blocked.
        if (_isSaving && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        else _closing.Cancel();
        base.OnFormClosing(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        TimeSpan? step = keyData switch
        {
            Keys.Left => TimeSpan.FromSeconds(-5),
            Keys.Right => TimeSpan.FromSeconds(5),
            Keys.Shift | Keys.Left => TimeSpan.FromMinutes(-1),
            Keys.Shift | Keys.Right => TimeSpan.FromMinutes(1),
            _ => null,
        };
        if (step is not null) _timeline.MovePosition(_timeline.Position + step.Value);
        else if (keyData == Keys.I) _timeline.MoveStart(_timeline.Position);
        else if (keyData == Keys.O) _timeline.MoveEnd(_timeline.Position);
        else return base.ProcessCmdKey(ref msg, keyData);
        return true;
    }

    private static string? AskForClip()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Edit clip",
            Filter = "Clips (*.mp4)|*.mp4",
            InitialDirectory = AppSettings.Load(AppSettings.DefaultPath).ClipFolder,
        };
        return dialog.ShowDialog() == DialogResult.OK ? dialog.FileName : null;
    }

    private async Task LoadAsync()
    {
        CancellationToken closing = _closing.Token;
        try
        {
            _duration = await _editor.GetDurationAsync(_clip, closing);
            _fileSize = new FileInfo(_clip).Length;
            _timeline.Reset(_duration);
            OnPositionChanged();

            for (int i = 0; i < ThumbnailCount; i++)
            {
                TimeSpan middle = _duration * ((i + 0.5) / ThumbnailCount);
                if (await _editor.GetFrameAsync(_clip, middle, ThumbnailWidth, closing) is { } jpeg)
                    _timeline.SetThumbnail(i, ToImage(jpeg));
            }
        }
        catch (OperationCanceledException)
        {
            // Window closed.
        }
        catch (Exception e) when (e is ClipException or IOException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, e.Message, "Clip cannot be opened", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private async void OnPositionChanged()
    {
        UpdateState();
        if (_isPreviewRunning) return; // The running loop picks up the newest position when it is done.
        _isPreviewRunning = true;
        try
        {
            TimeSpan shown;
            do
            {
                shown = _timeline.Position;
                byte[]? jpeg = await _editor.GetFrameAsync(_clip, shown, PreviewWidth, _closing.Token);
                if (jpeg is null) continue;
                Image? previous = _preview.Image;
                _preview.Image = ToImage(jpeg);
                previous?.Dispose();
            }
            while (shown != _timeline.Position);
        }
        catch (OperationCanceledException)
        {
            // Window closed.
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            _status.Text = $"No preview: {e.Message}";
        }
        finally
        {
            _isPreviewRunning = false;
        }
    }

    private async Task SaveAsync(bool replaceOriginal)
    {
        TimeSpan start = _timeline.Start, end = _timeline.End;
        if (replaceOriginal && MessageBox.Show(this,
                $"Keep {Format(end - start)} of {Format(_duration)} and permanently delete the rest?\n\n" +
                $"This frees about {FormatSize(_fileSize - EstimatedSize)}.",
                "Replace original", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        _isSaving = true;
        _status.Text = "Saving...";
        UpdateState();
        try
        {
            string saved = await _editor.TrimAsync(_clip, start, end, replaceOriginal, _closing.Token);
            _status.Text = $"Saved: {Path.GetFileName(saved)} ({FormatSize(new FileInfo(saved).Length)})";
        }
        catch (OperationCanceledException)
        {
            return; // Windows is shutting down.
        }
        catch (Exception e) when (e is ClipException or IOException or UnauthorizedAccessException
                                      or System.ComponentModel.Win32Exception)
        {
            _status.Text = "";
            MessageBox.Show(this, e.Message, "Clip could not be saved", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        finally
        {
            _isSaving = false;
            UpdateState();
        }

        if (replaceOriginal) await LoadAsync(); // The file on disk is a different one now.
    }

    private long EstimatedSize => _duration > TimeSpan.Zero
        ? (long)(_fileSize * ((_timeline.End - _timeline.Start) / _duration))
        : 0;

    private void UpdateState()
    {
        bool isLoaded = _duration > TimeSpan.Zero;
        bool isCut = isLoaded && _timeline.End - _timeline.Start < _duration;
        _timeline.Enabled = _setStart.Enabled = _setEnd.Enabled = isLoaded && !_isSaving;
        _saveNew.Enabled = _replace.Enabled = isCut && !_isSaving;
        _selection.Text = isLoaded
            ? $"Position {Format(_timeline.Position)}   |   Keep {Format(_timeline.Start)} - {Format(_timeline.End)}" +
              $" = {Format(_timeline.End - _timeline.Start)}, about {FormatSize(EstimatedSize)} of {FormatSize(_fileSize)}"
            : "Loading...";
    }

    private static Button ActionButton(string text) => new() { Text = text, AutoSize = true };

    private static Image ToImage(byte[] jpeg)
    {
        // Image.FromStream needs its stream for as long as it lives, a copy does not.
        using var stream = new MemoryStream(jpeg);
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    private static string Format(TimeSpan time) =>
        time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    private static string FormatSize(long bytes) => bytes >= 1e9 ? $"{bytes / 1e9:F1} GB" : $"{bytes / 1e6:F0} MB";
}
