using PKForge.Domain;
using PKForge.Domain.Strategy;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>
/// The battle helper's pure rules: the type chart of each era, abilities that change a matchup,
/// coverage, the embedded pack (tiers, usage), the speed maths and the "apply a set" plan.
/// </summary>
public sealed class StrategyTests
{
    private const int Normal = 0, Fighting = 1, Flying = 2, Poison = 3, Ground = 4, Rock = 5, Bug = 6, Ghost = 7, Steel = 8,
        Fire = 9, Water = 10, Grass = 11, Electric = 12, Psychic = 13, Ice = 14, Dragon = 15, Dark = 16, Fairy = 17;

    // ── Type chart per era ────────────────────────────────────────────────────

    [Fact]
    public void Gen1_has_its_own_quirks()
    {
        Assert.Equal(0, TypeChart.Multiplier(TypeEra.Gen1, Ghost, Psychic));
        Assert.Equal(2, TypeChart.Multiplier(TypeEra.Gen1, Bug, Poison));
        Assert.Equal(2, TypeChart.Multiplier(TypeEra.Gen1, Poison, Bug));
        Assert.Equal(1, TypeChart.Multiplier(TypeEra.Gen1, Ice, Fire));
        Assert.False(TypeChart.Exists(TypeEra.Gen1, Dark));
        Assert.False(TypeChart.Exists(TypeEra.Gen1, Steel));
        Assert.Equal(15, TypeChart.Types(TypeEra.Gen1).Count);
    }

    [Fact]
    public void Gen2_to_5_steel_resists_ghost_and_dark_and_there_is_no_fairy()
    {
        Assert.Equal(0.5, TypeChart.Multiplier(TypeEra.Gen2To5, Ghost, Steel));
        Assert.Equal(0.5, TypeChart.Multiplier(TypeEra.Gen2To5, Dark, Steel));
        Assert.Equal(2, TypeChart.Multiplier(TypeEra.Gen2To5, Ghost, Psychic));
        Assert.Equal(0.5, TypeChart.Multiplier(TypeEra.Gen2To5, Bug, Poison));
        Assert.Equal(0.5, TypeChart.Multiplier(TypeEra.Gen2To5, Ice, Fire));
        Assert.False(TypeChart.Exists(TypeEra.Gen2To5, Fairy));
        Assert.Equal(17, TypeChart.Types(TypeEra.Gen2To5).Count);
    }

    [Fact]
    public void Gen6_adds_fairy_and_steel_loses_its_ghost_and_dark_resistances()
    {
        Assert.Equal(1, TypeChart.Multiplier(TypeEra.Gen6Plus, Ghost, Steel));
        Assert.Equal(1, TypeChart.Multiplier(TypeEra.Gen6Plus, Dark, Steel));
        Assert.Equal(0, TypeChart.Multiplier(TypeEra.Gen6Plus, Dragon, Fairy));
        Assert.Equal(2, TypeChart.Multiplier(TypeEra.Gen6Plus, Fairy, Dragon));
        Assert.Equal(2, TypeChart.Multiplier(TypeEra.Gen6Plus, Poison, Fairy));
        Assert.Equal(0.5, TypeChart.Multiplier(TypeEra.Gen6Plus, Fighting, Fairy));
    }

    [Theory]
    [InlineData(1, TypeEra.Gen1)]
    [InlineData(2, TypeEra.Gen2To5)]
    [InlineData(5, TypeEra.Gen2To5)]
    [InlineData(6, TypeEra.Gen6Plus)]
    [InlineData(9, TypeEra.Gen6Plus)]
    public void Each_generation_reads_its_era(int generation, TypeEra era) => Assert.Equal(era, TypeChart.EraOf(generation));

    [Fact]
    public void Dual_types_multiply_and_a_repeated_type_counts_once()
    {
        Assert.Equal(4, TypeChart.Against(TypeEra.Gen6Plus, Ice, [Dragon, Ground])); // Garchomp
        Assert.Equal(0, TypeChart.Against(TypeEra.Gen6Plus, Ground, [Electric, Flying])); // Zapdos
        Assert.Equal(0.25, TypeChart.Against(TypeEra.Gen6Plus, Grass, [Fire, Flying])); // Charizard
        Assert.Equal(2, TypeChart.Against(TypeEra.Gen6Plus, Fire, [Grass, Grass]));
    }

    [Fact]
    public void The_chart_is_the_one_every_era_shares_elsewhere()
    {
        // A few classic cells that never changed.
        foreach (var era in Enum.GetValues<TypeEra>())
        {
            Assert.Equal(2, TypeChart.Multiplier(era, Water, Fire));
            Assert.Equal(0, TypeChart.Multiplier(era, Normal, Ghost));
            Assert.Equal(0, TypeChart.Multiplier(era, Electric, Ground));
            Assert.Equal(0, TypeChart.Multiplier(era, Ground, Flying));
            Assert.Equal(0.5, TypeChart.Multiplier(era, Fire, Rock));
            Assert.Equal(2, TypeChart.Multiplier(era, Rock, Flying));
        }
    }

    // ── Abilities ─────────────────────────────────────────────────────────────

    [Fact]
    public void EvolvingSaysWhatTheAbilityItLosesOrGainsChanges()
    {
        // Haunter to Gengar in Gen 8: Levitate gives way to Cursed Body.
        var haunter = Matchup.Defense(8, [Ghost, Poison], Matchup.Levitate, "Levitate");
        var gengar = Matchup.Defense(8, [Ghost, Poison], 130, "Cursed Body");
        Assert.Equal([(Ground, 0d, 2d)], Matchup.Changes(haunter, gengar));
        Assert.Equal("Without Levitate, Ground moves land", Matchup.Said(haunter, gengar));
        Assert.Equal("Ground moves do nothing to it now", Matchup.Said(gengar, haunter));
        // A type that changes says nothing of an ability: Charmeleon to Charizard.
        var charizard = Matchup.Defense(8, [Fire, 2]);
        Assert.Contains((Ground, 2d, 0d), Matchup.Changes(Matchup.Defense(8, [Fire]), charizard));
        Assert.Null(Matchup.Said(Matchup.Defense(8, [Fire]), charizard));
        Assert.Empty(Matchup.Changes(charizard, charizard));
    }

    [Fact]
    public void Levitate_and_absorbing_abilities_make_immunities()
    {
        var card = Matchup.Defense(9, [Ghost, Poison], Matchup.Levitate, "Levitate"); // Gengar (Gen 9 has no Levitate Gengar, the maths is the same)
        Assert.DoesNotContain(card.Weak, r => r.Type == Ground);
        Assert.Contains(card.Immune, r => r.Type == Ground && r.Ability == "Levitate");
        Assert.Single(card.Notes);
        Assert.Contains("Levitate", card.Notes[0], StringComparison.Ordinal);

        Assert.Equal(0, Matchup.Against(9, Fire, [Fire], Matchup.FlashFire));
        Assert.Equal(0, Matchup.Against(9, Water, [Water], Matchup.WaterAbsorb));
        Assert.Equal(0, Matchup.Against(9, Electric, [Electric], Matchup.VoltAbsorb));
        Assert.Equal(0, Matchup.Against(9, Grass, [Normal], Matchup.SapSipper));
        Assert.Equal(0, Matchup.Against(9, Ground, [Ground, Steel], Matchup.EarthEater));
    }

    [Fact]
    public void Ability_effects_follow_the_generation_they_arrived_in()
    {
        // Lightning Rod only redirected before Black/White.
        Assert.Equal(2, Matchup.Against(4, Electric, [Water], Matchup.LightningRod));
        Assert.Equal(0, Matchup.Against(5, Electric, [Water], Matchup.LightningRod));
        // No abilities at all on the Game Boy.
        Assert.Equal(2, Matchup.Against(2, Ground, [Electric], Matchup.Levitate));
    }

    [Fact]
    public void Halving_and_doubling_abilities_change_the_factor()
    {
        Assert.Equal(0.5, Matchup.Against(9, Fire, [Normal], Matchup.ThickFat));
        Assert.Equal(0.5, Matchup.Against(9, Ice, [Grass, Ice], Matchup.ThickFat)); // x1 from the types, halved
        Assert.Equal(0.625, Matchup.Against(9, Fire, [Water], Matchup.DrySkin)); // x0.5 × 1.25
        Assert.Equal(4, Matchup.Against(9, Fire, [Bug, Normal], Matchup.Fluffy));
        Assert.Equal(1.5, Matchup.Against(9, Ground, [Rock], Matchup.SolidRock));
    }

    [Fact]
    public void Wonder_guard_lets_only_super_effective_moves_through()
    {
        var card = Matchup.Defense(9, [Bug, Ghost], Matchup.WonderGuard, "Wonder Guard"); // Shedinja
        Assert.Equal(new[] { Flying, Rock, Ghost, Fire, Dark }.Order(), card.Weak.Select(r => r.Type).Order());
        Assert.Equal(TypeChart.Types(TypeEra.Gen6Plus).Count - 5, card.Immune.Count());
        Assert.Equal(["Wonder Guard: only super-effective moves hit it."], card.Notes);
    }

    // ── Coverage ──────────────────────────────────────────────────────────────

    [Fact]
    public void Coverage_lists_what_the_moves_hit_hard_and_what_walls_them()
    {
        AttackMove[] moves = [new(89, Ground, MoveCategory.Physical, 100), new(337, Dragon, MoveCategory.Physical, 80)]; // Earthquake, Dragon Claw
        var report = Matchup.Coverage(9, moves);
        Assert.Contains(Fire, report.SuperEffective);
        Assert.Contains(Dragon, report.SuperEffective);
        Assert.Contains(Fairy, report.Resisted.Concat(report.Immune).Concat(report.Neutral)); // Earthquake hits Fairy neutrally
        Assert.Empty(report.Immune); // Dragon Claw hits Flying
        Assert.True(report.HasAttacks);
    }

    [Fact]
    public void Status_and_fixed_damage_moves_cover_nothing()
    {
        AttackMove[] moves = [new(69, Fighting, MoveCategory.Physical), new(86, Electric, MoveCategory.Status)]; // Seismic Toss, Thunder Wave
        var report = Matchup.Coverage(9, moves);
        Assert.False(report.HasAttacks);
        Assert.Empty(report.SuperEffective);
    }

    [Fact]
    public void Freeze_dry_hits_water_and_flying_press_is_two_types()
    {
        var freezeDry = new AttackMove(Matchup.FreezeDry, Ice, MoveCategory.Special, 70);
        Assert.Equal(4, Matchup.MoveAgainst(9, freezeDry, [Water, Flying])); // Gyarados
        var flyingPress = new AttackMove(Matchup.FlyingPress, Fighting, MoveCategory.Physical, 100);
        Assert.Equal(4, Matchup.MoveAgainst(9, flyingPress, [Grass, Fighting])); // Fighting x1 x1, Flying x2 x2
    }

    // ── Pack, tiers and usage ─────────────────────────────────────────────────

    [Fact]
    public void The_embedded_pack_reads_and_is_stamped_with_its_month()
    {
        var pack = StrategyData.Default;
        Assert.Equal("2026-10", pack.Month);
        Assert.Equal("October 2026", pack.MonthLabel);
        Assert.Equal(12, pack.Formats.Count);
        Assert.Contains(pack.Sources, s => s.StartsWith("showdown@", StringComparison.Ordinal));
        var ou = pack.Format("gen9ou");
        Assert.NotNull(ou);
        Assert.Equal(100, ou!.Level);
        Assert.False(ou.Doubles);
        Assert.True(pack.Format("gen9vgc2026") is { Doubles: true, Level: 50 });
        var usage = pack.Usage("gen9ou");
        Assert.Equal(100, usage.Count);
        Assert.Equal(1, usage[0].Rank);
        Assert.True(usage.Zip(usage.Skip(1)).All(p => p.First.Usage >= p.Second.Usage));
    }

    [Theory]
    [InlineData("9", 984, 0, "OU")]   // Great Tusk
    [InlineData("1", 128, 0, "OU")]   // Tauros, RBY
    [InlineData("4", 445, 0, "Uber")] // Garchomp, DPP
    [InlineData("8b", 445, 0, "OU")]  // Garchomp, BDSP
    [InlineData("9", 445, 0, "UUBL")] // Garchomp, SV
    public void Tiers_are_per_game(string game, int species, int form, string tier) =>
        Assert.Equal(tier, StrategyData.Default.Tier(game, new SpeciesForm(species, form)));

    [Fact]
    public void A_species_without_a_tier_has_none()
    {
        Assert.Null(StrategyData.Default.Tier("1", new SpeciesForm(984, 0))); // no Great Tusk in Gen 1
        Assert.Null(StrategyData.Default.Tier("9", new SpeciesForm(0, 0)));
    }

    [Fact]
    public void Parse_skips_rows_it_cannot_read()
    {
        var text = "V\t2026-10\tsrc\nF\tgen9ou\t9\tGen 9 OU\ts\t100\t5\nU\tgen9ou\tx\t1\t0\nT\t9\t25\t0\tPU\nR\t9\t25\t0\t88\tFast Attacker\t9\tLight Ball\t85,237/9\t12\t84.84.84.84.84.84\t31.31.31.31.31.31\n";
        var pack = StrategyPack.Parse(new StringReader(text));
        Assert.Empty(pack.Usage("gen9ou"));
        Assert.Equal("PU", pack.Tier("9", new SpeciesForm(25, 0)));
        var role = Assert.Single(pack.RandomRoles("9", new SpeciesForm(25, 0)));
        Assert.Equal([new SetMove(85), new SetMove(237, 9)], role.Moves);
    }

    // ── Speed ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(9, 102, 31, 252, 100, 11, 333)] // Jolly 252 Garchomp
    [InlineData(9, 102, 31, 0, 100, 10, 240)]
    [InlineData(9, 30, 0, 0, 100, 9, 58)]       // base 30, 0 IV, Speed-lowering nature
    [InlineData(9, 102, 31, 252, 50, 11, 169)]  // VGC level
    [InlineData(1, 110, 30, 252, 100, 10, 318)] // Tauros, max DVs and stat experience
    [InlineData(2, 115, 30, 252, 100, 10, 328)] // base 115, max DVs and stat experience
    public void Speed_follows_each_eras_formula(int generation, int baseSpeed, int iv, int ev, int level, int nature, int expected) =>
        Assert.Equal(expected, SpeedTiers.Stat(generation, baseSpeed, iv, ev, level, nature));

    [Fact]
    public void Outspeed_plan_finds_the_fewest_evs()
    {
        // Garchomp (102) neutral at 100 vs a 300 target: (2·102+31+e/4)+5 > 300 → e/4 ≥ 61 → 244.
        var plan = SpeedTiers.PlanOutspeed(9, 102, 31, 100, 10, [0, 252, 0, 0, 4, 0], 300, 252, 510, mintAllowed: false, "Target");
        Assert.True(plan.Reachable);
        Assert.Equal(244, plan.SpeedEv);
        Assert.Equal(301, plan.Speed);
        Assert.False(plan.NeedsMint);
        // 252 + 4 + 244 = 500 fits under 510: nothing else moves.
        Assert.Equal([0, 252, 0, 0, 4, 244], plan.EVs);
    }

    [Fact]
    public void Outspeed_plan_takes_the_excess_from_the_largest_other_stat()
    {
        var plan = SpeedTiers.PlanOutspeed(9, 102, 31, 100, 10, [252, 252, 0, 0, 4, 0], 300, 252, 510, mintAllowed: false, "Target");
        Assert.InRange(plan.EVs.Sum(), 507, 510); // cut four at a time: no EV is left where it would be wasted
        Assert.Equal(244, plan.EVs[5]);
        Assert.True(plan.EVs[0] < 252 || plan.EVs[1] < 252);
        Assert.Equal(4, plan.EVs[4]);
    }

    [Fact]
    public void Outspeed_plan_uses_a_mint_only_when_allowed_and_needed()
    {
        // Neutral max is 303: a 320 target needs +Spe (333).
        var without = SpeedTiers.PlanOutspeed(9, 102, 31, 100, 10, new int[6], 320, 252, 510, mintAllowed: false, "Target");
        Assert.False(without.Reachable);
        var with = SpeedTiers.PlanOutspeed(9, 102, 31, 100, 10, new int[6], 320, 252, 510, mintAllowed: true, "Target");
        Assert.True(with.Reachable);
        Assert.True(with.NeedsMint);
        Assert.True(with.Speed > 320);
    }

    [Fact]
    public void Outspeed_plan_never_lowers_speed_and_says_when_nothing_is_needed()
    {
        var plan = SpeedTiers.PlanOutspeed(9, 102, 31, 100, 11, [0, 252, 0, 0, 4, 252], 300, 252, 510, mintAllowed: true, "Target");
        Assert.True(plan.Reachable);
        Assert.Equal(plan.Before, plan.EVs);
        Assert.Contains("already", plan.Summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3, new[] { 0, 252, 0, 0, 0, 0 }, 13)]  // Adamant → Jolly
    [InlineData(15, new[] { 0, 0, 0, 252, 0, 0 }, 10)] // Modest (−Atk) → Timid
    [InlineData(0, new[] { 0, 0, 0, 252, 0, 0 }, 10)]  // neutral special attacker → Timid
    [InlineData(0, new[] { 0, 252, 0, 0, 0, 0 }, 13)]  // neutral physical attacker → Jolly
    public void Speed_mint_keeps_the_lowered_stat(int nature, int[] evs, int expected)
    {
        var mint = SpeedTiers.SpeedMint(nature, evs);
        Assert.Equal(5, NatureFacts.Raised(mint));
        Assert.Equal(expected, mint);
    }

    [Fact]
    public void Placement_lists_the_nearest_speeds_on_each_side()
    {
        SpeedBenchmark B(int species, int speed) => new(new SpeciesForm(species, 0), "", speed, 0.1);
        var list = new[] { B(1, 400), B(2, 350), B(3, 333), B(4, 300), B(5, 250), B(6, 200) };
        var place = SpeedTiers.Place(333, list, near: 2);
        Assert.Equal([4, 5], place.Outspeeds.Select(b => b.Mon.Species));
        Assert.Equal([3], place.Ties.Select(b => b.Mon.Species));
        Assert.Equal([2, 1], place.OutspedBy.Select(b => b.Mon.Species));
        Assert.Equal(3, place.BeatenCount);
    }

    [Fact]
    public void Benchmarks_come_from_the_formats_common_spreads()
    {
        var pack = StrategyData.Default;
        var format = pack.Format("gen9ou")!;
        var list = SpeedTiers.Benchmarks(format, pack.Usage("gen9ou"), mon => mon.Species == 984 ? new BaseStats(115, 131, 131, 53, 53, 87) : null);
        var tusk = Assert.Single(list, b => !b.Scarf);
        Assert.Equal(300, tusk.Speed); // Jolly 252, base 87
    }

    // ── Sets and the apply plan ───────────────────────────────────────────────

    private static readonly StrategyGame Sv = StrategyGame.ForContext("Gen9")!;
    private static readonly StrategyGame Usum = StrategyGame.ForContext("Gen7")!;
    private static readonly StrategyGame Dppt = StrategyGame.ForContext("Gen4")!;

    [Fact]
    public void Games_without_a_helper_get_none()
    {
        Assert.Null(StrategyGame.ForContext("Gen8a"));
        Assert.Null(StrategyGame.ForContext("Gen9a"));
        Assert.Null(StrategyGame.ForContext("Gen8bLumi"));
        Assert.Equal(["gen9ou", "gen9vgc2026"], Sv.Formats);
        Assert.False(StrategyGame.ForContext("Gen7b")!.UsesEVs);
    }

    [Fact]
    public void Sets_come_from_usage_and_random_battles_never_named_sets()
    {
        var sets = BattleSets.For(StrategyData.Default, Sv, new SpeciesForm(984, 0)); // Great Tusk
        var usage = sets.Where(s => s.Source == SetSource.Usage).ToList();
        Assert.Contains(usage, s => s.FormatKey == "gen9ou" && s.Title == "Most common in Gen 9 OU");
        Assert.All(usage, s => Assert.Contains("Smogon usage, October 2026", s.Detail, StringComparison.Ordinal));
        var ou = usage.First(s => s.FormatKey == "gen9ou");
        Assert.Equal(4, ou.Moves.Count);
        Assert.Equal(13, ou.Nature); // Jolly
        Assert.Equal("Heavy-Duty Boots", ou.Item);
        Assert.Contains(sets, s => s.Source == SetSource.Random && s.Title.StartsWith("Random battles", StringComparison.Ordinal));
        Assert.All(sets, s => Assert.True(s.Moves.Count is > 0 and <= 4));
    }

    private static ApplyTarget Target(StrategyGame game, int level = 100, int ability = 24, int[]? slots = null, int nature = 3, int? statNature = null,
        int[]? ivs = null, int[]? moves = null, Func<int, bool>? canLearn = null) => new(
        game, level, moves ?? [89, 0, 0, 0], canLearn ?? (_ => true), ability, slots ?? [8, 8, 24], nature, statNature,
        ivs ?? [31, 20, 31, 31, 31, 10], new bool[6], new int[6], new TrainingCaps(31, game.Generation >= 6 ? 252 : 255), null, _ => true,
        null, m => $"Move{m}", a => $"Ability{a}", n => $"Nature{n}");

    private static BattleSet Set(int? nature = 13, int? ability = 24, int[]? ivs = null, int[]? moves = null) => new(
        SetSource.Usage, "t", "d", "gen9ou", new SpeciesForm(445, 0), ability, "Choice Scarf",
        [.. (moves ?? [89, 337, 444, 157]).Select(m => new SetMove(m))], nature, [0, 252, 0, 0, 4, 252], ivs ?? [31, 31, 31, 31, 31, 31], 7, 100, []);

    [Fact]
    public void Apply_uses_a_mint_in_scarlet_violet_but_needs_a_new_pokemon_before_sword_shield()
    {
        var sv = SetApply.Plan(Set(), Target(Sv));
        Assert.Contains(sv.Steps, s => s.Kind == ApplyKind.Mint && s.Nature == 13);
        var usum = SetApply.Plan(Set(), Target(Usum));
        Assert.DoesNotContain(usum.Steps, s => s.Kind == ApplyKind.Mint);
        Assert.Contains(usum.NeedsNewPokemon, n => n.StartsWith("Nature", StringComparison.Ordinal));
    }

    [Fact]
    public void Apply_keeps_identity_fields_out_of_every_step()
    {
        var plan = SetApply.Plan(Set(), Target(Sv));
        Assert.All(plan.Steps, s => Assert.Contains(s.Kind, new[] { ApplyKind.Moves, ApplyKind.EVs, ApplyKind.Item, ApplyKind.Mint, ApplyKind.Ability, ApplyKind.HyperTraining, ApplyKind.TeraType }));
    }

    [Fact]
    public void Apply_lists_moves_it_cannot_learn_and_keeps_its_own_in_the_free_places()
    {
        var plan = SetApply.Plan(Set(moves: [89, 337, 147, 444]), Target(Sv, moves: [89, 14, 0, 0], canLearn: m => m != 147)); // no Spore
        var moves = Assert.Single(plan.Steps, s => s.Kind == ApplyKind.Moves).Moves!;
        Assert.Equal([89, 337, 444, 14], moves);
        Assert.Contains(plan.NeedsNewPokemon, n => n.StartsWith("Move147", StringComparison.Ordinal));
    }

    [Fact]
    public void Ability_capsule_and_patch_follow_the_game()
    {
        // Garchomp: Sand Veil (8) twice, Rough Skin (24) hidden. From Sand Veil to Rough Skin needs a patch.
        var sv = SetApply.Plan(Set(), Target(Sv, ability: 8));
        Assert.Contains(sv.Steps, s => s.Kind == ApplyKind.Ability && s.Text.Contains("Patch", StringComparison.Ordinal));
        var usum = SetApply.Plan(Set(), Target(Usum, ability: 8));
        Assert.DoesNotContain(usum.Steps, s => s.Kind == ApplyKind.Ability);
        Assert.Contains(usum.NeedsNewPokemon, n => n.StartsWith("Ability", StringComparison.Ordinal));
        var dppt = SetApply.Plan(Set(ability: 8), Target(Dppt, ability: 24, slots: [8, 24]));
        Assert.Contains(dppt.NeedsNewPokemon, n => n.StartsWith("Ability", StringComparison.Ordinal));
    }

    [Fact]
    public void Hyper_training_raises_ivs_only_where_the_game_and_level_allow()
    {
        var sv = SetApply.Plan(Set(), Target(Sv, level: 50));
        var ht = Assert.Single(sv.Steps, s => s.Kind == ApplyKind.HyperTraining);
        Assert.Equal([false, true, false, false, false, true], ht.HyperTrain);

        var lowUsum = SetApply.Plan(Set(), Target(Usum, level: 60));
        Assert.DoesNotContain(lowUsum.Steps, s => s.Kind == ApplyKind.HyperTraining);
        Assert.Contains(lowUsum.Notes, n => n.Contains("level 100", StringComparison.Ordinal));

        var dppt = SetApply.Plan(Set(nature: 3), Target(Dppt, slots: [8, 24]));
        Assert.Contains(dppt.NeedsNewPokemon, n => n.StartsWith("IVs of 31", StringComparison.Ordinal));
    }

    [Fact]
    public void Ivs_are_never_lowered()
    {
        var plan = SetApply.Plan(Set(ivs: [31, 31, 31, 31, 31, 0]), Target(Sv));
        Assert.Contains(plan.NeedsNewPokemon, n => n.Contains("Spe 0", StringComparison.Ordinal));
        Assert.DoesNotContain(plan.Steps, s => s.Kind == ApplyKind.HyperTraining && s.HyperTrain![5]);
    }

    [Fact]
    public void Evs_respect_the_caps_of_the_game()
    {
        var set = Set() with { EVs = [255, 255, 255, 0, 0, 0] };
        var plan = SetApply.Plan(set, Target(Sv));
        var evs = Assert.Single(plan.Steps, s => s.Kind == ApplyKind.EVs).EVs!;
        Assert.True(evs.All(e => e <= 252));
        Assert.True(evs.Sum() <= 510);
    }

    // ── Team check ────────────────────────────────────────────────────────────

    private static TeamMember Member(string name, int[] types, params AttackMove[] moves) =>
        new(name, new SpeciesForm(1, 0), new SpriteLook(1, 0, false), types, null, null, "Leftovers", moves, 100, 50);

    [Fact]
    public void Team_check_finds_a_shared_weakness_nothing_resists()
    {
        var team = new[]
        {
            Member("A", [Electric], new AttackMove(85, Electric, MoveCategory.Special, 90)),
            Member("B", [Rock], new AttackMove(157, Rock, MoveCategory.Physical, 75)),
            Member("C", [Fire], new AttackMove(53, Fire, MoveCategory.Special, 90)),
        };
        var report = TeamCheck.Analyze(9, team, null, [], _ => null, _ => null, _ => null);
        var ground = report.Rows.Single(r => r.Type == Ground);
        Assert.Equal(3, ground.Weak);
        Assert.True(ground.IsHole);
        Assert.Contains(report.Tips, t => t.Text == "3 of 3 are weak to Ground and none resists it.");
    }

    [Fact]
    public void Team_check_tips_come_from_rules_over_the_team()
    {
        var team = new[]
        {
            Member("Bulky", [Water], new AttackMove(86, Electric, MoveCategory.Status)) with { Item = null },
            Member("Off", [Fire], new AttackMove(85, Electric, MoveCategory.Special, 90)),
        };
        var report = TeamCheck.Analyze(9, team, null, [], _ => null, _ => null, _ => null);
        Assert.Contains(report.Tips, t => t.Text == "Bulky has no attacking move.");
        Assert.Contains(report.Tips, t => t.Text == "Bulky holds no item.");
        Assert.Contains(report.Tips, t => t.Text == "Off runs no move of its own type.");
        Assert.All(report.Tips, t => Assert.False(string.IsNullOrWhiteSpace(t.Why)));
    }

    [Fact]
    public void Speed_order_is_fastest_first()
    {
        var team = new[] { Member("Slow", [Water]) with { Speed = 50 }, Member("Fast", [Fire]) with { Speed = 300 } };
        var report = TeamCheck.Analyze(9, team, null, [], _ => null, _ => null, _ => null);
        Assert.Equal(["Fast", "Slow"], report.SpeedOrder.Select(m => m.Name));
    }

    [Fact]
    public void Threats_are_common_pokemon_that_hit_most_of_the_team()
    {
        var pack = StrategyData.Default;
        var format = pack.Format("gen9ou")!;
        // Three Fire types: any common Water or Ground attacker is a threat.
        var team = Enumerable.Range(0, 3).Select(i => Member($"F{i}", [Fire], new AttackMove(53, Fire, MoveCategory.Special, 90))).ToArray();
        var report = TeamCheck.Analyze(9, team, format, pack.Usage("gen9ou"), _ => [Normal], _ => new BaseStats(80, 80, 80, 80, 80, 80),
            move => move switch { 838 or 89 => new AttackMove(move, Ground, MoveCategory.Physical, 100), _ => null });
        Assert.NotEmpty(report.Threats);
        Assert.All(report.Threats, t => Assert.Equal(3, t.HitsSuperEffective.Count));
    }
}
