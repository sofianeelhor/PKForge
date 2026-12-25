using PKForge.Domain;

namespace PKForge.Engine;

/// <summary>One Pokémon of a group bound for a save: what the import takes, and what it is where it stands.</summary>
public sealed record Traveller(TransferItem Item, MonSummary? Before);

/// <summary>What a rehearsal found for one Pokémon of the group.</summary>
/// <param name="Room">The free slot the import takes, null when it can't come in.</param>
/// <param name="Lands">Where it stands once the game has closed the gaps of its boxes (Generations 1 and 2, Let's Go).</param>
/// <param name="After">The Pokémon as that game has it, with its verdict when one was asked for.</param>
/// <param name="Bar">Why it can't come in; null when it can.</param>
public sealed record Arrival(
    int Index, SlotRef? Room, SlotRef? Lands, MonSummary? After, IReadOnlyList<CrossingLine> Lines, bool Backwards, TransferBar? Bar)
{
    public bool Goes => Bar is null;
}

/// <summary>
/// A whole transfer played in a throwaway session: the same imports into the same slots as the real one,
/// for every Pokémon of the group, and nothing written. A Pokémon the game can't take leaves its slot to the
/// next, so the places are the ones the others would really get.
/// </summary>
/// <param name="Slots">The save's slots as they stand, before anyone comes.</param>
/// <param name="Walls">The picture behind each box, null where the game has none.</param>
/// <param name="Judged">Whether the verdicts were asked for.</param>
/// <param name="Judges">Whether PKForge can tell what is legal in that game at all.</param>
public sealed record TransferRehearsal(
    IReadOnlyList<Arrival> Each, IReadOnlyList<SlotSummary> Slots, IReadOnlyList<string> BoxNames, IReadOnlyList<string?> Walls,
    StorageShape Storage, string Format, int Generation, bool Judged, bool Judges)
{
    /// <summary>Those that can go, in the group's order.</summary>
    public IReadOnlyList<Arrival> Going { get; } = [.. Each.Where(arrival => arrival.Goes)];

    /// <param name="scratch">A session of the destination's bytes that nobody will write.</param>
    /// <param name="game">The destination's name, for the sentences.</param>
    /// <param name="startAt">The slot to fill from; null for the first free one.</param>
    /// <param name="judge">Checks legality too, the slowest part by far.</param>
    public static TransferRehearsal Run(ISaveEngineSession scratch, string game, IReadOnlyList<Traveller> group, SlotRef? startAt,
        IMonSummaryService summaries, bool judge, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(scratch);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(summaries);
        var before = scratch.Snapshot;
        IReadOnlyList<SlotSummary> slots = [.. before.Slots];
        var boxes = Enumerable.Range(0, slots.Count == 0 ? 0 : slots.Max(slot => slot.Box) + 1).ToArray();
        string[] names = [.. boxes.Select(box => NameOf(scratch, box))];
        string?[] walls = [.. boxes.Select(box => WallOf(scratch, box))];

        var rooms = new Queue<SlotRef>(SlotPlanning.FreeSlotsFrom(slots, startAt));
        var rehearsal = new TransferPreviewService();
        var landed = new List<(int Index, SlotRef? Room, TransferPreview? Preview, TransferBar? Bar)>(group.Count);
        for (var i = 0; i < group.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var item = group[i].Item;
            // The snapshot can call a slot free that the session has filled since.
            while (rooms.TryPeek(out var taken) && !scratch.ReadEntity(taken.Box, taken.Slot).IsEmpty) rooms.Dequeue();
            if (!rooms.TryPeek(out var room))
            {
                // One the game can't have at all is told so, not that there is no room for it.
                landed.Add((i, null, null, Judge(item) ?? new TransferBar(TransferBarKind.NoRoom, $"{game} has no free slot for {item.Nickname}.")));
                continue;
            }
            if (rehearsal.Preview(scratch, room.Box, room.Slot, item.Data, item.Format) is not { } preview)
            {
                landed.Add((i, null, null, Judge(item) ?? new TransferBar(TransferBarKind.Lacks,
                    $"{item.Nickname} can't go to {game}: PKForge can't convert it for that game.", "PKForge can't convert it for that game.")));
                continue;
            }
            rooms.Dequeue();
            landed.Add((i, room, preview, null));
        }

        token.ThrowIfCancellationRequested();
        var packing = scratch.PackListBoxes();
        var each = new List<Arrival>(group.Count);
        foreach (var (index, room, preview, bar) in landed)
        {
            token.ThrowIfCancellationRequested();
            if (room is not { } taken || preview is null)
            {
                each.Add(new Arrival(index, null, null, null, [], false, bar));
                continue;
            }
            var lands = packing.Of(taken);
            var after = summaries.Build(scratch, lands.Box, lands.Slot, judge);
            each.Add(new Arrival(index, taken, lands, after, Lines(group[index].Before, after, preview), preview.Backwards, null));
        }
        return new TransferRehearsal(each, slots, names, walls, scratch.Storage, before.Format, before.Generation, judge, scratch.SupportsLegalityAnalysis);

        TransferBar? Judge(TransferItem item) =>
            TransferCompatibility.Judge(item.Data, item.Nickname, before.Format, before.Generation, game, item.Format);
    }

    private static IReadOnlyList<CrossingLine> Lines(MonSummary? before, MonSummary? after, TransferPreview preview)
    {
        // A record the game updates as it takes it says so in its changes: no value of it differs.
        IReadOnlyList<string> notes = [.. preview.Warnings, .. preview.Changes.Where(line => line.StartsWith("It is updated", StringComparison.Ordinal))];
        if (before is not null && after is not null) return Crossing.Of(before, after, notes);
        // Without a reading on both sides, what the conversion says is all there is, and it is said whole.
        return [.. preview.Warnings.Concat(preview.Changes).Select(line => new CrossingLine(CrossingTopic.Other, CrossingKind.Changed, "", line))];
    }

    private static string NameOf(ISaveEngineSession session, int box)
    {
        try { return session.GetBoxName(box) is { Length: > 0 } name ? name : $"Box {box + 1}"; }
        catch (ArgumentException) { return $"Box {box + 1}"; }
    }

    private static string? WallOf(ISaveEngineSession session, int box)
    {
        try { return BoxLayoutService.SupportsWallpapers(session) ? BoxLayoutService.GetBox(session, box).WallpaperAsset : null; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return null; }
    }
}
