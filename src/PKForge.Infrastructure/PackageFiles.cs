namespace PKForge.Infrastructure;

/// <summary>
/// Files of the app's package that must stand on the device as files (a font, a sound): copied
/// out the first time they are asked for, then read from there at every launch.
/// </summary>
/// <param name="root">The cache folder. The system may empty it at any time: a file that is gone is copied again.</param>
/// <param name="install">Which install of the app the copies are from: another one may bring other files under the same names.</param>
/// <param name="stale">Files and folders of the cache folder that are of no use any more.</param>
public sealed class PackageFiles(string root, string install, params string[] stale)
{
    private const string Prefix = "package-";
    private readonly string _folder = Path.Combine(root, Prefix + install);
    private readonly object _gate = new();
    private readonly Dictionary<string, object> _names = new(StringComparer.Ordinal);

    /// <summary>The path of <paramref name="name"/>, copied from <paramref name="open"/> when it is not there yet.</summary>
    /// <param name="again">Copies it even when it is there: the copy could not be read.</param>
    public string Get(string name, Func<Stream> open, bool again = false)
    {
        var path = Path.Combine(_folder, name);
        if (!again && IsThere(path)) return path;
        // Two readers of one file wait for one copy; the others are not held up by it.
        object mine;
        lock (_gate)
        {
            if (!_names.TryGetValue(name, out mine!)) _names[name] = mine = new object();
            Prepare();
        }
        lock (mine)
        {
            if (!again && IsThere(path)) return path;
            var part = path + ".part";
            using (var asset = open())
            using (var copy = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                asset.CopyTo(copy);
                // Without it a power cut can leave the final name on an empty file.
                copy.Flush(flushToDisk: true);
            }
            File.Move(part, path, overwrite: true);
            return path;
        }
    }

    private static bool IsThere(string path) => new FileInfo(path) is { Exists: true, Length: > 0 };

    private void Prepare()
    {
        if (Directory.Exists(_folder)) return;
        Directory.CreateDirectory(_folder);
        try
        {
            foreach (var other in Directory.GetDirectories(root, Prefix + "*").Concat(stale.Select(name => Path.Combine(root, name))))
            {
                if (other == _folder) continue;
                if (Directory.Exists(other)) Directory.Delete(other, recursive: true);
                else if (File.Exists(other)) File.Delete(other);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* only room lost */ }
    }
}
