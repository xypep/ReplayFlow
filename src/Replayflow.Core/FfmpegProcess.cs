using System.Diagnostics;

namespace Replayflow.Core;

/// <summary>Starts FFmpeg without a window and collects its last log lines for error messages.</summary>
public sealed class FfmpegProcess : IDisposable
{
    private const int MaxLogLines = 12;

    private readonly Process _process;
    private readonly Queue<string> _log = new();

    /// <param name="onStarted">Lets the host tie the process to its own lifetime.</param>
    /// <param name="onLogLine">Called on a worker thread for every stderr line.</param>
    public FfmpegProcess(string ffmpegPath, IEnumerable<string> arguments,
        Action<Process>? onStarted = null, Action<string>? onLogLine = null)
    {
        _process = new Process
        {
            StartInfo = new ProcessStartInfo(ffmpegPath, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };
        _process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            lock (_log)
            {
                _log.Enqueue(e.Data);
                if (_log.Count > MaxLogLines) _log.Dequeue();
            }
            onLogLine?.Invoke(e.Data);
        };
        _process.Start();
        _process.BeginErrorReadLine();
        onStarted?.Invoke(_process);
    }

    public StreamReader Output => _process.StandardOutput;
    public Stream Input => _process.StandardInput.BaseStream;

    public string Log
    {
        get { lock (_log) return string.Join(Environment.NewLine, _log); }
    }

    public void LowerPriority()
    {
        try
        {
            _process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already exited, or not permitted. Purely an optimisation.
        }
    }

    /// <summary>Waits for the exit and returns the exit code. Kills the process on cancellation.</summary>
    public async Task<int> WaitAsync(CancellationToken cancellation)
    {
        try
        {
            await _process.WaitForExitAsync(cancellation);
        }
        catch (OperationCanceledException)
        {
            Kill();
            throw;
        }
        return _process.ExitCode;
    }

    /// <summary>Asks FFmpeg to finish cleanly, so the segment in progress is not lost.</summary>
    public void RequestStop()
    {
        try
        {
            _process.StandardInput.Write('q');
            _process.StandardInput.Flush();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // Already gone.
        }
    }

    public void Kill()
    {
        try
        {
            _process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already exited.
        }
    }

    public void Dispose()
    {
        if (!HasExited) Kill();
        _process.Dispose();
    }

    private bool HasExited
    {
        get
        {
            try { return _process.HasExited; }
            catch (InvalidOperationException) { return true; }
        }
    }
}
