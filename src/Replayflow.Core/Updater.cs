using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Replayflow.Core;

/// <summary>An expected problem; the message is meant for the user.</summary>
public sealed class UpdateException(string message) : Exception(message);

/// <param name="Version">Newer than the running one.</param>
/// <param name="Download">Address of the package. That of its checksum is the same plus ".sha256".</param>
public sealed record UpdateInfo(Version Version, string Notes, Uri Download, long Size);

/// <summary>
/// Looks for releases on GitHub or a Forgejo server and fetches them. Nothing in here runs on its own: without
/// a call there is no connection.
/// </summary>
/// <param name="source">Address of the repository as shown in the browser.</param>
public sealed class Updater(string source) : IDisposable
{
    public const string PackageName = "Replayflow.zip";
    private const string ChecksumExtension = ".sha256";

    /// <summary>A server that is switched off often does not answer at all.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly HttpClient _http = new()
    {
        Timeout = Patience, // Up to the first byte of a download, not for all of it.
        DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue("Replayflow", null) } }, // GitHub requires a name.
    };

    public void Dispose() => _http.Dispose();

    /// <returns>Null if there is nothing newer.</returns>
    public async Task<UpdateInfo?> FindAsync(Version current)
    {
        Uri repository = ParseSource(source);
        using HttpResponseMessage response = await GetAsync(ApiAddress(repository), HttpCompletionOption.ResponseContentRead);
        try
        {
            using JsonDocument release = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            string tag = release.RootElement.GetProperty("tag_name").GetString()!;
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out Version? version) || version.Build < 0)
                throw new UpdateException($"The newest release is called \"{tag}\", which is not a version such as v1.2.3.");
            if (version <= current) return null;

            JsonElement package = release.RootElement.GetProperty("assets").EnumerateArray()
                .FirstOrDefault(a => a.GetProperty("name").GetString() == PackageName);
            if (package.ValueKind == JsonValueKind.Undefined)
                throw new UpdateException($"Release {tag} does not contain a file called {PackageName}.");

            // Same on GitHub and Forgejo. The address in the answer depends on how the server is configured.
            var download = new Uri($"{repository}/releases/download/{Uri.EscapeDataString(tag)}/{PackageName}");
            return new(version, release.RootElement.GetProperty("body").GetString()?.Trim() ?? "", download,
                package.GetProperty("size").GetInt64());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new UpdateException($"{repository.Host} did not answer like GitHub or Forgejo. Check the address.");
        }
    }

    /// <summary>Downloads, verifies and unpacks an update.</summary>
    /// <param name="folder">Emptied first.</param>
    /// <param name="progress">Receives values from 0 to 1.</param>
    public async Task DownloadAsync(UpdateInfo update, string folder, IProgress<double>? progress = null)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);

        string zip = folder + ".zip";
        try
        {
            await DownloadFileAsync(update, zip, progress);

            using HttpResponseMessage checksum =
                await GetAsync(new Uri(update.Download + ChecksumExtension), HttpCompletionOption.ResponseContentRead);
            string expected = (await checksum.Content.ReadAsStringAsync()).Split(' ', '\r', '\n')[0];
            await using (FileStream file = File.OpenRead(zip))
            {
                string actual = Convert.ToHexString(await SHA256.HashDataAsync(file));
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new UpdateException("The download is damaged. Please try again.");
            }
            await ZipFile.ExtractToDirectoryAsync(zip, folder);
            CheckVersion(update.Version, folder);
        }
        catch (InvalidDataException)
        {
            throw new UpdateException($"{PackageName} is not a readable ZIP file.");
        }
        finally
        {
            ClipFiles.TryDelete(zip);
        }
    }

    /// <summary>Puts the files of an update over the installed ones, or leaves everything as it was.</summary>
    public static void Install(string update, string target)
    {
        string[] files = [.. Directory.EnumerateFiles(update, "*", SearchOption.AllDirectories)
            .Select(f => Path.Combine(target, Path.GetRelativePath(update, f)))];
        var replaced = new Stack<string>();
        try
        {
            // Everything that takes time or space happens first. After that there are only renames.
            foreach (string file in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.Copy(Path.Combine(update, Path.GetRelativePath(target, file)), file + ".new", overwrite: true);
                File.Delete(file + ".old");
            }
            foreach (string file in files)
            {
                if (File.Exists(file)) File.Move(file, file + ".old");
                replaced.Push(file);
                File.Move(file + ".new", file);
            }
        }
        catch
        {
            foreach (string file in replaced)
            {
                if (File.Exists(file + ".old")) File.Move(file + ".old", file, overwrite: true);
                else ClipFiles.TryDelete(file); // Did not exist before.
            }
            throw;
        }
        finally
        {
            foreach (string file in files)
            {
                ClipFiles.TryDelete(file + ".new");
                ClipFiles.TryDelete(file + ".old");
            }
        }
    }

    /// <summary>With a wrong tag the app would offer the same update again and again.</summary>
    private static void CheckVersion(Version expected, string folder)
    {
        Version? actual;
        try
        {
            actual = AssemblyName.GetAssemblyName(Path.Combine(folder, "Replayflow.dll")).Version;
        }
        catch (Exception e) when (e is IOException or BadImageFormatException)
        {
            throw new UpdateException($"{PackageName} does not contain Replayflow.");
        }
        if (actual?.ToString(3) != expected.ToString(3))
            throw new UpdateException($"The release is called {expected}, but contains version {actual?.ToString(3)}. Nothing has been changed.");
    }

    internal static Uri ApiAddress(Uri repository)
    {
        if (repository.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            return new Uri($"https://api.github.com/repos{repository.AbsolutePath}/releases/latest");

        // A Forgejo server may live in a subfolder, so only the last two parts are owner and repository.
        string[] parts = repository.AbsolutePath.Trim('/').Split('/');
        string folder = string.Concat(parts[..^2].Select(p => "/" + p));
        return new Uri($"{repository.GetLeftPart(UriPartial.Authority)}{folder}/api/v1/repos/{parts[^2]}/{parts[^1]}/releases/latest");
    }

    /// <returns>The address without trailing slash or ".git", as it is also used for cloning.</returns>
    internal static Uri ParseSource(string source)
    {
        string address = source.Trim().TrimEnd('/');
        if (address.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) address = address[..^4];
        if (Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && uri.Scheme is "https" or "http" &&
            uri.Query.Length == 0 && uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries).Length >= 2) return uri;
        throw new UpdateException("The source must look like https://server/owner/repository.");
    }

    private async Task DownloadFileAsync(UpdateInfo update, string path, IProgress<double>? progress)
    {
        using HttpResponseMessage response = await GetAsync(update.Download, HttpCompletionOption.ResponseHeadersRead);
        using var stalled = new CancellationTokenSource();
        try
        {
            await using Stream input = await response.Content.ReadAsStreamAsync();
            await using FileStream output = File.Create(path);
            var buffer = new byte[128 * 1024];
            while (true)
            {
                stalled.CancelAfter(Patience); // Starts again with every piece.
                int read = await input.ReadAsync(buffer, stalled.Token);
                if (read == 0) break;
                await output.WriteAsync(buffer.AsMemory(0, read));
                progress?.Report(Math.Min(1, (double)output.Length / Math.Max(1, update.Size)));
            }
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or HttpIOException)
        {
            throw new UpdateException($"The connection to {update.Download.Host} was lost. Nothing has been changed, please try again.");
        }
    }

    private async Task<HttpResponseMessage> GetAsync(Uri address, HttpCompletionOption completion)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(address, completion);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            string reason = e is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError }
                ? "Its certificate is not trusted by Windows."
                : "The server may be switched off, or this PC is offline. Try again later.";
            throw new UpdateException($"{address.Host} cannot be reached. {reason}");
        }
        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            throw new UpdateException(response.StatusCode == HttpStatusCode.NotFound
                ? $"{address.Host} has no release for this. Either there is none yet, or the repository is private."
                : $"{address.Host} answered with error {(int)response.StatusCode}. Try again later.");
        }
    }
}
