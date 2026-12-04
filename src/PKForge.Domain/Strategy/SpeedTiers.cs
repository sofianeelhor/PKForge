using System.Globalization;

namespace PKForge.Domain.Strategy;

/// <summary>A speed to compare against: a common Pokémon of the format as it is usually built.</summary>
/// <param name="Basis">How it was built, e.g. "Jolly 252" or "Choice Scarf".</param>
public sealed record SpeedBenchmark(SpeciesForm Mon, string Basis, int Speed, double Usage, bool Scarf = false);

/// <summary>Where one speed lands among the benchmarks: the closest ones it beats, ties and loses to.</summary>
public sealed record SpeedPlacement(int Speed, IReadOnlyList<SpeedBenchmark> Outspeeds, IReadOnlyList<SpeedBenchmark> Ties,
    IReadOnlyList<SpeedBenchmark> OutspedBy, int BeatenCount, int Total);

/// <summary>The Speed EVs needed to move first against a target, and what it costs.</summary>
/// <param name="Reachable">False when even 252 (or 255) Speed EVs do not get there with this nature.</param>
/// <param name="SpeedEv">The fewest Speed EVs that beat the target (a multiple of 4).</param>
/// <param name="EVs">The whole spread after the change (display order), with any excess over the
/// total cap taken from the other stats, largest first.</param>
/// <param name="NeedsMint">Only a Speed-raising nature gets there (the plan assumes one).</param>
public sealed record OutspeedPlan(bool Reachable, int Target, int SpeedEv, int Speed, IReadOnlyList<int> EVs,
    IReadOnlyList<int> Before, bool NeedsMint, string Summary);

/// <summary>
/// Speed numbers: the stat formula of each era, the format's common speeds, and the fewest EVs
/// to outspeed a target. Pure arithmetic over base stats; IVs are taken at 31 for the
/// benchmarks (usage statistics do not record IVs) and the screens say so.
/// </summary>
public static class SpeedTiers
{
    private const int Spe = 5;

    /// <summary>
    /// The Speed stat. Gen 3+: ((2·Base + IV + EV/4)·Lv/100 + 5) × nature. Gen 1-2: IVs are
    /// Showdown's 0-30 scale (DV × 2) and EVs stand for stat experience the same way (252 = max).
    /// </summary>
    /// <param name="natureTenths">11 for a Speed-raising nature, 9 for a lowering one, 10 otherwise.</param>
    public static int Stat(int generation, int baseSpeed, int iv, int ev, int level, int natureTenths = 10)
    {
        level = Math.Clamp(level, 1, 100);
        ev = Math.Clamp(ev, 0, 255);
        if (generation <= 2)
        {
            var dv = Math.Clamp(iv, 0, 31) / 2;
            return ((baseSpeed + dv) * 2 + ev / 4) * level / 100 + 5;
        }
        var core = (2 * baseSpeed + Math.Clamp(iv, 0, 31) + ev / 4) * level / 100 + 5;
        return core * natureTenths / 10;
    }

    /// <summary>Speed tenths of a nature id (11, 10 or 9).</summary>
    public static int NatureTenths(int? nature) => nature is { } n ? NatureFacts.Multiplier(n, Spe) : 10;

    /// <summary>
    /// The format's common speeds: for each of the <paramref name="top"/> most used Pokémon, its most
    /// common spread at the format's level, and a Choice Scarf line when a tenth or more carry one.
    /// </summary>
    public static IReadOnlyList<SpeedBenchmark> Benchmarks(StrategyFormat format, IReadOnlyList<UsageEntry> usage,
        Func<SpeciesForm, BaseStats?> baseStats, int top = 40)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(baseStats);
        var list = new List<SpeedBenchmark>();
        foreach (var entry in usage.Take(top))
        {
            if (baseStats(entry.Mon) is not { } stats) continue;
            var spread = entry.Spreads.Count > 0 ? entry.Spreads[0].Value : null;
            var ev = spread?.EVs[Spe] ?? (format.Generation <= 2 ? 252 : 0);
            var tenths = format.Generation <= 2 || spread is null ? 10 : NatureTenths(spread.Nature);
            var speed = Stat(format.Generation, stats.Spe, 31, ev, format.Level, tenths);
            var basis = format.Generation <= 2 ? "max" : $"{NatureWord(tenths)}{ev} EVs";
            list.Add(new SpeedBenchmark(entry.Mon, basis, speed, entry.Usage));
            var scarf = entry.Items.FirstOrDefault(i => i.Value == "Choice Scarf");
            if (scarf.Value is not null && scarf.Part >= 0.1)
                list.Add(new SpeedBenchmark(entry.Mon, $"Choice Scarf, {NatureWord(tenths)}{ev} EVs", speed * 3 / 2, entry.Usage * scarf.Part, Scarf: true));
        }
        list.Sort((a, b) => b.Speed != a.Speed ? b.Speed.CompareTo(a.Speed) : b.Usage.CompareTo(a.Usage));
        return list;
    }

    private static string NatureWord(int tenths) => tenths switch { 11 => "+Spe ", 9 => "−Spe ", _ => "" };

    /// <summary>Where <paramref name="speed"/> sits: up to <paramref name="near"/> closest on each side.</summary>
    public static SpeedPlacement Place(int speed, IReadOnlyList<SpeedBenchmark> benchmarks, SpeciesForm? self = null, int near = 3)
    {
        ArgumentNullException.ThrowIfNull(benchmarks);
        var others = benchmarks.Where(b => self is null || b.Mon != self.Value).ToList();
        var faster = others.Where(b => b.Speed > speed).OrderBy(b => b.Speed).Take(near).ToList();
        var ties = others.Where(b => b.Speed == speed).ToList();
        var slower = others.Where(b => b.Speed < speed).OrderByDescending(b => b.Speed).Take(near).ToList();
        return new SpeedPlacement(speed, slower, ties, faster, others.Count(b => b.Speed < speed), others.Count);
    }

    /// <summary>
    /// The fewest Speed EVs that make this Pokémon strictly faster than <paramref name="target"/> at
    /// <paramref name="level"/>. EVs above the total cap come off the other stats (largest first).
    /// When its nature cannot get there and <paramref name="mintAllowed"/>, the plan assumes a Speed mint.
    /// </summary>
    public static OutspeedPlan PlanOutspeed(int generation, int baseSpeed, int iv, int level, int natureTenths,
        IReadOnlyList<int> evs, int target, int evMax, int evTotal, bool mintAllowed, string targetName)
    {
        ArgumentNullException.ThrowIfNull(evs);
        var before = evs.Count == 6 ? evs.ToArray() : new int[6];
        var now = Stat(generation, baseSpeed, iv, before[Spe], level, natureTenths);
        if (now > target)
            return new OutspeedPlan(true, target, before[Spe], now, before, before, false,
                $"It already outspeeds {targetName}: {now} vs {target}. Nothing to change.");
        var needsMint = false;
        var need = Need(natureTenths);
        if (need < 0 && mintAllowed && natureTenths < 11)
        {
            need = Need(11);
            needsMint = need >= 0;
        }
        if (need < 0)
        {
            var best = Stat(generation, baseSpeed, iv, evMax, level, natureTenths);
            return new OutspeedPlan(false, target, evMax, best, before, before, false,
                $"Even {evMax} Speed EVs reach only {best}, not more than {targetName}'s {target}.");
        }

        need = Math.Max(need, before[Spe]); // never takes Speed EVs away
        var after = before.ToArray();
        after[Spe] = need;
        var excess = after.Sum() - evTotal;
        while (excess > 0)
        {
            // Take from the largest other stat, four at a time so nothing is wasted.
            var from = Enumerable.Range(0, 6).Where(i => i != Spe && after[i] > 0).OrderByDescending(i => after[i]).ThenBy(i => i).First();
            var cut = Math.Min(after[from], (excess + 3) / 4 * 4);
            after[from] -= cut;
            excess -= cut;
        }
        var speed = Stat(generation, baseSpeed, iv, need, level, needsMint ? 11 : natureTenths);
        var changes = Enumerable.Range(0, 6).Where(i => after[i] != before[i])
            .Select(i => $"{NatureFacts.StatNames[i]} {before[i]} → {after[i]}");
        var parts = changes.ToList();
        if (needsMint) parts.Add("a Speed-raising mint");
        var summary = $"{Capitalize(string.Join(", ", parts))}: {speed} Speed vs {targetName}'s {target}.";
        return new OutspeedPlan(true, target, need, speed, after, before, needsMint, summary);

        int Need(int tenths)
        {
            for (var ev = 0; ev <= evMax; ev += 4)
                if (Stat(generation, baseSpeed, iv, ev, level, tenths) > target) return ev;
            return evMax % 4 != 0 && Stat(generation, baseSpeed, iv, evMax, level, tenths) > target ? evMax : -1;
        }
    }

    public static string Format(int speed) => speed.ToString(CultureInfo.InvariantCulture);

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>
    /// The Speed-raising mint for a Pokémon: it keeps the stat its nature already lowers (Adamant
    /// becomes Jolly), and a neutral one gives up whichever attack it trains less (Timid or Jolly).
    /// </summary>
    public static int SpeedMint(int nature, IReadOnlyList<int> evs)
    {
        ArgumentNullException.ThrowIfNull(evs);
        // Natures are numbered raised × 5 + lowered, in the order Atk, Def, Spe, SpA, SpD.
        const int speedRow = 2 * 5;
        var lowered = NatureFacts.IsValid(nature) && !NatureFacts.IsNeutral(nature) && nature % 5 != 2 ? nature % 5 : -1;
        if (lowered < 0) lowered = evs.Count == 6 && evs[1] > evs[3] ? 3 : 0;
        return speedRow + lowered;
    }
}
