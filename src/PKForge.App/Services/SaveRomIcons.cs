using System.Runtime.CompilerServices;
using PKForge.App.Views;
using PKForge.Domain;
using PKForge.Engine;
using PKForge.Engine.Roms;
using SkiaSharp;

namespace PKForge.App.Services;

/// <summary>
/// The open save's Pokémon drawn with their own game's box icons, as the Bank draws them: when the
/// save has a linked ROM (see <see cref="RomNames"/>) and the game names a Pokémon's species
/// differently from the national one PKForge would draw (a ROM hack's fakemon), its slot gets the
/// game's icon (<see cref="BoxGridRenderer.WithOwnIcon"/>). Each slot object is looked at once: a
/// changed slot is a new object and is looked at again. The ROM is read once, in the background;
/// the box repaints when it is ready. UI thread only.
/// </summary>
internal static class SaveRomIcons
{
    private static readonly ConditionalWeakTable<SlotSummary, object> Looked = new();
    private static readonly ConditionalWeakTable<object, StrongBox<string?>> Names = new();

    /// <summary>
    /// The game's own species name for the open save's Pokémon at <paramref name="box"/>,
    /// <paramref name="slot"/>, when it differs from the national species PKForge would name (a ROM
    /// hack's fakemon); else null. <paramref name="read"/> is what was read from that slot (a
    /// changed slot reads as a new object): the answer is kept for it. Null too while the linked
    /// ROM is still being read.
    /// </summary>
    public static string? InGameName(object read, int box, int slot, int nationalSpecies)
    {
        if (Names.TryGetValue(read, out var known))
            return known.Value;
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<RomNames>() is not { } roms
            || services.GetService<ISaveSessionService>() is not { Current: { } current, CurrentSession: { } session })
            return null;
        if (roms.LinkOf(current.Document.DocumentId)?.RomDocumentId is not { } romDocument)
        {
            Names.AddOrUpdate(read, new StrongBox<string?>(null)); // no linked ROM: PKForge's names
            return null;
        }
        if (!roms.TryLoaded(romDocument, out var rom))
            return null; // not read yet: ask again later
        var national = services.GetService<IGameDataService>()?.SpeciesNames ?? [];
        var name = rom?.Names is { } names ? GameName(session, box, slot, nationalSpecies, names, national).Name : null;
        Names.AddOrUpdate(read, new StrongBox<string?>(name));
        return name;
    }
    private static readonly object Seen = new();
    private static readonly Dictionary<(string Rom, int Species), SKImage> Images = [];
    private static string? _reading;

    /// <summary>Gives <paramref name="slots"/> (the shown box, the carried Pokémon) their game's icons where it differs.</summary>
    public static void Attach(IEnumerable<SlotSummary?> slots, Action invalidate)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<RomNames>() is not { } roms
            || services.GetService<ISaveSessionService>() is not { Current: { } current, CurrentSession: { } session }
            || roms.LinkOf(current.Document.DocumentId)?.RomDocumentId is not { } romDocument)
            return;
        if (!roms.TryLoaded(romDocument, out var rom))
        {
            Read(roms, romDocument, invalidate);
            return;
        }
        if (rom?.Names is not { } names)
            return;
        var national = services.GetService<IGameDataService>()?.SpeciesNames ?? [];
        foreach (var slot in slots)
        {
            if (slot is not { Species: > 0 } || Looked.TryGetValue(slot, out _))
                continue;
            Looked.AddOrUpdate(slot, Seen);
            if (IconFor(session, slot, rom, names, national) is { } icon)
                BoxGridRenderer.WithOwnIcon(slot, icon);
        }
    }

    /// <summary>
    /// The game's own box icon (PNG) for a Pokémon of the open save, given its exported bytes, when
    /// the save's linked ROM names its species differently from <paramref name="nationalSpecies"/>
    /// (a ROM hack's fakemon); else null. <paramref name="known"/> is false while the ROM has not been
    /// read yet (a read is started): the answer may change. Any thread.
    /// </summary>
    public static byte[]? IconPng(byte[] data, string? format, int nationalSpecies, out bool known)
    {
        known = true;
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<RomNames>() is not { } roms
            || services.GetService<ISaveSessionService>() is not { Current: { } current }
            || roms.LinkOf(current.Document.DocumentId)?.RomDocumentId is not { } romDocument)
            return null;
        if (!roms.TryLoaded(romDocument, out var rom))
        {
            known = false;
            MainThread.BeginInvokeOnMainThread(() => Read(roms, romDocument, static () => { }));
            return null;
        }
        if (rom?.Names is not { } names || EntityBytes.RawGen3(data, format) is not { } record)
            return null;
        var national = services.GetService<IGameDataService>()?.SpeciesNames ?? [];
        var nationalName = (uint)nationalSpecies < (uint)national.Count ? national[nationalSpecies] : "";
        var inGame = names.NameOf(record.Species);
        return inGame is null || Gen3RomMatch.SameName(inGame, nationalName) ? null : rom.Icons.GetValueOrDefault(record.Species);
    }

    private static SKImage? IconFor(ISaveEngineSession session, SlotSummary slot, RomNames.RomInfo rom,
        Gen3SpeciesNameTable names, IReadOnlyList<string> national)
    {
        var (name, species) = GameName(session, slot.Box, slot.Slot, slot.Species!.Value, names, national);
        if (name is null || !rom.Icons.TryGetValue(species, out var png))
            return null;
        var key = (rom.Sha1, species);
        if (!Images.TryGetValue(key, out var image))
        {
            image = SKImage.FromEncodedData(png);
            if (image is null) return null;
            Images[key] = image;
        }
        return image;
    }

    /// <summary>The game's own name for the Pokémon at a slot and its raw species id, or a null name
    /// when the game calls it what PKForge already does (or the slot cannot be read raw).</summary>
    private static (string? Name, int Species) GameName(ISaveEngineSession session, int box, int slot, int nationalSpecies,
        Gen3SpeciesNameTable names, IReadOnlyList<string> national)
    {
        try
        {
            var export = session.ExportSlot(box, slot);
            if (EntityBytes.RawGen3(export.Data, export.Format) is not { } record)
                return (null, 0);
            var inGame = names.NameOf(record.Species);
            var nationalName = (uint)nationalSpecies < (uint)national.Count ? national[nationalSpecies] : "";
            return inGame is null || Gen3RomMatch.SameName(inGame, nationalName)
                ? (null, record.Species) // the game calls it what PKForge already draws
                : (inGame, record.Species);
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or IndexOutOfRangeException)
        {
            return (null, 0); // a slot this engine cannot export keeps PKForge's own sprite and name
        }
    }

    private static void Read(RomNames roms, string romDocument, Action invalidate)
    {
        if (_reading == romDocument) return;
        _reading = romDocument;
        _ = Task.Run(async () =>
        {
            await roms.ReadAsync(romDocument).ConfigureAwait(false);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _reading = null;
                invalidate();
            });
        });
    }
}
