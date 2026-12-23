using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class ClipFilesTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("Ace on Mirage")]
    [InlineData("  Ace on Mirage. ")]
    public void Rename_KeepsFolderAndExtension(string name)
    {
        string clip = CreateClip("Clip 1");

        string renamed = ClipFiles.Rename(clip, name);

        Assert.Equal(_folder.File("Ace on Mirage.mp4"), renamed);
        Assert.True(File.Exists(renamed));
        Assert.False(File.Exists(clip));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" . ")]
    [InlineData("1/2")]
    [InlineData(@"..\Clip")]
    [InlineData("What?")]
    public void Rename_RejectsImpossibleNames(string name)
    {
        string clip = CreateClip("Clip 1");

        Assert.Throws<ClipException>(() => ClipFiles.Rename(clip, name));
        Assert.True(File.Exists(clip));
    }

    [Fact]
    public void Rename_NeverOverwritesAnotherClip()
    {
        string clip = CreateClip("Clip 1"), other = CreateClip("Clip 2");

        Assert.Throws<ClipException>(() => ClipFiles.Rename(clip, "Clip 2"));
        Assert.Equal("Clip 2", File.ReadAllText(other));
    }

    [Fact]
    public void Rename_ToTheSameName_DoesNothing()
    {
        string clip = CreateClip("Clip 1");

        Assert.Equal(clip, ClipFiles.Rename(clip, "Clip 1"));
        Assert.True(File.Exists(clip));
    }

    private string CreateClip(string name)
    {
        string path = _folder.File(name + ".mp4");
        File.WriteAllText(path, name);
        return path;
    }
}
