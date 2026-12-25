using System.Text;

namespace PKForge.Domain;

/// <summary>What becomes of one thing a Pokémon has when it goes to another game.</summary>
public enum CrossingKind { Kept, Changed, Lost, Gained }

public enum CrossingTopic
{
    Egg, Item, Move, Shiny, Form, Ability, Nature, Gender, Ball, Nickname, Trainer, Met, MetDate, Origin,
    Ivs, Evs, Tera, Ribbons, Level, Other,
}

/// <summary>One thing before and after the trip, in the words shown. A line that says something in a whole
/// sentence has it in <paramref name="After"/> and nothing in <paramref name="Before"/>. The types are the
/// move's own in each game (a Generation 1 Bite is Normal), -1 for anything else.</summary>
public sealed record CrossingLine(
    CrossingTopic Topic, CrossingKind Kind, string Before, string After, int TypeBefore = -1, int TypeAfter = -1)
{
    public bool Kept => Kind == CrossingKind.Kept;

    /// <summary>A sentence of its own rather than a value on each side.</summary>
    public bool Sentence => Before.Length == 0;
}

/// <summary>
/// What changes for a Pokémon that goes to another game, read from its two summaries: before it left and
/// as it landed. Moves are paired as a set (a conversion reorders them), items by their name (each game
/// numbers its own), and a value one of the two games doesn't keep is never made up.
/// </summary>
public static class Crossing
{
    /// <param name="notes">What the conversion says of itself (<see cref="CrossingNotes"/>): one that repeats a
    /// value already compared is left out, anything else is told.</param>
    public static IReadOnlyList<CrossingLine> Of(MonSummary before, MonSummary after, IReadOnlyList<string>? notes = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var lines = new List<CrossingLine>();
        if (before.IsEgg)
            lines.Add(new(CrossingTopic.Egg, after.IsEgg ? CrossingKind.Kept : CrossingKind.Changed, "Egg", after.IsEgg ? "Egg" : "Hatches"));

        Value(CrossingTopic.Item, before.HeldItemName, after.HeldItemName, "Lost for good", "No item");
        // What an egg knows says what is in it.
        if (!before.IsEgg)
        {
            Moves(lines, before.Moves, after.Moves);
            Traits();
        }
        Ball();
        Trainer();
        Places();
        Training();
        Extras();
        foreach (var note in notes ?? [])
            if (CrossingNotes.Read(note) is { } told && (told.Topic == CrossingTopic.Other
                    ? !lines.Contains(told)
                    : lines.All(line => line.Topic != told.Topic)))
                lines.Add(told);
        return lines;

        void Value(CrossingTopic topic, string? old, string? now, string gone, string none)
        {
            if (string.IsNullOrEmpty(old) && string.IsNullOrEmpty(now)) return;
            lines.Add(string.IsNullOrEmpty(old) ? new(topic, CrossingKind.Gained, none, now!)
                : string.IsNullOrEmpty(now) ? new(topic, CrossingKind.Lost, old, gone)
                : new(topic, Same(old, now) ? CrossingKind.Kept : CrossingKind.Changed, old, now));
        }

        void Traits()
        {
            if (before.IsShiny || after.IsShiny)
                lines.Add(before.IsShiny == after.IsShiny ? new(CrossingTopic.Shiny, CrossingKind.Kept, "Shiny", "Shiny")
                    : before.IsShiny ? new(CrossingTopic.Shiny, CrossingKind.Lost, "Shiny", "Not shiny")
                    : new(CrossingTopic.Shiny, CrossingKind.Gained, "Not shiny", "Shiny"));
            if (before.Form != after.Form && (before.FormName.Length > 0 || after.FormName.Length > 0) && !Same(before.FormName, after.FormName))
                lines.Add(new(CrossingTopic.Form, CrossingKind.Changed, Form(before), Form(after)));
            else if (before.FormName.Length > 0)
                lines.Add(new(CrossingTopic.Form, CrossingKind.Kept, before.FormName, before.FormName));
            Value(CrossingTopic.Ability, before.AbilityName, after.AbilityName, "No ability there", "No ability yet");
            Value(CrossingTopic.Nature, before.NatureName, after.NatureName, "No nature there", "No nature yet");
            if (before.Gender != after.Gender)
                lines.Add(new(CrossingTopic.Gender, CrossingKind.Changed, Gender(before.Gender), Gender(after.Gender)));
            if (before.Level != after.Level)
                lines.Add(new(CrossingTopic.Level, CrossingKind.Changed, $"Lv. {before.Level}", $"Lv. {after.Level}"));
            // The species' name in capitals, or without them, is no nickname.
            if (!string.Equals(Plain(before.Nickname), Plain(after.Nickname), StringComparison.OrdinalIgnoreCase)
                && !(IsSpecies(before) && IsSpecies(after)))
                lines.Add(new(CrossingTopic.Nickname, CrossingKind.Changed, before.Nickname, after.Nickname));
        }

        void Ball()
        {
            // Generations 1 and 2 keep no ball: every Pokémon of theirs reads as in a Poké Ball.
            if (after.Generation <= 2 && after.Ball == 0)
            {
                if (before.Ball > 0 && !Same(before.BallName, after.BallName))
                    lines.Add(new(CrossingTopic.Ball, CrossingKind.Lost, before.BallName, "No ball there"));
                return;
            }
            if (after.Ball > 0 && (before.Ball > 0 || before.Generation <= 2))
                Value(CrossingTopic.Ball, before.BallName, after.BallName, "", "");
        }

        void Trainer()
        {
            if (before.OriginalTrainer.Length == 0 || after.OriginalTrainer.Length == 0) return;
            if (!string.Equals(Plain(before.OriginalTrainer), Plain(after.OriginalTrainer), StringComparison.Ordinal))
                lines.Add(new(CrossingTopic.Trainer, CrossingKind.Changed, before.OriginalTrainer, after.OriginalTrainer));
            else if (before.TrainerId is { } id && after.TrainerId is { } now && id != now)
                lines.Add(new(CrossingTopic.Trainer, CrossingKind.Changed, Number(before), Number(after)));
            else
                lines.Add(new(CrossingTopic.Trainer, CrossingKind.Kept, before.OriginalTrainer, Number(after)));
        }

        void Places()
        {
            Value(CrossingTopic.Met, Place(before.Met), Place(after.Met), "No place kept", "No place yet");
            if (before.Met is not { } old || after.Met is not { } now) return;
            if (old.MetDate.Length > 0 && now.MetDate.Length > 0 && old.MetDate != now.MetDate)
                lines.Add(new(CrossingTopic.MetDate, CrossingKind.Changed, $"Met {old.MetDate}", now.MetDate));
            // Generations 1 and 2 write no game down.
            if (after.ClassicTraining || now.VersionName.Length == 0 || now.Version <= 0) return;
            if (before.ClassicTraining) lines.Add(new(CrossingTopic.Origin, CrossingKind.Gained, "No game yet", $"From {now.VersionName}"));
            else if (old.VersionName.Length > 0 && old.Version != now.Version && old.Version > 0)
                lines.Add(new(CrossingTopic.Origin, CrossingKind.Changed, $"From {old.VersionName}", $"From {now.VersionName}"));
        }

        void Training()
        {
            if (before.IVs is { Count: 6 } && after.IVs is { Count: 6 })
            {
                var (old, now) = (before.ClassicTraining ? "DVs" : "IVs", after.ClassicTraining ? "DVs" : "IVs");
                lines.Add(old != now ? new(CrossingTopic.Ivs, CrossingKind.Changed, old, now)
                    : before.IVs.SequenceEqual(after.IVs) ? new(CrossingTopic.Ivs, CrossingKind.Kept, old, now)
                    : new(CrossingTopic.Ivs, CrossingKind.Changed, old, $"Other {now}"));
            }
            if (before.EVs is { Count: 6 } && after.EVs is { Count: 6 })
            {
                var (old, now) = (before.Caps.EvMax > 255 ? "Stat Exp" : "EVs", after.Caps.EvMax > 255 ? "Stat Exp" : "EVs");
                lines.Add(old != now ? new(CrossingTopic.Evs, CrossingKind.Changed, old, now)
                    : before.EVs.SequenceEqual(after.EVs) ? new(CrossingTopic.Evs, CrossingKind.Kept, old, now)
                    : new(CrossingTopic.Evs, CrossingKind.Changed, old, $"Other {now}"));
            }
        }

        void Extras()
        {
            if (!before.IsEgg) Value(CrossingTopic.Tera, Tera(before), Tera(after), "No Tera Type there", "No Tera Type yet");
            var gone = before.RibbonNames.Except(after.RibbonNames, StringComparer.Ordinal).ToList();
            if (gone.Count > 0)
                lines.Add(new(CrossingTopic.Ribbons, CrossingKind.Lost, gone.Count == 1 ? gone[0] : $"{gone.Count} ribbons", "Not kept there"));
        }
    }

    /// <summary>What carries the most weight among the things that are neither an item nor a move.</summary>
    private static readonly CrossingTopic[] Weight =
    [
        CrossingTopic.Egg, CrossingTopic.Shiny, CrossingTopic.Form, CrossingTopic.Ability, CrossingTopic.Nature, CrossingTopic.Ball,
        CrossingTopic.Nickname, CrossingTopic.Level, CrossingTopic.Gender, CrossingTopic.Tera, CrossingTopic.Ribbons, CrossingTopic.Trainer, CrossingTopic.Met,
        CrossingTopic.Origin, CrossingTopic.Ivs, CrossingTopic.Evs, CrossingTopic.MetDate, CrossingTopic.Other,
    ];

    /// <summary>
    /// The few lines worth a plate each: the item, the moves in their own order, then what the Pokémon is (the
    /// same whatever the game, so the left side stays still while the games turn), and in the last place the
    /// weightiest thing this very game changes. Everything lost has its plate as long as there is room.
    /// </summary>
    public static IReadOnlyList<CrossingLine> Front(IReadOnlyList<CrossingLine> lines, int most = 6)
    {
        ArgumentNullException.ThrowIfNull(lines);
        // An egg says nothing of what is in it.
        if (lines.FirstOrDefault(line => line.Topic == CrossingTopic.Egg) is { } egg)
            return [egg, .. lines.Where(line => line.Topic == CrossingTopic.Item && line.Kind == CrossingKind.Lost)];
        var front = lines.Where(line => line.Topic is CrossingTopic.Item or CrossingTopic.Move && line.Kind != CrossingKind.Gained)
            .OrderBy(line => line.Topic != CrossingTopic.Item).Take(most).ToList();
        foreach (var topic in Weight.AsSpan(1, 5))
        {
            if (front.Count >= most - 1) break;
            if (Line(topic) is { Kind: not CrossingKind.Gained } line) front.Add(line);
        }
        var rest = lines.Where(line => !line.Sentence && !front.Contains(line) && line.Topic != CrossingTopic.Egg)
            .OrderBy(line => Array.IndexOf(Weight, line.Topic)).ToList();
        if (front.Count < most && (rest.Find(line => line.Kind == CrossingKind.Lost) ?? rest.Find(line => !line.Kept)
                ?? rest.Find(line => line.Topic is CrossingTopic.Ability or CrossingTopic.Nature or CrossingTopic.Ball or CrossingTopic.Met)) is { } last)
        {
            front.Add(last);
            rest.Remove(last);
        }
        // What is lost takes the place of the last thing that isn't.
        foreach (var lost in rest.Where(line => line.Kind == CrossingKind.Lost && line.Topic != CrossingTopic.Other))
        {
            var at = front.FindLastIndex(line => line.Kept && line.Topic is not (CrossingTopic.Item or CrossingTopic.Move));
            if (at < 0) at = front.FindLastIndex(line => line.Kind is CrossingKind.Changed or CrossingKind.Gained && line.Topic is not (CrossingTopic.Item or CrossingTopic.Move));
            if (at < 0) break;
            front[at] = lost;
        }
        return front;

        CrossingLine? Line(CrossingTopic topic) => lines.FirstOrDefault(line => line.Topic == topic);
    }

    /// <summary>What was lost first, then what changed or came, then what stays, as the whole list reads.</summary>
    public static IReadOnlyList<CrossingLine> InOrder(IReadOnlyList<CrossingLine> lines) =>
        [.. lines.OrderBy(line => line.Kind switch { CrossingKind.Lost => 0, CrossingKind.Changed => 1, CrossingKind.Gained => 2, _ => 3 })
            .ThenBy(line => line.Sentence)
            .ThenBy(line => line.Topic is CrossingTopic.Item ? -2 : line.Topic is CrossingTopic.Move ? -1 : Array.IndexOf(Weight, line.Topic))];

    private static void Moves(List<CrossingLine> lines, IReadOnlyList<SummaryMove> before, IReadOnlyList<SummaryMove> after)
    {
        var fresh = after.ToList();
        var met = new SummaryMove?[before.Count];
        for (var i = 0; i < before.Count; i++)
        {
            met[i] = fresh.Find(move => move.Id == before[i].Id || Same(move.Name, before[i].Name));
            if (met[i] is { } move) fresh.Remove(move);
        }
        for (var i = 0; i < before.Count; i++)
        {
            var old = before[i];
            if (met[i] is { } kept) lines.Add(new(CrossingTopic.Move, CrossingKind.Kept, old.Name, kept.Name, old.Type, kept.Type));
            else if (fresh.Count > 0)
            {
                lines.Add(new(CrossingTopic.Move, CrossingKind.Changed, old.Name, fresh[0].Name, old.Type, fresh[0].Type));
                fresh.RemoveAt(0);
            }
            else lines.Add(new(CrossingTopic.Move, CrossingKind.Lost, old.Name, "Forgotten", old.Type));
        }
        foreach (var move in fresh) lines.Add(new(CrossingTopic.Move, CrossingKind.Gained, "No move", move.Name, TypeAfter: move.Type));
    }

    /// <summary>The same name in two games' spellings ("Thunder Punch", "ThunderPunch").</summary>
    private static bool Same(string one, string two) => string.Equals(Letters(one), Letters(two), StringComparison.OrdinalIgnoreCase);

    private static string Letters(string text)
    {
        var letters = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormKC))
            if (char.IsLetterOrDigit(c)) letters.Append(c);
        return letters.Length > 0 ? letters.ToString() : text;
    }

    private static string Plain(string text) => text.Normalize(NormalizationForm.FormKC).Trim();

    private static bool IsSpecies(MonSummary mon) => mon.Nickname.Length == 0 || Same(mon.Nickname, mon.SpeciesName);

    private static string Form(MonSummary mon) => mon.FormName.Length > 0 ? mon.FormName : "Usual form";
    private static string Gender(int gender) => gender switch { 0 => "Male", 1 => "Female", _ => "No gender" };
    private static string Number(MonSummary mon) => mon.Met is { } met ? $"No. {met.Ids.TidText}" : "";
    private static string? Tera(MonSummary mon) => mon.TeraTypeName is { Length: > 0 } type ? $"Tera {type}" : null;

    /// <summary>Where it was met in words, null when the game keeps no place, a blank one ("(None)", "------")
    /// or only a number of its own.</summary>
    private static string? Place(MetInfo? met)
    {
        if (met is null || met.MetLocationName.Length == 0 || met.MetLocationName[0] == '#'
            || met.MetLocationName == "(None)" || !met.MetLocationName.Any(char.IsLetterOrDigit)) return null;
        return CrossingNotes.IsTrade(met.MetLocationName) ? "In a trade" : met.MetLocationName;
    }
}
