using System.Globalization;

namespace PKForge.Domain;

/// <summary>How the two sides of one compared value relate.</summary>
public enum CompareEdge
{
    /// <summary>At least one side does not store it, or the two are not on one scale: nothing to rank.</summary>
    None,
    /// <summary>Both sides hold the same value.</summary>
    Same,
    /// <summary>Different, with no "higher" (a nature, a ball, a move).</summary>
    Differs,
    /// <summary>The left side is higher.</summary>
    Left,
    /// <summary>The right side is higher.</summary>
    Right,
}

/// <summary>The pages of a comparison, in the order the tabs and L/R walk them.</summary>
public enum ComparePage { Profile, IVs, EVs, Stats, Base, Moves, Origin }

/// <summary>One text row: the label, each side's value ("—" when its format does not store it).</summary>
public sealed record CompareRow(string Label, string Left, string Right, CompareEdge Edge)
{
    public bool Differs => Edge is CompareEdge.Differs or CompareEdge.Left or CompareEdge.Right;
}

/// <summary>One numeric pair: each side's value (null = not stored), the value it is measured against
/// (a format's own IV/EV cap, or a shared scale) and, on Stats, what each one's nature does to it.</summary>
/// <param name="Full">The difference that counts as all of it, on this row.</param>
public sealed record CompareBar(string Label, int? Left, int? Right, int LeftMax, int RightMax, CompareEdge Edge,
    int LeftNature = 0, int RightNature = 0, int Full = 0)
{
    public float LeftFraction => Fraction(Left, LeftMax);
    public float RightFraction => Fraction(Right, RightMax);

    /// <summary>The sum of the six, last on its page.</summary>
    public bool IsTotal => Label == MonComparison.Total;

    /// <summary>
    /// How far one side is ahead, 1 at most: over 0 for the left one, under 0 for the right one, 0 when
    /// none is. The smallest difference already counts for 0.3, or it couldn't be seen.
    /// </summary>
    public float Lead => Edge is not (CompareEdge.Left or CompareEdge.Right) || Left is not { } a || Right is not { } b ? 0
        : (a > b ? 1 : -1) * Math.Clamp(Math.Abs(a - b) / (float)Math.Max(1, Full), 0.3f, 1f);

    private static float Fraction(int? value, int max) =>
        value is { } v && max > 0 ? Math.Clamp(v / (float)max, 0f, 1f) : 0f;
}

/// <summary>One page of the comparison: text rows or paired numbers.</summary>
public sealed record CompareSection(ComparePage Page, string Title, IReadOnlyList<CompareRow> Rows, IReadOnlyList<CompareBar> Bars)
{
    /// <summary>Both sides count on one scale: DVs against IVs, or Awakening Values against EVs, don't.</summary>
    public bool OneScale { get; init; } = true;

    public int Differences => Rows.Count(r => r.Differs) + Bars.Count(b => b.Edge is CompareEdge.Left or CompareEdge.Right);
}

/// <summary>Who one side is. An egg is an "Egg": its level and types stay hidden.</summary>
/// <param name="Level">Null for an egg.</param>
/// <param name="Types">None for an egg.</param>
public sealed record CompareHead(string Name, bool IsEgg, bool Shiny, int Gender, int? Level, IReadOnlyList<int> Types,
    string Where, string Format, int Generation, SpriteLook Look, bool? Legal)
{
    public static CompareHead Of(MonSummary s, string where) =>
        new(MonComparison.NameOf(s), s.IsEgg, s.IsShiny, s.IsEgg ? 2 : s.Gender, s.IsEgg ? null : s.Level, s.IsEgg ? [] : s.Types,
            where, s.Format, s.Generation, s.Look, s.Legal);
}

/// <summary>Both sides' six stats at one level.</summary>
public sealed record CompareStats(int Level, IReadOnlyList<int> Left, IReadOnlyList<int> Right);

/// <summary>Two moves standing across from each other; <c>Shared</c>: both know this one.</summary>
public sealed record CompareMoves(SummaryMove? Left, SummaryMove? Right, bool Shared);

/// <summary>Two Pokémon side by side, from any two formats (a save slot and a Bank entry,
/// Gen 3 against Gen 8): every value read from each one's own summary, nothing invented.</summary>
public sealed record MonComparison(CompareHead Left, CompareHead Right, IReadOnlyList<CompareSection> Sections)
{
    /// <summary>What a side shows for a value its format does not keep.</summary>
    public const string Missing = "—";
    public const string Total = "Total";

    public static readonly IReadOnlyList<string> StatLabels = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];

    public CompareSection this[ComparePage page] => Sections[(int)page];

    public int Differences => Sections.Sum(s => s.Differences);

    /// <summary>The level the Stats page counts at, or null when each stands at its own.</summary>
    public int? StatsLevel { get; init; }

    /// <summary>The four rows of Moves: those both know first, then the others across from each other.</summary>
    public IReadOnlyList<CompareMoves> MovePairs { get; init; } = [];

    /// <summary>The same Pokémon twice, down to the last value.</summary>
    public bool Copies { get; init; }

    /// <summary>The base stats have something to say: another species or form, or another game's numbers.</summary>
    public bool ShowsBase { get; init; }

    /// <summary>The name doesn't say the species, or the two aren't of one: Profile starts with it.</summary>
    public bool ShowsSpecies { get; init; }

    /// <summary>The pages there are, in their order.</summary>
    public IReadOnlyList<ComparePage> Pages => PagesFor(ShowsBase);

    public static IReadOnlyList<ComparePage> PagesFor(bool withBase) =>
        [.. Enum.GetValues<ComparePage>().Where(p => withBase || p != ComparePage.Base)];

    /// <summary>Compares <paramref name="left"/> with <paramref name="right"/>; the where-strings
    /// say where each lives ("Black, Box 1", "Bank, Box 3").</summary>
    /// <param name="stats">Their stats at one level; without them each keeps those of its own.</param>
    public static MonComparison Build(MonSummary left, string leftWhere, MonSummary right, string rightWhere, CompareStats? stats = null)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var pairs = Pair(left.AllMoves, right.AllMoves);
        var ivs = left.Caps.IvMax == right.Caps.IvMax;
        var effort = left.Effort.Kind == right.Effort.Kind;
        var most = left.Effort.Most >= right.Effort.Most ? left.Effort : right.Effort;
        var built = new MonComparison(CompareHead.Of(left, leftWhere), CompareHead.Of(right, rightWhere),
        [
            new(ComparePage.Profile, "Profile", Profile(left, right), []),
            new(ComparePage.IVs, IvTitle([left, right]), [], Numbers(left.IVs, right.IVs, left.Caps.IvMax, right.Caps.IvMax, 31, 60, ivs)) { OneScale = ivs },
            new(ComparePage.EVs, EffortTitle([left, right]), [], Numbers(left.Effort.Values, right.Effort.Values, left.Effort.Most, right.Effort.Most,
                most.Most, MostInAll(most), effort)) { OneScale = effort },
            new(ComparePage.Stats, "Stats", [], Numbers(stats?.Left ?? left.Stats, stats?.Right ?? right.Stats, null, null, 150, 400, true, left, right)),
            new(ComparePage.Base, "Base", [], Numbers(BaseOf(left), BaseOf(right), 255, 255, 150, 400, true)),
            new(ComparePage.Moves, "Moves", [.. pairs.Select((p, i) => new CompareRow($"Move {i + 1}", p.Left?.Name ?? Missing, p.Right?.Name ?? Missing,
                p.Shared || (p.Left is null && p.Right is null) ? CompareEdge.Same : CompareEdge.Differs))], []),
            new(ComparePage.Origin, "Origin", Origin(left, right), []),
        ])
        {
            StatsLevel = stats?.Level ?? (left.Level == right.Level && !left.IsEgg && !right.IsEgg ? left.Level : null),
            MovePairs = pairs,
            ShowsBase = !left.IsEgg && !right.IsEgg && OtherBase(left, right),
            ShowsSpecies = Hides(left) || Hides(right) || left.Species != right.Species,
        };
        return built with { Copies = built.Differences == 0 && left.Format == right.Format && Twins(left, right) };
    }

    /// <summary>What a Pokémon is called here: an egg doesn't say what is in it.</summary>
    public static string NameOf(MonSummary s) => s.IsEgg ? "Egg" : s.DisplayName;

    /// <summary>What the IVs' page is called: Game Boy games have DVs.</summary>
    public static string IvTitle(IReadOnlyList<MonSummary> mons) => mons.All(m => m.ClassicTraining) ? "DVs" : "IVs";

    /// <summary>What the EVs' page is called, by what the games of all of them keep.</summary>
    public static string EffortTitle(IReadOnlyList<MonSummary> mons) => mons.Select(m => m.Effort.Kind).Distinct().ToArray() switch
    {
        [EffortKind.StatExp] => "Exp",
        [EffortKind.Awakening] => "AVs",
        [EffortKind.Levels] => "Grit",
        _ => "EVs",
    };

    /// <summary>What a whole training adds up to: 510 EVs, and all six at their most where nothing limits the sum.</summary>
    internal static int MostInAll(EffortInfo effort) => effort.Kind == EffortKind.Evs ? 510 : effort.Most * 6;

    /// <summary>Whether two of them have other base stats, by species, by form or by game.</summary>
    public static bool OtherBase(MonSummary a, MonSummary b) => a.Species != b.Species || a.Form != b.Form || !a.BaseStats.SequenceEqual(b.BaseStats);

    private static bool Hides(MonSummary s) => !s.IsEgg && !string.Equals(s.DisplayName, s.SpeciesName, StringComparison.OrdinalIgnoreCase);

    // Two of one hatch or catch share their personality value; the Game Boy games keep none.
    private static bool Twins(MonSummary l, MonSummary r) => (l.Fields?.Pid, r.Fields?.Pid) switch
    {
        ({ } a, { } b) => a == b,
        _ => !l.IsEgg && !r.IsEgg,
    };

    private static IReadOnlyList<int> BaseOf(MonSummary s) => s.IsEgg ? [] : s.BaseStats;

    private static List<CompareRow> Profile(MonSummary l, MonSummary r) =>
    [
        Text("Species", SpeciesOf(l), SpeciesOf(r)),
        Text("Form", FormOf(l), FormOf(r)),
        Text("Color", ColourOf(l), ColourOf(r)),
        Number("Level", l.IsEgg ? null : l.Level, r.IsEgg ? null : r.Level),
        Text("Nature", NatureOf(l), NatureOf(r)),
        Text("Ability", AbilityOf(l), AbilityOf(r)),
        Text("Item", ItemOf(l), ItemOf(r)),
        Text("Ball", BallOf(l), BallOf(r)),
    ];

    /// <summary>Those both know, in the first one's order, then what is left of each, in its own.</summary>
    private static List<CompareMoves> Pair(IReadOnlyList<SummaryMove> left, IReadOnlyList<SummaryMove> right)
    {
        var theirs = right.ToList();
        var pairs = new List<CompareMoves>(4);
        var mine = new List<SummaryMove>(4);
        foreach (var move in left)
        {
            if (theirs.Find(move.Is) is not { } same) { mine.Add(move); continue; }
            theirs.Remove(same);
            pairs.Add(new(move, same, true));
        }
        for (var i = 0; pairs.Count < 4 || i < Math.Max(mine.Count, theirs.Count); i++)
            pairs.Add(new(mine.ElementAtOrDefault(i), theirs.ElementAtOrDefault(i), false));
        return pairs;
    }

    private static List<CompareRow> Origin(MonSummary l, MonSummary r) =>
    [
        Text("OT", TrainerOf(l), TrainerOf(r)),
        Text("ID", IdOf(l), IdOf(r)),
        Text("Game", GameOf(l), GameOf(r)),
        Text("Met at", MetAtOf(l), MetAtOf(r)),
        Text("Met on", MetOnOf(l), MetOnOf(r)),
        Number("Ribbons", RibbonsOf(l), RibbonsOf(r)),
        Text("Legality", VerdictOf(l), VerdictOf(r)),
    ];

    /// <summary>The six and their sum; the sum is ranked only when the six are.</summary>
    /// <param name="leftMax">What each side is measured against; null for one shared by both, a little above the larger.</param>
    private static List<CompareBar> Numbers(IReadOnlyList<int> a, IReadOnlyList<int> b, int? leftMax, int? rightMax, int full, int totalFull,
        bool oneScale, MonSummary? leftNature = null, MonSummary? rightNature = null)
    {
        var bars = new List<CompareBar>(7);
        for (var i = 0; i < 7; i++)
        {
            var total = i == 6;
            int? x = a.Count == 6 ? total ? a.Sum() : a[i] : null;
            int? y = b.Count == 6 ? total ? b.Sum() : b[i] : null;
            var shared = (int)MathF.Ceiling(Math.Max(x ?? 0, y ?? 0) * 1.15f);
            bars.Add(new(total ? Total : StatLabels[i], x, y, total ? shared : leftMax ?? shared, total ? shared : rightMax ?? shared,
                oneScale ? Edge(x, y) : CompareEdge.None, Mark(leftNature, i), Mark(rightNature, i), total ? totalFull : full));
        }
        return bars;
    }

    private static int Mark(MonSummary? s, int stat) => s is null ? 0 : s.StatNatureUp == stat && s.StatNatureDown != stat ? 1
        : s.StatNatureDown == stat && s.StatNatureUp != stat ? -1 : 0;

    private static CompareRow Text(string label, string a, string b) => new(label, a, b,
        a == Missing || b == Missing ? CompareEdge.None : string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ? CompareEdge.Same : CompareEdge.Differs);

    private static CompareRow Number(string label, int? left, int? right) => new(label, Said(left), Said(right), Edge(left, right));

    /// <summary>Which of two numbers is higher; None when either is not stored.</summary>
    public static CompareEdge Edge(int? left, int? right) => (left, right) switch
    {
        ({ } a, { } b) when a > b => CompareEdge.Left,
        ({ } a, { } b) when a < b => CompareEdge.Right,
        ({ }, { }) => CompareEdge.Same,
        _ => CompareEdge.None,
    };

    // ── What one Pokémon says on a row, the same words for two or for six ──

    /// <summary>A number as it is shown, "—" when there is none.</summary>
    public static string Said(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? Missing;

    private static string Blank(string? value) => string.IsNullOrWhiteSpace(value) ? Missing : value;

    internal static string SpeciesOf(MonSummary s) => s.IsEgg ? Missing : Blank(s.SpeciesName);
    internal static string FormOf(MonSummary s) => s.IsEgg ? Missing : s.FormName is { Length: > 0 } f ? f : s.Form == 0 ? "Base" : $"#{s.Form}";
    internal static string ColourOf(MonSummary s) => s.IsShiny ? "Shiny" : "Normal";
    internal static string NatureOf(MonSummary s) => Blank(s.StatNatureName);
    internal static string AbilityOf(MonSummary s) => s.IsEgg ? Missing : Blank(s.AbilityName);

    // Gen 1 keeps no held item (that byte is the catch rate).
    internal static string ItemOf(MonSummary s) => s.IsEgg || s.Generation <= 1 ? Missing : s.HeldItemName ?? "None";

    // Before Gen 3 the ball is not stored (Gen 2 Crystal keeps only some met data, no ball).
    internal static string BallOf(MonSummary s) => s.Generation < 3 && s.Ball <= 0 ? Missing : Blank(s.BallName);

    internal static string TrainerOf(MonSummary s) => Blank(s.OriginalTrainer);
    internal static string IdOf(MonSummary s) => s.TrainerId is null ? Missing : Blank(s.Met?.Ids.TidText);
    internal static string GameOf(MonSummary s) => Blank(s.Met?.VersionName);

    // A game that keeps no place answers its number, 0.
    internal static string MetAtOf(MonSummary s) => s.Met is { MetLocation: 0 } && s.Met.MetLocationName is "" or "#0" or "(None)" ? Missing : Blank(s.Met?.MetLocationName);
    internal static string MetOnOf(MonSummary s) => s.Met is { SupportsMetDate: true, MetDate: { Length: > 0 } date } ? date : Missing;

    // Ribbons arrived in Gen 3.
    internal static int? RibbonsOf(MonSummary s) => s.Generation < 3 || !s.KeepsRibbons ? null : s.RibbonCount;

    internal static string VerdictOf(MonSummary s) => s.Legal switch { true => "Legal", false => "Illegal", null => Missing };
}
