using System.Diagnostics;
using Replayflow.Core;

namespace Replayflow.Tests;

/// <summary>Uses a real FFmpeg from PATH on a clip with the same layout as the ones the app saves.</summary>
public sealed class ClipEditorTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly ClipEditor _editor = new("ffmpeg");
    private readonly string _clip;

    public ClipEditorTests()
    {
        _clip = _folder.File("Clip.mp4");
        string arguments = "-v error -f lavfi -i testsrc2=s=320x180:r=30 -f lavfi -i sine=r=48000 -map 0 -map 1 -map 1 -t 20 " +
                           $"-c:v libx264 -preset ultrafast -bf 0 -g 60 -c:a aac \"{_clip}\"";
        using var process = Process.Start("ffmpeg", arguments);
        process.WaitForExit();
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Trim_KeepsOriginalAndSelectedRange()
    {
        string trimmed = await TrimAsync(5, 11, replaceOriginal: false);

        Assert.Equal("Clip (trimmed).mp4", Path.GetFileName(trimmed));
        Assert.InRange((await DurationAsync(trimmed)).TotalSeconds, 6, 8.1); // Starts at the keyframe before.
        Assert.InRange((await DurationAsync(_clip)).TotalSeconds, 19.9, 20.1);
    }

    [Fact]
    public async Task Trim_Twice_DoesNotOverwriteTheFirstPart()
    {
        string first = await TrimAsync(0, 4, replaceOriginal: false);
        string second = await TrimAsync(10, 14, replaceOriginal: false);

        Assert.NotEqual(first, second);
        Assert.True(File.Exists(first));
    }

    [Fact]
    public async Task Trim_ReplacingOriginal_LeavesOnlyTheShortClip()
    {
        long before = new FileInfo(_clip).Length;

        string result = await TrimAsync(5, 11, replaceOriginal: true);

        Assert.Equal(_clip, result);
        Assert.Equal([_clip], Directory.GetFiles(_folder.Path));
        Assert.True(new FileInfo(_clip).Length < before / 2);
        Assert.InRange((await DurationAsync(_clip)).TotalSeconds, 6, 8.1);
    }

    [Fact]
    public async Task Trim_Failing_LeavesOriginalUntouched()
    {
        byte[] before = File.ReadAllBytes(_clip);

        // Beyond the end there is nothing to keep, so replacing the original would lose everything.
        await Assert.ThrowsAsync<ClipException>(() => TrimAsync(50, 60, replaceOriginal: true));

        Assert.Equal(before, File.ReadAllBytes(_clip));
        Assert.Equal([_clip], Directory.GetFiles(_folder.Path));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13.7)]
    [InlineData(20)]
    public async Task GetFrame_ReturnsJpeg(double seconds)
    {
        byte[]? jpeg = await FrameAsync(seconds);

        Assert.NotNull(jpeg);
        Assert.Equal([0xFF, 0xD8], jpeg[..2]);
    }

    [Fact]
    public async Task GetFrame_ShowsWhereTheCutWillStart()
    {
        // Keyframes are at 12 s and 14 s; cutting at 13.7 s starts at the earlier one.
        Assert.Equal(await FrameAsync(12), await FrameAsync(13.7));
        Assert.NotEqual(await FrameAsync(14), await FrameAsync(13.7));
    }

    [Fact]
    public async Task GetDuration_OfSomethingElse_Throws()
    {
        string file = _folder.File("broken.mp4");
        File.WriteAllText(file, "not a video");

        await Assert.ThrowsAsync<ClipException>(() => DurationAsync(file));
    }

    private Task<byte[]?> FrameAsync(double seconds) =>
        _editor.GetFrameAsync(_clip, TimeSpan.FromSeconds(seconds), 160, CancellationToken.None);

    private Task<TimeSpan> DurationAsync(string path) => _editor.GetDurationAsync(path, CancellationToken.None);

    private Task<string> TrimAsync(double start, double end, bool replaceOriginal) =>
        _editor.TrimAsync(_clip, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), replaceOriginal, CancellationToken.None);
}
