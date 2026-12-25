using PKForge.App.Views;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>Reads Pokémon to compare, off the UI thread, from a save's slot or a Bank entry. Nothing is written.</summary>
internal static class CompareReader
{
    /// <summary>The Pokémon of a slot, with a copy of its bytes; null when the slot is empty or can't be read.</summary>
    /// <param name="game">The save's game, for the words.</param>
    public static Task<CompareEntry?> FromSlotAsync(ISaveEngineSession session, IMonSummaryService summaries, string? documentId, string game, int box, int slot, bool judge) => Task.Run(() =>
    {
        if (Place(session, documentId, game, box, slot) is not { } read) return null;
        return summaries.Build(session, box, slot, judge) is { } summary
            ? new CompareEntry(summary, ComparePlace.Words(game, box, BoxOf(session, box)), read.Place, read.Data, read.Format) { Judged = judge } : null;
    });

    /// <summary>What a box is called in the game; null for the party, or when the save doesn't say.</summary>
    public static string? BoxOf(ISaveEngineSession session, int box)
    {
        try { return box < 0 ? null : session.GetBoxName(box); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException or IndexOutOfRangeException) { return null; }
    }

    /// <summary>Where a slot's Pokémon lives and what it is made of; null when it can't be read.</summary>
    public static (ComparePlace Place, byte[] Data, string? Format)? Place(ISaveEngineSession session, string? documentId, string game, int box, int slot)
    {
        try
        {
            var export = session.ExportSlot(box, slot);
            return (new(CompareHome.Save, documentId, box, slot, null, ComparePlace.Print(export.Data)) { Game = game }, export.Data, export.Format);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException or IndexOutOfRangeException)
        {
            return null; // an empty slot, or a damaged one
        }
    }

    /// <summary>A Bank entry; null when it is gone or can't be read.</summary>
    public static async Task<CompareEntry?> FromBankAsync(IBankService bank, ISaveEngine engine, IMonSummaryService summaries, Guid id, bool judge)
    {
        if (bank.GetAll().FirstOrDefault(e => e.Id == id) is not { } entry) return null;
        var data = await Task.Run(() => bank.GetData(id));
        return await SummaryLoaders.FromBank(bank, engine, summaries, entry, judge) is { } summary
            ? new CompareEntry(summary, ComparePlace.Words(null, entry.Box), Place(entry, data), data, entry.Info.Format) { Judged = judge } : null;
    }

    public static ComparePlace Place(BankEntry entry, byte[] data) => new(CompareHome.Bank, null, entry.Box, entry.Slot, entry.Id, ComparePlace.Print(data));

    /// <summary>
    /// The stats of all of them at the lowest of their levels, computed on copies; null when one can't
    /// be (the Game Boy games, a hack without stats): then each keeps those of its own level.
    /// </summary>
    public static Task<CompareLevel?> AtOneLevelAsync(IReadOnlyList<CompareEntry> all, ISaveEngine engine, IStatPreviewService stats) => Task.Run<CompareLevel?>(() =>
    {
        // An egg doesn't tell its level: it keeps its own numbers and sets nobody's.
        var hatched = all.Where(e => !e.Summary.IsEgg).ToList();
        if (hatched.Count == 0) return null;
        var level = hatched.Min(e => e.Summary.Level);
        var counted = new List<IReadOnlyList<int>>(all.Count);
        foreach (var entry in all)
        {
            var at = entry.Summary.IsEgg || entry.Summary.Level == level ? entry.Summary.Stats : Count(entry, level, engine, stats);
            if (at is not { Count: 6 }) return null;
            counted.Add(at);
        }
        return new CompareLevel(level, counted);
    });

    private static IReadOnlyList<int>? Count(CompareEntry entry, int level, ISaveEngine engine, IStatPreviewService stats)
    {
        try
        {
            using var copy = engine.OpenEntitySession(entry.Data, entry.Summary.SpeciesName, entry.Format);
            return copy is null ? null : stats.PreviewSlot(copy, 0, 0, new StatPreviewOverrides(Level: level))?.Current;
        }
        catch (InvalidOperationException) { return null; } // no context for this format
    }
}
