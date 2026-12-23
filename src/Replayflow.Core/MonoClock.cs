using System.Diagnostics;

namespace Replayflow.Core;

/// <summary>
/// Shared time base for audio and video. Monotonic, so NTP corrections or
/// daylight saving changes can never shift the two against each other.
/// </summary>
public static class MonoClock
{
    public static TimeSpan Now => Stopwatch.GetElapsedTime(0);
}
