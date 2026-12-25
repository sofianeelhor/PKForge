namespace PKForge.Domain;

/// <summary>Breaks a name, a place or a date over the few short lines of a narrow plate, so it isn't cut.</summary>
public static class NarrowLines
{
    private const string Vowels = "aeiouyàâäéèêëíìîïóòôöúùûü";
    // Said together, so written together.
    private static readonly HashSet<string> Pairs = new(StringComparer.Ordinal)
    {
        "th", "ch", "sh", "ph", "gh", "wh", "ck", "qu", "sp", "st", "sc", "sk", "sl", "sm", "sn", "sw",
        "bl", "br", "cl", "cr", "dr", "fl", "fr", "gl", "gr", "pl", "pr", "tr", "ng",
    };

    /// <param name="width">How wide a piece of text is.</param>
    /// <param name="room">How wide a line can be.</param>
    /// <param name="wished">How wide a line of several words should be; a word alone goes up to <paramref name="room"/>.</param>
    /// <param name="most">What is left after that many lines goes on the last one: the painter cuts it.</param>
    public static IReadOnlyList<string> Of(string text, Func<string, float> width, float room, float wished, int most = 3)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(width);
        if (width(text) <= MathF.Min(room, wished) || (!text.Contains(' ') && width(text) <= room)) return [text];
        // The year of a date, then its day.
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", out _)) return [text[..4], text[5..]];
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var rest = word;
            if (line.Length > 0 && width($"{line} {rest}") <= MathF.Min(room, wished)) { line += " " + rest; continue; }
            if (line.Length > 0) lines.Add(line);
            while (width(rest) > room && BreakOf(rest, width, room) is > 0 and var at)
            {
                lines.Add(rest[..at] + (Joined(rest[at - 1]) ? "" : "-"));
                rest = rest[at..];
            }
            line = rest;
        }
        lines.Add(line);
        return lines.Count <= most ? lines : [.. lines.Take(most - 1), string.Join(' ', lines.Skip(most - 1)).Replace("- ", "", StringComparison.Ordinal)];
    }

    // Where the first line of a word ends: between two syllables when one ends in the room.
    private static int BreakOf(string word, Func<string, float> width, float room)
    {
        var fits = 0;
        for (var at = word.Length - 1; at > 0; at--)
        {
            var joined = Joined(word[at - 1]);
            if (!joined && (at < 3 || word.Length - at < 3)) continue;
            if (width(word[..at] + (joined ? "" : "-")) > room) continue;
            if (joined) return at;
            if (fits == 0) fits = at;
            if (Syllable(word, at)) return at;
        }
        return fits;
    }

    private static bool Syllable(string word, int at)
    {
        var (before, after) = (char.ToLowerInvariant(word[at - 1]), char.ToLowerInvariant(word[at]));
        if (!char.IsLetter(before) || !char.IsLetter(after) || Vowels.Contains(after) || Pairs.Contains($"{before}{after}")) return false;
        // "Dragon-spiral", "Intimi-date".
        if (!Vowels.Contains(before)) return true;
        return at + 1 < word.Length && (Vowels.Contains(char.ToLowerInvariant(word[at + 1])) || Pairs.Contains($"{after}{char.ToLowerInvariant(word[at + 1])}"));
    }

    // Japanese, Chinese and Korean go on without a hyphen, wherever the line ends.
    private static bool Joined(char c) => c >= '\u2E80';
}
