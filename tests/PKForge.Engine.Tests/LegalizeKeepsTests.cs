using PKForge.Domain;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>What a player put into a Pokémon outlives a repair and a change of colour.</summary>
public sealed class LegalizeKeepsTests
{
    private static (SaveEngineSession Session, PKM Pk) Raised(GameVersion game, Species species, int level = 60)
    {
        var session = new SaveEngineSession(BlankSaveFile.Get(game, "Red", LanguageID.English), null);
        var outcome = new LegalizerService().Generate(session, 0, 0, new GenerationRequest((int)species, level, false, null, null, null, null));
        Assert.True(outcome.Success, outcome.Message);
        var pk = session.SaveFile.GetBoxSlotAtIndex(0, 0);
        pk.HeldItem = pk.Format == 3 ? 200 : 234; // Leftovers
        pk.SetEVs([4, 252, 0, 252, 0, 0]);
        pk.OriginalTrainerFriendship = 255;
        if (pk is IAppliedMarkings<bool> marks) marks.SetMarking(0, true);
        if (pk is IAppliedMarkings<MarkingColor> colours) colours.SetMarking(0, MarkingColor.Blue);
        if (pk is IDynamaxLevel dynamax) dynamax.DynamaxLevel = 10;
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        RibbonApplicator.SetAllValidRibbons(pk);
        if (pk is ITechRecord records) records.SetRecordFlags(pk, TechnicalRecordApplicatorOption.LegalAll);
        pk.RefreshChecksum();
        Assert.True(new LegalityAnalysis(pk).Valid, new LegalityAnalysis(pk).Report());
        session.SaveFile.SetBoxSlotAtIndex(pk, 0, 0, EntityImportSettings.None);
        return (session, session.SaveFile.GetBoxSlotAtIndex(0, 0));
    }

    private static (GenerationOutcome Outcome, PKM Pk) Legalize(SaveEngineSession session, PKM broken)
    {
        broken.RefreshChecksum();
        Assert.False(new LegalityAnalysis(broken).Valid);
        session.SaveFile.SetBoxSlotAtIndex(broken, 0, 0, EntityImportSettings.None);
        var outcome = new LegalizerService().LegalizeSlot(session, 0, 0);
        var after = session.SaveFile.GetBoxSlotAtIndex(0, 0);
        Assert.True(outcome.Success, outcome.Message);
        Assert.True(new LegalityAnalysis(after).Valid, new LegalityAnalysis(after).Report());
        return (outcome, after);
    }

    private static int Ribbons(PKM pk) => RibbonInfo.GetRibbonInfo(pk).Count(ribbon => ribbon.HasRibbon || ribbon.RibbonCount > 0);

    private static int Records(PKM pk) => pk is ITechRecord records
        ? Enumerable.Range(0, records.Permit.RecordCountUsed).Count(i => records.GetMoveRecordFlag(i)) : 0;

    private static int[] Evs(PKM pk)
    {
        var evs = new int[6];
        pk.GetEVs(evs);
        return evs;
    }

    private static void AsRaised(PKM before, PKM after)
    {
        Assert.Equal(before.HeldItem, after.HeldItem);
        Assert.Equal(Evs(before), Evs(after));
        Assert.Equal(before.CurrentLevel, after.CurrentLevel);
        Assert.Equal(before.OriginalTrainerFriendship, after.OriginalTrainerFriendship);
        Assert.Equal(Ribbons(before), Ribbons(after));
        Assert.Equal((before.ID32, before.OriginalTrainerName, before.Language), (after.ID32, after.OriginalTrainerName, after.Language));
        Assert.Equal((before as IDynamaxLevel)?.DynamaxLevel, (after as IDynamaxLevel)?.DynamaxLevel);
        Assert.True(Records(after) >= Records(before), $"{Records(before)} records became {Records(after)}");
    }

    [Theory]
    [InlineData(GameVersion.SW, Species.Gengar)]
    [InlineData(GameVersion.SW, Species.Pikachu)]
    [InlineData(GameVersion.Pt, Species.Gyarados)]
    [InlineData(GameVersion.HG, Species.Gengar)]
    [InlineData(GameVersion.E, Species.Gyarados)]
    public void Making_one_shiny_costs_it_nothing_or_does_not_happen(GameVersion game, Species species)
    {
        var (session, before) = Raised(game, species);

        var outcome = BulkBoxActions.SetShiny(session, [(0, 0)], true, true);

        var after = session.SaveFile.GetBoxSlotAtIndex(0, 0);
        Assert.Equal(outcome.Changed == 1, after.IsShiny);
        AsRaised(before, after);
    }

    [Theory]
    [InlineData(GameVersion.SW, Species.Gengar)]
    [InlineData(GameVersion.Pt, Species.Pikachu)]
    [InlineData(GameVersion.HG, Species.Gengar)]
    public void Picking_shiny_in_the_editor_costs_it_nothing(GameVersion game, Species species)
    {
        var (session, before) = Raised(game, species);

        MonFieldService.SetShinyKind(session, 0, 0, ShinyKind.Star);

        AsRaised(before, session.SaveFile.GetBoxSlotAtIndex(0, 0));
    }

    [Theory]
    [InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.X)]
    [InlineData(GameVersion.SW)]
    [InlineData(GameVersion.SL)]
    public void A_wrong_name_is_corrected_and_the_pokemon_stays_itself(GameVersion game)
    {
        var (session, pk) = Raised(game, Species.Pikachu);
        var before = pk.Clone();
        pk.Nickname = "Pichu";
        pk.IsNicknamed = false;

        var (outcome, after) = Legalize(session, pk);

        Assert.Equal((before.PID, before.Nickname), (after.PID, after.Nickname));
        AsRaised(before, after);
        Assert.Contains("name", outcome.Message);
    }

    [Theory]
    [InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.X)]
    [InlineData(GameVersion.SL)]
    public void An_item_it_cannot_hold_is_the_only_thing_taken(GameVersion game)
    {
        var (session, pk) = Raised(game, Species.Pikachu);
        var before = pk.Clone();
        pk.HeldItem = Enumerable.Range(1, session.SaveFile.MaxItemID).First(item => !ItemRestrictions.IsHeldItemAllowed(item, pk.Context));

        var (outcome, after) = Legalize(session, pk);

        before.HeldItem = 0;
        Assert.Equal((before.PID, before.EncryptionConstant), (after.PID, after.EncryptionConstant));
        AsRaised(before, after);
        Assert.Contains("held item", outcome.Message);
    }

    [Fact]
    public void A_good_move_is_never_written_over_by_another_good_one()
    {
        var (session, pk) = Raised(GameVersion.SW, Species.Gyarados, 50);
        foreach (var moves in new ushort[][] { [56, 57, 144, 58], [542, 57, 58, 144], [144, 56, 57, 349] })
        {
            var broken = pk.Clone();
            broken.SetMoves(moves);
            broken.HealPP();
            broken.RefreshChecksum();
            var good = moves.Where((_, i) => new LegalityAnalysis(broken).Info.Moves[i].Valid).ToArray();

            var (outcome, after) = Legalize(session, broken);

            Assert.All(good, move => Assert.True(after.HasMove(move), $"lost {move}: {outcome.Message}"));
        }
    }

    [Theory]
    [InlineData(GameVersion.SW, Species.Gengar)]
    [InlineData(GameVersion.SL, Species.Pikachu)]
    public void The_machines_it_was_taught_stay_learned(GameVersion game, Species species)
    {
        var (session, pk) = Raised(game, species);
        Assert.True(Records(pk) > 4);
        var before = pk.Clone();
        pk.SetMove(0, (ushort)Move.Transform);

        AsRaised(before, Legalize(session, pk).Pk);
    }

    [Theory]
    [InlineData(GameVersion.Pt, Species.Gyarados)]
    [InlineData(GameVersion.HG, Species.Gyarados)]
    [InlineData(GameVersion.SW, Species.Gengar)]
    public void A_level_too_low_never_moves_the_catch_nor_wipes_the_training(GameVersion game, Species species)
    {
        var (session, pk) = Raised(game, species);
        var before = pk.Clone();
        pk.CurrentLevel = 10;

        var (_, after) = Legalize(session, pk);

        Assert.Equal((before.PID, before.MetLocation, before.HeldItem), (after.PID, after.MetLocation, after.HeldItem));
        Assert.Equal(Evs(before), Evs(after));
    }

    [Theory]
    [InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.B)]
    [InlineData(GameVersion.X)]
    public void A_party_pokemon_has_the_stats_of_what_it_became(GameVersion game)
    {
        var (session, pk) = Raised(game, Species.Dragonite);
        pk.SetEVs([252, 252, 252, 252, 252, 252]);
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        session.SaveFile.SetPartySlotAtIndex(pk, 0, EntityImportSettings.None);

        var outcome = new LegalizerService().LegalizeSlot(session, -1, 0);

        Assert.Contains("EVs", outcome.Message);
        var after = session.SaveFile.GetPartySlotAtIndex(0);
        var fresh = after.Clone();
        fresh.ResetPartyStats();
        Assert.Equal((fresh.Stat_HPMax, fresh.Stat_ATK, fresh.Stat_SPE, fresh.Stat_Level), (after.Stat_HPMax, after.Stat_ATK, after.Stat_SPE, after.Stat_Level));
    }

    [Theory]
    [InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.B)]
    [InlineData(GameVersion.X)]
    [InlineData(GameVersion.SW)]
    public void A_shiny_egg_is_mended_and_stays_a_shiny_egg(GameVersion game)
    {
        var session = new SaveEngineSession(BlankSaveFile.Get(game, "Red", LanguageID.English), null);
        Assert.True(new LegalizerService().Generate(session, 0, 0, new GenerationRequest((int)Species.Magikarp, 10, false, null, null, null, null)).Success);
        var made = EggService.MakeEgg(session, 0, 0);
        Assert.True(made.Success, made.Message);
        var before = session.SaveFile.GetBoxSlotAtIndex(0, 0);
        // PKHeX draws the shiny PID at random, and once in 800 it is one Platinum can't give.
        do
        {
            before.SetShiny();
            before.RefreshChecksum();
        } while (!new LegalityAnalysis(before).Valid);
        Assert.True(before.IsEgg && before.IsShiny);
        foreach (var fault in new Action<PKM>[] { pk => pk.HeldItem = 234, pk => pk.Nickname = "Magikarp", pk => pk.CurrentLevel = 30 })
        {
            var broken = before.Clone();
            fault(broken);

            var (_, after) = Legalize(session, broken);

            Assert.True(after.IsEgg && after.IsShiny);
            Assert.Equal(before.PID, after.PID);
        }
    }
}
