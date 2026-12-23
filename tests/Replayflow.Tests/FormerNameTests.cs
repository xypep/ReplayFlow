using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class FormerNameTests : IDisposable
{
    private readonly TempFolder _folder = new();

    private string OldData => _folder.File("old-data");
    private string NewData => _folder.File("new-data");
    private string OldClips => _folder.File("old-clips");
    private string OldBuffer => _folder.File("old-buffer");
    private string NewSettings => Path.Combine(NewData, "settings.json");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void SettingsAndStats_AreTakenOver()
    {
        new AppSettings { Fps = 144, ClipFolder = OldClips, BufferFolder = OldBuffer }.Save(Path.Combine(OldData, "settings.json"));
        File.WriteAllText(Path.Combine(OldData, "stats.json"), "[]");

        TakeOver();

        AppSettings settings = AppSettings.Load(NewSettings);
        Assert.Equal(144, settings.Fps);
        Assert.Equal(OldClips, settings.ClipFolder);
        Assert.Equal(new AppSettings().BufferFolder, settings.BufferFolder);
        Assert.True(File.Exists(Path.Combine(NewData, "stats.json")));
        Assert.False(Directory.Exists(OldData));
    }

    [Fact]
    public void WithoutSettings_ExistingClipsStayVisible()
    {
        Directory.CreateDirectory(OldClips);

        TakeOver();

        Assert.Equal(OldClips, AppSettings.Load(NewSettings).ClipFolder);
    }

    [Fact]
    public void LeftoverBuffer_IsDeleted_ButNothingElse()
    {
        string custom = _folder.File("custom");
        string buffer = Path.Combine(custom, "ReplayClipBuffer");
        Directory.CreateDirectory(buffer);
        File.WriteAllText(Path.Combine(buffer, "v0001_000001.ts"), "x");
        File.WriteAllText(Path.Combine(buffer, "a_System_000000.pcm"), "x");
        File.WriteAllText(Path.Combine(buffer, "holiday.mp4"), "x");
        new AppSettings { BufferFolder = custom }.Save(Path.Combine(OldData, "settings.json"));

        TakeOver();

        Assert.Equal(["holiday.mp4"], Directory.GetFiles(buffer).Select(Path.GetFileName));
        Assert.Equal(custom, AppSettings.Load(NewSettings).BufferFolder);
    }

    [Fact]
    public void ExistingData_IsNeverOverwritten()
    {
        new AppSettings { Fps = 144 }.Save(Path.Combine(OldData, "settings.json"));
        new AppSettings { Fps = 30 }.Save(NewSettings);

        TakeOver();

        Assert.Equal(30, AppSettings.Load(NewSettings).Fps);
        Assert.True(Directory.Exists(OldData));
    }

    [Fact]
    public void NewInstallation_IsLeftAlone()
    {
        TakeOver();

        Assert.False(Directory.Exists(NewData));
    }

    private void TakeOver() => FormerName.TakeOver(OldData, NewData, OldClips, OldBuffer);
}
