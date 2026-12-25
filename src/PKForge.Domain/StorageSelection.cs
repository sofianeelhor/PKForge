namespace PKForge.Domain;

/// <summary>
/// The storage organizer's marks: a set of (box, slot) references to occupied slots, kept
/// across box changes like the games' multi-select. Box -1 is the party: it can be marked
/// slot by slot or as a page, but never by the "all boxes" sweep (a party cannot be emptied).
/// Pure bookkeeping over the save's slot summaries - the view model owns the writes.
/// </summary>
public sealed class StorageMarks
{
    private readonly HashSet<(int Box, int Slot)> _marked = [];

    // Let's Go shows a team member twice, in the party and in the boxes: one Pokémon, one mark,
    // kept at the place it was marked at.
    private Dictionary<(int Box, int Slot), (int Box, int Slot)> _also = [];

    /// <summary>The save's slots changed: who is shown in two places is read again.</summary>
    public void Know(IReadOnlyList<SlotSummary> slots) =>
        _also = slots.Where(s => s.Also is not null).ToDictionary(s => (s.Box, s.Slot), s => (s.Also!.Value.Box, s.Also.Value.Slot));

    public int Count => _marked.Count;

    public bool Contains(int box, int slot) => _marked.Contains((box, slot)) || _also.TryGetValue((box, slot), out var also) && _marked.Contains(also);

    /// <summary>Every place a marked Pokémon is shown at.</summary>
    public IReadOnlyList<(int Box, int Slot)> Shown =>
        [.. Ordered.SelectMany(m => _also.TryGetValue(m, out var also) ? new[] { m, also } : [m])];

    /// <summary>The box slot a place stands for: its own, or in Let's Go the one behind a place of the party.</summary>
    public SlotRef Stored((int Box, int Slot) place) =>
        place.Box < 0 && _also.TryGetValue(place, out var also) ? new(also.Box, also.Slot) : new(place.Box, place.Slot);

    private bool Remove((int Box, int Slot) place) => _marked.Remove(place) || _also.TryGetValue(place, out var also) && _marked.Remove(also);

    /// <summary>Every mark in storage order (party first, then box by box).</summary>
    public IReadOnlyList<(int Box, int Slot)> Ordered =>
        _marked.OrderBy(m => m.Box).ThenBy(m => m.Slot).ToList();

    public int CountIn(int box) => _marked.Count(m => m.Box == box);

    /// <summary>Flips one occupied slot; false (and no change) for an empty one.</summary>
    public bool Toggle(IReadOnlyList<SlotSummary> slots, int box, int slot)
    {
        if (!IsOccupied(slots, box, slot)) return false;
        if (!Remove((box, slot))) _marked.Add((box, slot));
        return true;
    }

    /// <summary>True when the page has Pokémon and every one of them is marked.</summary>
    public bool IsPageFullyMarked(IReadOnlyList<SlotSummary> slots, int box)
    {
        var occupied = OnPage(slots, box).ToList();
        return occupied.Count > 0 && occupied.All(s => Contains(s.Box, s.Slot));
    }

    /// <summary>Marks every Pokémon on one page (a box, or the party).</summary>
    public void MarkPage(IReadOnlyList<SlotSummary> slots, int box) => Set(OnPage(slots, box), mark: true);

    public void UnmarkPage(int box) => _marked.RemoveWhere(m => m.Box == box || _also.TryGetValue(m, out var also) && also.Box == box);

    // The party a box of Let's Go holds stays out of what marks the box: it is marked one by one, or on its own page.
    private static IEnumerable<SlotSummary> OnPage(IReadOnlyList<SlotSummary> slots, int box) =>
        Occupied(slots).Where(s => s.Box == box && (box < 0 || s.Also is null));

    /// <summary>The one-button "select all in this box": marks the page, or clears it when it
    /// is already fully marked. Returns true when the page ended up marked.</summary>
    public bool TogglePage(IReadOnlyList<SlotSummary> slots, int box)
    {
        if (IsPageFullyMarked(slots, box)) { UnmarkPage(box); return false; }
        MarkPage(slots, box);
        return IsPageFullyMarked(slots, box);
    }

    /// <summary>Marks every boxed Pokémon. The party stays out: it cannot be emptied.</summary>
    public void MarkAllBoxes(IReadOnlyList<SlotSummary> slots) =>
        Set(Occupied(slots).Where(s => s.Box >= 0 && s.Also is null), mark: true);

    /// <summary>Marks every Pokémon in the given boxes (the box manager's hand-off).</summary>
    public void MarkBoxes(IReadOnlyList<SlotSummary> slots, IReadOnlyCollection<int> boxes) =>
        Set(Occupied(slots).Where(s => s.Box >= 0 && s.Also is null && boxes.Contains(s.Box)), mark: true);

    /// <summary>Flips every occupied slot of one page.</summary>
    public void InvertPage(IReadOnlyList<SlotSummary> slots, int box)
    {
        foreach (var s in OnPage(slots, box).ToList())
            if (!Remove((s.Box, s.Slot))) _marked.Add((s.Box, s.Slot));
    }

    /// <summary>Marks the given slots (the held-item finder's "mark all"); empty or unknown
    /// slots are skipped, since only occupied slots can be marked.</summary>
    public void MarkSlots(IReadOnlyList<SlotSummary> slots, IEnumerable<(int Box, int Slot)> targets)
    {
        var wanted = targets.ToHashSet();
        Set(Occupied(slots).Where(s => wanted.Contains((s.Box, s.Slot))), mark: true);
    }

    public void Clear() => _marked.Clear();

    /// <summary>Drops marks that no longer point at a Pokémon (after a write moved things).</summary>
    public void Prune(IReadOnlyList<SlotSummary> slots)
    {
        var live = Occupied(slots).Select(s => (s.Box, s.Slot)).ToHashSet();
        _marked.RemoveWhere(m => !live.Contains(m));
    }

    /// <summary>
    /// Forgets the marks of Pokémon that just left (released, sent to the Bank or another game)
    /// and moves the others with what closed up behind them. A party closes up in every game,
    /// and so does a Game Boy box (<paramref name="listBoxes"/>): without this, the Pokémon that
    /// slid into a freed slot would inherit its mark, and the next action would take it instead.
    /// </summary>
    public void Released(IReadOnlyCollection<(int Box, int Slot)> released, bool listBoxes)
    {
        var gone = released.ToHashSet();
        var kept = _marked.Where(m => !gone.Contains(m)).ToList();
        _marked.Clear();
        foreach (var (box, slot) in kept)
        {
            var closes = box == -1 || listBoxes;
            _marked.Add((box, closes ? slot - gone.Count(g => g.Box == box && g.Slot < slot) : slot));
        }
    }

    /// <summary>The marked ones that stay when <paramref name="leaving"/> go, by the box slot each stands in.</summary>
    public IReadOnlyList<(SlotRef Stored, bool InParty)> Staying(IReadOnlyCollection<(int Box, int Slot)> leaving)
    {
        var gone = leaving.Select(Stored).ToHashSet();
        return [.. Ordered.Where(m => !gone.Contains(Stored(m))).Select(m => (Stored(m), m.Box < 0))];
    }

    /// <summary>Marks them again where they stand once every box closed up as one list (Let's Go).</summary>
    public void Resume(IReadOnlyList<(SlotRef Stored, bool InParty)> staying, ListPacking packing)
    {
        _marked.Clear();
        foreach (var (stored, inParty) in staying)
        {
            var now = packing.Of(stored);
            _marked.Add(inParty && _also.TryGetValue((now.Box, now.Slot), out var place) ? place : (now.Box, now.Slot));
        }
    }

    /// <summary>Marks (or unmarks) every occupied slot of the rectangle spanned by two slots
    /// of one page - the hold-A / drag gesture.</summary>
    public void SetRectangle(IReadOnlyList<SlotSummary> slots, int box, int from, int to, int columns, bool mark) =>
        Set(Occupied(slots).Where(s => s.Box == box && StorageRectangle.Contains(from, to, s.Slot, columns)), mark);

    private void Set(IEnumerable<SlotSummary> targets, bool mark)
    {
        foreach (var s in targets.ToList())
            if (!mark) Remove((s.Box, s.Slot));
            else if (!Contains(s.Box, s.Slot)) _marked.Add((s.Box, s.Slot));
    }

    private static bool IsOccupied(IReadOnlyList<SlotSummary> slots, int box, int slot) =>
        slots.Any(s => s.Box == box && s.Slot == slot && s.Species is not null);

    private static IEnumerable<SlotSummary> Occupied(IReadOnlyList<SlotSummary> slots) =>
        slots.Where(s => s.Species is not null);
}

/// <summary>Grid rectangle arithmetic for a page laid out row-major in <c>columns</c> columns.</summary>
public static class StorageRectangle
{
    public static bool Contains(int from, int to, int slot, int columns)
    {
        if (columns <= 0 || from < 0 || to < 0 || slot < 0) return false;
        var (left, right) = (Math.Min(from % columns, to % columns), Math.Max(from % columns, to % columns));
        var (top, bottom) = (Math.Min(from / columns, to / columns), Math.Max(from / columns, to / columns));
        var (col, row) = (slot % columns, slot / columns);
        return col >= left && col <= right && row >= top && row <= bottom;
    }
}

/// <summary>Several Pokémon leaving one save in one edit.</summary>
public static class SlotReleases
{
    /// <summary>
    /// Releases every given slot. A party closes up as soon as one of its Pokémon leaves, so
    /// its slots go from the last to the first: in storage order, the second index would
    /// already point at the Pokémon after the one meant (and the last one past the party).
    /// </summary>
    public static void ReleaseAll(ISaveEngineSession session, IEnumerable<(int Box, int Slot)> slots)
    {
        foreach (var (box, slot) in slots.Distinct().OrderBy(s => s.Box).ThenByDescending(s => s.Slot))
            session.ReleaseSlot(box, slot);
    }
}
