namespace PKForge.Domain;

/// <summary>Where a batch of Pokémon lands in a save's boxes.</summary>
public static class SlotPlanning
{
    /// <summary>
    /// The empty box slots at or after <paramref name="start"/>, in box then slot order, never
    /// wrapping back and never the party. Null <paramref name="start"/> means the first box.
    /// Occupied slots are skipped, so nothing already stored is ever replaced.
    /// </summary>
    public static IEnumerable<SlotRef> FreeSlotsFrom(IEnumerable<SlotSummary> slots, SlotRef? start)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var (box, slot) = start is { } from ? (from.Box, from.Slot) : (0, 0);
        return slots
            .Where(s => s.Box >= 0 && s.Species is null && (s.Box > box || s.Box == box && s.Slot >= slot))
            .OrderBy(s => s.Box).ThenBy(s => s.Slot)
            .Select(s => new SlotRef(s.Box, s.Slot));
    }

    /// <summary>
    /// Whether every place still holds who it held before an edit of <paramref name="edited"/>. What was planned on
    /// <paramref name="before"/> can only be done if so: a list that closed up, or a free slot taken since, would
    /// have it act on another Pokémon. The nickname is left out: a list may give the species' name for none.
    /// </summary>
    public static bool SamePlaces(IEnumerable<SlotSummary> before, IEnumerable<SlotSummary> now, SlotRef edited)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(now);
        // A place the save doesn't list is an empty one: the party's are not always there.
        var held = before.Where(s => s.Species is not null).ToDictionary(s => new SlotRef(s.Box, s.Slot));
        foreach (var slot in now)
        {
            if (slot.Species is null) continue;
            var place = new SlotRef(slot.Box, slot.Slot);
            if (!held.Remove(place, out var was) || (was.Species, was.IsEgg) != (slot.Species, slot.IsEgg)) return false;
            if (place != edited && was.Also != edited && (was.Form, was.IsShiny, was.Traits) != (slot.Form, slot.IsShiny, slot.Traits)) return false;
        }
        return held.Count == 0;
    }
}
