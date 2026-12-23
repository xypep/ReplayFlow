using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace ReplayClip.UI;

internal static class Microphones
{
    /// <summary>Connected recording devices, sorted by name.</summary>
    public static IReadOnlyList<(string Id, string Name)> List()
    {
        var result = new List<(string Id, string Name)>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (device) result.Add((device.ID, device.FriendlyName));
            }
        }
        catch (COMException)
        {
            // Audio service not running. The dialog still offers the Windows default.
        }
        return [.. result.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
}
