using ReplayClip.Core;

namespace ReplayClip.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void SaveAndLoad_RoundTrips()
    {
        using var folder = new TempFolder();
        string path = folder.File("sub/settings.json");
        var settings = new AppSettings { Fps = 144, SeparateAudioTracks = false, Hotkeys = [new(120, 15)] };

        settings.Save(path);
        AppSettings loaded = AppSettings.Load(path);

        Assert.Equal(144, loaded.Fps);
        Assert.False(loaded.SeparateAudioTracks);
        Assert.Equal(settings.Hotkeys, loaded.Hotkeys);
        Assert.False(settings.RequiresNewBuffer(loaded));
    }

    [Fact]
    public void RequiresNewBuffer_OnlyForChangesThatAffectTheRecording()
    {
        var settings = new AppSettings();

        Assert.True(settings.RequiresNewBuffer(settings with { MaxHeight = 1080 }));
        Assert.False(settings.RequiresNewBuffer(settings with { MicrophoneId = "other" }));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{ "Fps": 99999, "ClipFolder": "", "Hotkeys": null }""")]
    public void Load_BrokenFile_YieldsUsableSettings(string content)
    {
        using var folder = new TempFolder();
        string path = folder.File("settings.json");
        File.WriteAllText(path, content);

        AppSettings loaded = AppSettings.Load(path);

        Assert.InRange(loaded.Fps, 15, 240);
        Assert.NotEmpty(loaded.ClipFolder);
        Assert.NotNull(loaded.Hotkeys);
    }
}
