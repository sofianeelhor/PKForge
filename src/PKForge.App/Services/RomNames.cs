using PKForge.Domain;
using PKForge.Engine;
using PKForge.Engine.Roms;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>
/// The game's own names for Gen 3 Pokémon, read from the ROM of the save they leave. A save
/// names no ROM, so the ROM is the one beside the save (found by the scanner) or one the player
/// picked for it (see <see cref="Views.RomLinkFlow"/>). Each ROM is read once per run: its SHA-1
/// (the exact game id) and its species-name table are kept, the bytes are not. ROMs are only read.
/// </summary>
public sealed class RomNames(ISaveFileAccess files, JsonRomLinkStore links)
{
    /// <summary>What one read of a ROM keeps: its id, its species names, and its box icons as small
    /// PNGs by raw species id (decoded once, so the ROM itself is not kept in memory).</summary>
    public sealed record RomInfo(string Sha1, string? Title, Gen3SpeciesNameTable? Names, IReadOnlyDictionary<int, byte[]> Icons,
        Gen3RomPack? Pack = null);

    private readonly Dictionary<string, RomInfo?> _loaded = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    /// <summary>The save's ROM link (or its "no ROM" choice), if any.</summary>
    public RomLink? LinkOf(string saveDocumentId) => links.Get(saveDocumentId);

    /// <summary>Links the ROM the scanner found beside a save, unless the player already chose
    /// (another ROM, or none).</summary>
    public void RememberFound(string saveDocumentId, string? romDocumentId, string? romName)
    {
        if (romDocumentId is null || links.Get(saveDocumentId) is not null) return;
        links.Set(new RomLink(saveDocumentId, romDocumentId, RomName: romName));
    }

    /// <summary>True when this save has a ROM to read names from.</summary>
    public bool HasRom(string saveDocumentId) => links.Get(saveDocumentId) is { RomDocumentId: not null };

    /// <summary>True when the player may be asked for this save's ROM at a deposit (none linked, never declined).</summary>
    public bool MayAsk(string saveDocumentId) => links.Get(saveDocumentId) is null;

    /// <summary>Makes <paramref name="romDocumentId"/> this save's ROM.</summary>
    public void Link(string saveDocumentId, string romDocumentId, string? romName) =>
        links.Set(new RomLink(saveDocumentId, romDocumentId, RomName: romName));

    /// <summary>No ROM for this save: deposits stop asking and a ROM found beside it is not linked.
    /// The save's menu can still pick one.</summary>
    public void Decline(string saveDocumentId) => links.Set(new RomLink(saveDocumentId, null, Declined: true));

    /// <summary>
    /// <paramref name="info"/> with the Pokémon's game recorded: the ROM's SHA-1 and title, its raw
    /// species id and the name that game gives it, and whether the Pokémon's own nickname field
    /// agrees. Unchanged when the save has no readable ROM or the bytes are not a Gen 3 GBA record.
    /// </summary>
    public async Task<BankEntryInfo> StampAsync(string saveDocumentId, BankEntryInfo info, SlotExport export)
    {
        if (EntityBytes.RawGen3(export.Data, export.Format) is not { } record) return info;
        if (links.Get(saveDocumentId)?.RomDocumentId is not { } romDocumentId) return info;
        if (await ReadAsync(romDocumentId).ConfigureAwait(false) is not { } rom) return info;
        var name = rom.Names?.NameOf(record.Species);
        return info with
        {
            Rom = new RomOrigin(rom.Sha1, rom.Title, record.Species, name, Gen3RomMatch.SameName(name, record.Nickname),
                rom.Icons.GetValueOrDefault(record.Species)),
        };
    }

    /// <summary>True when these bytes are a Gen 3 GBA record a ROM could name.</summary>
    public static bool CanName(SlotExport export) => EntityBytes.RawGen3(export.Data, export.Format) is not null;

    /// <summary>The ROM as already read this run, without reading it: false when it has not been
    /// read yet; true with null when reading it failed.</summary>
    public bool TryLoaded(string romDocumentId, out RomInfo? info)
    {
        lock (_gate) return _loaded.TryGetValue(romDocumentId, out info);
    }

    /// <summary>Reads a ROM once (cached for the run; <paramref name="refresh"/> reads it again).
    /// Null when it cannot be read: moved, deleted or no longer granted.</summary>
    public async Task<RomInfo?> ReadAsync(string romDocumentId, bool refresh = false)
    {
        lock (_gate)
        {
            if (!refresh && _loaded.TryGetValue(romDocumentId, out var cached)) return cached;
        }
        RomInfo? loaded;
        try
        {
            var bytes = await files.ReadAsync(romDocumentId).ConfigureAwait(false);
            loaded = await Task.Run(() =>
            {
                var rom = bytes.ToArray();
                var names = Gen3SpeciesNameTable.Find(rom);
                // The game's species data and names, kept by SHA-1 for its Pokémon's summaries.
                var pack = RomPacks.Get(RomIdentity.Sha1(rom)) ?? Gen3RomPack.Extract(rom);
                RomPacks.Save(pack);
                return new RomInfo(pack.Sha1, pack.Title, names, IconsOf(rom, names), pack);
            }).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
                                          or ArgumentException or Java.Lang.SecurityException)
        {
            loaded = null;
        }
        lock (_gate) _loaded[romDocumentId] = loaded;
        return loaded;
    }

    /// <summary>Every box icon the ROM has, by raw species id, as PNGs (a few hundred bytes each).</summary>
    private static Dictionary<int, byte[]> IconsOf(byte[] rom, Gen3SpeciesNameTable? names)
    {
        var icons = new Dictionary<int, byte[]>();
        if (Gen3IconTable.Find(rom, names) is not { } table)
            return icons;
        var last = Math.Max(names?.Count ?? 0, 512);
        for (var species = 0; species < last; species++)
            if (table.IconOf(species) is { } icon)
                icons[species] = icon.ToPng();
        return icons;
    }
}
