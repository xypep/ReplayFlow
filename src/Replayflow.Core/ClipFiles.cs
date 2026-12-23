namespace Replayflow.Core;

internal static class ClipFiles
{
    // Moving the index to the front rewrites the whole file, which only pays off for clips one would upload.
    public static readonly TimeSpan FastStartLimit = TimeSpan.FromMinutes(5);

    public static string UniquePath(string folder, string name)
    {
        string path = Path.Combine(folder, name + ".mp4");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} ({i}).mp4");
        return path;
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Only temporary files are deleted this way, a leftover is not worth an error.
        }
    }
}
