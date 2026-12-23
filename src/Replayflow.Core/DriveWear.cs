namespace Replayflow.Core;

/// <summary>What the user knows about an SSD, because it cannot be read reliably.</summary>
/// <param name="Id">See <see cref="PhysicalDrive.Id"/>.</param>
/// <param name="RatingTb">Terabytes the maker guarantees (TBW).</param>
/// <param name="WrittenTb">Written by all programs up to <paramref name="WrittenOn"/>; 0 = unknown.</param>
/// <param name="WrittenOn">Day on which <paramref name="WrittenTb"/> was entered.</param>
public sealed record DriveSetting(
    string Id, int RatingTb = DriveSetting.DefaultRatingTb, int WrittenTb = 0, DateOnly? WrittenOn = null)
{
    /// <summary>Deliberately low. Better a pleasant surprise than a wrong promise.</summary>
    public const int DefaultRatingTb = 100;
}

/// <param name="WrittenBytes">Everything known to be written to the SSD.</param>
/// <param name="BytesPerYear">Replayflow's share at the pace of the last month; null with less than a week to judge by.</param>
/// <param name="YearsLeft">Until the rating is reached; null if unknown.</param>
public sealed record DriveWear(long RatingBytes, long WrittenBytes, double? BytesPerYear, double? YearsLeft)
{
    private const long BytesPerTerabyte = 1_000_000_000_000;

    /// <param name="days">Entries of this drive only.</param>
    public static DriveWear Calculate(DriveSetting drive, IReadOnlyList<DayStats> days, DateOnly today)
    {
        long rating = drive.RatingTb * BytesPerTerabyte;
        // The entered amount already contains what Replayflow had written by then.
        long written = drive.WrittenTb * BytesPerTerabyte +
                       days.Where(d => drive.WrittenOn is null || d.Day > drive.WrittenOn).Sum(d => d.WrittenBytes);
        double? perYear = UsageHistory.BytesPerYear(days, today);
        // Without knowing the past of the SSD, any number of years would be made up.
        double? years = drive.WrittenTb > 0 && perYear > 0 ? Math.Max(0, rating - written) / perYear : null;
        return new(rating, written, perYear, years);
    }
}
