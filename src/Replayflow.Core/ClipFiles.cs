namespace Replayflow.Core;

public static class ClipFiles
{
    private const string ForbiddenCharacters = "<>:\"/\\|?*";

    // Moving the index to the front rewrites the whole file, which only pays off for clips one would upload.
    internal static readonly TimeSpan FastStartLimit = TimeSpan.FromMinutes(5);

    /// <param name="name">New name without extension.</param>
    /// <returns>The new path.</returns>
    /// <exception cref="ClipException">The name is not possible or already taken.</exception>
    public static string Rename(string clip, string name)
    {
        name = name.Trim().TrimEnd('.', ' '); // Windows silently drops these at the end.
        if (name.Length == 0) throw new ClipException("The name is empty.");
        if (name.Any(c => char.IsControl(c) || ForbiddenCharacters.Contains(c)))
            throw new ClipException($"These characters are not allowed: {string.Join(' ', ForbiddenCharacters.ToArray())}");

        string target = Path.Combine(Path.GetDirectoryName(clip)!, name + Path.GetExtension(clip));
        bool isSameFile = string.Equals(clip, target, StringComparison.OrdinalIgnoreCase); // Only upper and lower case changes.
        if (!isSameFile && File.Exists(target)) throw new ClipException($"\"{name}\" already exists.");
        File.Move(clip, target);
        return target;
    }

    internal static string UniquePath(string folder, string name)
    {
        string path = Path.Combine(folder, name + ".mp4");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} ({i}).mp4");
        return path;
    }

    internal static void TryDelete(string path)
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
