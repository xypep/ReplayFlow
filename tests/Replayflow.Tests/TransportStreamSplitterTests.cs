using System.Diagnostics;
using Replayflow.Core;

namespace Replayflow.Tests;

/// <summary>Uses streams of a real FFmpeg from PATH.</summary>
public sealed class TransportStreamSplitterTests
{
    [Fact]
    public async Task EveryKeyframe_StartsASegment()
    {
        List<(double Start, double End, byte[] Data)> segments = await SplitAsync(offset: 100);

        Assert.Equal([100, 102, 104, 106], segments.Select(s => Math.Round(s.Start, 3)));
        Assert.Equal([102, 104, 106, 107], segments.Select(s => Math.Round(s.End, 3)));
    }

    [Fact]
    public async Task EverySegment_PlaysOnItsOwn()
    {
        foreach ((_, _, byte[] data) in await SplitAsync(offset: 0))
        {
            string frames = Run("ffprobe", "-v error -f mpegts -count_frames -show_entries stream=nb_read_frames -of csv=p=0 -", data);
            Assert.Contains(frames.Split('\n', StringSplitOptions.TrimEntries)[0], (string[])["60", "30"]);
        }
    }

    [Fact]
    public async Task TimeStamps_MayStartAgain()
    {
        List<(double Start, double End, byte[] Data)> segments =
            await SplitAsync(offset: Math.Floor(TransportStreamSplitter.WrapSeconds) - 3);

        Assert.Equal(4, segments.Count);
        Assert.All(segments, s => Assert.InRange(s.End - s.Start, -TransportStreamSplitter.WrapSeconds, 2.1));
        Assert.InRange(segments[^1].Start, 0, 10);
    }

    [Fact]
    public async Task NoData_IsNoSegment()
    {
        await foreach (StreamSegment _ in new TransportStreamSplitter(new MemoryStream()).ReadAsync()) Assert.Fail();
    }

    private static async Task<List<(double Start, double End, byte[] Data)>> SplitAsync(double offset)
    {
        byte[] stream = RunBytes("ffmpeg",
            "-v error -f lavfi -i testsrc2=size=320x180:rate=30 -t 7 -c:v libx264 -preset ultrafast -bf 0 -g 60 " +
            string.Join(' ', CapturePipeline.ToStream(TimeSpan.FromSeconds(offset))), []);
        var segments = new List<(double, double, byte[])>();
        await foreach (StreamSegment segment in new TransportStreamSplitter(new MemoryStream(stream)).ReadAsync())
            segments.Add((segment.Start, segment.End, segment.Data.ToArray()));
        return segments;
    }

    private static string Run(string program, string arguments, byte[] input) =>
        System.Text.Encoding.UTF8.GetString(RunBytes(program, arguments, input));

    private static byte[] RunBytes(string program, string arguments, byte[] input)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;
        using var output = new MemoryStream();
        Task writing = Task.Run(() =>
        {
            process.StandardInput.BaseStream.Write(input);
            process.StandardInput.Close();
        });
        process.StandardOutput.BaseStream.CopyTo(output);
        writing.Wait();
        return output.ToArray();
    }
}
