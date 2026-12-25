namespace PKForge.Domain;

/// <summary>One turn of the gift ribbon: the gifts it carries, and whether a group starts or ends on it.</summary>
/// <param name="Head">Its first place is the group's label, so it carries one gift fewer.</param>
/// <param name="Last">The group's last gifts: the ribbon is cut after them.</param>
public sealed record GiftPass(int Group, bool Head, bool Last, int Start, int Count);

/// <summary>
/// The gift database wound as one long ribbon: every group (a year, an event) is a length of it,
/// cut into turns of a few gifts. No drawing here, only where each gift sits.
/// </summary>
public static class GiftSpool
{
    /// <summary>From this many turns on, the ribbon goes round without an end.</summary>
    public const int EndlessFrom = 9;

    public static IReadOnlyList<GiftPass> Wind(IReadOnlyList<WonderCardGroup> groups, int count, int places)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(places, 2);
        IReadOnlyList<WonderCardGroup> lengths = groups.Count > 0 ? groups : count > 0 ? [new WonderCardGroup("", 0, count)] : [];
        var passes = new List<GiftPass>();
        for (var g = 0; g < lengths.Count; g++)
        {
            var (start, left, head) = (lengths[g].Start, lengths[g].Count, true);
            while (left > 0)
            {
                var on = Math.Min(left, head ? places - 1 : places);
                passes.Add(new GiftPass(g, head, on == left, start, on));
                (start, left, head) = (start + on, left - on, false);
            }
        }
        return passes;
    }

    /// <summary>The turn carrying a gift, or 0.</summary>
    public static int PassOf(IReadOnlyList<GiftPass> passes, int index)
    {
        for (var i = passes.Count - 1; i > 0; i--)
            if (index >= passes[i].Start) return i;
        return 0;
    }

    /// <summary>How far to turn from one turn to another when going <paramref name="direction"/> on an endless ribbon.</summary>
    public static int Turns(int from, int to, int direction, int passes)
    {
        var by = to - from;
        if (passes < EndlessFrom) return by;
        if (direction > 0 && by < 0) by += passes;
        if (direction < 0 && by > 0) by -= passes;
        return by;
    }
}
