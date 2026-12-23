namespace ReplayClip.UI;

internal static class Format
{
    public static string Time(TimeSpan time) =>
        time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    /// <summary>For long durations, where seconds do not matter.</summary>
    public static string Hours(double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min" : $"{time.Minutes} min";
    }

    public static string Size(long bytes) => bytes switch
    {
        >= 1_000_000_000_000 => $"{bytes / 1e12:F2} TB",
        >= 1_000_000_000 => $"{bytes / 1e9:F1} GB",
        >= 1_000_000 => $"{bytes / 1e6:F0} MB",
        _ => $"{bytes / 1e3:F0} KB",
    };
}
