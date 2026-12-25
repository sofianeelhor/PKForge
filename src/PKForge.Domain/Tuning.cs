namespace PKForge.Domain;

/// <summary>What fills a stat over time in a game: EVs, the Stat Exp of the Game Boy games, Let's Go's AVs, Legends: Arceus' Grit.</summary>
public enum TrainingKind { EVs, StatExp, Awakening, Grit }

/// <summary>What a stat is made of, on top of its species' base.</summary>
public enum TunePart { Level, Nature, IVs, Training }

/// <summary>The numbers a Pokémon's six stats come from. Lists are in display order (HP/Atk/Def/SpA/SpD/Spe).</summary>
public sealed record TuneValues(int Level, int Nature, IReadOnlyList<int> IVs, IReadOnlyList<int> Training)
{
    /// <summary>The numbers a slot holds, with what trains it in its game: AVs and Grit are kept apart from the EVs.</summary>
    public static TuneValues Of(ISaveEngineSession session, int box, int slot, EntityDetail detail, TrainingKind kind)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(detail);
        return new(detail.Level, detail.Nature, detail.IVs, kind switch
        {
            TrainingKind.Awakening => session.GetPotential(box, slot).Awakening,
            TrainingKind.Grit => session.GetPotential(box, slot).Ganbaru,
            _ => detail.EVs,
        });
    }

    /// <summary>Same numbers, whichever lists hold them.</summary>
    public bool Matches(TuneValues other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Level == other.Level && Nature == other.Nature && IVs.SequenceEqual(other.IVs) && Training.SequenceEqual(other.Training);
    }

    public IReadOnlyList<int> Of(TunePart part) => part switch
    {
        TunePart.IVs => IVs,
        TunePart.Training => Training,
        _ => throw new ArgumentOutOfRangeException(nameof(part)),
    };

    public TuneValues With(TunePart part, IReadOnlyList<int> values) => part switch
    {
        TunePart.IVs => this with { IVs = values },
        TunePart.Training => this with { Training = values },
        _ => throw new ArgumentOutOfRangeException(nameof(part)),
    };
}

/// <summary>What was changed, as a session takes it: only what differs. AVs and Grit go second, since the IVs say how much Grit fits.</summary>
public sealed record TuneChange(EntityEdit? Edit, PotentialEdit? Potential)
{
    /// <summary>
    /// The way from some numbers to others. An unchanged level would lose the points it has over that level, an
    /// unchanged nature its personality: neither is handed back.
    /// </summary>
    public static TuneChange Between(TuneLimits limits, TuneValues before, TuneValues after, bool dropsEVs = false)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        int[]? ivs = after.IVs.SequenceEqual(before.IVs) ? null : [.. after.IVs], training = after.Training.SequenceEqual(before.Training) ? null : [.. after.Training];
        var edit = new EntityEdit(Level: after.Level == before.Level ? null : after.Level, Nature: after.Nature == before.Nature ? null : after.Nature, IVs: ivs,
            EVs: limits.Kind is TrainingKind.EVs or TrainingKind.StatExp ? training : dropsEVs ? [0, 0, 0, 0, 0, 0] : null);
        return new(edit == new EntityEdit() ? null : edit, training is null ? null : limits.Kind switch
        {
            TrainingKind.Awakening => new PotentialEdit(Awakening: training),
            TrainingKind.Grit => new PotentialEdit(Ganbaru: training),
            _ => null,
        });
    }
}

/// <summary>What the Game Boy games read from the DVs, next to the stats.</summary>
public sealed record TuneSide(bool Shiny, int Gender, int Form);

/// <summary>Grit effort levels of Legends: Arceus.</summary>
public static class GritMath
{
    public const int Top = 10;

    /// <summary>The most Grit a stat takes: a high IV already counts for some of the ten levels.</summary>
    public static int Most(int iv) => Top - iv switch { >= 31 => 3, >= 26 => 2, >= 20 => 1, _ => 0 };
}

/// <summary>
/// What the open game lets the player change on one Pokémon, and how far. A reason ("Only in a box")
/// means that part is only shown; the session refuses to write it.
/// </summary>
public sealed record TuneLimits(TrainingKind Kind, int IvMax, int TrainingMax, int? TrainingTotal, int Step)
{
    public string? LevelWhy { get; init; }
    public string? NatureWhy { get; init; }
    public string? IvWhy { get; init; }
    public string? TrainingWhy { get; init; }

    /// <summary>False in Generations 1 and 2.</summary>
    public bool HasNature { get; init; } = true;

    /// <summary>False when this game's IVs and training can't be read: the zeros of the record mean nothing.</summary>
    public bool ValuesKnown { get; init; } = true;

    /// <summary>The IVs each stat can have, when the game keeps only a few.</summary>
    public IReadOnlyList<IReadOnlyList<int>>? IvChoices { get; init; }

    /// <summary>The Game Boy rules: the HP DV comes from the four others, and one Special stands for both Sp. Atk and Sp. Def.</summary>
    public bool GameBoy { get; init; }

    public int MetLevel { get; init; }

    /// <summary>EVs a Let's Go Pokémon holds although its game has none, and which make it illegal.</summary>
    public bool StrayEVs { get; init; }

    /// <summary>Stats Hyper Training counts as 31, whatever their IV.</summary>
    public IReadOnlyList<bool> Trained { get; init; } = [false, false, false, false, false, false];

    public const string OnlyInABox = "Only in a box";
    public const string NoIVs = "This game keeps no IVs.";
    public const string CantRead = "PKForge can't read these.";
    public const string NotHere = "This game doesn't let PKForge change it.";

    public static TuneLimits For(int generation, TrainingCaps caps)
    {
        ArgumentNullException.ThrowIfNull(caps);
        return generation <= 2
            ? new(TrainingKind.StatExp, caps.IvMax, caps.EvMax, null, 2560) { HasNature = false, GameBoy = true }
            : new(TrainingKind.EVs, caps.IvMax, caps.EvMax, 510, 4);
    }

    public static TuneLimits Awakening { get; } = new(TrainingKind.Awakening, 31, 200, null, 1);
    public static TuneLimits Grit { get; } = new(TrainingKind.Grit, 31, GritMath.Top, null, 1);

    public string? Why(TunePart part) => part switch
    {
        TunePart.Level => LevelWhy,
        TunePart.Nature => NatureWhy,
        TunePart.IVs => IvWhy,
        _ => TrainingWhy,
    };

    /// <summary>Whether a stat has a number of its own to turn. In the Game Boy games the HP DV and Sp. Def only follow.</summary>
    public bool Turns(TunePart part, int stat) =>
        Why(part) is null && !(GameBoy && (stat == 4 || (stat == 0 && part == TunePart.IVs)))
        && (part != TunePart.IVs || IvChoices is not { } choices || choices[stat].Count > 1);

    /// <summary>The most one stat can hold on its own. EVs stop at 252 where the game stores 255: the last three change nothing.</summary>
    public int Most(TunePart part, int stat, TuneValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return part switch
        {
            TunePart.IVs => IvChoices?[stat].Max() ?? IvMax,
            _ => Kind switch
            {
                TrainingKind.EVs => Math.Min(TrainingMax, 252),
                TrainingKind.Grit => GritMath.Most(values.IVs[stat]),
                _ => TrainingMax,
            },
        };
    }

    /// <summary>What is still to give, null where nothing is shared; below zero when there is too much.</summary>
    public int? Left(TuneValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return TrainingTotal - values.Training.Sum();
    }

    /// <summary>The six maximums together.</summary>
    public int Whole(TunePart part, TuneValues values) =>
        part == TunePart.Training && TrainingTotal is { } total ? total : Enumerable.Range(0, 6).Sum(stat => Most(part, stat, values));

    /// <summary>All four parts held by the same reason, or free when it is null.</summary>
    public TuneLimits Locked(string? why) => this with { LevelWhy = why, NatureWhy = why, IvWhy = why, TrainingWhy = why };
}

/// <summary>
/// One Pokémon's stat calculator: its game's own formula, with every number it reads replaceable.
/// Works on a copy; the slot is never touched.
/// </summary>
public interface IStatBench
{
    /// <summary>What the Pokémon holds.</summary>
    TuneValues Stored { get; }
    TuneLimits Limits { get; }

    /// <summary>The nature a mint gave its stats, when it isn't its own: its nature then changes no stat.</summary>
    int? Mint { get; }

    /// <summary>The six stats (display order). The IVs are taken as they are, Hyper Training left out.</summary>
    IReadOnlyList<int> Compute(int level, int nature, IReadOnlyList<int> ivs, IReadOnlyList<int> training);

    /// <summary>What the DVs also decide in the Game Boy games; elsewhere what is stored.</summary>
    TuneSide Side(TuneValues values);

    /// <summary>The least training its level gives it by itself (Let's Go), or null.</summary>
    IReadOnlyList<int>? Least(TuneValues values);
}

/// <summary>The calculator of a ROM hack's Pokémon: Generation 3's formula over the hack's own base stats.</summary>
public sealed class FormulaBench(BaseStats bases, TuneValues stored, TuneLimits limits, TuneSide side) : IStatBench
{
    public TuneValues Stored => stored;
    public TuneLimits Limits => limits;
    public int? Mint => null;
    public IReadOnlyList<int> Compute(int level, int nature, IReadOnlyList<int> ivs, IReadOnlyList<int> training) =>
        NatureStatMath.Compute(bases, level, ivs, training, nature);
    public TuneSide Side(TuneValues values) => side;
    public IReadOnlyList<int>? Least(TuneValues values) => null;
}

/// <summary>The arithmetic of tuning a Pokémon, the same for every game.</summary>
public static class TuneMath
{
    private const int Stats6 = 6;
    private static readonly int[] None = new int[Stats6];

    /// <summary>The six stats with these numbers, Hyper Training and mint counted as the game does.</summary>
    public static IReadOnlyList<int> Stats(this IStatBench bench, TuneValues values)
    {
        ArgumentNullException.ThrowIfNull(bench);
        ArgumentNullException.ThrowIfNull(values);
        return bench.Compute(values.Level, bench.Mint ?? values.Nature, Counted(bench, values.IVs), values.Training);
    }

    private static int[] Counted(IStatBench bench, IReadOnlyList<int> ivs) =>
        [.. ivs.Select((iv, stat) => bench.Limits.Trained[stat] ? bench.Limits.IvMax : iv)];

    /// <summary>
    /// What each part brings to each stat: the level and the base first, then nature, IVs and training, with
    /// <paramref name="tuned"/> counted last. Each share is the difference it makes, so the four add up to the stat.
    /// </summary>
    public static IReadOnlyDictionary<TunePart, int[]> Shares(IStatBench bench, TuneValues values, TunePart tuned)
    {
        ArgumentNullException.ThrowIfNull(bench);
        ArgumentNullException.ThrowIfNull(values);
        var (nature, ivs, training) = (0, (IReadOnlyList<int>)None, (IReadOnlyList<int>)None);
        var before = bench.Compute(values.Level, nature, ivs, training);
        var shares = new Dictionary<TunePart, int[]> { [TunePart.Level] = [.. before] };
        foreach (var part in ((TunePart[])[TunePart.Nature, TunePart.IVs, TunePart.Training]).OrderBy(part => part == tuned))
        {
            switch (part)
            {
                case TunePart.Nature: nature = bench.Mint ?? values.Nature; break;
                case TunePart.IVs: ivs = Counted(bench, values.IVs); break;
                default: training = values.Training; break;
            }
            var after = bench.Compute(values.Level, nature, ivs, training);
            shares[part] = [.. after.Select((stat, i) => stat - before[i])];
            before = after;
        }
        return shares;
    }

    /// <summary>The most each stat reaches at this level and nature, alone: the best IV and all the training it takes.</summary>
    public static IReadOnlyList<int> Best(IStatBench bench, TuneValues values)
    {
        ArgumentNullException.ThrowIfNull(bench);
        ArgumentNullException.ThrowIfNull(values);
        var limits = bench.Limits;
        var full = values with { IVs = [.. Enumerable.Range(0, Stats6).Select(stat => limits.Most(TunePart.IVs, stat, values))] };
        return bench.Compute(values.Level, bench.Mint ?? values.Nature, full.IVs,
            [.. Enumerable.Range(0, Stats6).Select(stat => limits.Most(TunePart.Training, stat, full))]);
    }

    /// <summary>The value one press away: EVs and Stat Exp land on a multiple of their step, and no further than what is left to give.</summary>
    public static int Step(TuneLimits limits, TuneValues values, TunePart part, int stat, int by)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(values);
        var now = values.Of(part)[stat];
        if (by == 0 || !limits.Turns(part, stat)) return now;
        if (part == TunePart.IVs && limits.IvChoices is { } choices)
            return by > 0 ? choices[stat].Where(iv => iv > now).DefaultIfEmpty(now).Min() : choices[stat].Where(iv => iv < now).DefaultIfEmpty(now).Max();
        var step = part == TunePart.IVs ? 1 : limits.Step;
        var times = Math.Abs(by);
        var next = by > 0 ? now - now % step + step * times : (now + step - 1) / step * step - step * times;
        return by > 0 ? Math.Max(now, Math.Min(next, Reach(limits, values, part, stat))) : Math.Max(0, next);
    }

    /// <summary>A number turned in place: one press away (1, -1), or straight to the most it can take now (2) or to its least (-2).</summary>
    public static int Turn(TuneLimits limits, TuneValues values, TunePart part, int stat, int by)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(values);
        var now = values.Of(part)[stat];
        if (!limits.Turns(part, stat)) return now;
        return by switch { 2 => Math.Max(now, Reach(limits, values, part, stat)), -2 => Least(limits, part, stat), _ => Step(limits, values, part, stat, by) };
    }

    /// <summary>The most this stat can go to now, with what the other five leave.</summary>
    public static int Reach(TuneLimits limits, TuneValues values, TunePart part, int stat)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(values);
        var most = limits.Most(part, stat, values);
        if (part != TunePart.Training || limits.Left(values) is not { } left) return most;
        return Math.Min(most, values.Training[stat] + Math.Max(0, left));
    }

    /// <summary>
    /// Where a fresh press lands at an end: from the stat's own most to nothing, from nothing to the most that is left.
    /// Null when it isn't at that end, or when only what is left stops it.
    /// </summary>
    public static int? Round(TuneLimits limits, TuneValues values, TunePart part, int stat, int by)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(values);
        if (!limits.Turns(part, stat)) return null;
        var now = values.Of(part)[stat];
        if (by > 0) return now >= limits.Most(part, stat, values) && now > 0 ? Least(limits, part, stat) : null;
        var reach = Reach(limits, values, part, stat);
        return now <= Least(limits, part, stat) && reach > now ? reach : null;
    }

    private static int Least(TuneLimits limits, TunePart part, int stat) =>
        part == TunePart.IVs && limits.IvChoices is { } choices ? choices[stat].Min() : 0;

    /// <summary>The numbers with one of them changed, and what the game changes along with it.</summary>
    public static TuneValues Set(TuneLimits limits, TuneValues values, TunePart part, int stat, int value)
    {
        ArgumentNullException.ThrowIfNull(values);
        var list = values.Of(part).ToArray();
        list[stat] = value;
        return Follow(limits, values.With(part, list));
    }

    /// <summary>
    /// What follows by itself: in the Game Boy games Sp. Def is Sp. Atk and the HP DV is made of the lowest bit of the four
    /// others; in Legends: Arceus a better IV leaves less room for Grit.
    /// </summary>
    public static TuneValues Follow(TuneLimits limits, TuneValues values)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(values);
        if (limits.GameBoy)
        {
            var (iv, exp) = (values.IVs, values.Training);
            var hp = ((iv[1] & 1) << 3) | ((iv[2] & 1) << 2) | ((iv[5] & 1) << 1) | (iv[3] & 1);
            return values with { IVs = [hp, iv[1], iv[2], iv[3], iv[3], iv[5]], Training = [exp[0], exp[1], exp[2], exp[3], exp[3], exp[5]] };
        }
        return limits.Kind == TrainingKind.Grit
            ? values with { Training = [.. values.Training.Select((grit, stat) => Math.Min(grit, GritMath.Most(values.IVs[stat])))] }
            : values;
    }

    /// <summary>The least this stat's IV or training must be to end strictly above <paramref name="target"/>, or null when even its most doesn't.</summary>
    public static int? Need(IStatBench bench, TuneValues values, TunePart part, int stat, int target)
    {
        ArgumentNullException.ThrowIfNull(bench);
        ArgumentNullException.ThrowIfNull(values);
        var limits = bench.Limits;
        if (!limits.Turns(part, stat)) return null;
        // What is left to give doesn't count here: the caller says whether it is enough.
        var free = limits with { TrainingTotal = null };
        for (var at = values;;)
        {
            var now = at.Of(part)[stat];
            if (bench.Stats(at)[stat] > target) return now;
            var next = Step(free, at, part, stat, 1);
            if (next == now) return null;
            at = Set(free, at, part, stat, next);
        }
    }
}

/// <summary>Six values to take at once. <paramref name="Type"/> is the Hidden Power type they give.</summary>
public sealed record ReadySet(string Name, IReadOnlyList<int> Values, int? Type = null, bool Reachable = true)
{
    /// <summary>Takes off the EVs a Let's Go Pokémon shouldn't have, and leaves the rest.</summary>
    public bool DropsEVs { get; init; }
}

/// <summary>The sets offered ready-made, in display order (HP/Atk/Def/SpA/SpD/Spe).</summary>
public static class ReadySets
{
    private static readonly ReadySet[] Spreads =
    [
        new("Fast strong", [4, 252, 0, 0, 0, 252]),
        new("Fast special", [4, 0, 0, 252, 0, 252]),
        new("Bulky special", [252, 0, 0, 252, 4, 0]),
        new("Bulky strong", [252, 252, 0, 0, 4, 0]),
        new("Bulky fast", [252, 0, 4, 0, 0, 252]),
        new("Special wall", [252, 0, 4, 0, 252, 0]),
        new("Wall", [252, 0, 252, 0, 4, 0]),
        new("None at all", [0, 0, 0, 0, 0, 0]),
    ];

    /// <summary>EV spreads, or all and nothing where the six don't share a total.</summary>
    public static IReadOnlyList<ReadySet> Training(TuneLimits limits, TuneValues now)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(now);
        if (limits.Kind == TrainingKind.EVs) return Spreads;
        var most = Enumerable.Range(0, 6).Select(stat => limits.Most(TunePart.Training, stat, now)).ToArray();
        List<ReadySet> sets = [new(limits.Kind == TrainingKind.StatExp ? "All of it" : "All maxed", most), Spreads[^1]];
        if (limits.StrayEVs) sets.Add(new("Take its EVs off", now.Training) { DropsEVs = true });
        return sets;
    }

    /// <summary>
    /// The best IVs, the two battle classics that keep one at nothing, and each Hidden Power type reached from the IVs it has now.
    /// </summary>
    /// <param name="hiddenPower">The IVs that give a type (1-16) from the current ones, or null; null itself where the game has no Hidden Power.</param>
    public static IReadOnlyList<ReadySet> IVs(TuneLimits limits, TuneValues now, Func<int, IReadOnlyList<int>?>? hiddenPower)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(now);
        var best = Enumerable.Range(0, 6).Select(stat => limits.Most(TunePart.IVs, stat, now)).ToArray();
        List<ReadySet> sets = [new(limits.IvChoices is null ? $"All {limits.IvMax}" : "Full Speed", best)];
        if (limits.IvChoices is not null) sets.Add(new("No Speed", Without(best, 5)));
        else if (!limits.GameBoy) sets.AddRange([new("No Attack", Without(best, 1)), new("No Speed", Without(best, 5))]);
        if (hiddenPower is null || limits.IvChoices is not null) return sets;
        for (var type = 1; type <= 16; type++)
            sets.Add(hiddenPower(type) is { } ivs
                ? new(TypeFacts.Name(type), TuneMath.Follow(limits, now with { IVs = ivs }).IVs, type)
                : new(TypeFacts.Name(type), now.IVs, type, Reachable: false));
        return sets;
    }

    private static int[] Without(int[] values, int stat)
    {
        var list = values.ToArray();
        list[stat] = 0;
        return list;
    }
}
