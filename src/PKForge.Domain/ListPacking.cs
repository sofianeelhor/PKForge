namespace PKForge.Domain;

/// <summary>
/// Who changed places when a game that stores its Pokémon as a list closed the gaps an edit left:
/// each box of its own in the Game Boy games, all the boxes as one in Let's Go. A place nobody
/// moved from, or that held nobody, is its own answer.
/// </summary>
public sealed class ListPacking(IReadOnlyDictionary<SlotRef, SlotRef> moved)
{
    public static ListPacking None { get; } = new(new Dictionary<SlotRef, SlotRef>());

    public bool Moved => moved.Count > 0;

    /// <summary>Where the Pokémon that stood at <paramref name="place"/> stands now.</summary>
    public SlotRef Of(SlotRef place) => moved.TryGetValue(place, out var now) ? now : place;
}

/// <summary>How a game keeps its boxes.</summary>
public enum StorageShape
{
    /// <summary>Every slot is a place of its own, and may be empty between two others.</summary>
    Places,
    /// <summary>Each box is a list without gaps (Generations 1 and 2).</summary>
    ListPerBox,
    /// <summary>All the boxes are one list without gaps, and the party is six of its places (Let's Go).</summary>
    OneList,
}

public static class SlotRows
{
    /// <summary>
    /// Each Pokémon once. Let's Go keeps its party in its boxes, so a team member has two rows, one
    /// in each: what counts, compares or releases Pokémon wants only the one in the boxes.
    /// </summary>
    public static IEnumerable<SlotSummary> Once(this IEnumerable<SlotSummary> slots) =>
        slots.Where(slot => slot.Box >= 0 || slot.Also is null);
}
