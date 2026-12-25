namespace PKForge.Domain.Strategy;

/// <summary>One attacking type against a Pokémon: the factor after its ability, and the note
/// when the ability changed it ("Levitate").</summary>
public sealed record TypeRelation(int Type, double Factor, double TypeFactor, string? Ability);

/// <summary>
/// What hits a Pokémon hard and what bounces off it, in its game's chart: every attacking type
/// with a factor other than ×1, strongest first. Abilities the Pokémon really has are applied.
/// </summary>
public sealed record DefenseCard(TypeEra Era, IReadOnlyList<TypeRelation> Relations, IReadOnlyList<string> Notes)
{
    public IEnumerable<TypeRelation> Weak => Relations.Where(r => r.Factor > 1);
    public IEnumerable<TypeRelation> Resisted => Relations.Where(r => r.Factor is > 0 and < 1);
    public IEnumerable<TypeRelation> Immune => Relations.Where(r => r.Factor == 0);

    /// <summary>The relations grouped by factor, strongest first: (×4, [Ice]), (×2, [...]), (×½, ...), (×0, ...).</summary>
    public IReadOnlyList<(double Factor, IReadOnlyList<TypeRelation> Types)> Groups =>
        [.. Relations.GroupBy(r => r.Factor).OrderByDescending(g => g.Key).Select(g => (g.Key, (IReadOnlyList<TypeRelation>)[.. g]))];
}

/// <summary>A move as a matchup sees it: its type and category in the open game.</summary>
public readonly record struct AttackMove(int Move, int Type, MoveCategory Category, int Power = 0)
{
    public bool Damaging => Category != MoveCategory.Status && !Matchup.IsFixedDamage(Move);
}

/// <summary>
/// Which defending types a set of moves hits super-effectively, and which none of them can
/// hurt for more than half (the "walls"). Types are the single types of the era.
/// </summary>
public sealed record CoverageReport(TypeEra Era, IReadOnlyList<int> SuperEffective, IReadOnlyList<int> Neutral,
    IReadOnlyList<int> Resisted, IReadOnlyList<int> Immune, int AttackCount)
{
    public bool HasAttacks => AttackCount > 0;
}

/// <summary>Type matchups: a Pokémon's weaknesses and resistances, and its moves' reach.</summary>
public static class Matchup
{
    // Ability ids (PKHeX's numbering; the Engine tests pin them against its enum).
    public const int VoltAbsorb = 10, WaterAbsorb = 11, FlashFire = 18, WonderGuard = 25, Levitate = 26, LightningRod = 31,
        ThickFat = 47, MotorDrive = 78, Heatproof = 85, DrySkin = 87, Filter = 111, StormDrain = 114, SolidRock = 116,
        SapSipper = 157, WaterBubble = 199, Fluffy = 218, PrismArmor = 232, PurifyingSalt = 272, WellBakedBody = 273, EarthEater = 297;

    // Move ids with a matchup rule of their own.
    public const int FlyingPress = 560, FreezeDry = 573;

    private const int Flying = 2, Ground = 4, Ghost = 7, Fire = 9, Water = 10, Grass = 11, Electric = 12, Ice = 14;

    /// <summary>Moves whose damage ignores type matchups (Seismic Toss, Night Shade, Super Fang, Counter...):
    /// they cover nothing and are no one's weakness.</summary>
    private static readonly HashSet<int> FixedDamage = [49, 68, 69, 82, 101, 117, 149, 162, 243, 283, 368, 515, 717, 877];

    public static bool IsFixedDamage(int move) => FixedDamage.Contains(move);

    /// <summary>
    /// How an ability changes one attacking type against its holder, in a game of that generation;
    /// null when it does not. Only unconditional effects: Tera Shell (full HP only) and the
    /// contact half of Fluffy are left out.
    /// </summary>
    public static (double Factor, bool Replace)? AbilityEffect(int ability, int generation, int attack, double typeFactor) => ability switch
    {
        Levitate when generation >= 3 && attack == Ground => (0, true),
        EarthEater when generation >= 9 && attack == Ground => (0, true),
        FlashFire when generation >= 3 && attack == Fire => (0, true),
        WellBakedBody when generation >= 9 && attack == Fire => (0, true),
        WaterAbsorb when generation >= 3 && attack == Water => (0, true),
        StormDrain when generation >= 5 && attack == Water => (0, true),
        DrySkin when generation >= 4 && attack == Water => (0, true),
        DrySkin when generation >= 4 && attack == Fire => (1.25, false),
        VoltAbsorb when generation >= 3 && attack == Electric => (0, true),
        LightningRod when generation >= 5 && attack == Electric => (0, true),
        MotorDrive when generation >= 4 && attack == Electric => (0, true),
        SapSipper when generation >= 5 && attack == Grass => (0, true),
        ThickFat when generation >= 3 && attack is Fire or Ice => (0.5, false),
        Heatproof when generation >= 4 && attack == Fire => (0.5, false),
        WaterBubble when generation >= 7 && attack == Fire => (0.5, false),
        Fluffy when generation >= 7 && attack == Fire => (2, false),
        PurifyingSalt when generation >= 9 && attack == Ghost => (0.5, false),
        WonderGuard when generation >= 3 && typeFactor <= 1 => (0, true),
        Filter or SolidRock when generation >= 4 && typeFactor > 1 => (0.75, false),
        PrismArmor when generation >= 7 && typeFactor > 1 => (0.75, false),
        _ => null,
    };

    /// <summary>One attacking type against a Pokémon with these types and (optional) ability.</summary>
    public static double Against(int generation, int attack, IReadOnlyList<int> types, int? ability = null)
    {
        var era = TypeChart.EraOf(generation);
        var factor = TypeChart.Against(era, attack, types);
        if (ability is { } a && AbilityEffect(a, generation, attack, factor) is { } effect)
            factor = effect.Replace ? effect.Factor : factor * effect.Factor;
        return factor;
    }

    /// <summary>The defensive card of a Pokémon in a game of <paramref name="generation"/>.</summary>
    /// <param name="abilityName">The ability's display name, for the notes ("Levitate: Ground ×0").</param>
    public static DefenseCard Defense(int generation, IReadOnlyList<int> types, int? ability = null, string? abilityName = null)
    {
        ArgumentNullException.ThrowIfNull(types);
        var era = TypeChart.EraOf(generation);
        var relations = new List<TypeRelation>();
        var changed = new List<(int Type, double From, double To)>();
        var name = abilityName ?? "Its ability";
        foreach (var attack in TypeChart.Types(era))
        {
            var typeFactor = TypeChart.Against(era, attack, types);
            var factor = typeFactor;
            if (ability is { } a && AbilityEffect(a, generation, attack, typeFactor) is { } effect)
                factor = effect.Replace ? effect.Factor : typeFactor * effect.Factor;
            if (factor != typeFactor) changed.Add((attack, typeFactor, factor));
            if (factor != 1) relations.Add(new TypeRelation(attack, factor, typeFactor, factor != typeFactor ? name : null));
        }
        relations.Sort((x, y) => y.Factor != x.Factor ? y.Factor.CompareTo(x.Factor) : x.Type.CompareTo(y.Type));
        List<string> notes = changed.Count == 0 ? [] : ability switch
        {
            WonderGuard => [$"{name}: only super-effective moves hit it."],
            Filter or SolidRock or PrismArmor => [$"{name}: super-effective hits deal ×0.75 of their damage."],
            _ => [$"{name}: " + string.Join(", ", changed.Select(c => $"{TypeFacts.Name(c.Type)} {FactorLabel(c.From)} → {FactorLabel(c.To)}")) + "."],
        };
        return new DefenseCard(era, relations, notes);
    }

    /// <summary>The attacking types that do more or less to a Pokémon once it has changed, as when it evolves; the hardest now first.</summary>
    public static IReadOnlyList<(int Type, double Before, double After)> Changes(DefenseCard before, DefenseCard after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        double Of(DefenseCard card, int type) => card.Relations.FirstOrDefault(relation => relation.Type == type)?.Factor ?? 1;
        return [.. TypeChart.Types(after.Era).Select(type => (type, Of(before, type), Of(after, type)))
            .Where(change => change.Item2 != change.Item3).OrderByDescending(change => change.Item3).ThenBy(change => change.type)];
    }

    /// <summary>What losing or gaining an ability that stops a type changes, in a sentence; null when no ability does.</summary>
    public static string? Said(DefenseCard before, DefenseCard after)
    {
        foreach (var (type, was, now) in Changes(before, after))
        {
            if (was == 0 && before.Immune.First(relation => relation.Type == type).Ability is { } lost) return $"Without {lost}, {TypeFacts.Name(type)} moves land";
            if (now == 0 && after.Immune.First(relation => relation.Type == type).Ability is not null) return $"{TypeFacts.Name(type)} moves do nothing to it now";
        }
        return null;
    }

    /// <summary>A move's factor against one defending type (Freeze-Dry and Flying Press included).</summary>
    public static double MoveAgainst(TypeEra era, AttackMove move, int defend)
    {
        var factor = TypeChart.Multiplier(era, move.Type, defend);
        if (move.Move == FreezeDry && defend == Water) return 2;
        if (move.Move == FlyingPress) factor *= TypeChart.Multiplier(era, Flying, defend);
        return factor;
    }

    /// <summary>A move's factor against a Pokémon of these types.</summary>
    public static double MoveAgainst(int generation, AttackMove move, IReadOnlyList<int> types, int? ability = null)
    {
        ArgumentNullException.ThrowIfNull(types);
        var era = TypeChart.EraOf(generation);
        var factor = 1.0;
        for (var i = 0; i < types.Count; i++)
        {
            if (i > 0 && types[i] == types[0]) continue;
            factor *= MoveAgainst(era, move, types[i]);
        }
        if (ability is { } a && AbilityEffect(a, generation, move.Type, factor) is { } effect)
            factor = effect.Replace ? effect.Factor : factor * effect.Factor;
        return factor;
    }

    /// <summary>The reach of these moves over every single type of the era.</summary>
    public static CoverageReport Coverage(int generation, IEnumerable<AttackMove> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        var era = TypeChart.EraOf(generation);
        var attacks = moves.Where(m => m.Damaging && TypeChart.Exists(era, m.Type)).ToList();
        List<int> super = [], neutral = [], resisted = [], immune = [];
        if (attacks.Count > 0)
        {
            foreach (var defend in TypeChart.Types(era))
            {
                var best = attacks.Max(m => MoveAgainst(era, m, defend));
                (best >= 2 ? super : best >= 1 ? neutral : best > 0 ? resisted : immune).Add(defend);
            }
        }
        return new CoverageReport(era, super, neutral, resisted, immune, attacks.Count);
    }

    /// <summary>"×4", "×2", "×1.25", "×½", "×¼", "×0".</summary>
    public static string FactorLabel(double factor) => factor switch
    {
        0 => "×0",
        0.25 => "×¼",
        0.5 => "×½",
        _ => "×" + factor.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
    };
}
