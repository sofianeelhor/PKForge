namespace PKForge.Domain;

/// <summary>What one Pokémon does better than another, in plain words with the numbers in them.</summary>
public static class CompareWords
{
    /// <summary>
    /// What <paramref name="one"/> does better than <paramref name="other"/>, the best reasons first;
    /// only what both games keep, and nothing for a tie.
    /// </summary>
    /// <param name="stats">Their stats at one level, or null when each stands at its own.</param>
    /// <param name="first"><paramref name="one"/> is the left one of <paramref name="stats"/>.</param>
    public static IReadOnlyList<string> BetterAt(MonSummary one, MonSummary other, CompareStats? stats, bool first, int most = 4)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);
        var said = new List<string>();
        // An egg only shows what it will hatch with.
        var egg = one.IsEgg || other.IsEgg;
        if (!egg && one.Level > other.Level) said.Add(Many(one.Level - other.Level, "level", "ahead"));
        if (one.IsShiny && !other.IsShiny) said.Add("Shiny");
        if (one.Caps.IvMax == other.Caps.IvMax && one.IVs.Count == 6 && other.IVs.Count == 6 && one.IvTotal > other.IvTotal)
            said.Add(Many(one.IvTotal - other.IvTotal, one.ClassicTraining ? "DV" : "IV", "more"));
        if (egg) return [.. said.Take(most)];

        // Without a common level the higher one wins every stat: its level says it already.
        var (mine, theirs) = stats is not null ? first ? (stats.Left, stats.Right) : (stats.Right, stats.Left)
            : one.Level == other.Level ? (one.Stats, other.Stats) : ([], []);
        if (mine.Count == 6 && theirs.Count == 6)
        {
            Stat("Faster", mine[5], theirs[5]);
            Stat("Hits harder", Math.Max(mine[1], mine[3]), Math.Max(theirs[1], theirs[3]));
            Stat("Tougher", Half(mine[2] + mine[4]), Half(theirs[2] + theirs[4]));
            Stat("More HP", mine[0], theirs[0]);
        }
        var attacks = one.Moves.Count(m => m.Power > 0) - other.Moves.Count(m => m.Power > 0);
        if (attacks > 0) said.Add($"{(attacks switch { 1 => "One", 2 => "Two", 3 => "Three", _ => "Four" })} more attack{(attacks == 1 ? "" : "s")}");
        if (one.HeldItemName is { Length: > 0 } item && other.Generation > 1 && other.HeldItemName is null) said.Add($"Holds {WithArticle(item)}");
        if (MonComparison.RibbonsOf(one) is { } own && MonComparison.RibbonsOf(other) is { } its && own > its) said.Add(Many(own - its, "ribbon", "more"));
        return [.. said.Take(most)];

        void Stat(string what, int a, int b) { if (a > b) said.Add($"{what}, {a} to {b}"); }
    }

    private static string Many(int count, string what, string how) => $"{count} {what}{(count == 1 ? "" : "s")} {how}";

    private static int Half(int sum) => (sum + 1) / 2;

    private static string WithArticle(string item) => item.EndsWith('s') ? item : $"{("AEIOUaeiou".Contains(item[0]) ? "an" : "a")} {item}";
}
