using PKForge.Domain;
using PKForge.Domain.Strategy;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// The battle helper on real PKHeX Pokémon: which games it speaks for, the summary sections,
/// set application (identity kept, only legal changes), Showdown text for "Make this set",
/// the outspeed write and Team check.
/// </summary>
[Collection(nameof(LegalityEraCollection))] // a pasted set is read in PKHeX's process-wide RecentTrainerCache context
public sealed class StrategyEngineTests
{
    private static readonly LegalizerService Legalizer = new();

    [Fact]
    public void Ability_and_move_ids_match_PKHeX()
    {
        Assert.Equal((int)Ability.Levitate, Matchup.Levitate);
        Assert.Equal((int)Ability.FlashFire, Matchup.FlashFire);
        Assert.Equal((int)Ability.WaterAbsorb, Matchup.WaterAbsorb);
        Assert.Equal((int)Ability.VoltAbsorb, Matchup.VoltAbsorb);
        Assert.Equal((int)Ability.LightningRod, Matchup.LightningRod);
        Assert.Equal((int)Ability.StormDrain, Matchup.StormDrain);
        Assert.Equal((int)Ability.MotorDrive, Matchup.MotorDrive);
        Assert.Equal((int)Ability.SapSipper, Matchup.SapSipper);
        Assert.Equal((int)Ability.DrySkin, Matchup.DrySkin);
        Assert.Equal((int)Ability.ThickFat, Matchup.ThickFat);
        Assert.Equal((int)Ability.Heatproof, Matchup.Heatproof);
        Assert.Equal((int)Ability.WaterBubble, Matchup.WaterBubble);
        Assert.Equal((int)Ability.Fluffy, Matchup.Fluffy);
        Assert.Equal((int)Ability.PurifyingSalt, Matchup.PurifyingSalt);
        Assert.Equal((int)Ability.WellBakedBody, Matchup.WellBakedBody);
        Assert.Equal((int)Ability.EarthEater, Matchup.EarthEater);
        Assert.Equal((int)Ability.WonderGuard, Matchup.WonderGuard);
        Assert.Equal((int)Ability.Filter, Matchup.Filter);
        Assert.Equal((int)Ability.SolidRock, Matchup.SolidRock);
        Assert.Equal((int)Ability.PrismArmor, Matchup.PrismArmor);
        Assert.Equal((int)Move.FreezeDry, Matchup.FreezeDry);
        Assert.Equal((int)Move.FlyingPress, Matchup.FlyingPress);
        Assert.Equal((int)Move.HiddenPower, SetMove.HiddenPower);
        foreach (var fixedDamage in new[] { Move.SeismicToss, Move.NightShade, Move.SuperFang, Move.DragonRage, Move.SonicBoom, Move.Counter, Move.MirrorCoat })
            Assert.True(Matchup.IsFixedDamage((int)fixedDamage), fixedDamage.ToString());
    }

    [Theory]
    [InlineData(GameVersion.SL, "9")]
    [InlineData(GameVersion.SW, "8")]
    [InlineData(GameVersion.BD, "8b")]
    [InlineData(GameVersion.GP, "7b")]
    [InlineData(GameVersion.US, "7")]
    [InlineData(GameVersion.HG, "4")]
    [InlineData(GameVersion.E, "3")]
    [InlineData(GameVersion.C, "2")]
    [InlineData(GameVersion.RD, "1")]
    public void The_helper_knows_each_retail_game(GameVersion version, string key)
    {
        using var session = new SaveEngine().OpenBlankSession(version);
        Assert.Equal(key, StrategyService.GameOf(session)?.Key);
    }

    [Fact]
    public void The_helper_stays_silent_on_legends_games()
    {
        using var session = new SaveEngine().OpenBlankSession(GameVersion.PLA);
        Assert.Null(StrategyService.GameOf(session));
    }

    private static SaveEngineSession Make(GameVersion version, string set, int slot = 0)
    {
        var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(version);
        Place(session, set, slot);
        return session;
    }

    private static void Place(SaveEngineSession session, string set, int slot)
    {
        var outcome = Legalizer.GenerateFromShowdown(session, 0, slot, set);
        Assert.True(outcome.Success, outcome.Message);
        Assert.True(new LegalityAnalysis(session.GetEntity(0, slot)).Valid, "the test Pokémon must start legal");
    }

    private const string Garchomp = """
        Garchomp @ Leftovers
        Ability: Sand Veil
        Level: 100
        Adamant Nature
        - Dragon Claw
        - Earthquake
        - Rock Slide
        - Swords Dance
        """;

    [Fact]
    public void The_summary_carries_matchups_tier_speed_and_coverage()
    {
        using var session = Make(GameVersion.SL, Garchomp);
        var summary = new MonSummaryService().Build(session, 0, 0);
        var battle = summary?.Battle;
        Assert.NotNull(battle);
        Assert.Equal(TypeEra.Gen6Plus, battle!.Defense.Era);
        Assert.Contains(battle.Defense.Relations, r => r.Type == 14 && r.Factor == 4); // Ice
        Assert.Contains(battle.Defense.Immune, r => r.Type == 12); // Electric
        Assert.Equal("UUBL", battle.Tier);
        Assert.Equal("Gen 9 OU", battle.FormatLabel);
        Assert.Contains(9, battle.Coverage.SuperEffective); // Earthquake hits Fire
        Assert.NotNull(battle.Speed);
        Assert.Equal("October 2026", battle.Month);
    }

    [Fact]
    public void Gen_1_summaries_use_the_gen_1_chart()
    {
        using var session = Make(GameVersion.RD, "Gengar\n- Night Shade\n- Hypnosis");
        var battle = StrategyService.Describe(session, 0, 0);
        Assert.NotNull(battle);
        Assert.Equal(TypeEra.Gen1, battle!.Defense.Era);
        Assert.Equal("1", battle.GameKey);
        Assert.False(battle.Coverage.HasAttacks); // Night Shade is fixed damage
    }

    [Fact]
    public void Apply_keeps_who_it_is_and_writes_only_legal_changes()
    {
        using var session = Make(GameVersion.SL, Garchomp);
        var before = session.GetEntity(0, 0);
        var set = StrategyService.Sets(session, new SpeciesForm((int)Species.Garchomp, 0)).First(s => s.Source == SetSource.Usage);

        var preview = StrategyService.PreviewApply(session, 0, 0, set);
        Assert.NotNull(preview);
        Assert.True(preview!.WasLegal);
        Assert.True(preview.EndsLegal);
        Assert.NotEmpty(preview.Accepted);
        Assert.True(StrategyService.Apply(session, 0, 0, preview));

        var after = session.GetEntity(0, 0);
        Assert.True(new LegalityAnalysis(after).Valid);
        Assert.Equal(before.PID, after.PID);
        Assert.Equal(before.EncryptionConstant, after.EncryptionConstant);
        Assert.Equal(before.OriginalTrainerName, after.OriginalTrainerName);
        Assert.Equal(before.TID16, after.TID16);
        Assert.Equal(before.Ball, after.Ball);
        Assert.Equal(before.Nature, after.Nature); // a mint changes the stats' nature only
        Assert.Equal(before.CurrentLevel, after.CurrentLevel);
        if (set.Nature is { } nature) Assert.Equal(nature, (int)after.StatAlignment);
        foreach (var move in new[] { after.Move1, after.Move2, after.Move3, after.Move4 }.Where(m => m > 0))
            Assert.True(set.Moves.Any(m => m.Move == move) || new[] { before.Move1, before.Move2, before.Move3, before.Move4 }.Contains(move));
    }

    [Fact]
    public void Apply_lists_what_only_a_new_pokemon_could_have_in_older_games()
    {
        using var session = Make(GameVersion.Pt, "Garchomp\nLevel: 100\nAdamant Nature\n- Dragon Claw\n- Earthquake");
        var before = session.GetEntity(0, 0);
        var set = new BattleSet(SetSource.Usage, "t", "d", "gen4ou", new SpeciesForm((int)Species.Garchomp, 0), null, "Choice Scarf",
            [new SetMove((int)Move.Outrage), new SetMove((int)Move.Earthquake), new SetMove((int)Move.Spore)], (int)Nature.Jolly,
            [0, 252, 0, 0, 4, 252], [31, 31, 31, 31, 31, 31], null, 100, []);

        var preview = StrategyService.PreviewApply(session, 0, 0, set)!;
        Assert.Contains(preview.Plan.NeedsNewPokemon, n => n.StartsWith("Nature", StringComparison.Ordinal));
        Assert.Contains(preview.Plan.NeedsNewPokemon, n => n.StartsWith("Spore", StringComparison.Ordinal));
        Assert.DoesNotContain(preview.Accepted, s => s.Kind is ApplyKind.Mint or ApplyKind.HyperTraining);
        Assert.True(StrategyService.Apply(session, 0, 0, preview));

        var after = session.GetEntity(0, 0);
        Assert.True(new LegalityAnalysis(after).Valid);
        Assert.Equal(before.PID, after.PID);
        Assert.Equal(Nature.Adamant, after.Nature);
        Assert.DoesNotContain((ushort)Move.Spore, new[] { after.Move1, after.Move2, after.Move3, after.Move4 });
        Assert.Contains((ushort)Move.Outrage, new[] { after.Move1, after.Move2, after.Move3, after.Move4 });
        Assert.Equal(252, after.EV_SPE);
    }

    [Fact]
    public void Make_this_set_goes_through_the_showdown_import_and_comes_out_legal()
    {
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(GameVersion.SL);
        var set = StrategyService.Sets(session, new SpeciesForm((int)Species.Garchomp, 0)).First(s => s.FormatKey == "gen9ou");
        var text = StrategyService.ShowdownText(set, 9);

        var parsed = ShowdownTeamService.Split(text).Single().Set;
        Assert.Equal((ushort)Species.Garchomp, parsed.Species);
        Assert.Equal(set.Moves.Count, parsed.Moves.Count(m => m != 0));
        Assert.Empty(parsed.InvalidLines);

        var preview = Assert.Single(ShowdownTeamService.Preview(session, Legalizer, text));
        Assert.True(preview.Generated, preview.Verdict);
        var outcome = ShowdownTeamService.Place(session, Legalizer, [preview], ShowdownTeamService.EmptySlots(session, 0, true));
        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal((int)Species.Garchomp, session.ReadEntity(0, 0).Species);
    }

    [Fact]
    public void Outspeed_writes_the_evs_and_stays_legal()
    {
        using var session = Make(GameVersion.SL, Garchomp);
        var report = StrategyService.Speed(session, 0, 0);
        Assert.NotNull(report);
        Assert.True(report!.CanPlan);
        var target = new SpeedBenchmark(new SpeciesForm(1, 0), "test", report.Speed + 20, 0.1);
        var plan = StrategyService.PlanOutspeed(session, 0, 0, report.Format, target, "Target");
        Assert.NotNull(plan);
        Assert.True(plan!.Reachable, plan.Summary);
        Assert.True(StrategyService.ApplyOutspeed(session, 0, 0, plan));
        var after = StrategyService.Speed(session, 0, 0)!;
        Assert.True(after.Speed > target.Speed);
        Assert.True(new LegalityAnalysis(session.GetEntity(0, 0)).Valid);
    }

    [Fact]
    public void Team_check_reads_a_box()
    {
        using var session = Make(GameVersion.SL, Garchomp);
        Place(session, "Gholdengo\n- Make It Rain\n- Shadow Ball", 1);
        var report = StrategyService.CheckTeam(session, 0);
        Assert.NotNull(report);
        Assert.Equal(2, report!.Members.Count);
        Assert.Equal(18, report.Rows.Count);
        Assert.Equal("Gen 9 OU", report.FormatLabel);
        Assert.Equal(report.Members.Max(m => m.Speed), report.SpeedOrder[0].Speed);
    }
}
