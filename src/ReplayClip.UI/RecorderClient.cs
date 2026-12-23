using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using ReplayClip.Core;

namespace ReplayClip.UI;

/// <summary>The window's view of the recorder process. Use on the UI thread only.</summary>
public sealed class RecorderClient
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    private bool _isPolling;

    public RecorderClient() => _timer.Tick += async (_, _) => await PollAsync();

    public event Action? Changed;

    /// <summary>Null while the recorder is not running.</summary>
    public RecorderSnapshot? Status { get; private set; }

    public static string RecorderPath => Path.Combine(AppContext.BaseDirectory, "ReplayClip.exe");

    public async Task StartPollingAsync()
    {
        await PollAsync();
        _timer.Start();
    }

    /// <summary>No need to ask while nobody is looking.</summary>
    public void SetPolling(bool isEnabled) => _timer.IsEnabled = isEnabled;

    /// <returns>Null if the recorder is not running.</returns>
    public async Task<ControlResponse?> SendAsync(ControlRequest request)
    {
        ControlResponse? response = await ControlChannel.SendAsync(ControlChannel.RecorderPipe, request);
        Status = response?.Status;
        Changed?.Invoke();
        return response;
    }

    private async Task PollAsync()
    {
        if (_isPolling) return; // A slow answer must not pile up requests.
        _isPolling = true;
        await SendAsync(new(ControlCommand.GetStatus));
        _isPolling = false;
    }

    public static void StartRecorder() => Process.Start(RecorderPath, "--background").Dispose();
}
