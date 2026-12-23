using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Replayflow.Core;

public enum RecorderState { Stopped, Starting, Recording, Failed }

/// <param name="Detail">Pipeline name while recording, error text after a failure.</param>
public sealed record RecorderStatus(RecorderState State, string Detail = "");

/// <summary>
/// Keeps an FFmpeg screen capture running and reports each finished segment. Restarts on its own,
/// because desktop duplication ends on resolution changes, the lock screen or UAC prompts.
/// </summary>
public sealed partial class VideoRecorder(
    string ffmpegPath,
    AppSettings settings,
    IChunkStore store,
    IReadOnlyList<CapturePipeline> pipelines,
    Action<Process>? onProcessStarted = null)
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(10);

    private readonly TimeSpan _streamOrigin = MonoClock.Now;

    private CancellationTokenSource? _cancellation;
    private Task _loop = Task.CompletedTask;
    private CapturePipeline? _pipeline;
    private int _session;

    public event Action<VideoSegment>? SegmentCompleted;
    public event Action<RecorderStatus>? StatusChanged;

    public void Start()
    {
        if (_cancellation is not null) return;
        _cancellation = new CancellationTokenSource();
        CancellationToken token = _cancellation.Token;
        _loop = Task.Run(() => RunAsync(token));
    }

    public async Task StopAsync()
    {
        if (_cancellation is null) return;
        await _cancellation.CancelAsync();
        await _loop;
        _cancellation.Dispose();
        _cancellation = null;
        StatusChanged?.Invoke(new(RecorderState.Stopped));
    }

    private async Task RunAsync(CancellationToken cancellation)
    {
        int failures = 0;
        while (!cancellation.IsCancellationRequested)
        {
            string error;
            try
            {
                if (failures == 0) StatusChanged?.Invoke(new(RecorderState.Starting));
                (CapturePipeline? candidate, error) = _pipeline is null
                    ? await ProbeAsync(cancellation)
                    : (_pipeline, "");

                if (candidate is not null)
                {
                    (int segments, error) = await RecordAsync(candidate, cancellation);
                    if (segments > 0)
                    {
                        // Proven to work: stick with it. Probing again while e.g. the lock screen is
                        // active would wrongly downgrade to CPU encoding.
                        _pipeline = candidate;
                        failures = 0;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or OutOfMemoryException or System.ComponentModel.Win32Exception)
            {
                error = e.Message; // ffmpeg missing or blocked, disk gone or memory full, ...
            }

            if (cancellation.IsCancellationRequested) return;

            failures++;
            if (failures >= 2) StatusChanged?.Invoke(new(RecorderState.Failed, error));
            TimeSpan delay = TimeSpan.FromMilliseconds(250 * Math.Pow(2, Math.Min(failures, 8)));
            await Task.Delay(delay < MaxRetryDelay ? delay : MaxRetryDelay, cancellation)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<(CapturePipeline? Pipeline, string Error)> ProbeAsync(CancellationToken cancellation)
    {
        // The first error belongs to the preferred pipeline and is the one worth showing.
        string? firstError = null;
        foreach (CapturePipeline pipeline in pipelines)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(ProbeTimeout);
            using var process = new FfmpegProcess(ffmpegPath, pipeline.ProbeArguments(settings), onProcessStarted);
            try
            {
                if (await process.WaitAsync(timeout.Token) == 0) return (pipeline, "");
                firstError ??= process.Log;
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                firstError ??= $"{pipeline.Name}: timed out";
            }
        }
        return (null, firstError ?? "No capture method available.");
    }

    private async Task<(int Segments, string Error)> RecordAsync(
        CapturePipeline pipeline, CancellationToken cancellation)
    {
        string prefix = $"v{++_session:D4}_";
        string format = pipeline.Name;

        // Same instant on both clocks: FFmpeg stamps frames in Unix time, the app thinks in MonoClock time.
        TimeSpan origin = MonoClock.Now;
        long epochMicroseconds = (DateTime.UtcNow - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond;

        string[] output = store is FileStore files
            // The folder is part of a printf-style pattern.
            ? CapturePipeline.ToFiles(files.PathOf(prefix).Replace("%", "%%") + "%06d.ts")
            : CapturePipeline.ToStream(origin - _streamOrigin);

        using var process = new FfmpegProcess(
            ffmpegPath,
            pipeline.RecordArguments(settings, epochMicroseconds, output),
            onProcessStarted,
            line =>
            {
                // The output stream is logged last and is the only one with a target bitrate. Its size
                // decides which segments can be joined later.
                Match match = VideoStreamPattern().Match(line);
                if (match.Success) format = $"{match.Groups[1].Value} {match.Groups[2].Value}";
            });

        await using CancellationTokenRegistration stop = cancellation.Register(process.RequestStop);
        using var killTimer = new Timer(_ => process.Kill());
        await using CancellationTokenRegistration kill =
            cancellation.Register(() => killTimer.Change(StopTimeout, Timeout.InfiniteTimeSpan));

        int segments = 0;
        IAsyncEnumerable<(string Name, TimeSpan Start, TimeSpan End)> completed =
            store is FileStore ? ReadFileListAsync(process, origin) : StoreStreamAsync(process, prefix);
        await foreach ((string name, TimeSpan start, TimeSpan end) in completed)
        {
            if (segments++ == 0) StatusChanged?.Invoke(new(RecorderState.Recording, pipeline.Name));
            SegmentCompleted?.Invoke(new VideoSegment(name, start, end, format));
        }

        await process.WaitAsync(CancellationToken.None);
        return (segments, process.Log);
    }

    private static async IAsyncEnumerable<(string Name, TimeSpan Start, TimeSpan End)> ReadFileListAsync(
        FfmpegProcess process, TimeSpan origin)
    {
        while (await process.Output.ReadLineAsync(CancellationToken.None) is { } line)
        {
            // <file name>,<start seconds>,<end seconds>
            string[] fields = line.Split(',');
            if (fields.Length != 3 ||
                !double.TryParse(fields[1], CultureInfo.InvariantCulture, out double start) ||
                !double.TryParse(fields[2], CultureInfo.InvariantCulture, out double end)) continue;
            yield return (fields[0], origin + TimeSpan.FromSeconds(start), origin + TimeSpan.FromSeconds(end));
        }
    }

    private async IAsyncEnumerable<(string Name, TimeSpan Start, TimeSpan End)> StoreStreamAsync(
        FfmpegProcess process, string prefix)
    {
        int number = 0;
        await foreach (StreamSegment segment in new TransportStreamSplitter(process.Output.BaseStream).ReadAsync())
        {
            string name = $"{prefix}{number++:D6}.ts";
            await using (Stream chunk = store.OpenWrite(name, segment.Data.Length)) chunk.Write(segment.Data.Span);

            // The time stamps only tell the position within the last 26.5 hours.
            double passed = (MonoClock.Now - _streamOrigin).TotalSeconds;
            double wraps = Math.Round((passed - segment.Start) / TransportStreamSplitter.WrapSeconds);
            TimeSpan start = _streamOrigin + TimeSpan.FromSeconds(segment.Start + wraps * TransportStreamSplitter.WrapSeconds);
            yield return (name, start, start + TimeSpan.FromSeconds(segment.End - segment.Start));
        }
    }

    [GeneratedRegex(@"Stream #0:0.*: Video: (\w+).*?, (\d{2,}x\d{2,})")]
    private static partial Regex VideoStreamPattern();
}
