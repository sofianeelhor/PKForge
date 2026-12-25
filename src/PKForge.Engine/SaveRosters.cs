using PKForge.Domain;
using PKForge.Engine.Quetzal;

namespace PKForge.Engine;

/// <summary>Everyone in a save, each with who they are, for comparing it with another.</summary>
public static class SaveRosters
{
    /// <summary>Each Pokémon once, Eggs left out: the team in its order, then the boxes in theirs. The save is only read.</summary>
    public static IReadOnlyList<RosterMon> Read(ISaveEngineSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return [.. session.Snapshot.Slots.Once()
            .Where(slot => slot is { Species: > 0, IsEgg: false })
            .Select(slot => new RosterMon(slot, IdentityOf(session, slot)))
            .OrderBy(mon => !mon.InTeam).ThenBy(mon => mon.Place.Box).ThenBy(mon => mon.Place.Slot)];
    }

    /// <summary>Whether two species are stages of one family.</summary>
    public static bool SameFamily(int a, int b) => a == b || SpeciesFamily.Of(a).Stages.Any(stage => stage.Contains(b));

    private static string? IdentityOf(ISaveEngineSession session, SlotSummary slot)
    {
        // Quetzal's boxes keep no PID, so theirs is made up; its party has the real one, and nobody would be both.
        if (session is QuetzalEngineSession && slot.Box < 0) return null;
        try
        {
            var soul = ParkSourceReader.Soul(session, slot.Box, slot.Slot);
            return soul.Length == 0 || ParkIdentity.IsSharedGameBoyLegacy(soul) ? null : soul;
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException
            or IndexOutOfRangeException or IOException or FormatException)
        {
            return null;
        }
    }
}
