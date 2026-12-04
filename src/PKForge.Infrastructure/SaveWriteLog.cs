using System.Text.Json;

namespace PKForge.Infrastructure;

/// <summary>
/// The save files PKForge has written on this device, by document id: <see cref="SafeSaveWriter"/>,
/// the only way PKForge writes a save, adds a file before it writes it. Kept in one small JSON file
/// that only grows. The achievements read it so that money PKForge may have edited is never taken
/// as the game's own. Device-bound: document ids are this device's.
/// </summary>
public sealed class SaveWriteLog(string path)
{
    private readonly Lock _gate = new();
    private HashSet<string>? _written;

    public string FilePath => path;

    /// <summary>Whether PKForge has written <paramref name="documentId"/> on this device (since this log exists).</summary>
    public bool HasWritten(string documentId)
    {
        if (string.IsNullOrWhiteSpace(documentId)) return false;
        lock (_gate)
        {
            var written = Load();
            return written.Contains(documentId) || written.Contains(Everything);
        }
    }

    /// <summary>Kept in place of the ids when the log was found damaged: nothing is known clean any more,
    /// every file counts as written, and it stays so.</summary>
    private const string Everything = "*";

    /// <summary>Records a write of <paramref name="documentId"/>. A file that cannot be written is
    /// tried again on the next write; the id stays known while the app runs.</summary>
    public void Record(string documentId)
    {
        if (string.IsNullOrWhiteSpace(documentId)) return;
        lock (_gate)
        {
            var written = Load();
            if (!written.Add(documentId)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temporary = path + ".tmp";
                File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(written.Order(StringComparer.Ordinal).ToList()));
                File.Move(temporary, path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private HashSet<string> Load()
    {
        if (_written is not null) return _written;
        try
        {
            _written = File.Exists(path)
                ? new HashSet<string>(JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(path)) ?? [], StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _written = new HashSet<string>(StringComparer.Ordinal) { Everything };
        }
        return _written;
    }
}
