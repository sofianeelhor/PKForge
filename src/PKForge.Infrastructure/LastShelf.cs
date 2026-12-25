using System.Text.Json;
using System.Text.Json.Serialization;
using PKForge.Domain;

namespace PKForge.Infrastructure;

/// <summary>A save a scan found, as detected (no name or color of the player's), and the link it was found under.</summary>
public sealed record ShelvedSave(string Root, DetectedSave Save);

/// <summary>
/// What the last scan found, kept as one JSON file, so a launch can show its shelf before it has read
/// the folders again. It is only a picture of that scan: one of another version or another install is
/// dropped, and nothing of a folder no longer linked comes back.
/// </summary>
public static class LastShelf
{
    private const int Version = 1;

    internal sealed record Page(int Version, long Install, List<ShelvedSave>? Saves);

    /// <param name="install">This install's own number; 0 when it can't be told, and then nothing is kept.</param>
    public static void Save(string path, long install, IReadOnlyList<ShelvedSave> saves)
    {
        ArgumentNullException.ThrowIfNull(saves);
        if (install == 0) return;
        try { AtomicFile.WriteText(path, JsonSerializer.Serialize(new Page(Version, install, [.. saves]), LastShelfJsonContext.Default.Page)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The next launch shows an older shelf until its scan is done, or none.
        }
    }

    /// <summary>The saves kept, whatever is linked now; none when the file can't be used.</summary>
    public static IReadOnlyList<ShelvedSave> Read(string path, long install)
    {
        if (install == 0) return [];
        try
        {
            if (!File.Exists(path) || JsonSerializer.Deserialize(File.ReadAllBytes(path), LastShelfJsonContext.Default.Page) is not { Version: Version, Saves: { } saves } page
                || page.Install != install) return [];
            return [.. saves.Where(kept => kept is { Save.DocumentId.Length: > 0, Save.FileName: not null, Save.GameLabel: not null })
                .DistinctBy(kept => kept.Save.DocumentId, StringComparer.Ordinal)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>Those found under a link that is still there.</summary>
    public static IReadOnlyList<ShelvedSave> StillLinked(IReadOnlyList<ShelvedSave> saves, IReadOnlyList<WatchedRoot> roots)
    {
        ArgumentNullException.ThrowIfNull(saves);
        ArgumentNullException.ThrowIfNull(roots);
        return [.. saves.Where(kept => IsLinked(kept, roots))];
    }

    /// <summary>Whether the folder or file a save was found under is still linked, for the same emulator.</summary>
    public static bool IsLinked(ShelvedSave kept, IReadOnlyList<WatchedRoot> roots)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(roots);
        return roots.Any(root => root.Kind == kept.Save.Emulator && root.TreeId == kept.Root);
    }
}

[JsonSerializable(typeof(LastShelf.Page))]
internal partial class LastShelfJsonContext : JsonSerializerContext;
