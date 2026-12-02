using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine.Roms;

/// <summary>
/// A Gen 3 Pokémon's summary as its own game shows it: the record (<see cref="Gen3RomRecord"/>)
/// read through the data of the ROM it came from (<see cref="Gen3RomPack"/>), not through PKHeX's
/// vanilla tables. Pokémon Clover's Semdrop is Normal-type with Insomnia, not the Fire-type Vulpix
/// its id maps to in FireRed. From the game's data come the species name, types, abilities, base
/// stats, the level (EXP through the species' own growth rate), the computed stats and the gender
/// (through its own gender ratio), and the names of its moves, ability and held item. Legality is
/// left out: PKHeX's checks only know the retail games.
/// </summary>
public static class Gen3RomSummary
{
    /// <summary>
    /// The summary through the ROM's data. With <paramref name="baseSummary"/> (PKForge's own), only
    /// what depends on the game's data is replaced, so met data, ribbons, markings and the rest stay;
    /// without one (a sealed Bank entry), a summary is built from the record alone.
    /// <paramref name="nationalSpecies"/> and <paramref name="traits"/> key the sprite. Returns
    /// <paramref name="baseSummary"/> unchanged when the ROM has no data for the record's species.
    /// </summary>
    public static MonSummary? Apply(Gen3RomRecord record, Gen3RomPack pack, MonSummary? baseSummary,
        int nationalSpecies = 0, SpriteTraits traits = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(pack);
        if (pack.SpeciesData(record.Species) is not { } data)
            return baseSummary;
        if (baseSummary is not null && SameSpecies(record, pack, data, baseSummary))
            return baseSummary; // the game's species is the one PKForge already shows: keep its legality and texts

        var strings = GameInfo.GetStrings("en");
        var level = Experience.GetLevel(record.Experience, (byte)data.GrowthRate);
        // The game keeps HP, Atk, Def, Spe, SpA, SpD; PKForge shows HP, Atk, Def, SpA, SpD, Spe.
        int[] bases = [data.BaseStats[0], data.BaseStats[1], data.BaseStats[2], data.BaseStats[4], data.BaseStats[5], data.BaseStats[3]];
        var nature = (int)(record.Pid % 25);
        var stats = Stats(bases, record.Ivs, record.Evs, level, nature);
        var gender = data.GenderRatio switch
        {
            255 => 2,
            254 => 1,
            0 => 0,
            var ratio => (record.Pid & 0xFF) < ratio ? 1 : 0,
        };
        var shiny = (record.TrainerId ^ record.SecretId ^ (int)(record.Pid & 0xFFFF) ^ (int)(record.Pid >> 16)) < 8;
        var ability = record.AbilitySlot switch
        {
            2 when data.HiddenAbility != 0 => data.HiddenAbility,
            1 when data.Ability2 != 0 => data.Ability2,
            _ => data.Ability1,
        };
        int[] gameTypes = data.Type1 == data.Type2 ? [data.Type1] : [data.Type1, data.Type2];
        var types = gameTypes.Select(t => pack.StandardType(t) ?? -1).ToList();
        var typeNames = gameTypes.Select(t => pack.TypeDisplayName(t) ?? "???").ToList();
        var speciesName = pack.SpeciesName(record.Species) ?? baseSummary?.SpeciesName ?? "???";
        var natureName = (uint)nature < (uint)strings.Natures.Count ? strings.Natures[nature] : null;
        var itemName = record.HeldItem == 0 ? null : pack.ItemName(record.HeldItem) ?? baseSummary?.HeldItemName;
        var moves = Moves(record, pack, baseSummary);
        var hiddenPower = HiddenPowerType(record.Ivs);
        var dex = pack.DexEntry(record.Species);

        if (baseSummary is not null)
        {
            return baseSummary with
            {
                SpeciesName = speciesName,
                Gender = gender,
                Level = level,
                Types = types,
                TypeNames = typeNames,
                Nature = nature,
                NatureName = natureName,
                Ability = ability,
                AbilityName = pack.AbilityName(ability) ?? baseSummary.AbilityName,
                AbilityEffect = null, // PKForge's effect text is the vanilla ability's
                HeldItemName = itemName,
                HeldItemEffect = null,
                Stats = stats,
                BaseStats = bases,
                HiddenPowerType = hiddenPower,
                Moves = moves,
                RelearnMoves = [],
                Legal = null,
                LegalityLines = [],
                LegalityChecks = null,
                MoveVerdicts = null,
                Category = dex?.Category,
                DexText = dex?.Description,
            };
        }

        var balls = strings.balllist;
        return new MonSummary(
            nationalSpecies, 0, speciesName, "", record.Nickname, record.IsEgg, shiny, gender, level, types, 3, "PK3",
            record.OriginalTrainer, record.TrainerId, record.SecretId,
            nature, natureName, ability, pack.AbilityName(ability), null,
            record.HeldItem, itemName, null,
            record.Ball, (uint)record.Ball < (uint)balls.Length ? balls[record.Ball] : "Poké Ball",
            record.Friendship, null, [],
            stats, bases, record.Ivs, record.Evs, new TrainingCaps(31, 255), hiddenPower, null, null, null,
            moves, [], null, 0, 0, [], null, [], null, traits, null, typeNames, dex?.Category, dex?.Description);
    }

    /// <summary>
    /// True when PKForge's own summary already describes the game's species: same name, same base
    /// stats, same types (a vanilla ROM, or a hack's unchanged Bulbasaur). Then nothing is replaced
    /// and its legality and Pokédex texts stay.
    /// </summary>
    private static bool SameSpecies(Gen3RomRecord record, Gen3RomPack pack, Gen3SpeciesData data, MonSummary summary)
    {
        if (!string.Equals(pack.SpeciesName(record.Species)?.Trim(), summary.SpeciesName.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        int[] bases = [data.BaseStats[0], data.BaseStats[1], data.BaseStats[2], data.BaseStats[4], data.BaseStats[5], data.BaseStats[3]];
        if (summary.BaseStats.Count != 6 || !summary.BaseStats.SequenceEqual(bases))
            return false;
        int[] gameTypes = data.Type1 == data.Type2 ? [data.Type1] : [data.Type1, data.Type2];
        var types = gameTypes.Select(t => pack.StandardType(t) ?? -1);
        return types.SequenceEqual(summary.Types);
    }

    /// <summary>
    /// The moves by the game's own names. A move keeps PKForge's power, type and PP only when
    /// PKForge names it the same: hacks reuse ids for other moves (Pokémon Odyssey's 12 is Flare
    /// Blitz), and a move PKForge does not know is shown by name alone.
    /// </summary>
    private static List<SummaryMove> Moves(Gen3RomRecord record, Gen3RomPack pack, MonSummary? baseSummary)
    {
        var known = baseSummary?.Moves.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase) ?? [];
        var moves = new List<SummaryMove>(4);
        for (var i = 0; i < record.Moves.Count; i++)
        {
            var id = record.Moves[i];
            if (id == 0)
                continue;
            var name = pack.MoveName(id) ?? (known.Count > 0 ? baseSummary!.Moves.ElementAtOrDefault(i)?.Name : null) ?? $"Move {id}";
            var pp = i < record.MovePp.Count ? record.MovePp[i] : 0;
            moves.Add(known.TryGetValue(name, out var same)
                ? same with { Name = name, PP = pp }
                : new SummaryMove(id, name, -1, MoveCategory.Status, 0, 0, pp, 0, 0, ""));
        }
        return moves;
    }

    /// <summary>Gen 3 stats: HP = (2B + IV + EV/4)·L/100 + L + 10 (Shedinja 1), the others
    /// (2B + IV + EV/4)·L/100 + 5, ±10% by nature. All in PKForge's order.</summary>
    private static int[] Stats(int[] bases, IReadOnlyList<int> ivs, IReadOnlyList<int> evs, int level, int nature)
    {
        var stats = new int[6];
        for (var i = 0; i < 6; i++)
        {
            var core = (2 * bases[i] + ivs[i] + evs[i] / 4) * level / 100;
            stats[i] = i == 0 ? (bases[0] == 1 ? 1 : core + level + 10) : core + 5;
        }
        // Natures raise and lower Atk, Def, Spe, SpA, SpD (that order); PKForge's indices for them.
        int[] byNature = [1, 2, 5, 3, 4];
        int up = byNature[nature / 5], down = byNature[nature % 5];
        if (up != down)
        {
            stats[up] = stats[up] * 110 / 100;
            stats[down] = stats[down] * 90 / 100;
        }
        return stats;
    }

    /// <summary>Hidden Power's type from the IVs (Gen 3 formula), as a standard type id (Fighting … Dark).</summary>
    private static int HiddenPowerType(IReadOnlyList<int> ivs)
    {
        // PKForge's order is HP, Atk, Def, SpA, SpD, Spe; the formula weighs HP, Atk, Def, Spe, SpA, SpD.
        var bits = (ivs[0] & 1) | (ivs[1] & 1) << 1 | (ivs[2] & 1) << 2 | (ivs[5] & 1) << 3 | (ivs[3] & 1) << 4 | (ivs[4] & 1) << 5;
        return bits * 15 / 63 + 1;
    }
}
