using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ReplayClip.Core;

public sealed class ClipException(string message) : Exception(message);

/// <summary>Joins buffered segments and audio into an MP4. Video is copied, never re-encoded.</summary>
public sealed class ClipExporter(string ffmpegPath, string tempFolder, Action<Process>? onProcessStarted = null)
{
    // Moving the index to the front rewrites the whole file, which only pays off for clips one would upload.
    private static readonly TimeSpan FastStartLimit = TimeSpan.FromMinutes(5);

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
            await File.WriteAllTextAsync(listPath, BuildConcatList(segments));
            await Task.Run(() =>
            {
                for (int i = 0; i < tracks.Count; i++) tracks[i].Export(start, end, audioPaths[i]);
            });

            List<string> arguments = BuildArguments(listPath, audioPaths, tracks, end - start,
                separateTracks, isHevc: segments[0].Format.StartsWith("hevc", StringComparison.Ordinal), partialPath);

            using var process = new FfmpegProcess(ffmpegPath, arguments, onProcessStarted);
            process.LowerPriority(); // The game matters more than finishing a second earlier.
            if (await process.WaitAsync(CancellationToken.None) != 0)
                throw new ClipException($"FFmpeg could not write the clip:{Environment.NewLine}{process.Log}");

            File.Move(partialPath, outputPath);
        }
        finally
        {
            foreach (string path in (string[])[listPath, partialPath, .. audioPaths]) TryDelete(path);
        }
    }

    private static string BuildConcatList(IReadOnlyList<VideoSegment> segments)
    {
        var list = new StringBuilder("ffconcat version 1.0\n");
        for (int i = 0; i < segments.Count; i++)
        {
            string path = segments[i].Path.Replace('\\', '/').Replace("'", @"'\''");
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

    private static List<string> BuildArguments(string listPath, string[] audioPaths, IReadOnlyList<AudioTrack> tracks,
        TimeSpan duration, bool separateTracks, bool isHevc, string outputPath)
    {
        List<string> args = ["-hide_banner", "-loglevel", "error", "-nostats", "-nostdin", "-y",
            "-f", "concat", "-safe", "0", "-i", listPath];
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
        if (duration <= FastStartLimit) args.AddRange(["-movflags", "+faststart"]);
        args.AddRange(["-t", duration.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture), "-f", "mp4", outputPath]);
        return args;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Leftovers are removed on the next start.
        }
    }
}
