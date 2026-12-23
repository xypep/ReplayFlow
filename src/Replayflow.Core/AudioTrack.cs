namespace Replayflow.Core;

/// <summary>
/// Rolling on-disk buffer for one audio source (48 kHz, stereo, 16 bit PCM).
/// Every sample has a fixed position on the <see cref="MonoClock"/> timeline. WASAPI delivers
/// nothing while the system is silent, so gaps are simply never written and read back as silence.
/// </summary>
public sealed class AudioTrack : IDisposable
{
    public const int SampleRate = 48_000;
    public const int BytesPerFrame = 4;
    public const int BytesPerSecond = SampleRate * BytesPerFrame;

    private const long ChunkFrames = SampleRate * 30L;
    private const long ChunkBytes = ChunkFrames * BytesPerFrame;

    // Callback jitter below this is ignored so continuous audio stays gapless;
    // anything above is a real gap (silence) or accumulated clock drift.
    private const long ToleranceFrames = SampleRate * 12 / 100;

    private readonly Lock _gate = new();
    private readonly string _pathPrefix;
    private readonly TimeSpan _origin;
    private long _nextFrame;
    private long _oldestChunk;
    private long _openChunk = -1;
    private FileStream? _file;
    private long _bytesWritten;
    private bool _disposed;

    public AudioTrack(string folder, string name, TimeSpan origin)
    {
        Name = name;
        _origin = origin;
        _pathPrefix = Path.Combine(folder, $"a_{name}_");
    }

    public string Name { get; }

    /// <summary>Everything written so far, including what has been deleted since.</summary>
    public long BytesWritten => Interlocked.Read(ref _bytesWritten);

    /// <param name="pcm">Interleaved samples.</param>
    /// <param name="end">Time at which the last sample was captured.</param>
    public void Append(ReadOnlySpan<byte> pcm, TimeSpan end)
    {
        long frames = pcm.Length / BytesPerFrame;
        lock (_gate)
        {
            if (_disposed || frames == 0) return;

            long drift = ToFrame(end) - frames - _nextFrame;
            if (drift > ToleranceFrames)
            {
                _nextFrame += drift;
            }
            else if (drift < -ToleranceFrames)
            {
                long skip = Math.Min(-drift, frames);
                pcm = pcm[(int)(skip * BytesPerFrame)..];
                frames -= skip;
            }

            pcm = pcm[..(int)(frames * BytesPerFrame)];
            while (!pcm.IsEmpty)
            {
                long chunk = _nextFrame / ChunkFrames;
                long offset = _nextFrame % ChunkFrames * BytesPerFrame;
                int count = (int)Math.Min(pcm.Length, ChunkBytes - offset);

                FileStream file = OpenForWriting(chunk);
                long gap = Math.Max(0, offset - file.Position);
                if (file.Position != offset) file.Position = offset; // Seeking past the end zero-fills.
                file.Write(pcm[..count]);
                Interlocked.Add(ref _bytesWritten, gap + count);

                pcm = pcm[count..];
                _nextFrame += count / BytesPerFrame;
            }
        }
    }

    /// <summary>Writes exactly the given time range as raw PCM, filling gaps with silence.</summary>
    public void Export(TimeSpan start, TimeSpan end, string path)
    {
        // Only the flush needs the lock. Copying minutes of audio inside it would stall the capture thread.
        lock (_gate) _file?.Flush();

        long position = ToFrame(start) * BytesPerFrame;
        long stop = ToFrame(end) * BytesPerFrame;
        var buffer = new byte[256 * 1024];

        using var output = new FileStream(path, FileMode.Create, FileAccess.Write);
        while (position < stop)
        {
            if (position < 0)
            {
                position += WriteSilence(output, buffer, Math.Min(stop, 0) - position);
                continue;
            }

            long offset = position % ChunkBytes;
            long wanted = Math.Min(stop - position, ChunkBytes - offset);
            long copied = CopyFromChunk(output, buffer, position / ChunkBytes, offset, wanted);
            WriteSilence(output, buffer, wanted - copied);
            position += wanted;
        }
    }

    public void Prune(TimeSpan olderThan)
    {
        lock (_gate)
        {
            long keepFrom = Math.Min(ToFrame(olderThan), _nextFrame) / ChunkFrames;
            for (; _oldestChunk < keepFrom; _oldestChunk++)
            {
                if (_oldestChunk == _openChunk) CloseFile();
                File.Delete(ChunkPath(_oldestChunk)); // No-op for chunks that were entirely silent.
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            CloseFile();
        }
    }

    // 48000 frames per 10^7 ticks, reduced to 3/625 so that whole frames are not lost to rounding.
    private long ToFrame(TimeSpan time) => (long)Math.Floor((time - _origin).Ticks * 3 / 625.0);

    private string ChunkPath(long chunk) => $"{_pathPrefix}{chunk:D6}.pcm";

    private FileStream OpenForWriting(long chunk)
    {
        if (_file is null || _openChunk != chunk)
        {
            CloseFile();
            _file = new FileStream(ChunkPath(chunk), FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.ReadWrite, bufferSize: 128 * 1024);
            _openChunk = chunk;
        }
        return _file;
    }

    private void CloseFile()
    {
        _file?.Dispose();
        _file = null;
        _openChunk = -1;
    }

    private long CopyFromChunk(Stream output, byte[] buffer, long chunk, long offset, long wanted)
    {
        string path = ChunkPath(chunk);
        if (!File.Exists(path)) return 0;

        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        input.Position = offset;
        long copied = 0;
        while (copied < wanted)
        {
            int read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, wanted - copied));
            if (read == 0) break;
            output.Write(buffer, 0, read);
            copied += read;
        }
        return copied;
    }

    private static long WriteSilence(Stream output, byte[] buffer, long bytes)
    {
        Array.Clear(buffer);
        for (long left = bytes; left > 0; left -= buffer.Length)
            output.Write(buffer, 0, (int)Math.Min(buffer.Length, left));
        return bytes;
    }
}
