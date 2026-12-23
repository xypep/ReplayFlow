using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Replayflow.Core;

public sealed class ClipException(string message) : Exception(message);

/// <summary>Joins buffered segments and audio into an MP4. Video is copied, never re-encoded.</summary>
public sealed class ClipExporter(string ffmpegPath, IChunkStore store, string tempFolder, Action<Process>? onProcessStarted = null)
{
    /// <param name="segments">Joinable segments in order. The clip starts at the first one's start.</param>
    /// <param name="end">Exact end of the clip, usually somewhere inside the last segment.</param>
    public async Task ExportAsync(IReadOnlyList<VideoSegment> segments, IReadOnlyList<AudioTrack> tracks,
        TimeSpan end, bool separateTracks, string outputPath)
    {
        string id = Guid.NewGuid().ToString("N");
        string listPath = Path.Combine(tempFolder, $"export_{id}.txt");
        string[] audioPaths = tracks.Select(t => Path.Combine(tempFolder, $"export_{id}_{t.Name}.pcm")).ToArray();
        string partialPath = outputPath + ".partial";

        try
        {
            TimeSpan start = segments[0].Start;
            if (store is FileStore files) await File.WriteAllTextAsync(listPath, BuildConcatList(files, segments));
            await Task.Run(() =>
            {
                for (int i = 0; i < tracks.Count; i++) tracks[i].Export(start, end, audioPaths[i]);
            });

            string[] video = store is FileStore
                ? ["-nostdin", "-f", "concat", "-safe", "0", "-i", listPath]
                // Gaps between captures are real, FFmpeg must not close them.
                : ["-dts_delta_threshold", "3600", "-f", "mpegts", "-i", "pipe:0"];
            List<string> arguments = BuildArguments(video, audioPaths, tracks, end - start,
                separateTracks, isHevc: segments[0].Format.StartsWith("hevc", StringComparison.Ordinal), partialPath);

            using var process = new FfmpegProcess(ffmpegPath, arguments, onProcessStarted);
            process.LowerPriority(); // The game matters more than finishing a second earlier.
            if (store is not FileStore) await SendAsync(segments, process.Input);
            if (await process.WaitAsync(CancellationToken.None) != 0)
                throw new ClipException($"FFmpeg could not write the clip:{Environment.NewLine}{process.Log}");

            File.Move(partialPath, outputPath);
        }
        finally
        {
            foreach (string path in (string[])[listPath, partialPath, .. audioPaths]) ClipFiles.TryDelete(path);
        }
    }

    private async Task SendAsync(IReadOnlyList<VideoSegment> segments, Stream ffmpeg)
    {
        try
        {
            await using (ffmpeg)
            {
                foreach (VideoSegment segment in segments)
                {
                    await using Stream? data = store.OpenRead(segment.Name);
                    if (data is not null) await data.CopyToAsync(ffmpeg);
                }
            }
        }
        catch (IOException)
        {
            // FFmpeg stops reading at the end of the clip. If it failed instead, its exit code tells.
        }
    }

    private static string BuildConcatList(FileStore files, IReadOnlyList<VideoSegment> segments)
    {
        var list = new StringBuilder("ffconcat version 1.0\n");
        for (int i = 0; i < segments.Count; i++)
        {
            string path = files.PathOf(segments[i].Name).Replace('\\', '/').Replace("'", @"'\''");
            list.Append(CultureInfo.InvariantCulture, $"file '{path}'\n");
            // By default FFmpeg analyses each segment almost completely, although the header is all it needs.
            list.Append("option probesize 100000\n");

            // Real distance to the next segment, so a capture restart cannot shift video against audio.
            if (i + 1 < segments.Count)
                list.Append(CultureInfo.InvariantCulture,
                    $"duration {(segments[i + 1].Start - segments[i].Start).TotalSeconds:F6}\n");
        }
        return list.ToString();
    }

    private static List<string> BuildArguments(string[] video, string[] audioPaths, IReadOnlyList<AudioTrack> tracks,
        TimeSpan duration, bool separateTracks, bool isHevc, string outputPath)
    {
        List<string> args = ["-hide_banner", "-loglevel", "error", "-nostats", "-y", .. video];
        foreach (string path in audioPaths)
            args.AddRange(["-f", "s16le", "-ar", $"{AudioTrack.SampleRate}", "-ac", "2", "-i", path]);

        args.AddRange(["-map", "0:v"]);
        if (tracks.Count == 2 && !separateTracks)
        {
            args.AddRange(["-filter_complex", "[1:a][2:a]amix=inputs=2:normalize=0[a]", "-map", "[a]"]);
        }
        else
        {
            for (int i = 0; i < tracks.Count; i++)
                args.AddRange(["-map", $"{i + 1}:a", $"-metadata:s:a:{i}", $"handler_name={tracks[i].Name}"]);
        }

        args.AddRange(["-c:v", "copy"]);
        if (isHevc) args.AddRange(["-tag:v", "hvc1"]); // Needed by most non-FFmpeg players.
        // Audio encoding dominates the export time; the fast coder halves it.
        if (tracks.Count > 0) args.AddRange(["-c:a", "aac", "-aac_coder", "fast", "-b:a", "192k"]);
        if (duration <= ClipFiles.FastStartLimit) args.AddRange(["-movflags", "+faststart"]);
        args.AddRange(["-t", duration.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture), "-f", "mp4", outputPath]);
        return args;
    }
}
