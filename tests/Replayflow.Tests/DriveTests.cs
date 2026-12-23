using System.Buffers.Binary;
using System.Text;
using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class DriveTests
{
    private const long Gigabyte = 1_000_000_000;
    private const long Terabyte = 1000 * Gigabyte;
    private static readonly DateOnly Today = new(2026, 12, 23);

    private static readonly PhysicalDrive Sata = new("S1", "SATA SSD", "C:", IsNvme: false, IsHardDisk: false);
    private static readonly PhysicalDrive Nvme = new("N1", "NVMe SSD", "D:", IsNvme: true, IsHardDisk: false);
    private static readonly PhysicalDrive HardDisk = new("H1", "Hard disk", "E:", IsNvme: false, IsHardDisk: true);

    [Fact]
    public void Wear_CountsOnlyWhatIsNotYetPartOfTheEnteredAmount()
    {
        var drive = new DriveSetting("D", RatingTb: 220, WrittenTb: 16, WrittenOn: Today.AddDays(-10));

        DriveWear wear = DriveWear.Calculate(drive, Days(count: 60, gigabytes: 40), Today);

        Assert.Equal(16 * Terabyte + 10 * 40 * Gigabyte, wear.WrittenBytes);
        Assert.Equal(40 * Gigabyte * 365.25, wear.BytesPerYear!.Value, 1.0);
        Assert.Equal((220 * Terabyte - wear.WrittenBytes) / (40 * Gigabyte * 365.25), wear.YearsLeft!.Value, 6);
    }

    [Fact]
    public void Wear_WithoutKnowingThePast_MakesNoPromise()
    {
        DriveWear wear = DriveWear.Calculate(new("D"), Days(count: 30, gigabytes: 40), Today);

        Assert.Equal(100 * Terabyte, wear.RatingBytes);
        Assert.Equal(30 * 40 * Gigabyte, wear.WrittenBytes);
        Assert.NotNull(wear.BytesPerYear);
        Assert.Null(wear.YearsLeft);
    }

    [Fact]
    public void Wear_BeyondTheRating_LeavesNoYears() =>
        Assert.Equal(0, DriveWear.Calculate(new("D", 100, 150, Today), Days(count: 30, gigabytes: 40), Today).YearsLeft);

    [Fact]
    public void Pace_FollowsTheLastMonth_AndNeedsAWeek()
    {
        DayStats[] slower = [.. Days(30, 40), .. Days(60, 1000).Where(d => d.Day <= Today.AddDays(-30))];

        Assert.Equal(40 * Gigabyte * 365.25, UsageHistory.BytesPerYear(slower, Today)!.Value, 1.0);
        Assert.Null(UsageHistory.BytesPerYear(Days(count: 6, gigabytes: 40), Today));
        Assert.Null(UsageHistory.BytesPerYear([], Today));
    }

    [Theory]
    [InlineData(@"C:\Users\Me\Replayflow", "N1")]
    [InlineData(@"c:\Users\Me\Replayflow", "N1")]
    [InlineData(@"D:\Buffer", null)]
    [InlineData(@"E:\Buffer", null)] // A hard disk does not wear out.
    [InlineData(@"\\server\share", null)]
    public void BetterForBuffer_IsOnlySuggestedOnSlowerSsds(string folder, string? expected) =>
        Assert.Equal(expected, PhysicalDrive.FindBetterForBuffer(folder, [Sata, Nvme, HardDisk])?.Id);

    [Fact]
    public void BetterForBuffer_NeedsAnNvme() =>
        Assert.Null(PhysicalDrive.FindBetterForBuffer(@"C:\Buffer", [Sata, HardDisk]));

    [Fact]
    public void Partitions_OfOneDevice_AreOneDrive()
    {
        PhysicalDrive drive = Assert.Single(PhysicalDrive.Combine([Sata, Sata with { Letters = "F:" }]));

        Assert.Equal("C:, F:", drive.Letters);
        Assert.Equal("N1", PhysicalDrive.FindBetterForBuffer(@"F:\Buffer", [drive, Nvme])?.Id);
    }

    [Fact]
    public void Descriptor_IsReadLikeWindowsWritesIt()
    {
        var descriptor = new byte[1024];
        Write(descriptor, field: 16, position: 40, "CT1000P310SSD8  ");
        Write(descriptor, field: 24, position: 80, "  25355280");
        BinaryPrimitives.WriteInt32LittleEndian(descriptor.AsSpan(28), 17);

        Assert.Equal(new("25355280", "CT1000P310SSD8", "D:", true, false), PhysicalDrive.Parse(descriptor, "D:", false));
        Assert.Null(PhysicalDrive.Parse(new byte[1024], "D:", false));
    }

    private static void Write(byte[] descriptor, int field, int position, string text)
    {
        BinaryPrimitives.WriteInt32LittleEndian(descriptor.AsSpan(field), position);
        Encoding.ASCII.GetBytes(text, descriptor.AsSpan(position));
    }

    private static DayStats[] Days(int count, long gigabytes) =>
        [.. Enumerable.Range(0, count).Select(i => new DayStats(Today.AddDays(-i), BufferBytes: gigabytes * Gigabyte))];
}
