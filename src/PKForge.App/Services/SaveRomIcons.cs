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

    private static SKImage? IconFor(ISaveEngineSession session, SlotSummary slot, RomNames.RomInfo rom,
        Gen3SpeciesNameTable names, IReadOnlyList<string> national)
    {
        try
        {
            var export = session.ExportSlot(slot.Box, slot.Slot);
            if (EntityBytes.RawGen3(export.Data, export.Format) is not { } record)
                return null;
            var inGame = names.NameOf(record.Species);
            var nationalName = (uint)slot.Species!.Value < (uint)national.Count ? national[slot.Species.Value] : "";
            if (inGame is null || Gen3RomMatch.SameName(inGame, nationalName))
                return null; // the game calls it what PKForge already draws
            if (!rom.Icons.TryGetValue(record.Species, out var png))
                return null;
            var key = (rom.Sha1, record.Species);
            if (!Images.TryGetValue(key, out var image))
            {
                image = SKImage.FromEncodedData(png);
                if (image is null) return null;
                Images[key] = image;
            }
            return image;
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or IndexOutOfRangeException)
        {
            return null; // a slot this engine cannot export keeps PKForge's own sprite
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
