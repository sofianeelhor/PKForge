using PKForge.Domain;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Legalize corrects what is wrong and leaves the rest: one impossible move does not stop it.</summary>
public sealed class LegalizeRepairTests
{
    private static (SaveEngineSession Session, PKM Pk) Made(GameVersion game, Species species, int level = 50)
    {
        var session = new SaveEngineSession(BlankSaveFile.Get(game, "Red", LanguageID.English), null);
        var outcome = new LegalizerService().Generate(session, 0, 0, new GenerationRequest((int)species, level, false, null, null, null, null));
        Assert.True(outcome.Success, outcome.Message);
        return (session, session.SaveFile.GetBoxSlotAtIndex(0, 0));
    }

    private static (GenerationOutcome Outcome, PKM Pk) Legalize(SaveEngineSession session, PKM broken)
    {
        broken.RefreshChecksum();
        Assert.False(new LegalityAnalysis(broken).Valid);
        session.SaveFile.SetBoxSlotAtIndex(broken, 0, 0, EntityImportSettings.None);
        var outcome = new LegalizerService().LegalizeSlot(session, 0, 0);
        return (outcome, session.SaveFile.GetBoxSlotAtIndex(0, 0));
    }

    private static void Legal(GenerationOutcome outcome, PKM pk)
    {
        Assert.True(outcome.Success, outcome.Message);
        Assert.True(new LegalityAnalysis(pk).Valid, new LegalityAnalysis(pk).Report());
    }

    [Theory]
    [InlineData(GameVersion.E, Species.Pikachu)]
    [InlineData(GameVersion.Pt, Species.Pikachu)]
    [InlineData(GameVersion.B, Species.Gyarados)]
    [InlineData(GameVersion.X, Species.Lucario)]
    [InlineData(GameVersion.US, Species.Gengar)]
    [InlineData(GameVersion.SW, Species.Gengar)]
    [InlineData(GameVersion.SL, Species.Gyarados)]
    public void An_impossible_move_is_replaced_and_nothing_else_moves(GameVersion game, Species species)
    {
        var (session, pk) = Made(game, species);
        var before = pk.Clone();
        pk.SetMove(0, (ushort)Move.Transform);

        var (outcome, after) = Legalize(session, pk);

        Legal(outcome, after);
        Assert.Contains("Transform was replaced.", outcome.Message);
        Assert.False(after.HasMove((ushort)Move.Transform));
        Assert.Equal((before.PID, before.EncryptionConstant, before.IV_HP, before.IV_SPE, before.Ball, before.MetLocation, before.CurrentLevel, before.Nature),
            (after.PID, after.EncryptionConstant, after.IV_HP, after.IV_SPE, after.Ball, after.MetLocation, after.CurrentLevel, after.Nature));
        foreach (var kept in new[] { before.Move2, before.Move3, before.Move4 }.Where(move => move != 0)) Assert.True(after.HasMove(kept));
    }

    [Theory]
    [InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.X)]
    [InlineData(GameVersion.SW)]
    public void An_ability_of_another_species_gives_way_to_its_own(GameVersion game)
    {
        var (session, pk) = Made(game, Species.Pikachu);
        var pid = pk.PID;
        pk.Ability = (int)Ability.WonderGuard;

        var (outcome, after) = Legalize(session, pk);

        Legal(outcome, after);
        Assert.Contains("ability", outcome.Message);
        Assert.Equal(pid, after.PID);
    }

    [Theory]
    [InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.HG)]
    [InlineData(GameVersion.B)]
    [InlineData(GameVersion.SW)]
    public void A_level_too_low_for_its_evolution_goes_up(GameVersion game)
    {
        var (session, pk) = Made(game, Species.Dragonite, 60);
        pk.CurrentLevel = 5;

        var (outcome, after) = Legalize(session, pk);

        Legal(outcome, after);
        Assert.InRange(after.CurrentLevel, 6, 100);
        Assert.Contains($"level {after.CurrentLevel}", outcome.Message);
    }

    [Theory]
    [InlineData(GameVersion.SN)]
    [InlineData(GameVersion.SL)]
    public void One_met_as_what_it_evolved_from_is_made_again_and_evolved(GameVersion game)
    {
        // Pikachu's place is Pichu's too: a Pichu made there is no failure.
        var (session, pk) = Made(game, Species.Pikachu);
        var place = pk.MetLocation;
        var made = LegalizerService.LegalizeKeepingOrigin(session.SaveFile, pk);

        Assert.Equal(((ushort)Species.Pikachu, place), (made.Species, made.MetLocation));
        Assert.True(new LegalityAnalysis(made).Valid, new LegalityAnalysis(made).Report());
    }

    [Fact]
    public void A_partner_keeps_its_level_when_made_again()
    {
        var (session, pk) = Made(GameVersion.GP, Species.Pikachu);
        pk.CurrentLevel = 20;
        pk.MetLevel = 50;

        var (outcome, after) = Legalize(session, pk);

        Legal(outcome, after);
        Assert.Equal(20, after.CurrentLevel);
    }

    [Fact]
    public async Task A_gender_it_cannot_have_never_searches_forever()
    {
        var (session, pk) = Made(GameVersion.HG, Species.Mewtwo, 100);
        pk.Gender = 1;
        pk.RefreshChecksum();

        var repair = Task.Run(() => LegalizerService.LegalizeKeepingOrigin(session.SaveFile, pk));

        Assert.Same(repair, await Task.WhenAny(repair, Task.Delay(TimeSpan.FromSeconds(30))));
        Assert.True(new LegalityAnalysis(await repair).Valid);
    }

    [Fact]
    public void A_shiny_that_cannot_be_is_left_alone_and_the_reason_said()
    {
        var (session, pk) = Made(GameVersion.B, Species.Victini);
        pk.SetShiny();
        pk.RefreshChecksum();
        var before = pk.Data.ToArray();

        var (outcome, after) = Legalize(session, pk);

        Assert.False(outcome.Success);
        Assert.Equal("Victini can't be shiny here. Turn shiny off, then legalize it again.", outcome.Message);
        Assert.Equal(before, after.Data.ToArray());
    }

    [Fact]
    public void A_whole_box_says_which_ones_could_not_be()
    {
        var (session, pk) = Made(GameVersion.B, Species.Victini);
        var victini = pk.Clone();
        Assert.True(new LegalizerService().Generate(session, 0, 1, new GenerationRequest((int)Species.Gyarados, 50, false, null, null, null, null)).Success);
        var gyarados = session.SaveFile.GetBoxSlotAtIndex(0, 1);
        victini.SetShiny();
        victini.RefreshChecksum();
        gyarados.SetMove(0, (ushort)Move.Transform);
        gyarados.RefreshChecksum();
        session.SaveFile.SetBoxSlotAtIndex(victini, 0, 0, EntityImportSettings.None);
        session.SaveFile.SetBoxSlotAtIndex(gyarados, 0, 1, EntityImportSettings.None);

        var outcome = new LegalizerService().LegalizeSlots(session, [(0, 0), (0, 1)]);

        Assert.True(outcome.Success);
        Assert.Equal("Legalized 1 Pokémon. 1 couldn't be and stayed as they were. Victini can't be shiny here. Turn shiny off, then legalize it again.", outcome.Message);
        Assert.True(session.SaveFile.GetBoxSlotAtIndex(0, 0).IsShiny);
    }
}
