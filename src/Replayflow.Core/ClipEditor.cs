using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Replayflow.Core;

/// <summary>Cuts finished clips without re-encoding, and provides still frames for the preview.</summary>
public sealed partial class ClipEditor(string ffmpegPath, Action<Process>? onProcessStarted = null)
{
    public async Task<TimeSpan> GetDurationAsync(string clip, CancellationToken cancellation)
    {
        TimeSpan? duration = null;
        using var process = new FfmpegProcess(ffmpegPath, ["-hide_banner", "-nostdin", "-i", clip], onProcessStarted, line =>
        {
            Match match = DurationPattern().Match(line);
            if (match.Success) duration ??= TimeSpan.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        });
        await process.WaitAsync(cancellation); // Always fails for lack of an output file; only the log matters.
        return duration ?? throw new ClipException($"Not a readable video:{Environment.NewLine}{process.Log}");
    }

    /// <summary>JPEG of the last keyframe at or before the given time, which is exactly where a cut would start.</summary>
    /// <returns>Null if there is no frame.</returns>
    public async Task<byte[]?> GetFrameAsync(string clip, TimeSpan time, int width, CancellationToken cancellation)
    {
        using var process = new FfmpegProcess(ffmpegPath,
        [
            "-hide_banner", "-loglevel", "error", "-nostdin",
            "-skip_frame", "nokey", "-noaccurate_seek", "-ss", Seconds(time), "-i", clip,
            // Without passthrough FFmpeg drops this keyframe, as it lies before the requested time, and
            // returns the next one instead.
            "-fps_mode", "passthrough", "-frames:v", "1", "-an", "-vf", $"scale={width}:-2", "-c:v", "mjpeg", "-q:v", "4", "-f", "image2pipe", "pipe:1",
        ], onProcessStarted);

        await using CancellationTokenRegistration kill = cancellation.Register(process.Kill);
        using var jpeg = new MemoryStream();
        await process.Output.BaseStream.CopyToAsync(jpeg, CancellationToken.None);
        await process.WaitAsync(CancellationToken.None);
        cancellation.ThrowIfCancellationRequested();
        return jpeg.Length == 0 ? null : jpeg.ToArray();
    }

    /// <summary>
    /// Keeps only the given range. Video can only be cut at a keyframe, so the result starts up to two
    /// seconds early; the end is exact.
    /// </summary>
    /// <param name="replaceOriginal">Overwrites the original, but only after the new file has been checked.</param>
    /// <returns>Path of the resulting clip.</returns>
    public async Task<string> TrimAsync(string clip, TimeSpan start, TimeSpan end, bool replaceOriginal,
        CancellationToken cancellation)
    {
        TimeSpan length = end - start;
        string trimmed = ClipFiles.UniquePath(
            Path.GetDirectoryName(Path.GetFullPath(clip))!, Path.GetFileNameWithoutExtension(clip) + " (trimmed)");
        string partial = trimmed + ".partial";

        try
        {
            List<string> arguments =
            [
                "-hide_banner", "-loglevel", "error", "-nostdin", "-y",
                "-ss", Seconds(start), "-i", clip, "-t", Seconds(length),
                "-map", "0:v", "-map", "0:a?", "-c", "copy",
                // Otherwise the frames before the cut are hidden through an edit list. Players that ignore
                // edit lists would then play audio and video up to two seconds apart.
                "-avoid_negative_ts", "make_zero",
            ];
            if (length <= ClipFiles.FastStartLimit) arguments.AddRange(["-movflags", "+faststart"]);
            arguments.AddRange(["-f", "mp4", partial]);

            using (var process = new FfmpegProcess(ffmpegPath, arguments, onProcessStarted))
            {
                process.LowerPriority();
                if (await process.WaitAsync(cancellation) != 0)
                    throw new ClipException($"FFmpeg could not cut the clip:{Environment.NewLine}{process.Log}");
            }

            // The original may be about to disappear, so do not rely on the exit code alone.
            if (await GetDurationAsync(partial, cancellation) < length - TimeSpan.FromSeconds(1))
                throw new ClipException("The cut clip is incomplete. The original was not changed.");

            File.Move(partial, trimmed);
        }
        finally
        {
            ClipFiles.TryDelete(partial);
        }

        if (!replaceOriginal) return trimmed;
        try
        {
            File.Move(trimmed, clip, overwrite: true);
            return clip;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ClipException(
                $"The original is in use and was kept. The cut clip was saved as \"{Path.GetFileName(trimmed)}\".");
        }
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\s*Duration: (\d+:\d+:\d+\.\d+)")]
    private static partial Regex DurationPattern();
}
