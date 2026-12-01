using System.Text.Json;

namespace PKForge.Infrastructure;

/// <summary>
/// Which ROM belongs to a save: found beside it by the scanner, or picked by the player.
/// <see cref="Declined"/> records "no ROM for this save" (don't ask, don't link one found beside
/// it) until the player picks one from the save's menu. <see cref="RomName"/> is the ROM file's
/// name, to show which one is linked.
/// </summary>
public sealed record RomLink(string SaveDocumentId, string? RomDocumentId, bool Declined = false, string? RomName = null);

/// <summary>
/// <see cref="RomLink"/>s as one small JSON file, written atomically. Kept apart from the save
/// identities on purpose: a link is not a customisation, so "reset to detected" leaves it alone
/// and setting it raises none of the identity store's change events. A null path keeps it in memory.
/// </summary>
public sealed class JsonRomLinkStore
{
    private readonly string? _path;
    private readonly Dictionary<string, RomLink> _links;
    private readonly Lock _gate = new();

    public JsonRomLinkStore(string? path)
    {
        _path = path;
        _links = Load(path);
    }

    public RomLink? Get(string saveDocumentId)
    {
        lock (_gate) return _links.GetValueOrDefault(saveDocumentId);
    }

    public void Set(RomLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentException.ThrowIfNullOrWhiteSpace(link.SaveDocumentId);
        lock (_gate)
        {
            if (link.RomDocumentId is null && !link.Declined) _links.Remove(link.SaveDocumentId);
            else _links[link.SaveDocumentId] = link;
            Persist();
        }
    }

    private void Persist()
    {
        if (_path is null) return;
        try
        {
            AtomicFile.WriteText(_path, JsonSerializer.Serialize(_links.Values.ToList()));
        }
        catch (IOException) { } // a link is a convenience: a lost one is asked for again
        catch (UnauthorizedAccessException) { }
    }

    private static Dictionary<string, RomLink> Load(string? path)
    {
        var links = new Dictionary<string, RomLink>(StringComparer.Ordinal);
        if (path is null || !File.Exists(path)) return links;
        try
        {
            foreach (var link in JsonSerializer.Deserialize<List<RomLink>>(File.ReadAllText(path)) ?? [])
                if (link is { SaveDocumentId.Length: > 0 }) links[link.SaveDocumentId] = link;
        }
        catch (JsonException) { }
        catch (NotSupportedException) { }
        catch (IOException) { }
        return links;
    }
}
