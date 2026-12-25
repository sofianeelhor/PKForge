namespace PKForge.Domain.Strategy;

/// <summary>A Pokémon often seen in battles, and what one of its stats usually is.</summary>
public sealed record StatFieldMon(SpeciesForm Mon, int Value, double Usage);

/// <summary>Everyone often seen in a format, one stat at one level, highest first.</summary>
public sealed record StatField(string Format, IReadOnlyList<StatFieldMon> Mons);

/// <summary>
/// What a stat stands against: each of the format's most used Pokémon with its most common spread and
/// nature, at the level asked for. IVs are taken at their best, as usage numbers don't record them.
/// </summary>
public static class StatTiers
{
    public static IReadOnlyList<StatFieldMon> Field(StrategyFormat format, IReadOnlyList<UsageEntry> usage,
        Func<SpeciesForm, BaseStats?> baseStats, int stat, int level, int top = 40)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(baseStats);
        ArgumentOutOfRangeException.ThrowIfNegative(stat);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(stat, 5);
        var list = new List<StatFieldMon>();
        foreach (var entry in usage.Take(top))
        {
            if (baseStats(entry.Mon) is not { } bases) continue;
            var spread = entry.Spreads.Count > 0 ? entry.Spreads[0].Value : null;
            list.Add(new(entry.Mon, format.Generation <= 2 ? Old(bases, stat, spread?.EVs[stat] ?? 252, level)
                : NatureStatMath.Compute(bases, level, [31, 31, 31, 31, 31, 31], spread?.EVs ?? [0, 0, 0, 0, 0, 0], spread?.Nature ?? 0)[stat], entry.Usage));
        }
        return [.. list.OrderByDescending(mon => mon.Value).ThenByDescending(mon => mon.Usage)];
    }

    /// <summary>The Game Boy formula is the same for every stat, but HP, which adds the level and ten instead of five.</summary>
    private static int Old(BaseStats b, int stat, int ev, int level)
    {
        int[] bases = [b.Hp, b.Atk, b.Def, b.SpA, b.SpD, b.Spe];
        return SpeedTiers.Stat(1, bases[stat], 31, ev, level) + (stat == 0 ? Math.Clamp(level, 1, 100) + 5 : 0);
    }
}
