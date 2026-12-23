using System.Runtime.InteropServices;
using NAudio;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Replayflow.Core;
using Timer = System.Threading.Timer;

namespace Replayflow;

/// <summary>
/// Records the playback device (loopback) or a microphone into a track. Follows the Windows default, e.g. when
/// a headset is plugged in, unless a specific device is given. That one is never replaced by another:
/// while it is unplugged the track stays silent, and recording continues once it is back.
/// </summary>
internal sealed class WasapiSource : IDisposable
{
    private static readonly TimeSpan DeviceCheckInterval = TimeSpan.FromSeconds(2);

    private readonly Lock _gate = new();
    private readonly AudioTrack _track;
    private readonly DataFlow _flow;
    private readonly string? _fixedDeviceId;
    private readonly Timer _timer;
    private WasapiCapture? _capture;
    private string? _deviceId;
    private volatile bool _stopped;
    private bool _disposed;

    public WasapiSource(AudioSourceKind kind, AudioTrack track, string? fixedDeviceId = null)
    {
        _fixedDeviceId = fixedDeviceId;
        _track = track;
        _flow = kind == AudioSourceKind.System ? DataFlow.Render : DataFlow.Capture;
        _timer = new Timer(_ => FollowDevice(), null, TimeSpan.Zero, DeviceCheckInterval);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer.Dispose();
            StopCapture();
        }
    }

    private void FollowDevice()
    {
        if (!_gate.TryEnter()) return; // Previous check is still starting a slow device.
        try
        {
            if (_disposed) return;
            using var enumerator = new MMDeviceEnumerator();
            string? current = FindDeviceId(enumerator);
            if (current == _deviceId && !_stopped) return;

            StopCapture();
            if (current is not null) StartCapture(enumerator.GetDevice(current));
        }
        catch (Exception e) when (e is COMException or MmException or InvalidOperationException
                                      or UnauthorizedAccessException or ArgumentException)
        {
            // Device vanished, is held exclusively, or microphone access is blocked. Retried on the next tick;
            // until then the track simply contains silence.
            StopCapture();
        }
        finally
        {
            _gate.Exit();
        }
    }

    /// <returns>Null if there is currently nothing to record from.</returns>
    private string? FindDeviceId(MMDeviceEnumerator enumerator)
    {
        if (_fixedDeviceId is not null)
        {
            using MMDevice chosen = enumerator.GetDevice(_fixedDeviceId);
            return chosen.State == DeviceState.Active ? _fixedDeviceId : null;
        }

        if (!enumerator.HasDefaultAudioEndpoint(_flow, Role.Multimedia)) return null;
        using MMDevice device = enumerator.GetDefaultAudioEndpoint(_flow, Role.Multimedia);
        return device.ID;
    }

    private void StartCapture(MMDevice device)
    {
        WasapiCapture capture = _flow == DataFlow.Render ? new WasapiLoopbackCapture(device) : new WasapiCapture(device);
        // Windows converts from the device's own format (AUTOCONVERTPCM, set by NAudio in shared mode).
        capture.WaveFormat = new WaveFormat(AudioTrack.SampleRate, 16, 2);
        capture.DataAvailable += (_, e) => _track.Append(e.Buffer.AsSpan(0, e.BytesRecorded), MonoClock.Now);
        capture.RecordingStopped += (_, _) => _stopped = true;

        _capture = capture;
        _stopped = false;
        capture.StartRecording();
        _deviceId = device.ID;
    }

    private void StopCapture()
    {
        _capture?.Dispose(); // Waits for the capture thread, so two devices never write at once.
        _capture = null;
        _deviceId = null;
        _stopped = false;
    }
}
