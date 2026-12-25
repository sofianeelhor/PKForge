using System.Text.RegularExpressions;

namespace PKForge.Domain;

/// <summary>
/// Reads what a conversion says of itself. Most of its sentences are about a value <see cref="Crossing"/>
/// compares already (the held item, a move, the ability): their topic says so, and they are only told when
/// that comparison found nothing. The few things no summary holds get short words of their own. A sentence
/// nobody knows is told whole, so nothing a conversion gives up can go unsaid.
/// </summary>
public static partial class CrossingNotes
{
    private static readonly (Regex Pattern, CrossingTopic Topic, CrossingKind Kind, string Before, string After)[] Rules =
    [
        // The verdict says these.
        (new("^(Backwards transfer|No official route|Legality re-checked)"), CrossingTopic.Other, CrossingKind.Kept, "", ""),
        (new("egg hatches", RegexOptions.IgnoreCase), CrossingTopic.Egg, CrossingKind.Changed, "Egg", "Hatches"),
        (new("^(Held item |PKForge can't tell which item)"), CrossingTopic.Item, CrossingKind.Lost, "Its item", "Lost for good"),
        (new("did not exist in .* and cannot be kept|is forgotten\\.$"), CrossingTopic.Move, CrossingKind.Lost, "", ""),
        (new("^(Form |Its .* form .*becomes a regular )"), CrossingTopic.Form, CrossingKind.Changed, "", ""),
        (new("^(Hidden Ability |Ability |Its (hidden )?ability )|: its ability becomes |can't tell its ability"), CrossingTopic.Ability, CrossingKind.Changed, "", ""),
        (new("^Its nature becomes "), CrossingTopic.Nature, CrossingKind.Changed, "", ""),
        (new(" is (genderless|always female|always male) in "), CrossingTopic.Gender, CrossingKind.Changed, "", ""),
        (new("Poké Ball(\\.$|: )"), CrossingTopic.Ball, CrossingKind.Changed, "", ""),
        (new("^Shininess "), CrossingTopic.Shiny, CrossingKind.Lost, "Shiny", "Not shiny"),
        (new("^Nickname '"), CrossingTopic.Nickname, CrossingKind.Changed, "", ""),
        (new("^Trainer name '"), CrossingTopic.Trainer, CrossingKind.Changed, "", ""),
        (new("^(Met location |It comes through Poké Transfer)"), CrossingTopic.Met, CrossingKind.Changed, "", ""),
        (new("^Origin game "), CrossingTopic.Origin, CrossingKind.Changed, "", ""),
        (new("^PKForge can't tell its level"), CrossingTopic.Level, CrossingKind.Changed, "", ""),
        (new("^IVs become "), CrossingTopic.Ivs, CrossingKind.Changed, "", ""),
        (new("^Tera Type is dropped"), CrossingTopic.Tera, CrossingKind.Lost, "", ""),
        (new("^\\d+ ribbons? of later games"), CrossingTopic.Ribbons, CrossingKind.Lost, "", ""),
        (new("^Egg location "), CrossingTopic.Other, CrossingKind.Changed, "Egg came from", "Not kept there"),
        (new("^Hyper Training "), CrossingTopic.Other, CrossingKind.Lost, "Hyper Training", "Not there"),
        (new("^Gigantamax Factor "), CrossingTopic.Other, CrossingKind.Lost, "Gigantamax", "Not there"),
        (new("^Alpha status "), CrossingTopic.Other, CrossingKind.Lost, "Alpha", "Not there"),
        (new("^Relearnable moves "), CrossingTopic.Other, CrossingKind.Lost, "Moves to relearn", "Not kept there"),
        (new("^Memories "), CrossingTopic.Other, CrossingKind.Lost, "Memories", "Not kept there"),
        (new("^(New PID generated|Its PID becomes )"), CrossingTopic.Other, CrossingKind.Changed, "PID", "A new one"),
        (new("^Its EXP becomes "), CrossingTopic.Other, CrossingKind.Changed, "EXP", "Counted its way"),
    ];

    /// <summary>The line a conversion's sentence stands for, null when the verdict already says it.</summary>
    public static CrossingLine? Read(string note)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (Language().Match(note) is { Success: true } language)
            return new(CrossingTopic.Other, CrossingKind.Changed, language.Groups[1].Value, language.Groups[2].Value);
        foreach (var (pattern, topic, kind, before, after) in Rules)
        {
            if (!pattern.IsMatch(note)) continue;
            if (kind == CrossingKind.Kept) return null;
            return before.Length > 0 ? new(topic, kind, before, after) : new(topic, kind, "", note);
        }
        return new(CrossingTopic.Other, CrossingKind.Changed, "", note);
    }

    /// <summary>The games write one thing five ways: "(In-game Trade)", "Link trade", "a Link Trade".</summary>
    public static bool IsTrade(string place) =>
        place.Contains("Link Trade", StringComparison.OrdinalIgnoreCase) || place.Contains("In-game Trade", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^Language (\S+) did not exist in .*: recorded as (\S+?)\.$")]
    private static partial Regex Language();
}

/// <summary>The short sentences of a trip to another game.</summary>
public static class CrossingWords
{
    /// <summary>One game's answer in a list of games: "Loses its Life Orb, illegal".</summary>
    /// <param name="legal">Null when nobody can tell there.</param>
    /// <param name="legalBefore">False for a Pokémon that was illegal already: no news there.</param>
    public static string Short(IReadOnlyList<CrossingLine> lines, bool? legal, bool copy, bool? legalBefore = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var what = Loses(lines, copy) ?? Changes(lines);
        var illegal = legal == false && legalBefore != false;
        return what is null ? illegal ? "Nothing lost, but illegal" : "Nothing lost" : illegal ? $"{what}, illegal" : what;
    }

    /// <summary>The key bar's two halves, for the Pokémon and the game on screen.</summary>
    public static (string First, string Second) Bar(string name, string from, IReadOnlyList<CrossingLine> lines, bool? legalBefore, bool? legalAfter, bool copy)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (copy)
            return ($"{name} stays in {from}", lines.FirstOrDefault(line => line.Topic == CrossingTopic.Item && line.Before.Length > 0) is { } item
                ? $"with its {item.Before}." : "as it is.");
        var shown = Crossing.Front(lines);
        var hidden = lines.Count(line => line.Kind == CrossingKind.Lost && !shown.Contains(line));
        var first = hidden > 0 ? hidden == 1 ? "One more thing is lost" : $"{hidden} more things are lost"
            : lines.Any(line => line.Kind == CrossingKind.Lost) ? "The rest stays"
            : lines.Any(line => line is { Topic: CrossingTopic.Egg, Kind: CrossingKind.Changed }) ? "It'll hatch"
            : Changes(lines) ?? "Nothing is lost";
        return (first, legalAfter switch
        {
            null => "legality unknown.",
            true => first is "Nothing is lost" or "The rest stays" ? "and it stays legal." : "but it stays legal.",
            false when legalBefore == false => "and it was illegal already.",
            _ => "but it's illegal there.",
        });
    }

    /// <summary>Why it isn't legal there, in one line under the verdict.</summary>
    public static string Why(bool backwards, bool? legal, IReadOnlyList<LegalityCheck>? checks, IReadOnlyList<string>? lines = null)
    {
        if (legal is null) return "PKForge can't check legality in this game.";
        if (legal == true) return "";
        if (backwards) return "Real games only send forward";
        if (checks?.FirstOrDefault(check => check.Judgement == LegalityJudgement.Invalid) is { } bad)
            return bad.Reasons.Count > 0 ? bad.Reasons[0] : bad.Name;
        return lines is { Count: > 0 } ? lines[0] : "";
    }

    /// <summary>What a list of games says when several travel: "2 lose something, 3 illegal".</summary>
    public static string Group(int count, int barred, int lose, int illegal)
    {
        if (barred == count) return count == 2 ? "Neither can go" : "None of them can go";
        List<string> parts = [];
        if (barred > 0) parts.Add($"Takes {count - barred} of {count}");
        if (lose > 0) parts.Add(lose == count - barred && barred == 0 ? "All lose something" : $"{lose} {(lose == 1 ? "loses" : "lose")} something");
        if (illegal > 0) parts.Add(illegal == count - barred && barred == 0 ? "all illegal" : $"{illegal} illegal");
        if (parts.Count == 0) return "Nothing lost";
        var said = string.Join(", ", parts);
        return char.ToUpperInvariant(said[0]) + said[1..];
    }

    /// <summary>What becomes of one of several, in two short lines at most: "Loses its Life Orb", "Three new moves".</summary>
    /// <param name="single">There is room for one line only.</param>
    public static IReadOnlyList<string> Pair(IReadOnlyList<CrossingLine> lines, bool copy, bool single = false)
    {
        ArgumentNullException.ThrowIfNull(lines);
        List<string> said = [];
        if (lines.Any(line => line is { Topic: CrossingTopic.Egg, Kind: CrossingKind.Changed })) said.Add("Hatches on the way");
        var lost = Crossing.InOrder(lines).Where(line => line.Kind == CrossingKind.Lost).ToList();
        if (lost.Count > 0) said.Add($"{(copy ? "Without" : "Loses")} {(single && lost.Count > 1 ? $"{lost.Count} things" : Named(lost[0]))}");
        if (lost.Count > 1) said.Add(lost.Count == 2 ? $"and {Named(lost[1])}" : $"and {lost.Count - 1} more things");
        var moves = lines.Where(line => line is { Topic: CrossingTopic.Move, Kind: CrossingKind.Changed }).ToList();
        if (moves.Count > 1 || (moves.Count == 1 && said.Count > 0))
            said.Add(moves.Count switch { 1 => "One new move", 2 => "Two new moves", 3 => "Three new moves", _ => "Four new moves" });
        else if (moves.Count == 1) Swapped(moves[0]);
        if (said.Count < 2 && lines.FirstOrDefault(line => line is { Topic: CrossingTopic.Ability, Kind: CrossingKind.Changed, Sentence: false }) is { } ability)
        {
            if (said.Count == 0) Swapped(ability); else said.Add($"Gets {ability.After}");
        }
        if (said.Count < 2 && lines.FirstOrDefault(line => line is { Topic: CrossingTopic.Form, Kind: CrossingKind.Changed, Sentence: false }) is { } form)
            said.Add($"Becomes {form.After}");
        if (said.Count == 0) said.Add(lines.All(line => line.Kept) ? "Nothing changes" : "Nothing is lost");
        return said[..Math.Min(said.Count, single ? 1 : 2)];

        // The copy never had the old one.
        void Swapped(CrossingLine line) => said.AddRange(copy ? [$"Has {line.After}", $"instead of {line.Before}"] : [$"Loses {line.Before}", $"Gets {line.After}"]);
    }

    private static string? Loses(IReadOnlyList<CrossingLine> lines, bool copy)
    {
        var lost = Crossing.InOrder(lines).Where(line => line.Kind == CrossingKind.Lost).ToList();
        if (lost.Count == 0) return null;
        return $"{(copy ? "The copy loses" : "Loses")} {Named(lost[0])}{(lost.Count == 1 ? "" : $" and {lost.Count - 1} more")}";
    }

    private static string Named(CrossingLine line) => line.Before.Length == 0 ? "something" : line.Topic switch
    {
        CrossingTopic.Shiny => "its color",
        CrossingTopic.Ability or CrossingTopic.Nature or CrossingTopic.Ball or CrossingTopic.Item => $"its {line.Before}",
        CrossingTopic.Met => "its met place",
        CrossingTopic.Other when line.Before is "Memories" => "its memories",
        CrossingTopic.Other when line.Before is "Moves to relearn" => "moves to relearn",
        CrossingTopic.Other when line.Before is "Alpha" => "its alpha status",
        _ => line.Before,
    };

    private static string? Changes(IReadOnlyList<CrossingLine> lines)
    {
        var moves = lines.Count(line => line is { Topic: CrossingTopic.Move, Kind: CrossingKind.Changed });
        if (moves > 0) return moves == 1 ? "1 move changes" : $"{moves} moves change";
        if (lines.Any(line => line is { Topic: CrossingTopic.Form, Kind: CrossingKind.Changed })) return "Its form changes";
        return lines.Any(line => line is { Topic: CrossingTopic.Ability, Kind: CrossingKind.Changed }) ? "Its ability changes" : null;
    }
}
