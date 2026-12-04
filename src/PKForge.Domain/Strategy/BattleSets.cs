namespace PKForge.Domain.Strategy;

/// <summary>Where a set comes from: the format's usage numbers, or Showdown's random battles.</summary>
public enum SetSource { Usage, Random }

/// <summary>
/// One set a player can build or apply: ids in PKHeX's numbering, the item by its English
/// name (item ids differ per game). Null fields leave the Pokémon's own value.
/// </summary>
public sealed record BattleSet(
    SetSource Source,
    string Title,
    string Detail,
    string FormatKey,
    SpeciesForm Mon,
    int? Ability,
    string? Item,
    IReadOnlyList<SetMove> Moves,
    int? Nature,
    IReadOnlyList<int>? EVs,
    IReadOnlyList<int>? IVs,
    int? TeraType,
    int Level,
    IReadOnlyList<SetMove> Alternatives);

/// <summary>
/// The sets offered for a species: the most common build in each of the game's formats
/// (derived from Smogon usage numbers, never Smogon's named sets) and each Showdown random
/// battle role. Pure: the pack and the game decide everything.
/// </summary>
public static class BattleSets
{
    public static IReadOnlyList<BattleSet> For(StrategyPack pack, StrategyGame game, SpeciesForm mon)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(game);
        var sets = new List<BattleSet>();
        foreach (var key in game.Formats)
            if (pack.Format(key) is { } format && pack.Usage(key, mon) is { } entry)
                sets.Add(FromUsage(pack, format, entry));
        var usage = pack.Format(game.DefaultFormat) is { } main ? pack.Usage(main.Key, mon) : null;
        var level = pack.Format(game.DefaultFormat)?.Level ?? 100;
        foreach (var role in pack.RandomRoles(game.Key, mon))
            sets.Add(FromRandom(game, role, usage, level));
        return sets;
    }

    /// <summary>The most common build: top ability, item, nature and spread, the four most used moves.</summary>
    public static BattleSet FromUsage(StrategyPack pack, StrategyFormat format, UsageEntry entry)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(entry);
        var gameBoy = format.Generation <= 2;
        var spread = entry.Spreads.Count > 0 ? entry.Spreads[0].Value : null;
        var moves = entry.Moves.Select(m => m.Value).Distinct().ToList();
        return new BattleSet(
            SetSource.Usage,
            $"Most common in {format.Label}",
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Smogon usage, {pack.MonthLabel} · #{entry.Rank} · {entry.Usage * 100:0.#}% of teams"),
            format.Key,
            entry.Mon,
            gameBoy || entry.Abilities.Count == 0 ? null : entry.Abilities[0].Value,
            format.Generation < 2 || entry.Items.Count == 0 ? null : entry.Items[0].Value,
            [.. moves.Take(4)],
            gameBoy ? null : spread?.Nature,
            gameBoy || format.Key == "gen7letsgoou" ? null : spread?.EVs, // Let's Go keeps AVs, not EVs
            gameBoy ? null : [31, 31, 31, 31, 31, 31],
            format.Generation == 9 && entry.TeraTypes.Count > 0 ? entry.TeraTypes[0].Value : null,
            format.Level,
            [.. moves.Skip(4)]);
    }

    /// <summary>
    /// A random battle role as one set: its first ability, item and Tera type, and four moves from
    /// its pool (the ones most used in the game's main format first, then the pool's order).
    /// Random battles carry no nature: the Pokémon keeps its own.
    /// </summary>
    public static BattleSet FromRandom(StrategyGame game, RandomRole role, UsageEntry? usage, int level)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(role);
        var used = usage?.Moves.ToDictionary(m => m.Value, m => m.Part) ?? [];
        var ranked = role.Moves.Select((move, index) => (move, index))
            .OrderByDescending(x => used.GetValueOrDefault(x.move))
            .ThenBy(x => x.index)
            .Select(x => x.move)
            .ToList();
        var gameBoy = game.Generation <= 2;
        return new BattleSet(
            SetSource.Random,
            role.Role.Length > 0 ? $"Random battles: {role.Role}" : "Random battles",
            role.Moves.Count > 4 ? $"Pokémon Showdown · {role.Moves.Count} moves in its pool" : "Pokémon Showdown",
            $"gen{game.Key}random",
            role.Mon,
            gameBoy || role.Abilities.Count == 0 ? null : role.Abilities[0],
            game.Generation < 2 || role.Items.Count == 0 ? null : role.Items[0],
            [.. ranked.Take(4)],
            null,
            gameBoy || !game.UsesEVs ? null : role.EVs,
            gameBoy ? null : role.IVs,
            game.Generation == 9 && role.TeraTypes.Count > 0 ? role.TeraTypes[0] : null,
            level,
            [.. ranked.Skip(4)]);
    }
}
