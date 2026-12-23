using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Replayflow.Core;

/// <summary>The device behind one or more drive letters. Asking Windows for it needs no admin rights.</summary>
/// <param name="Id">Serial number, because letters may change.</param>
/// <param name="Letters">For example "D:", or "C:, E:" for two partitions.</param>
public sealed partial record PhysicalDrive(string Id, string Model, string Letters, bool IsNvme, bool IsHardDisk)
{
    private const int DeviceProperty = 0;
    private const int SeekPenaltyProperty = 7;
    private const int NvmeBus = 17;

    public string Name => $"{Letters}  {Model}";

    /// <summary>All built-in and external drives, but no USB sticks or network shares.</summary>
    [SupportedOSPlatform("windows")]
    public static IReadOnlyList<PhysicalDrive> List() =>
        Combine(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => Query(d.Name)).OfType<PhysicalDrive>());

    /// <returns>The <see cref="Id"/>, or an empty text for network shares and the like.</returns>
    [SupportedOSPlatform("windows")]
    public static string IdOf(string folder) => Query(Path.GetPathRoot(Path.GetFullPath(folder))!)?.Id ?? "";

    /// <returns>An NVMe SSD, if the buffer is on a slower SSD although there is one.</returns>
    public static PhysicalDrive? FindBetterForBuffer(string folder, IReadOnlyList<PhysicalDrive> drives)
    {
        PhysicalDrive? current = drives.FirstOrDefault(d =>
            d.Letters.Split(", ").Any(letter => folder.StartsWith(letter, StringComparison.OrdinalIgnoreCase)));
        return current is { IsNvme: false, IsHardDisk: false } ? drives.FirstOrDefault(d => d.IsNvme) : null;
    }

    /// <summary>Several partitions of one device become a single entry.</summary>
    internal static IReadOnlyList<PhysicalDrive> Combine(IEnumerable<PhysicalDrive> partitions) =>
        [.. partitions.GroupBy(d => d.Id).Select(g => g.First() with { Letters = string.Join(", ", g.Select(d => d.Letters)) })];

    /// <param name="descriptor">STORAGE_DEVICE_DESCRIPTOR: a header with the positions of the texts behind it.</param>
    internal static PhysicalDrive? Parse(ReadOnlySpan<byte> descriptor, string letter, bool isHardDisk)
    {
        string model = ReadText(descriptor, 16), serial = ReadText(descriptor, 24);
        string id = serial.Length > 0 ? serial : model;
        if (id.Length == 0) return null;
        return new(id, model.Length > 0 ? model : "Unknown model", letter,
            BinaryPrimitives.ReadInt32LittleEndian(descriptor[28..]) == NvmeBus, isHardDisk);
    }

    private static string ReadText(ReadOnlySpan<byte> descriptor, int field)
    {
        int start = BinaryPrimitives.ReadInt32LittleEndian(descriptor[field..]);
        if (start <= 0 || start >= descriptor.Length) return ""; // 0 = not reported
        ReadOnlySpan<byte> text = descriptor[start..];
        int end = text.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? text : text[..end]).Trim();
    }

    [SupportedOSPlatform("windows")]
    private static PhysicalDrive? Query(string root)
    {
        const uint readWriteShare = 3, openExisting = 3;
        string letter = root.TrimEnd('\\');
        if (letter.Length != 2) return null; // Network share

        // No access rights requested: enough for questions about the device, and possible without admin rights.
        using SafeFileHandle volume = CreateFile($@"\\.\{letter}", 0, readWriteShare, 0, openExisting, 0, 0);
        if (volume.IsInvalid) return null;

        var descriptor = new byte[1024];
        if (!TryQuery(volume, DeviceProperty, descriptor)) return null;
        var seekPenalty = new byte[12];
        bool isHardDisk = TryQuery(volume, SeekPenaltyProperty, seekPenalty) && seekPenalty[8] != 0;
        return Parse(descriptor, letter, isHardDisk);
    }

    private static bool TryQuery(SafeFileHandle volume, int property, byte[] answer)
    {
        const uint queryProperty = 0x2D1400;
        int[] question = [property, 0, 0]; // STORAGE_PROPERTY_QUERY
        return DeviceIoControl(volume, queryProperty, question, question.Length * sizeof(int), answer, answer.Length, out _, 0);
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(
        string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(
        SafeFileHandle device, uint code, int[] input, int inputSize, [Out] byte[] output, int outputSize, out int returned, nint overlapped);
}
