using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class UpdaterTests : IDisposable
{
    private static readonly Version Current = new(2, 6, 0);

    /// <summary>Stands in for the program in a package. Has the version of this build.</summary>
    private static readonly string Program = typeof(Updater).Assembly.Location;
    private static readonly Version Packed = new(typeof(Updater).Assembly.GetName().Version!.ToString(3));

    private readonly TempFolder _folder = new();
    private readonly HttpListener _server = new();
    private readonly Dictionary<string, byte[]> _pages = [];
    private readonly string _address;

    public UpdaterTests()
    {
        _address = $"http://localhost:{FindFreePort()}/";
        _server.Prefixes.Add(_address);
        _server.Start();
        _ = Task.Run(AnswerAsync);
    }

    private string Source => _address + "me/app";

    public void Dispose()
    {
        _server.Close();
        _folder.Dispose();
    }

    [Theory]
    [InlineData("https://github.com/xypep/ReplayFlow", "https://api.github.com/repos/xypep/ReplayFlow/releases/latest")]
    [InlineData(" https://github.com/xypep/ReplayFlow.git/ ", "https://api.github.com/repos/xypep/ReplayFlow/releases/latest")]
    [InlineData("https://forge.example/me/app", "https://forge.example/api/v1/repos/me/app/releases/latest")]
    [InlineData("http://192.168.1.5:3000/git/me/app", "http://192.168.1.5:3000/git/api/v1/repos/me/app/releases/latest")]
    public void ApiAddress_FitsTheServer(string source, string expected) =>
        Assert.Equal(expected, Updater.ApiAddress(Updater.ParseSource(source)).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("github.com/me/app")]
    [InlineData("https://github.com/me")]
    [InlineData("file:///c:/me/app")]
    public void Source_MustBeARepository(string source) =>
        Assert.Throws<UpdateException>(() => Updater.ParseSource(source));

    [Fact]
    public async Task NewerRelease_IsFoundDownloadedAndUnpacked()
    {
        Publish($"v{Packed}", CreateZip(("Replayflow.exe", "new"), ("sub/file.txt", "text")));
        using var updater = new Updater(Source);

        UpdateInfo update = (await updater.FindAsync(new Version(1, 0, 0)))!;
        await updater.DownloadAsync(update, _folder.File("update"));

        Assert.Equal((Packed, "What is new"), (update.Version, update.Notes));
        Assert.Equal("new", File.ReadAllText(_folder.File("update/Replayflow.exe")));
        Assert.Equal("text", File.ReadAllText(_folder.File("update/sub/file.txt")));
        Assert.False(File.Exists(_folder.File("update.zip")));
    }

    [Theory]
    [InlineData("v2.6.0")]
    [InlineData("v2.5.9")]
    public async Task SameOrOlderRelease_IsNoUpdate(string tag)
    {
        Publish(tag, []);
        using var updater = new Updater(Source);

        Assert.Null(await updater.FindAsync(Current));
    }

    [Fact]
    public async Task TenthRelease_IsNewerThanTheNinth()
    {
        Publish("v2.10.0", []);
        using var updater = new Updater(Source);

        Assert.Equal(new Version(2, 10, 0), (await updater.FindAsync(new Version(2, 9, 0)))?.Version);
    }

    [Fact]
    public async Task TagThatDoesNotMatchTheProgram_IsRejected()
    {
        Publish("v99.0.0", CreateZip());
        using var updater = new Updater(Source);
        UpdateInfo update = (await updater.FindAsync(Current))!;

        var error = await Assert.ThrowsAsync<UpdateException>(() => updater.DownloadAsync(update, _folder.File("update")));

        Assert.Contains($"called 99.0.0, but contains version {Packed}", error.Message);
    }

    [Fact]
    public async Task DamagedDownload_IsRejected()
    {
        Publish("v3.0.0", CreateZip(("Replayflow.exe", "new")));
        _pages["/me/app/releases/download/v3.0.0/Replayflow.zip"][^1] ^= 1;
        using var updater = new Updater(Source);
        UpdateInfo update = (await updater.FindAsync(Current))!;

        var error = await Assert.ThrowsAsync<UpdateException>(() => updater.DownloadAsync(update, _folder.File("update")));

        Assert.Contains("damaged", error.Message);
        Assert.Empty(Directory.GetFiles(_folder.File("update")));
    }

    [Fact]
    public async Task ServerThatIsOff_IsAReadableMessage()
    {
        _server.Stop();
        using var updater = new Updater(Source);

        var error = await Assert.ThrowsAsync<UpdateException>(() => updater.FindAsync(Current));

        Assert.StartsWith("localhost cannot be reached.", error.Message);
    }

    [Fact]
    public async Task NoRelease_AndForeignAnswers_AreReadableMessages()
    {
        using var updater = new Updater(Source);
        Assert.Contains("has no release", (await Assert.ThrowsAsync<UpdateException>(() => updater.FindAsync(Current))).Message);

        _pages["/api/v1/repos/me/app/releases/latest"] = "<html>Router login</html>"u8.ToArray();
        Assert.Contains("did not answer like", (await Assert.ThrowsAsync<UpdateException>(() => updater.FindAsync(Current))).Message);
    }

    [Fact]
    public void Install_ReplacesFiles_AndKeepsTheRest()
    {
        Write("update/Replayflow.exe", "new");
        Write("update/sub/added.dll", "new");
        Write("dist/Replayflow.exe", "old");
        Write("dist/ffmpeg.exe", "ffmpeg");

        Updater.Install(_folder.File("update"), _folder.File("dist"));

        Assert.Equal("new", File.ReadAllText(_folder.File("dist/Replayflow.exe")));
        Assert.Equal("new", File.ReadAllText(_folder.File("dist/sub/added.dll")));
        Assert.Equal("ffmpeg", File.ReadAllText(_folder.File("dist/ffmpeg.exe")));
        Assert.Equal(3, Directory.GetFiles(_folder.File("dist"), "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void FailedInstall_RestoresEverything()
    {
        foreach (string name in (string[])["a", "b", "c", "added"]) Write($"update/{name}", "new");
        foreach (string name in (string[])["a", "c"]) Write($"dist/{name}", "old");
        Directory.CreateDirectory(_folder.File("dist/b")); // Cannot be replaced by a file.

        for (int attempt = 0; attempt < 2; attempt++)
            Assert.ThrowsAny<IOException>(() => Updater.Install(_folder.File("update"), _folder.File("dist")));

        Assert.Equal(["a", "c"], Directory.GetFiles(_folder.File("dist")).Select(Path.GetFileName).Order());
        Assert.All(Directory.GetFiles(_folder.File("dist")), f => Assert.Equal("old", File.ReadAllText(f)));
    }

    private void Publish(string tag, byte[] zip)
    {
        _pages["/api/v1/repos/me/app/releases/latest"] = Encoding.UTF8.GetBytes($$"""
            {"tag_name":"{{tag}}","body":"What is new\n","assets":[{"name":"other.txt","size":1},{"name":"Replayflow.zip","size":{{zip.Length}}}]}
            """);
        _pages[$"/me/app/releases/download/{tag}/Replayflow.zip"] = zip;
        _pages[$"/me/app/releases/download/{tag}/Replayflow.zip.sha256"] =
            Encoding.ASCII.GetBytes($"{Convert.ToHexStringLower(SHA256.HashData(zip))}  Replayflow.zip\r\n");
    }

    private void Write(string name, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_folder.File(name))!);
        File.WriteAllText(_folder.File(name), text);
    }

    private static byte[] CreateZip(params (string Name, string Text)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(Program, "Replayflow.dll");
            foreach ((string name, string text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }
        return stream.ToArray();
    }

    private async Task AnswerAsync()
    {
        try
        {
            while (true)
            {
                HttpListenerContext context = await _server.GetContextAsync();
                bool exists = _pages.TryGetValue(context.Request.Url!.AbsolutePath, out byte[]? page);
                context.Response.StatusCode = exists ? 200 : 404;
                context.Response.Close(page ?? [], willBlock: true);
            }
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            // Stopped by the test.
        }
    }

    private static int FindFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
