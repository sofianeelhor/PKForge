namespace PKForge.Domain;

/// <summary>One number of every Pokémon of a line-up, and who has the best one.</summary>
/// <param name="Values">In the order they were chosen; null when its game does not keep it.</param>
/// <param name="Places">From 1, the same for equals ("1st", "1st", "3rd"); 0 for a value that can't be ranked with the others.</param>
/// <param name="Fulls">What each value is measured against.</param>
public sealed record LineupRow(string Label, IReadOnlyList<int?> Values, IReadOnlyList<int> Places, IReadOnlyList<int> Fulls)
{
    /// <summary>The sum of the six, last on its page.</summary>
    public bool IsTotal => Label == MonComparison.Total;

    /// <summary>All of them hold the same: nobody is first.</summary>
    public bool Even => !Places.Any(p => p > 1);

    /// <summary>Best first, those that aren't ranked last; equals in the order they were chosen.</summary>
    public IReadOnlyList<int> Order => [.. Enumerable.Range(0, Values.Count).OrderBy(i => Places[i] == 0 ? int.MaxValue : Places[i])];

    /// <summary>Nobody does better, and somebody does worse.</summary>
    public bool Best(int mon) => Places[mon] == 1 && !Even;

    /// <summary>"1st", "4th"; null when it isn't ranked or all are equal.</summary>
    public string? Rank(int mon) => Places[mon] == 0 || Even ? null : Places[mon] switch { 1 => "1st", 2 => "2nd", 3 => "3rd", var n => $"{n}th" };

    /// <summary>How long its card is: 0 for the lowest value of all, 1 for the highest, a little over half when all are equal.</summary>
    public float Length(int mon)
    {
        if (Places[mon] == 0 || Values[mon] is not { } own) return 0;
        if (Even) return 0.55f;
        var ranked = Values.Where((_, i) => Places[i] > 0).Select(v => v!.Value).ToList();
        return (own - ranked.Min()) / (float)(ranked.Max() - ranked.Min());
    }

    /// <summary>How much of all it could be a value is.</summary>
    public float Fraction(int mon) => Values[mon] is { } own ? Math.Clamp(own / (float)Math.Max(1, Fulls[mon]), 0, 1) : 0;

    /// <summary>The highest ranked value, as a part of what <paramref name="mon"/> is measured against; null when that one isn't ranked.</summary>
    public float? Top(int mon) => Places[mon] == 0 ? null : Math.Clamp(Values.Where((_, i) => Places[i] > 0).Max()!.Value / (float)Math.Max(1, Fulls[mon]), 0, 1);
}

/// <summary>One thing said in words of every Pokémon of a line-up; nobody is ranked on it.</summary>
public sealed record LineupWords(string Label, IReadOnlyList<string> Values)
{
    /// <summary>The same as the chosen one's. What isn't kept is like nothing else.</summary>
    public bool Same(int mon, int chosen) => mon == chosen
        || (Values[chosen] != MonComparison.Missing && string.Equals(Values[mon], Values[chosen], StringComparison.OrdinalIgnoreCase));
}

/// <summary>One page of a line-up: numbers to rank, or words.</summary>
public sealed record LineupPage(ComparePage Page, string Title, IReadOnlyList<LineupRow> Numbers, IReadOnlyList<LineupWords> Words)
{
    /// <summary>All count on one scale; those that don't aren't ranked.</summary>
    public bool OneScale { get; init; } = true;
}

/// <summary>Three to six Pokémon next to each other, from any formats: the same values and words as for two.</summary>
public sealed record MonLineup(IReadOnlyList<MonSummary> Mons, IReadOnlyList<LineupPage> All)
{
    /// <summary>The level their stats are counted at, or null when each stands at its own.</summary>
    public int? StatsLevel { get; init; }

    public bool ShowsBase { get; init; }

    /// <summary>One species: "6 Garchomp".</summary>
    public string Named => Mons.Any(m => m.IsEgg) || Mons.Select(m => m.Species).Distinct().Skip(1).Any() ? $"{Mons.Count} Pokémon" : $"{Mons.Count} {Mons[0].SpeciesName}";

    public LineupPage this[ComparePage page] => All[(int)page];

    /// <summary>The pages there are, in their order.</summary>
    public IReadOnlyList<ComparePage> Pages => MonComparison.PagesFor(ShowsBase);

    /// <param name="level">Their stats at one level; without them each keeps those of its own.</param>
    public static MonLineup Build(IReadOnlyList<MonSummary> mons, CompareLevel? level = null)
    {
        ArgumentNullException.ThrowIfNull(mons);
        var ivs = Counted(mons, m => m.Caps.IvMax);
        var effort = Counted(mons, m => -(int)m.Effort.Kind);
        bool[] all = [.. mons.Select(_ => true)];
        var stats = mons.Select((m, i) => level?.Stats[i] ?? m.Stats).ToList();
        var bases = mons.Select(m => m.IsEgg ? [] : m.BaseStats).ToList();
        LineupPage Six(ComparePage page, string title, IReadOnlyList<IReadOnlyList<int>> values, bool[] ranked, Func<int, int> full, Func<int, int> totalFull) =>
            new(page, title, Numbers(values, ranked, full, totalFull), []) { OneScale = ranked.All(r => r) };
        LineupPage Said(ComparePage page, string title, params (string Label, Func<MonSummary, string> Of)[] rows) =>
            new(page, title, [], [.. rows.Select(r => new LineupWords(r.Label, [.. mons.Select(r.Of)]))]);
        // One scale for the six stats of all: a long bar is a high stat, whoever's it is.
        int Most(List<IReadOnlyList<int>> of) => (int)MathF.Ceiling(of.SelectMany(v => v).DefaultIfEmpty(1).Max() * 1.05f);
        int MostInAll(List<IReadOnlyList<int>> of) => (int)MathF.Ceiling(of.Select(v => v.Sum()).DefaultIfEmpty(1).Max() * 1.15f);
        (string, Func<MonSummary, string>)[] species = mons.Any(m => m.Species != mons[0].Species || m.Form != mons[0].Form) ? [("Species", KindOf)] : [];
        return new(mons,
        [
            Said(ComparePage.Profile, "Profile", [("Nature", MonComparison.NatureOf), ("Ability", MonComparison.AbilityOf), ("Item", MonComparison.ItemOf),
                ("Met at", MonComparison.MetAtOf), ("Ball", MonComparison.BallOf), .. species]),
            Six(ComparePage.IVs, MonComparison.IvTitle(mons), [.. mons.Select(m => m.IVs)], ivs, i => mons[i].Caps.IvMax, i => mons[i].Caps.IvMax * 6),
            Six(ComparePage.EVs, MonComparison.EffortTitle(mons), [.. mons.Select(m => m.Effort.Values)], effort, i => mons[i].Effort.Most, i => MonComparison.MostInAll(mons[i].Effort)),
            Six(ComparePage.Stats, "Stats", stats, all, _ => Most(stats), _ => MostInAll(stats)),
            Six(ComparePage.Base, "Base", bases, all, _ => Most(bases), _ => MostInAll(bases)),
            new(ComparePage.Moves, "Moves", [], []),
            Said(ComparePage.Origin, "Origin", ("OT", MonComparison.TrainerOf), ("Game", MonComparison.GameOf), ("Met on", MonComparison.MetOnOf),
                ("Ribbons", m => MonComparison.Said(MonComparison.RibbonsOf(m))), ("Legality", MonComparison.VerdictOf)),
        ])
        {
            StatsLevel = level?.Level ?? (mons.All(m => !m.IsEgg && m.Level == mons[0].Level) ? mons[0].Level : null),
            ShowsBase = mons.Skip(1).Any(m => !m.IsEgg && !mons[0].IsEgg && MonComparison.OtherBase(m, mons[0])),
        };
    }

    // The species, and its form when it has a name: "Raichu, Alola".
    private static string KindOf(MonSummary m) => MonComparison.SpeciesOf(m) is var name && name == MonComparison.Missing || m.FormName is not { Length: > 0 } form ? name : $"{name}, {form}";

    /// <summary>Who is ranked when they don't all count alike: those of the scale most of them have, the larger one between two.</summary>
    private static bool[] Counted(IReadOnlyList<MonSummary> mons, Func<MonSummary, int> scale)
    {
        var most = mons.GroupBy(scale).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
        return [.. mons.Select(m => scale(m) == most)];
    }

    private static List<LineupRow> Numbers(IReadOnlyList<IReadOnlyList<int>> values, bool[] ranked, Func<int, int> full, Func<int, int> totalFull)
    {
        var rows = new List<LineupRow>(7);
        for (var stat = 0; stat < 7; stat++)
        {
            var total = stat == 6;
            int?[] own = [.. values.Select(v => v.Count == 6 ? total ? v.Sum() : (int?)v[stat] : null)];
            int[] places = [.. own.Select((v, i) => v is null || !ranked[i] ? 0 : 1 + own.Where((o, j) => ranked[j] && o > v).Count())];
            rows.Add(new(total ? MonComparison.Total : MonComparison.StatLabels[stat], own, places, [.. own.Select((_, i) => total ? totalFull(i) : full(i))]));
        }
        return rows;
    }

    /// <summary>Whether a Pokémon of the line-up knows a move.</summary>
    public bool Knows(int mon, SummaryMove move) => Mons[mon].AllMoves.Any(move.Is);

    /// <summary>
    /// How many share what the chosen one has on a row: "2 are Jolly", "only one with Sand Veil". Empty
    /// when it has nothing there.
    /// </summary>
    public string Shared(ComparePage page, int row, int chosen)
    {
        if (page == ComparePage.Moves)
        {
            if (Mons[chosen].AllMoves.ElementAtOrDefault(row) is not { } move) return "";
            var know = Enumerable.Range(0, Mons.Count).Count(i => Knows(i, move));
            return know > 1 ? $"{know} know {move.Name}" : $"only one with {move.Name}";
        }
        if (this[page].Words.ElementAtOrDefault(row) is not { } words || words.Values[chosen] is var own && own == MonComparison.Missing) return "";
        var n = Enumerable.Range(0, Mons.Count).Count(i => words.Same(i, chosen));
        return words.Label switch
        {
            "Nature" => n > 1 ? $"{n} are {own}" : $"the only {own} one",
            "Legality" => n > 1 ? $"{n} are {own.ToLowerInvariant()}" : $"the only {own.ToLowerInvariant()} one",
            "Item" when Mons[chosen].HeldItemName is null => n > 1 ? $"{n} hold nothing" : "the only one without",
            "Item" => n > 1 ? $"{n} hold {own}" : $"only one with {own}",
            "Met at" => n > 1 ? $"{n} met there" : "only one met there",
            "Met on" => n > 1 ? $"{n} met that day" : "only one met that day",
            "Game" => n > 1 ? $"{n} from {own}" : $"only one from {own}",
            "OT" => n > 1 ? $"{n} are {own}'s" : $"only one of {own}'s",
            "Ribbons" => "",
            "Species" => n > 1 ? $"{n} are {own}" : $"the only {own}",
            _ => n > 1 ? $"{n} have {own}" : $"only one with {own}",
        };
    }

    /// <summary>The seat around the wheel of each place, from the left: the best on top, then right, left, right.</summary>
    public static IReadOnlyList<int> Seats(int count)
    {
        var seats = new List<int>(count);
        var top = (count - 1) / 2;
        if (count > 0) seats.Add(top);
        for (var k = 1; seats.Count < count; k++)
        {
            if (top + k < count) seats.Add(top + k);
            if (top - k >= 0) seats.Add(top - k);
        }
        return seats;
    }
}
