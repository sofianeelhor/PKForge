namespace PKForge.Infrastructure;

/// <summary>The copies of the app's pictures in the cache folder, named "kind-version-picture.png".</summary>
public static class PictureCopies
{
    /// <summary>
    /// Deletes the copies of these kinds that are of another version than <paramref name="version"/>, those named
    /// before there were versions too. Every other file stays. False when one could not go: worth another try.
    /// </summary>
    public static bool Sweep(string folder, IReadOnlyList<string> kinds, string version)
    {
        var all = true;
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder).ToList())
            {
                var name = Path.GetFileName(path);
                if (!kinds.Any(kind => name.StartsWith($"{kind}-", StringComparison.Ordinal) && !name.StartsWith($"{kind}-{version}-", StringComparison.Ordinal))) continue;
                try { File.Delete(path); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { all = false; }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        return all;
    }
}
