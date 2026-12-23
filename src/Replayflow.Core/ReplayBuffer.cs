using System.Diagnostics;

namespace Replayflow.Core;

public enum AudioSourceKind { System, Microphone }

/// <summary>Creates a running capture that feeds the given track until disposed.</summary>
public delegate IDisposable AudioSourceFactory(AudioSourceKind kind, AudioTrack track);

/// <summary>Ties capture, rolling buffer and export together. This is the entry point for the UI.</summary>
public sealed class ReplayBuffer : IAsyncDisposable
{
    private static readonly TimeSpan PruneInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SegmentTimeout = TimeSpan.FromSeconds(5);

    // WASAPI hands over samples up to ~100 ms after they were played.
    private static readonly TimeSpan AudioLatency = TimeSpan.FromMilliseconds(150);

    /// <summary>Left to the game and Windows, which would otherwise move memory to the disk.</summary>
    private const long MemoryReserve = 1_000_000_000;

    private readonly Lock _gate = new();
    private readonly IChunkStore _store;
    private readonly SegmentRing _ring;
    private readonly Func<long> _availableMemory;
    private readonly SemaphoreSlim _exportQueue = new(1, 1);
    private readonly Dictionary<AudioSourceKind, AudioTrack> _tracks = [];
    private readonly List<IDisposable> _audioSources = [];
    private readonly string _folder;
    private readonly TimeSpan _length;
    private readonly AudioSourceFactory _audioSourceFactory;
    private readonly VideoRecorder _recorder;
    private readonly ClipExporter _exporter;
    private readonly Timer _pruneTimer;
    private int _pendingExports;
    private long _countedAudioBytes;
    private volatile RecorderStatus _status = new(RecorderState.Stopped);

    /// <param name="availableMemory">Free bytes; only asked for a buffer in memory. Null means there is always enough.</param>
    public ReplayBuffer(AppSettings settings, string ffmpegPath, AudioSourceFactory audioSourceFactory,
        Action<Process>? onProcessStarted = null, IReadOnlyList<CapturePipeline>? pipelines = null,
        Func<long>? availableMemory = null)
    {
        _audioSourceFactory = audioSourceFactory;
        _length = TimeSpan.FromMinutes(settings.BufferMinutes);
        _folder = Path.Combine(settings.BufferFolder, "ReplayflowBuffer");
        Directory.CreateDirectory(_folder);
        DeleteLeftovers(_folder);

        _store = settings.BufferInRam ? new MemoryStore() : new FileStore(_folder);
        _ring = new SegmentRing(_store);
        _availableMemory = availableMemory ?? (() => long.MaxValue);

        TimeSpan origin = MonoClock.Now;
        if (settings.RecordSystemAudio) _tracks[AudioSourceKind.System] = new(_store, "System", origin);
        if (settings.RecordMicrophone) _tracks[AudioSourceKind.Microphone] = new(_store, "Microphone", origin);

        _exporter = new ClipExporter(ffmpegPath, _store, _folder, onProcessStarted);
        _recorder = new VideoRecorder(ffmpegPath, settings, _store, pipelines ?? CapturePipeline.Defaults, onProcessStarted);
        _recorder.SegmentCompleted += segment =>
        {
            lock (_gate) _ring.Add(segment);
            CountSegment(segment);
        };
        _recorder.StatusChanged += status =>
        {
            _status = status;
            StatusChanged?.Invoke(status);
        };
        _pruneTimer = new Timer(_ => Prune(), null, PruneInterval, PruneInterval);
    }

    /// <summary>Raised on a worker thread.</summary>
    public event Action<RecorderStatus>? StatusChanged;

    /// <summary>
    /// Raised on a worker thread with the length of newly recorded video and the number of bytes written to
    /// the buffer folder, temporary files included.
    /// </summary>
    public event Action<TimeSpan, long>? Written;

    /// <summary>Length of the longest clip that could be saved right now.</summary>
    public TimeSpan BufferedLength
    {
        get
        {
            lock (_gate)
            {
                if (_ring.LastEnd is not { } end) return TimeSpan.Zero;
                return end - _ring.Select(TimeSpan.MinValue, end)[0].Start;
            }
        }
    }

    public void Start()
    {
        if (_audioSources.Count == 0)
            foreach ((AudioSourceKind kind, AudioTrack track) in _tracks)
                _audioSources.Add(_audioSourceFactory(kind, track));
        _recorder.Start();
    }

    /// <summary>Stops capturing. What is already buffered can still be saved.</summary>
    public async Task StopAsync()
    {
        await _recorder.StopAsync();
        foreach (IDisposable source in _audioSources) source.Dispose();
        _audioSources.Clear();
    }

    /// <summary>Saves the most recent <paramref name="length"/> and returns the path of the clip.</summary>
    public async Task<string> SaveClipAsync(TimeSpan length, string clipFolder, bool separateAudioTracks)
    {
        TimeSpan requested = MonoClock.Now;
        DateTime timestamp = DateTime.Now;

        List<VideoSegment> segments;
        TimeSpan end;
        lock (_gate) _pendingExports++; // Suspends pruning, so no selected segment disappears.
        try
        {
            await WaitForSegmentAsync(requested);
            lock (_gate)
            {
                TimeSpan available = _ring.LastEnd ?? throw new ClipException("Nothing has been buffered yet.");
                end = available < requested ? available : requested;
                segments = _ring.Select(end - length, end);
            }

            await _exportQueue.WaitAsync();
            try
            {
                Directory.CreateDirectory(clipFolder);
                string path = ClipFiles.UniquePath(clipFolder, $"Clip {timestamp:yyyy-MM-dd HH-mm-ss}");
                await _exporter.ExportAsync(segments, [.. _tracks.Values], end, separateAudioTracks, path);
                // The exporter needs a temporary copy of the sound.
                Written?.Invoke(TimeSpan.Zero,
                    (long)((end - segments[0].Start).TotalSeconds * AudioTrack.BytesPerSecond) * _tracks.Count);
                return path;
            }
            finally
            {
                _exportQueue.Release();
            }
        }
        finally
        {
            lock (_gate) _pendingExports--;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        await _pruneTimer.DisposeAsync();
        while (HasPendingExports) await Task.Delay(50); // They still need the buffered files.
        foreach (AudioTrack track in _tracks.Values) track.Dispose();
        (_store as IDisposable)?.Dispose();
        DeleteLeftovers(_folder);
    }

    private void CountSegment(VideoSegment segment)
    {
        if (_store is not FileStore files)
        {
            Written?.Invoke(segment.End - segment.Start, 0);
            return;
        }

        long audioBytes = _tracks.Values.Sum(t => t.BytesWritten);
        long bytes = audioBytes - _countedAudioBytes;
        _countedAudioBytes = audioBytes;

        var file = new FileInfo(files.PathOf(segment.Name));
        if (file.Exists) bytes += file.Length;
        Written?.Invoke(segment.End - segment.Start, bytes);
    }

    private bool HasPendingExports
    {
        get { lock (_gate) return _pendingExports > 0; }
    }

    /// <summary>The moment of the key press is still inside the segment being written, so wait for it to finish.</summary>
    private async Task WaitForSegmentAsync(TimeSpan time)
    {
        while (_status.State == RecorderState.Recording && MonoClock.Now - time < SegmentTimeout)
        {
            lock (_gate)
                if (_ring.LastEnd >= time) break;
            await Task.Delay(50);
        }

        TimeSpan remaining = time + AudioLatency - MonoClock.Now;
        if (remaining > TimeSpan.Zero) await Task.Delay(remaining);
    }

    private void Prune()
    {
        lock (_gate)
        {
            if (_pendingExports > 0) return;
            TimeSpan limit = MonoClock.Now - _length - PruneInterval;
            if (_store is MemoryStore && _availableMemory() < MemoryReserve && _ring is { FirstStart: { } first, LastEnd: { } last })
            {
                // The game matters more than the oldest minutes. Repeated until there is enough.
                TimeSpan shortened = first + (last - first) / 4;
                if (shortened > limit) limit = shortened;
            }
            _ring.Prune(limit);
            try
            {
                foreach (AudioTrack track in _tracks.Values) track.Prune(limit);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Temporarily locked file. Retried on the next tick.
            }
        }
    }

    internal static void DeleteLeftovers(string folder)
    {
        foreach (string pattern in (string[])["v*_*.ts", "a_*.pcm", "export_*"])
        {
            foreach (string file in Directory.EnumerateFiles(folder, pattern))
            {
                ClipFiles.TryDelete(file); // If still in use, the next start gets another chance.
            }
        }
    }
}
