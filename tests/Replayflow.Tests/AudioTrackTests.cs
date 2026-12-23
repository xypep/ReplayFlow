using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class AudioTrackTests : IDisposable
{
    private static readonly TimeSpan Origin = TimeSpan.FromSeconds(1000);
    private readonly TempFolder _folder = new();
    private readonly AudioTrack _track;

    public AudioTrackTests() => _track = new AudioTrack(_folder.Path, "Test", Origin);

    public void Dispose()
    {
        _track.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Gap_IsExportedAsSilence()
    {
        Append(value: 1, start: 0, end: 1);
        Append(value: 2, start: 3, end: 4);

        byte[] pcm = Export(0, 5);

        Assert.Equal(5 * AudioTrack.BytesPerSecond, pcm.Length);
        Assert.Equal([1, 0, 0, 2, 0], SampleEachSecond(pcm));
    }

    [Fact]
    public void Jitter_DoesNotCreateGaps()
    {
        var random = new Random(1);
        for (int i = 1; i <= 100; i++)
            _track.Append(Pcm(7, 0.05), At(i * 0.05 + random.NextDouble() * 0.08));

        // The first packet may start late by its own jitter; after that everything has to be contiguous.
        Assert.All(Export(0.1, 4.9), b => Assert.Equal(7, b));
    }

    [Fact]
    public void FastDeviceClock_StaysAlignedWithRealTime()
    {
        // 1 % more samples than real time would be 600 ms off after a minute if it was not corrected.
        for (int i = 1; i <= 600; i++) _track.Append(Pcm(1, 0.101), At(i * 0.1));
        Append(value: 2, start: 61, end: 62);

        byte[] pcm = Export(60, 62);

        int lastOld = Array.LastIndexOf(pcm, (byte)1);
        Assert.InRange(lastOld / (double)AudioTrack.BytesPerSecond, 0, 0.13);
        Assert.Equal(AudioTrack.BytesPerSecond, Array.IndexOf(pcm, (byte)2));
    }

    [Fact]
    public void Export_AcrossChunkBoundary_IsSeamless()
    {
        for (int second = 25; second < 35; second++) Append((byte)second, second, second + 1);

        Assert.Equal(Enumerable.Range(25, 10).Select(i => (byte)i), SampleEachSecond(Export(25, 35)));
    }

    [Fact]
    public void Export_BeforeOrigin_StartsWithSilence()
    {
        Append(value: 3, start: 0, end: 1);

        Assert.Equal([0, 0, 3], SampleEachSecond(Export(-2, 1)));
    }

    [Fact]
    public void Prune_DeletesOnlyExpiredChunks()
    {
        for (int second = 0; second < 95; second++) Append((byte)(second + 1), second, second + 1);
        Assert.Equal(4, Directory.GetFiles(_folder.Path, "*.pcm").Length);

        _track.Prune(At(65));

        Assert.Equal(2, Directory.GetFiles(_folder.Path, "*.pcm").Length);
        Assert.Equal([66, 67], SampleEachSecond(Export(65, 67)));
    }

    [Fact]
    public void Prune_BeyondLastSample_KeepsTrackUsable()
    {
        Append(value: 1, start: 0, end: 1);
        _track.Prune(At(100)); // Nothing was playing for a long time.
        Append(value: 2, start: 101, end: 102);

        Assert.Equal([0, 2], SampleEachSecond(Export(100, 102)));
    }

    private static TimeSpan At(double seconds) => Origin + TimeSpan.FromSeconds(seconds);

    private static byte[] Pcm(byte value, double seconds)
    {
        var pcm = new byte[(int)(seconds * AudioTrack.SampleRate) * AudioTrack.BytesPerFrame];
        Array.Fill(pcm, value);
        return pcm;
    }

    private static IEnumerable<byte> SampleEachSecond(byte[] pcm) =>
        pcm.Chunk(AudioTrack.BytesPerSecond).Select(second => second[second.Length / 2]);

    private void Append(byte value, double start, double end) => _track.Append(Pcm(value, end - start), At(end));

    private byte[] Export(double start, double end)
    {
        string path = _folder.File("out.raw");
        _track.Export(At(start), At(end), path);
        return File.ReadAllBytes(path);
    }
}
