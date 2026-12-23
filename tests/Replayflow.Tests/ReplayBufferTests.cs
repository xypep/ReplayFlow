using System.Diagnostics;
using System.Globalization;
using Replayflow.Core;

namespace Replayflow.Tests;

/// <summary>
/// End-to-end with a real FFmpeg from PATH. A synthetic source replaces the screen, everything else
/// (segmenting, timestamps, restarts, export) is the production code path.
/// </summary>
public sealed class ReplayBufferTests : IDisposable
{
    private static readonly CapturePipeline Broken = new("Broken", [], "nosuchfilter", ["-c:v", "libx264"]);
    private static readonly CapturePipeline Synthetic = new("Synthetic", [],
        "testsrc2=size=320x180:rate={1},realtime" + CapturePipeline.ScaleOnCpu + ",format=yuv420p", ["-c:v", "libx264", "-preset", "ultrafast"]);

    private readonly TempFolder _folder = new();
    private readonly List<Process> _processes = [];

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(true, 2, false)]
    [InlineData(false, 1, false)]
    [InlineData(true, 2, true)]
    public async Task SaveClip_ContainsRequestedRange(bool separateTracks, int expectedAudioStreams, bool inRam)
    {
        await using ReplayBuffer buffer = CreateBuffer(inRam: inRam);
        await RecordAsync(buffer, TimeSpan.FromSeconds(7));

        string clip = await buffer.SaveClipAsync(TimeSpan.FromSeconds(4), _folder.File("clips"), separateTracks);

        // Starts on the keyframe before the requested point, so it may be up to one segment longer.
        Assert.InRange(Duration(clip), 4.0, 6.2);
        Assert.Equal(expectedAudioStreams, Probe(clip, "-select_streams a -show_entries stream=index").Length);
        Assert.Empty(Directory.GetFiles(_folder.Path, "export_*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(_folder.File("clips"), "*.partial"));
    }

    [Theory]
    [InlineData(0, "320,180")]
    [InlineData(90, "160,90")]
    [InlineData(1080, "320,180")] // Never scaled up.
    public async Task MaxHeight_ScalesDownOnly(int maxHeight, string expectedSize)
    {
        await using ReplayBuffer buffer = CreateBuffer(maxHeight);
        await RecordAsync(buffer, TimeSpan.FromSeconds(1));

        string clip = await buffer.SaveClipAsync(TimeSpan.FromSeconds(1), _folder.File("clips"), true);

        Assert.Equal([expectedSize], Probe(clip, "-select_streams v -show_entries stream=width,height"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaptureCrash_IsRestartedAndBridged(bool inRam)
    {
        await using ReplayBuffer buffer = CreateBuffer(inRam: inRam);
        await RecordAsync(buffer, TimeSpan.FromSeconds(5));

        lock (_processes) _processes[^1].Kill();
        await Task.Delay(TimeSpan.FromSeconds(6));
        string clip = await buffer.SaveClipAsync(TimeSpan.FromSeconds(9), _folder.File("clips"), true);

        // Without the bridged gap the clip would be shorter than the time that really passed.
        Assert.InRange(Duration(clip), 9.0, 11.2);
    }

    [Fact]
    public async Task Paused_StillSavesWhatWasBuffered()
    {
        await using ReplayBuffer buffer = CreateBuffer();
        await RecordAsync(buffer, TimeSpan.FromSeconds(4));
        await buffer.StopAsync();
        await Task.Delay(1000);

        string clip = await buffer.SaveClipAsync(TimeSpan.FromSeconds(2), _folder.File("clips"), true);

        Assert.InRange(Duration(clip), 2.0, 4.2);
    }

    [Fact]
    public async Task SaveClip_WithEmptyBuffer_Throws()
    {
        await using ReplayBuffer buffer = CreateBuffer();

        await Assert.ThrowsAsync<ClipException>(
            () => buffer.SaveClipAsync(TimeSpan.FromSeconds(5), _folder.File("clips"), true));
    }

    [Fact]
    public async Task Dispose_RemovesBufferFiles()
    {
        ReplayBuffer buffer = CreateBuffer();
        await RecordAsync(buffer, TimeSpan.FromSeconds(3));
        string bufferFolder = _folder.File("ReplayflowBuffer");
        Assert.NotEmpty(Directory.GetFiles(bufferFolder));

        await buffer.DisposeAsync();

        Assert.Empty(Directory.GetFiles(bufferFolder));
    }

    [Fact]
    public async Task Written_MatchesTheFilesOnDisk()
    {
        await using ReplayBuffer buffer = CreateBuffer();
        long bytes = 0;
        double seconds = 0;
        buffer.Written += (length, written) =>
        {
            bytes += written;
            seconds += length.TotalSeconds;
        };
        await RecordAsync(buffer, TimeSpan.FromSeconds(6));
        await buffer.StopAsync();

        long onDisk = new DirectoryInfo(_folder.File("ReplayflowBuffer")).EnumerateFiles().Sum(f => f.Length);
        // Sound is counted together with the next segment, so the last moment may be missing.
        Assert.InRange(bytes, onDisk - 2 * AudioTrack.BytesPerSecond, onDisk + 2 * AudioTrack.BytesPerSecond);
        Assert.InRange(seconds, 5, 10);
    }

    [Fact]
    public async Task Written_InRam_IsNothingUntilAClipIsSaved()
    {
        await using ReplayBuffer buffer = CreateBuffer(inRam: true);
        long bytes = 0;
        double seconds = 0;
        buffer.Written += (length, written) =>
        {
            bytes += written;
            seconds += length.TotalSeconds;
        };
        await RecordAsync(buffer, TimeSpan.FromSeconds(6));

        Assert.Empty(Directory.GetFiles(_folder.File("ReplayflowBuffer")));
        Assert.Equal(0, bytes);
        Assert.InRange(seconds, 3, 10);
    }

    [Fact]
    public async Task Paused_InRam_GivesUpTheOldestPartWhenMemoryIsShort()
    {
        long available = long.MaxValue;
        await using ReplayBuffer buffer = CreateBuffer(inRam: true, availableMemory: () => Interlocked.Read(ref available));
        await RecordAsync(buffer, TimeSpan.FromSeconds(12));
        await buffer.StopAsync();
        TimeSpan before = buffer.BufferedLength;

        Interlocked.Exchange(ref available, 100_000_000);
        await Task.Delay(TimeSpan.FromSeconds(6)); // Checked every 5 s.

        Assert.InRange(buffer.BufferedLength, before * 0.3, before * 0.9);
    }

    // The broken pipeline comes first, so every test also covers the fallback.
    private ReplayBuffer CreateBuffer(int maxHeight = 0, bool inRam = false, Func<long>? availableMemory = null) => new(
        new AppSettings { Fps = 30, BitrateMbps = 2, MaxHeight = maxHeight, BufferInRam = inRam, BufferFolder = _folder.Path }, "ffmpeg",
        (_, track) => new ToneSource(track),
        process => { lock (_processes) _processes.Add(process); },
        [Broken, Synthetic],
        availableMemory);

    private static async Task RecordAsync(ReplayBuffer buffer, TimeSpan duration)
    {
        var recording = new TaskCompletionSource();
        buffer.StatusChanged += status =>
        {
            if (status.State == RecorderState.Recording) recording.TrySetResult();
        };
        buffer.Start();
        await recording.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await Task.Delay(duration);
    }

    private static double Duration(string clip) =>
        double.Parse(Probe(clip, "-show_entries format=duration").Single(), CultureInfo.InvariantCulture);

    private static string[] Probe(string clip, string query)
    {
        using var process = Process.Start(new ProcessStartInfo("ffprobe", $"-v error {query} -of csv=p=0 \"{clip}\"")
        {
            RedirectStandardOutput = true,
        })!;
        return process.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private sealed class ToneSource : IDisposable
    {
        private readonly Timer _timer;
        private TimeSpan _last = MonoClock.Now;

        public ToneSource(AudioTrack track)
        {
            _timer = new Timer(_ =>
            {
                TimeSpan now = MonoClock.Now;
                var pcm = new byte[(int)((now - _last).TotalSeconds * AudioTrack.SampleRate) * AudioTrack.BytesPerFrame];
                Random.Shared.NextBytes(pcm);
                track.Append(pcm, now);
                _last = now;
            }, null, 50, 50);
        }

        public void Dispose() => _timer.Dispose();
    }
}
