namespace PKForge.Domain;

/// <summary>
/// Setting a carried group down in a box: where each one lands, and who makes room for it. Nobody is
/// ever refused for want of a free slot: whoever stands where one lands goes to a place the group left.
/// </summary>
/// <param name="Landing">The box's slots the group takes, in the group's order; empty when it is larger than the box.</param>
/// <param name="Steps">The same, as moves and swaps of two places done one after the other.</param>
/// <param name="Trades">Whoever was not in the group and moves: from where, to where.</param>
public sealed record GroupDrop(IReadOnlyList<int> Landing, IReadOnlyList<(SlotRef From, SlotRef To)> Steps, IReadOnlyList<(SlotRef From, SlotRef To)> Trades)
{
    public static GroupDrop None { get; } = new([], [], []);

    /// <summary>
    /// Pointing at a Pokémon trades: the group takes the slots from it on, one after the other. Pointing
    /// at an empty slot fills the empty ones from there on, round the end of the box, and trades only for
    /// the ones that are missing.
    /// </summary>
    /// <param name="group">Where the carried ones stand, the party being box -1.</param>
    /// <param name="occupied">Whether someone stands there.</param>
    public static GroupDrop Plan(IReadOnlyList<SlotRef> group, int box, int slots, int cursor, Func<SlotRef, bool> occupied)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(occupied);
        if (group.Count == 0 || group.Count > slots) return None;
        var carried = group.ToHashSet();
        bool Taken(int slot) => new SlotRef(box, slot) is var at && !carried.Contains(at) && occupied(at);

        var start = Math.Clamp(cursor, 0, slots - 1);
        var round = Enumerable.Range(0, slots).Select(i => (start + i) % slots).ToArray();
        var landing = round;
        if (!Taken(start))
        {
            var free = round.Where(slot => !Taken(slot)).Take(group.Count).ToHashSet();
            var traded = round.Where(Taken).Take(group.Count - free.Count).ToHashSet();
            landing = [.. round.Where(slot => free.Contains(slot) || traded.Contains(slot))];
        }
        landing = landing[..group.Count];

        // Who stands where, by the place they stood in at first.
        var standing = new Dictionary<SlotRef, SlotRef>();
        var steps = new List<(SlotRef, SlotRef)>();
        // The party closes up behind whoever leaves it: its last ones go first, and only once the
        // others have landed, so that none of the group is taken for one who makes room.
        var order = Enumerable.Range(0, group.Count).OrderBy(i => group[i].Box < 0).ThenByDescending(i => group[i].Box < 0 ? group[i].Slot : -i);
        var now = group.ToDictionary(at => at);
        foreach (var i in order)
        {
            var (from, to) = (now[group[i]], new SlotRef(box, landing[i]));
            if (from == to) continue;
            steps.Add((from, to));
            var there = standing.TryGetValue(to, out var moved) ? moved : to;
            (standing[to], standing[from]) = (group[i], there);
            if (now.ContainsKey(there)) now[there] = from;
            now[group[i]] = to;
        }
        var trades = landing.Where(Taken).Select(slot => new SlotRef(box, slot))
            .Select(from => (from, standing.First(pair => pair.Value == from).Key)).ToList();
        return new(landing, steps, trades);
    }
}
