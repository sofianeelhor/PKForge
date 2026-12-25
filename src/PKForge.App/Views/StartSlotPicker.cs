using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// Where a batch starts landing in a save: a box, then a slot. Each box shows its free spaces and each
/// slot whether it is free, so the player sees what will happen; occupied slots are always skipped,
/// never replaced.
/// </summary>
public static class StartSlotPicker
{
    /// <summary>Null when the player backs out; otherwise where the batch should start.</summary>
    public static async Task<SlotRef?> PickAsync(Grid host, string title, IReadOnlyList<SlotSummary> slots, int count)
    {
        var boxes = slots.Where(s => s.Box >= 0).GroupBy(s => s.Box).OrderBy(g => g.Key).ToList();
        var options = boxes.Select(box =>
        {
            var free = box.Count(s => s.Species is null);
            return new PadOption($"Box {box.Key + 1:00}", IconPath: "box", Detail: free == 0 ? "Full" : $"{free} free");
        }).ToArray();
        var boxChoice = await PadMenu.ShowAsync(host, title, $"{count} Pokémon", options);
        if (boxChoice is null) return null;
        var boxIndex = boxes[Array.FindIndex(options, o => o.Label == boxChoice)].Key;

        var boxSlots = boxes.First(g => g.Key == boxIndex).OrderBy(s => s.Slot).ToList();
        var slotOptions = boxSlots
            .Select(s => new PadOption($"Slot {s.Slot + 1:00}", Detail: s.Species is null ? "Free" : "Taken, skipped"))
            .ToArray();
        var slotChoice = await PadMenu.ShowAsync(host, $"Box {boxIndex + 1:00}: start at which slot?",
            "Taken slots are skipped.", slotOptions);
        if (slotChoice is null) return null;
        return new SlotRef(boxIndex, boxSlots[Array.FindIndex(slotOptions, o => o.Label == slotChoice)].Slot);
    }

    /// <summary>"box 08 slot 07 to box 08 slot 12", or why there is no room, for the confirmation.</summary>
    public static string Describe(IReadOnlyList<SlotSummary> slots, SlotRef? start, int count)
    {
        var landing = SlotPlanning.FreeSlotsFrom(slots, start).Take(count).ToList();
        if (landing.Count == 0) return "There is no free slot from there on";
        static string Name(SlotRef s) => $"box {s.Box + 1:00} slot {s.Slot + 1:00}";
        var range = landing.Count == 1 ? Name(landing[0]) : $"{Name(landing[0])} to {Name(landing[^1])}";
        return landing.Count < count ? $"{range}; {count - landing.Count} won't fit" : range;
    }
}
