using System.IO.Pipes;
using System.Text.Json;

namespace Replayflow.Core;

/// <summary>Sent as numbers, also between two versions during an update. So only ever add new ones at the end.</summary>
public enum ControlCommand
{
    // Handled by the recorder
    GetStatus,
    SaveClip,
    SetPaused,
    ReloadSettings,
    SuspendHotkeys,
    ResumeHotkeys,
    GetStats,
    ReportTrim,

    // Handled by the window
    Show,
    Close,

    /// <summary>Handled by the recorder. The buffer is lost.</summary>
    Exit,
}

/// <param name="Seconds">Clip length for <see cref="ControlCommand.SaveClip"/>.</param>
/// <param name="Paused">New state for <see cref="ControlCommand.SetPaused"/>.</param>
/// <param name="ClipPath">Clip to edit for <see cref="ControlCommand.Show"/>.</param>
/// <param name="WrittenBytes">Size of the new clip for <see cref="ControlCommand.ReportTrim"/>.</param>
/// <param name="FreedBytes">By how much the original got smaller for <see cref="ControlCommand.ReportTrim"/>.</param>
public sealed record ControlRequest(
    ControlCommand Command, int Seconds = 0, bool Paused = false, string? ClipPath = null,
    long WrittenBytes = 0, long FreedBytes = 0);

/// <param name="Error">Null on success.</param>
/// <param name="ClipPath">The saved clip.</param>
/// <param name="Stats">Only in answers to <see cref="ControlCommand.GetStats"/>.</param>
public sealed record ControlResponse(
    string? Error = null, string? ClipPath = null, RecorderSnapshot? Status = null, IReadOnlyList<DayStats>? Stats = null);

/// <param name="Detail">Encoder while recording, error text after a failure.</param>
/// <param name="HotkeyProblem">Hotkeys that belong to another app, if any.</param>
public sealed record RecorderSnapshot(
    RecorderState State, string Detail, double BufferedSeconds, int BufferMinutes, string? HotkeyProblem);

/// <summary>
/// Connects the recorder in the tray with the window, which is a separate process. One request and one
/// response per connection, as a line of JSON each. Named pipes stay on this PC and need no open port.
/// </summary>
public static class ControlChannel
{
    // Pipe names are shared by all users of the PC.
    public static string RecorderPipe { get; } = $"Replayflow.Recorder.{Environment.UserName}";
    public static string WindowPipe { get; } = $"Replayflow.Window.{Environment.UserName}";

    // Long enough for a recorder that gets little CPU time next to a game.
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    /// <param name="timeout">How long to look for the other side. The answer itself may take any time.</param>
    /// <returns>Null if nobody is listening.</returns>
    public static async Task<ControlResponse?> SendAsync(
        string pipeName, ControlRequest request, TimeSpan? timeout = null, CancellationToken cancellation = default)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(
                ".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeout ?? DefaultTimeout, cancellation);
            await WriteAsync(pipe, request, cancellation);
            return await ReadAsync<ControlResponse>(pipe, cancellation);
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static async Task WriteAsync<T>(PipeStream pipe, T message, CancellationToken cancellation)
    {
        byte[] line = [.. JsonSerializer.SerializeToUtf8Bytes(message), (byte)'\n'];
        await pipe.WriteAsync(line, cancellation);
        await pipe.FlushAsync(cancellation);
    }

    internal static async Task<T?> ReadAsync<T>(PipeStream pipe, CancellationToken cancellation)
    {
        using var reader = new StreamReader(pipe, leaveOpen: true);
        string? line = await reader.ReadLineAsync(cancellation);
        return line is null ? default : JsonSerializer.Deserialize<T>(line);
    }
}

/// <summary>Answers requests until disposed. Waiting for one costs no CPU time.</summary>
public sealed class ControlServer : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly string _pipeName;
    private readonly Func<ControlRequest, Task<ControlResponse>> _handler;
    private readonly Task _loop;

    /// <param name="handler">Called on a worker thread; several requests may run at the same time.</param>
    public ControlServer(string pipeName, Func<ControlRequest, Task<ControlResponse>> handler)
    {
        _pipeName = pipeName;
        _handler = handler;
        _loop = Task.Run(AcceptAsync);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _loop;
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                _ = AnswerAsync(pipe); // Saving takes a while, status requests must get through meanwhile.
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                pipe?.Dispose();
                await Task.Delay(500, _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream pipe)
    {
        await using (pipe)
        {
            try
            {
                if (await ControlChannel.ReadAsync<ControlRequest>(pipe, CancellationToken.None) is not { } request) return;
                await ControlChannel.WriteAsync(pipe, await _handler(request), CancellationToken.None);
            }
            catch (Exception e) when (e is IOException or JsonException or ObjectDisposedException)
            {
                // The other side went away or sent nonsense. Nobody is left to report it to.
            }
        }
    }
}
