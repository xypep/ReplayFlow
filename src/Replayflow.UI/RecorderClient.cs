using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Replayflow.Core;

namespace Replayflow.UI;

/// <summary>The window's view of the recorder process. Use on the UI thread only.</summary>
public sealed class RecorderClient
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    private bool _isPolling;

    public RecorderClient() => _timer.Tick += async (_, _) => await PollAsync();

    public event Action? Changed;

    /// <summary>Null while the recorder is not running.</summary>
    public RecorderSnapshot? Status { get; private set; }

    public static string RecorderPath => Path.Combine(AppContext.BaseDirectory, "Replayflow.exe");

    /// <summary>False for programs taken from somewhere else than the finished build.</summary>
    public static bool IsComplete =>
        File.Exists(RecorderPath) && File.Exists(Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"));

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

    public async Task<IReadOnlyList<DayStats>> GetStatsAsync() =>
        (Status is null ? null : (await SendAsync(new(ControlCommand.GetStats)))?.Stats)
        ?? UsageStats.Load(UsageStats.DefaultPath).Days;

    /// <summary>The recorder owns the file with the statistics. Only without it, the window writes there itself.</summary>
    public async Task ReportTrimAsync(string clipFolder, long writtenBytes, long freedBytes)
    {
        var request = new ControlRequest(ControlCommand.ReportTrim, WrittenBytes: writtenBytes, FreedBytes: freedBytes);
        if (await SendAsync(request) is not null) return;

        UsageStats stats = UsageStats.Load(UsageStats.DefaultPath);
        stats.AddTrim(PhysicalDrive.IdOf(clipFolder), writtenBytes, freedBytes);
        stats.Save();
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
