using PKForge.Domain;
using PKForge.Engine.RadicalRed;

namespace PKForge.Engine;

/// <summary>
/// What the Poképark reads from a save or the Bank before a Pokémon moves in: who it is, and
/// whether it is still an Egg. It works in every game PKForge opens: a ROM hack's engine has no
/// met data to ask (<see cref="ISaveEngineSession.GetMetInfo"/> is refused there), and some
/// cannot export a Pokémon either.
/// </summary>
public static class ParkSourceReader
{
    /// <summary>Every slot of the save that holds an Egg (the party is box -1).</summary>
    public static IReadOnlySet<(int Box, int Slot)> Eggs(ISaveEngineSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.Snapshot.Slots.Where(s => s.IsEgg).Select(s => (s.Box, s.Slot)).ToHashSet();
    }

    /// <summary>The identity of a Pokémon from its stored bytes; empty when they cannot be read.
    /// A ROM hack's record is read as it is: Generation 3's view of it is missing for every
    /// species, form, move or item that generation lacks.</summary>
    public static string Soul(byte[] data, string? format)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (HackEntity.Recognize(format, data) is { } hack) return HackEntity.Soul(data, hack) ?? "";
        return EntityBytes.Parse(data, string.IsNullOrEmpty(format) ? null : format) is { Species: > 0 } pk ? PokemonHistoryService.Soul(pk) : "";
    }

    /// <summary>The identity of a Pokémon in a save: the one its exported bytes have, else, in a
    /// game whose bytes say nothing outside it, its PID, IVs and trainer (a Shiny cheat gives every
    /// Pokémon caught with it one PID). Empty when it has no PID.</summary>
    public static string Soul(ISaveEngineSession session, int box, int slot)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (Export(session, box, slot) is { } export && Soul(export.Data, export.Format) is { Length: > 0 } soul) return soul;
        return session.GetRngInfo(box, slot) is { Pid: not 0 } rng
            ? $"soul:hack:{rng.Pid:X8}:{string.Join('.', rng.IVs)}:{session.ReadEntity(box, slot).OriginalTrainer}"
            : "";
    }

    /// <summary>The Pokémon's bytes, or null in a game PKForge cannot export from.</summary>
    public static SlotExport? Export(ISaveEngineSession session, int box, int slot)
    {
        ArgumentNullException.ThrowIfNull(session);
        try { return session.ExportSlot(box, slot); }
        catch (NotSupportedException) { return null; }
    }
}
