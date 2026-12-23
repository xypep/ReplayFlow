using System.Globalization;

namespace Replayflow.Core;

/// <summary>One way of grabbing and encoding the screen, expressed as FFmpeg arguments.</summary>
/// <param name="Input">Input arguments; empty if the filter graph itself is the source.</param>
/// <param name="Filter">
/// Filter chain without output label. {0} = monitor index, {1} = fps, <see cref="ScaleOnGpu"/> and
/// <see cref="ScaleOnCpu"/> mark where to scale if the settings ask for it.
/// </param>
public sealed record CapturePipeline(string Name, string[] Input, string Filter, string[] Encoder)
{
    // One keyframe every 2 s. Every keyframe starts a new segment, so this is also the segment length.
    private const int KeyframeSeconds = 2;

    public const string ScaleOnGpu = "{scaleOnGpu}";
    public const string ScaleOnCpu = "{scaleOnCpu}";

    private const string DesktopDuplication = "ddagrab=output_idx={0}:framerate={1}";
    private const string ToCpu = ",hwdownload,format=bgra";
    private const string ToEvenYuv = ",crop=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p";

    private static readonly string[] NvencOptions = ["-preset", "p4", "-rc", "vbr", "-spatial-aq", "1"];
    private static readonly string[] X264 = ["-c:v", "libx264", "-preset", "ultrafast"];

    /// <summary>Ordered by cost. The first one that works on this machine is used.</summary>
    public static IReadOnlyList<CapturePipeline> Defaults { get; } =
    [
        // Frames never leave the GPU.
        new("NVENC H.264", [], DesktopDuplication + ScaleOnGpu, ["-c:v", "h264_nvenc", .. NvencOptions]),
        // H.264 is limited to 4096 px width, so ultrawide monitors need HEVC.
        new("NVENC HEVC", [], DesktopDuplication + ScaleOnGpu, ["-c:v", "hevc_nvenc", .. NvencOptions]),
        // Laptops: the monitor hangs off the integrated GPU, so frames must be copied over.
        new("NVENC H.264 (copy)", [], DesktopDuplication + ToCpu + ScaleOnCpu, ["-c:v", "h264_nvenc", .. NvencOptions]),
        new("CPU H.264", [], DesktopDuplication + ToCpu + ScaleOnCpu + ToEvenYuv, X264),
        // Last resort where desktop duplication is unavailable (VMs, some remote sessions).
        // Without the probe limits FFmpeg buffers frames before stamping them, which delays video by ~100 ms.
        new("CPU H.264 (GDI)",
            ["-probesize", "32", "-analyzeduration", "0", "-f", "gdigrab", "-framerate", "{1}", "-i", "desktop"],
            "[0:v]null" + ScaleOnCpu + ToEvenYuv, X264),
    ];

    /// <summary>
    /// Usually not visibly worse than the original. Lower numbers are better and need more space; NVENC and
    /// x264 use similar scales.
    /// </summary>
    private const string QualityLevel = "23";

    /// <summary>Captures a moment into nothing, only to see whether this pipeline works here.</summary>
    public IEnumerable<string> ProbeArguments(AppSettings settings) =>
    [
        "-hide_banner", "-loglevel", "error", "-nostats",
        .. Resolve(Input, settings),
        "-filter_complex", Resolve(Filter, settings) + "[v]", "-map", "[v]",
        .. Encoder, .. RateArguments(settings), "-frames:v", "5", "-f", "null", "-",
    ];

    /// <param name="epochMicroseconds">
    /// Unix time that becomes timestamp 0. FFmpeg needs a varying time to start up, so the first frame is
    /// stamped with the real time that has passed since then. This is what keeps audio and video in sync.
    /// </param>
    /// <param name="output"><see cref="ToFiles"/> or <see cref="ToStream"/>.</param>
    public IEnumerable<string> RecordArguments(AppSettings settings, long epochMicroseconds, IEnumerable<string> output)
    {
        string stamp = string.Create(CultureInfo.InvariantCulture,
            $",setpts='if(eq(N,0),st(0,(RTCTIME-{epochMicroseconds})/1000000/TB));PTS-STARTPTS+ld(0)'");
        return
        [
            "-hide_banner", "-loglevel", "info", "-nostats",
            .. Resolve(Input, settings),
            "-filter_complex", Resolve(Filter, settings) + stamp + "[v]", "-map", "[v]",
            .. Encoder, .. RateArguments(settings),
            "-bf", "0", "-g", $"{settings.Fps * KeyframeSeconds}",
            // Constant frame rate is required: with VFR the segment list reports a wrong start time.
            "-fps_mode", "cfr", "-r", $"{settings.Fps}",
            .. output,
        ];
    }

    /// <summary>One file per segment. Each finished one is announced on the standard output.</summary>
    /// <param name="pattern">Output path containing a %06d placeholder.</param>
    public static string[] ToFiles(string pattern) =>
    [
        // Shorter than the keyframe interval, so the muxer splits at every keyframe.
        "-f", "segment", "-segment_time", "0.5", "-segment_format", "mpegts", "-reset_timestamps", "1",
        "-segment_list", "pipe:1", "-segment_list_type", "csv", pattern,
    ];

    /// <summary>Everything to the standard output.</summary>
    /// <param name="offset">Added to all time stamps, so that captures after a restart continue the time line.</param>
    public static string[] ToStream(TimeSpan offset) =>
    [
        "-output_ts_offset", offset.TotalSeconds.ToString("F6", CultureInfo.InvariantCulture),
        "-muxdelay", "0", "-muxpreload", "0", "-flush_packets", "1", "-f", "mpegts", "pipe:1",
    ];

    private string[] RateArguments(AppSettings settings)
    {
        string limit = $"{settings.BitrateMbps}M", window = $"{settings.BitrateMbps * 2}M";
        if (!settings.ConstantQuality)
            return ["-b:v", limit, "-maxrate", $"{settings.BitrateMbps * 3 / 2}M", "-bufsize", window];

        bool isNvenc = Encoder.Any(a => a.EndsWith("_nvenc", StringComparison.Ordinal));
        return isNvenc
            ? ["-cq", QualityLevel, "-b:v", "0", "-maxrate", limit, "-bufsize", window]
            : ["-crf", QualityLevel, "-maxrate", limit, "-bufsize", window];
    }

    private static string Resolve(string template, AppSettings settings)
    {
        string gpu = "", cpu = "";
        if (settings.MaxHeight > 0)
        {
            string height = $"'min(ih,{settings.MaxHeight})'"; // Never scale up; -2 keeps the aspect ratio, even width.
            cpu = $",scale=-2:{height}";
            // This filter also converts RGB to YUV (BT.601, limited range) but keeps the RGB labels of its
            // input. Uncorrected, the clip would be played back with wrong colours.
            gpu = $",scale_d3d11=width=-2:height={height}:format=nv12,setparams=range=tv:colorspace=smpte170m";
        }

        return template
            .Replace("{0}", $"{settings.MonitorIndex}")
            .Replace("{1}", $"{settings.Fps}")
            .Replace(ScaleOnGpu, gpu)
            .Replace(ScaleOnCpu, cpu);
    }

    private static IEnumerable<string> Resolve(string[] templates, AppSettings settings) =>
        templates.Select(t => Resolve(t, settings));
}
