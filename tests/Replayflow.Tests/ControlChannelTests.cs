using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class ControlChannelTests
{
    private readonly string _pipe = $"Replayflow.Test.{Guid.NewGuid():N}";

    [Fact]
    public async Task Request_IsAnswered()
    {
        await using var server = new ControlServer(_pipe, request => Task.FromResult(new ControlResponse(
            ClipPath: $"{request.Command} {request.Seconds}",
            Status: new(RecorderState.Recording, "NVENC \"H.264\"\nline", 12.5, 30, null))));

        ControlResponse? response = await ControlChannel.SendAsync(_pipe, new(ControlCommand.SaveClip, Seconds: 300));

        Assert.Equal("SaveClip 300", response?.ClipPath);
        Assert.Equal(new(RecorderState.Recording, "NVENC \"H.264\"\nline", 12.5, 30, null), response?.Status);
    }

    [Fact]
    public async Task StatusIsAvailable_WhileAClipIsBeingSaved()
    {
        var saving = new TaskCompletionSource<ControlResponse>();
        await using var server = new ControlServer(_pipe,
            request => request.Command == ControlCommand.SaveClip ? saving.Task : Task.FromResult(new ControlResponse()));

        Task<ControlResponse?> save = ControlChannel.SendAsync(_pipe, new(ControlCommand.SaveClip));
        for (int i = 0; i < 5; i++)
            Assert.NotNull(await ControlChannel.SendAsync(_pipe, new(ControlCommand.GetStatus)));

        Assert.False(save.IsCompleted);
        saving.SetResult(new(ClipPath: "done"));
        Assert.Equal("done", (await save)?.ClipPath);
    }

    /// <summary>A game that keeps the CPU busy must not make a running recorder look like a missing one.</summary>
    [Fact]
    public async Task SlowServer_IsStillReached()
    {
        Task<ControlResponse?> request = ControlChannel.SendAsync(_pipe, new(ControlCommand.GetStatus));
        await Task.Delay(1000);
        await using var server = new ControlServer(_pipe, _ => Task.FromResult(new ControlResponse()));

        Assert.NotNull(await request);
    }

    [Fact]
    public async Task NoServer_YieldsNull()
    {
        Assert.Null(await ControlChannel.SendAsync(_pipe, new(ControlCommand.GetStatus)));
    }
}
