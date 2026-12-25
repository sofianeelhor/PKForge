using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PKForge.Domain;

/// <summary>One Pokémon of the team at a restore point.</summary>
public sealed record RestoreMember(SpriteLook Look, string Name, int? Level, bool IsEgg);

/// <summary>What a save held at one moment. Null or zero where the game keeps none.</summary>
public sealed record RestoreState(
    int Pokemon, int? PlayMinutes, SaveBadges? Badges, uint Money, IReadOnlyList<RestoreMember> Team, IReadOnlyList<SlotSummary> Slots)
{
    public static RestoreState Read(ISaveEngineSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var slots = session.Snapshot.Slots.Where(slot => slot.Species is > 0).ToList();
        var team = new List<RestoreMember>();
        foreach (var slot in slots.Where(slot => slot.Box == -1).OrderBy(slot => slot.Slot))
        {
            var own = Try(() => session.ReadEntity(slot.Box, slot.Slot));
            team.Add(new RestoreMember(slot.Look, slot.IsEgg ? "Egg" : slot.Nickname ?? own?.SpeciesName ?? "", slot.IsEgg ? null : own?.Level, slot.IsEgg));
        }
        var stats = Try(session.GetTrainerStats);
        return new RestoreState(
            slots.Once().Count(slot => !slot.IsEgg),
            stats is { SupportsPlayTime: true } ? stats.PlayTimeHours * 60 + stats.PlayTimeMinutes : null,
            Try(session.GetBadges) is { Total: > 0 } badges ? badges : null,
            Try(session.GetTrainer)?.Money ?? 0,
            team, [.. slots.Once()]);
    }

    // One part a game cannot tell must not hide the others.
    private static T? Try<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException or InvalidOperationException or NotSupportedException) { return null; }
    }
}

/// <summary>What a restore point undoes, in a few words, and the Pokémon it was about when one can be told.</summary>
public sealed record RestoreTale(string Text, SpriteLook? Look = null, bool IsEgg = false);

/// <summary>
/// Tells a restore point to the player. Each write records a sentence, made for the moment it was
/// said ("Here's your gift. Take good care of it!", "Move #25: Box 1, Slot 11 -> Box 1, Slot 2");
/// in a list of them it is what was done, and to whom, that finds the right one.
/// </summary>
public static partial class RestoreTales
{
    private enum Whom { Named, Came, Left, Nobody }

    /// <param name="names">Every species' name, by its national number.</param>
    /// <param name="then">The save at the point, before the change; null while it isn't read.</param>
    /// <param name="after">The save at the next point, or now.</param>
    public static RestoreTale Tell(string? description, IReadOnlyList<string> names, RestoreState? then = null, RestoreState? after = null)
    {
        ArgumentNullException.ThrowIfNull(names);
        // The Game Boy Advance and DS games write names in wide letters.
        var said = (description ?? "").Normalize(NormalizationForm.FormKC).Trim();
        if (said.Length == 0) return new RestoreTale("A change");
        if (SaveLibrary.SnapshotName(said) is { } snapshot) return new RestoreTale(snapshot);
        var (text, who, whom) = Words(said, names);
        var mon = who is null || then is null ? null : Find(then, who, names) ?? (after is null ? null : Find(after, who, names));
        if (mon is null && who is null && whom is Whom.Came or Whom.Left && then is not null && after is not null)
        {
            var (from, to) = whom == Whom.Came ? (then, after) : (after, then);
            var others = Only(to.Slots, from.Slots);
            // Several, and any of them could be the one meant: the first stands for them, unnamed.
            if (others.Count > 0) mon = others[0];
            if (others.Count == 1) text = text.Replace("a Pokémon", Named(mon!, names), StringComparison.Ordinal).Replace("a gift", Named(mon!, names), StringComparison.Ordinal);
        }
        if (mon is not null) return new RestoreTale(text, mon.Look, mon.IsEgg);
        var species = who is null ? 0 : IdOf(who, names);
        return new RestoreTale(text, species > 0 ? new SpriteLook(species, 0, false) : null, string.Equals(who, "Egg", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The exact slots a sentence names ("Box 1, Slot 11 to Box 1, Slot 2"); null when it names none.</summary>
    public static string? Where(string? description) =>
        description is not null && Slots().Match(description) is { Success: true } match ? match.Groups[1].Value.Replace(" -> ", " to ", StringComparison.Ordinal) : null;

    [GeneratedRegex(@"(?:: |\()((?:Box \d+|Party)[^()]*\d)\)?$")]
    private static partial Regex Slots();

    /// <summary>The sentence as what was done, and the name in it.</summary>
    private static (string Text, string? Who, Whom Whom) Words(string said, IReadOnlyList<string> names)
    {
        string Nice(string who) => who.StartsWith('#') && int.TryParse(who.AsSpan(1), out var id) && id > 0 && id < names.Count ? names[id]
            : IdOf(who, names) is > 0 and var known ? names[known] : who;

        if (said.StartsWith("Safety copy", StringComparison.Ordinal)) return (RestorePoints.WentBackTo(said) is { } at
            ? $"Went back to {at.ToString("MMM d, H:mm", CultureInfo.InvariantCulture)}" : "Went back to an earlier point", null, Whom.Nobody);
        if (said.StartsWith("Here's your gift", StringComparison.Ordinal)) return ("Received a gift", null, Whom.Came);
        // Points made by an older version say "Generated - ".
        if (said.StartsWith("Created, ", StringComparison.Ordinal) || said.StartsWith("Made with HaX mode", StringComparison.Ordinal)
            || said.StartsWith("Generated - ", StringComparison.Ordinal)) return ("Created a Pokémon", null, Whom.Came);
        if (Emptied().IsMatch(said)) return ("Emptied a Day Care place", null, Whom.Nobody);
        if (said == "Evolve") return ("Evolved a Pokémon", null, Whom.Came);
        if (Moved().Match(said) is { Success: true } move)
        {
            var (from, to) = (move.Groups[2].Value, move.Groups[3].Value);
            return ($"Moved {Nice(move.Groups[1].Value)} {(from == to ? $"within {Place(from)}" : $"to {Place(to)}")}", move.Groups[1].Value, Whom.Named);
        }
        foreach (var (pattern, told) in Sentences)
            if (pattern.Match(said) is { Success: true } match)
            {
                var who = match.Groups["who"].Value;
                // "Released 9 Pokémon" is about no one in particular.
                var many = Several().IsMatch(who);
                var place = match.Groups["to"].Value;
                return (string.Format(CultureInfo.InvariantCulture, told, many ? who : Nice(who), place), many ? null : who,
                    !many ? Whom.Named : told.StartsWith("Received", StringComparison.Ordinal) ? Whom.Came : Whom.Left);
            }
        var text = Plural().Replace(Marked().Replace(said, ": $1 Pokémon"), match => match.Groups[1].Value == "1" ? $"1 {match.Groups[2].Value}" : $"{match.Groups[1].Value} {match.Groups[2].Value}{match.Groups[3].Value}");
        text = text.Replace(" -> ", " to ", StringComparison.Ordinal);
        if (text.StartsWith("Import ", StringComparison.Ordinal)) text = "Imported " + text[7..];
        return (text.EndsWith('.') && !text.EndsWith("..", StringComparison.Ordinal) ? text[..^1] : text, null, Whom.Nobody);
    }

    private static string Place(string box) => box.StartsWith("Box ", StringComparison.Ordinal) ? "box " + box[4..] : "the party";

    private static readonly (Regex Pattern, string Told)[] Sentences =
    [
        (new(@"^Legalize (?<who>\d+) flagged (?<to>Pokémon)$"), "Legalized {0} {1}"),
        (new(@"^Legalize (?<who>.+?) \([^()]*\)$"), "Legalized {0}"),
        (new(@"^Edit (?<who>.+?) \([^()]*\)$"), "Edited {0}"),
        (new(@"^Deposit (?<who>.+?) in the Bank\b"), "Sent {0} to the Bank"),
        (new(@"^(?<who>.+?) arrived from a transfer$"), "Received {0}"),
        (new(@"^(?<who>.+?) arrived from the bank$", RegexOptions.IgnoreCase), "Took {0} out of the Bank"),
        (new(@"^(?<who>.+?) went back to the bank\.?$", RegexOptions.IgnoreCase), "Sent {0} to the Bank"),
        (new(@"^(?<who>.+?) sent back: the transfer was undone$"), "Sent back {0}"),
        (new(@"^(?<who>.+?) moved to (?:Pokémon )?(?<to>(?!box\b).+?)\.$"), "Sent {0} to {1}"),
        (new(@"^Released (?<who>\d+ Pokémon)\. Bye-bye!$"), "Released {0}"),
        (new(@"^(?<who>.+?) was released\. Bye-bye!$"), "Released {0}"),
        (new(@"^(?<who>.+?) went to live in the Wilds\.$", RegexOptions.IgnoreCase), "Released {0}"),
        (new(@"^(?<who>.+?) duplicated\.$"), "Duplicated {0}"),
        (new(@"^(?<who>.+?) deleted\.$"), "Deleted {0}"),
        (new(@"^(?<who>.+?) joined the game\.$"), "Created {0}"),
        (new(@"^(?<who>.+?) now belongs to (?<to>.+?)\.$"), "Gave {0} to {1}"),
        (new(@"^(?<who>.+?) waits in place \d+\.$"), "Put {0} in the Day Care"),
        (new(@"^Pokéwalker: (?<who>.+?) came home$"), "{0} came back from its walk"),
        (new(@"^Poképark daycare: (?<who>.+?) grew from level (?<to>.+)$"), "{0} grew from level {1}"),
    ];

    [GeneratedRegex(@"^Move (.+?): (Box \d+|[^,]+?)(?:,? Slot \d+| \d+)? -> (Box \d+|[^,]+?)(?:,? Slot \d+| \d+)?$")]
    private static partial Regex Moved();
    [GeneratedRegex(@"^Place \d+ is empty\.$")]
    private static partial Regex Emptied();
    [GeneratedRegex(@"^\d+( Pokémon)?$")]
    private static partial Regex Several();
    [GeneratedRegex(@" \((\d+) marked\)$")]
    private static partial Regex Marked();
    [GeneratedRegex(@"(\d+) ([\p{L} -]*?)\((s|es)\)")]
    private static partial Regex Plural();

    private static int IdOf(string who, IReadOnlyList<string> names)
    {
        if (who.StartsWith('#') && int.TryParse(who.AsSpan(1), out var number)) return number > 0 && number < names.Count ? number : 0;
        for (var id = 1; id < names.Count; id++)
            if (string.Equals(names[id], who, StringComparison.OrdinalIgnoreCase)) return id;
        return 0;
    }

    private static string Named(SlotSummary mon, IReadOnlyList<string> names) =>
        mon.IsEgg ? "an Egg" : mon.Species is { } id && id < names.Count ? names[id] : mon.Nickname ?? "a Pokémon";

    private static SlotSummary? Find(RestoreState state, string who, IReadOnlyList<string> names)
    {
        var id = IdOf(who, names);
        return state.Slots.FirstOrDefault(slot => slot.Nickname?.Normalize(NormalizationForm.FormKC) is { } own && string.Equals(own, who, StringComparison.OrdinalIgnoreCase))
            ?? (id > 0 ? state.Slots.FirstOrDefault(slot => slot.Species == id && !slot.IsEgg) : null);
    }

    /// <summary>Who <paramref name="here"/> has that <paramref name="there"/> hasn't, wherever they stand; twins pair off.</summary>
    private static List<SlotSummary> Only(IReadOnlyList<SlotSummary> here, IReadOnlyList<SlotSummary> there)
    {
        var left = there.GroupBy(Same).ToDictionary(group => group.Key, group => group.Count());
        var only = new List<SlotSummary>();
        foreach (var slot in here)
        {
            if (left.TryGetValue(Same(slot), out var count) && count > 0) left[Same(slot)] = count - 1;
            else only.Add(slot);
        }
        return only;
    }

    private static (int?, int, bool, bool, string?) Same(SlotSummary slot) => (slot.Species, slot.Form, slot.IsShiny, slot.IsEgg, slot.Nickname);
}
