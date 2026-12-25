namespace PKForge.Domain;

/// <summary>A Pokémon of a save and who it is.</summary>
/// <param name="Identity">What it keeps through moves, levels, names and evolution; null when its game can't tell.</param>
public sealed record RosterMon(SlotSummary Slot, string? Identity)
{
    /// <summary>In the team, whether the game keeps that apart or in its boxes (Let's Go).</summary>
    public bool InTeam => Slot.Box == -1 || Slot.Also is { Box: -1 };

    /// <summary>The place it is shown at: a team member's is in the team.</summary>
    public SlotRef Place => Slot.Also is { Box: -1 } team ? team : new SlotRef(Slot.Box, Slot.Slot);
}

/// <summary>The same Pokémon, in each of two saves.</summary>
public sealed record MetPair(RosterMon First, RosterMon Second);

/// <summary>Two saves side by side.</summary>
/// <param name="Changed">The same one in both under another species, grown up in one of them: each is still among those only its own save has.</param>
public sealed record SaveMeeting(
    IReadOnlyList<RosterMon> OnlyInFirst, IReadOnlyList<RosterMon> OnlyInSecond,
    IReadOnlyList<MetPair> InBoth, IReadOnlyList<MetPair> Changed);

/// <summary>What two saves are to each other.</summary>
public enum SaveKinship
{
    /// <summary>The same moment of the same game.</summary>
    SameSave,
    /// <summary>The same Pokémon, played a little further in one of them.</summary>
    SamePokemon,
    /// <summary>One adventure that went two ways.</summary>
    SameAdventure,
    TwoAdventures,
}

/// <summary>A save's numbers, for comparing it with another.</summary>
/// <param name="PlayMinutes">The time played, or null when the game doesn't keep it.</param>
public sealed record SaveFacts(SaveInsight Insight, int? PlayMinutes);

/// <summary>Who is who between two saves of one game.</summary>
public static class SaveMatch
{
    /// <summary>
    /// Pairs the Pokémon of two saves, each of them once. The same one is still that one after it moved, grew,
    /// took a name or another form; when it evolved it is <see cref="SaveMeeting.Changed"/>. Two that only look
    /// alike are two, unless one of them can't tell who it is: then species, form, shine and name decide.
    /// </summary>
    /// <param name="sameFamily">Whether two species are stages of one family.</param>
    public static SaveMeeting Meet(IReadOnlyList<RosterMon> first, IReadOnlyList<RosterMon> second, Func<int, int, bool> sameFamily)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(sameFamily);
        // Where each one's other self stands in the other save; -1: nowhere.
        var there = Enumerable.Repeat(-1, first.Count).ToArray();
        var taken = new bool[second.Count];
        var grown = new List<(int First, int Second)>();

        var known = Enumerable.Range(0, second.Count).Where(i => second[i].Identity is not null)
            .GroupBy(i => second[i].Identity!, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        // Clones share an identity: the one that hasn't moved is still itself, then the ones that also look alike go together.
        Pair((a, b) => a.Place == b.Place && a.Slot.Species == b.Slot.Species && a.Slot.Look == b.Slot.Look && a.Slot.Nickname == b.Slot.Nickname);
        Pair((a, b) => a.Slot.Species == b.Slot.Species && a.Slot.Look == b.Slot.Look && a.Slot.Nickname == b.Slot.Nickname);
        Pair((a, b) => a.Slot.Species == b.Slot.Species);
        var grownThere = new bool[second.Count];
        for (var i = 0; i < first.Count; i++)
        {
            if (there[i] >= 0 || Twins(i) is not { } twins) continue;
            var other = twins.FindIndex(j => !taken[j] && !grownThere[j] && sameFamily(first[i].Slot.Species ?? 0, second[j].Slot.Species ?? 0));
            if (other < 0) continue;
            grownThere[twins[other]] = true;
            grown.Add((i, twins[other]));
        }

        var alike = Enumerable.Range(0, second.Count).Where(j => !taken[j] && !grownThere[j]).ToLookup(j => Alike(second[j]));
        var grownHere = grown.Select(pair => pair.First).ToHashSet();
        for (var i = 0; i < first.Count; i++)
        {
            if (there[i] >= 0 || grownHere.Contains(i)) continue;
            foreach (var j in alike[Alike(first[i])])
            {
                if (taken[j] || (first[i].Identity is not null && second[j].Identity is not null)) continue;
                (there[i], taken[j]) = (j, true);
                break;
            }
        }

        return new SaveMeeting(
            [.. first.Where((_, i) => there[i] < 0)],
            [.. second.Where((_, j) => !taken[j])],
            [.. Enumerable.Range(0, first.Count).Where(i => there[i] >= 0).Select(i => new MetPair(first[i], second[there[i]]))],
            [.. grown.Select(pair => new MetPair(first[pair.First], second[pair.Second]))]);

        List<int>? Twins(int i) => first[i].Identity is { } who ? known.GetValueOrDefault(who) : null;

        void Pair(Func<RosterMon, RosterMon, bool> same)
        {
            for (var i = 0; i < first.Count; i++)
            {
                if (there[i] >= 0 || Twins(i) is not { } twins) continue;
                var at = twins.FindIndex(j => !taken[j] && same(first[i], second[j]));
                if (at >= 0) (there[i], taken[twins[at]]) = (twins[at], true);
            }
        }
    }

    private static (int?, int, bool, string?) Alike(RosterMon mon) => (mon.Slot.Species, mon.Slot.Form, mon.Slot.IsShiny, mon.Slot.Nickname);

    /// <summary>What the two saves are to each other. Nothing on the shelf says it: a trainer can be renamed, a copy can go its own way.</summary>
    /// <param name="sameBytes">The two files hold the same bytes.</param>
    public static SaveKinship KinshipOf(SaveFacts first, SaveFacts second, SaveMeeting meeting, bool sameBytes)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(meeting);
        if (sameBytes) return SaveKinship.SameSave;
        var (here, there) = (first.Insight, second.Insight);
        var sameTrainer = !string.IsNullOrWhiteSpace(here.Trainer) && string.Equals(here.Trainer, there.Trainer, StringComparison.Ordinal) && here.Ids == there.Ids;
        var both = meeting.InBoth.Count;
        if (meeting.OnlyInFirst.Count == 0 && meeting.OnlyInSecond.Count == 0 && (both > 0 || sameTrainer))
            return first.PlayMinutes == second.PlayMinutes && here.Money == there.Money && here.Badges?.Earned == there.Badges?.Earned && here.DexCaught == there.DexCaught
                ? SaveKinship.SameSave
                : both > 0 ? SaveKinship.SamePokemon : SaveKinship.SameAdventure;
        // Someone who was renamed, or given another ID, still has the Pokémon they set out with.
        var smaller = Math.Min(meeting.OnlyInFirst.Count, meeting.OnlyInSecond.Count) + both;
        return sameTrainer || (smaller > 0 && (both + meeting.Changed.Count) * 2 >= smaller) ? SaveKinship.SameAdventure : SaveKinship.TwoAdventures;
    }
}
