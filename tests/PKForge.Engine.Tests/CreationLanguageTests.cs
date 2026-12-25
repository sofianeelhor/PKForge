using PKHeX.Core;
using PKForge.Domain;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// A Pokémon made for a save is named in the save's language. Auto-Legality's trainers all speak
/// English, and a gift only given out in Japan comes in Japanese.
/// </summary>
public class CreationLanguageTests
{
    private static GenerationRequest Asked(Species species) => new((int)species, null, false, null, null, null, null);

    private static (GenerationOutcome Outcome, PKM Made) Make(SaveFile save, Species species)
    {
        using var session = new SaveEngineSession(save, null);
        var outcome = new LegalizerService().Generate(session, 0, 0, Asked(species));
        return (outcome, save.GetBoxSlotAtIndex(0, 0));
    }

    [Theory]
    [InlineData(GameVersion.B, Species.Bulbasaur), InlineData(GameVersion.B, Species.Charmander), InlineData(GameVersion.B, Species.Squirtle)]
    [InlineData(GameVersion.W2, Species.Charizard), InlineData(GameVersion.HG, Species.Gengar), InlineData(GameVersion.Pt, Species.Bulbasaur), InlineData(GameVersion.E, Species.Bulbasaur)]
    [InlineData(GameVersion.X, Species.Bulbasaur), InlineData(GameVersion.AS, Species.Charizard), InlineData(GameVersion.US, Species.Bulbasaur), InlineData(GameVersion.GP, Species.Bulbasaur)]
    [InlineData(GameVersion.SW, Species.Bulbasaur), InlineData(GameVersion.BD, Species.Bulbasaur), InlineData(GameVersion.PLA, Species.Gengar), InlineData(GameVersion.SL, Species.Bulbasaur)]
    [InlineData(GameVersion.ZA, Species.Bulbasaur), InlineData(GameVersion.C, Species.Bulbasaur), InlineData(GameVersion.RD, Species.Bulbasaur)]
    public void A_French_save_gets_French_names(GameVersion game, Species species)
    {
        var (outcome, mon) = Make(BlankSaveFile.Get(game, "Red", LanguageID.French), species);
        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal((int)species, mon.Species);
        Assert.Equal((int)LanguageID.French, mon.Language);
        Assert.Equal(SpeciesName.GetSpeciesNameGeneration((ushort)species, (int)LanguageID.French, mon.Format), mon.Nickname);
        var legality = new LegalityAnalysis(mon);
        Assert.True(legality.Valid, legality.Report());
    }

    [Theory]
    [InlineData(GameVersion.B, LanguageID.Japanese, "サトシ"), InlineData(GameVersion.B2, LanguageID.Korean, "지우"), InlineData(GameVersion.D, LanguageID.German, "Rot")]
    [InlineData(GameVersion.US, LanguageID.ChineseS, "小智"), InlineData(GameVersion.SL, LanguageID.Spanish, "Rojo"), InlineData(GameVersion.ZA, LanguageID.SpanishL, "Rojo")]
    [InlineData(GameVersion.SW, LanguageID.English, "Red"), InlineData(GameVersion.C, LanguageID.Japanese, "サトシ")]
    public void Every_language_has_its_own(GameVersion game, LanguageID language, string trainer)
    {
        var (outcome, mon) = Make(BlankSaveFile.Get(game, trainer, language), Species.Pikachu);
        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(language, (LanguageID)mon.Language);
    }

    /// <summary>Emerald's Celebi was only ever given out abroad: it is still made, in the language it was.</summary>
    [Fact]
    public void What_was_never_given_in_the_language_is_still_made()
    {
        var (outcome, mon) = Make(BlankSaveFile.Get(GameVersion.E, "Red", LanguageID.French), Species.Celebi);
        Assert.True(outcome.Success, outcome.Message);
        Assert.NotEqual((int)LanguageID.French, mon.Language);
        Assert.True(new LegalityAnalysis(mon).Valid);
    }

    [Fact]
    public void A_pasted_set_keeps_the_language_and_the_ball_it_asks_for()
    {
        var save = BlankSaveFile.Get(GameVersion.SL, "Red", LanguageID.French);
        using var session = new SaveEngineSession(save, null);
        var outcome = new LegalizerService().GenerateFromShowdown(session, 0, 0, "Pikachu\nBall: Luxury Ball\nLanguage: German");
        Assert.True(outcome.Success, outcome.Message);
        var mon = save.GetBoxSlotAtIndex(0, 0);
        Assert.Equal((LanguageID.German, Ball.Luxury), ((LanguageID)mon.Language, (Ball)mon.Ball));
    }

    /// <summary>Red's only come from trades, which name them.</summary>
    [Theory]
    [InlineData(GameVersion.RD, Species.MrMime), InlineData(GameVersion.RD, Species.Jynx), InlineData(GameVersion.YW, Species.MrMime)]
    public void A_Game_Boy_trade_keeps_the_name_it_came_with(GameVersion game, Species species)
    {
        for (var i = 0; i < 5; i++)
        {
            var (outcome, mon) = Make(BlankSaveFile.Get(game, "Red", LanguageID.French), species);
            Assert.True(outcome.Success, outcome.Message);
            Assert.NotEqual("", mon.Nickname);
            var legality = new LegalityAnalysis(mon);
            Assert.True(legality.Valid, legality.Report());
        }
    }

    /// <summary>PKHeX calls every international Game Boy and GBA save English: what the player caught says better.</summary>
    [Theory]
    [InlineData(GameVersion.C), InlineData(GameVersion.E), InlineData(GameVersion.RD)]
    public void An_old_save_speaks_as_the_Pokemon_caught_in_it(GameVersion game)
    {
        var save = BlankSaveFile.Get(game, "Red", LanguageID.French);
        Assert.True(Make(save, Species.Bulbasaur).Outcome.Success);
        save.Language = (int)LanguageID.English;
        Assert.Equal(LanguageID.French, TrainerLanguage.Of(save));
        using var session = new SaveEngineSession(save, null);
        Assert.True(new LegalizerService().Generate(session, 0, 1, Asked(Species.Charmander)).Success);
        Assert.Equal((int)LanguageID.French, save.GetBoxSlotAtIndex(0, 1).Language);
    }

    /// <summary>
    /// What a game has is made as met in that game, not in the other one of its pair, nor in an older
    /// game it would have to be sent from.
    /// </summary>
    [Theory]
    [InlineData(GameVersion.SL), InlineData(GameVersion.VL), InlineData(GameVersion.ZA), InlineData(GameVersion.SW), InlineData(GameVersion.SH), InlineData(GameVersion.BD), InlineData(GameVersion.SP)]
    [InlineData(GameVersion.PLA), InlineData(GameVersion.GP), InlineData(GameVersion.US), InlineData(GameVersion.X), InlineData(GameVersion.HG), InlineData(GameVersion.SS), InlineData(GameVersion.Pt)]
    public void A_game_gives_its_own_Pokemon(GameVersion game)
    {
        var save = BlankSaveFile.Get(game, "Red", LanguageID.French);
        var (outcome, mon) = Make(save, Species.Pikachu);
        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(game, mon.Version);
        Assert.True(save.IsFromTrainer(mon));
        Assert.True(new LegalityAnalysis(mon).Valid);
    }

    /// <summary>Their save says "Diamond or Pearl", which no Pokémon is from.</summary>
    [Fact]
    public void Diamond_and_Pearl_give_their_own_Pokemon()
    {
        var save = new SAV4DP { OT = "Red", TID16 = 1234, SID16 = 4321, Language = (int)LanguageID.French };
        var (outcome, mon) = Make(save, Species.Pikachu);
        Assert.Equal((true, GenerationOutcome.MadeLegal), (outcome.Success, outcome.Message));
        Assert.True(mon.Version is GameVersion.D or GameVersion.P, $"{mon.Version}");
        Assert.Equal((int)LanguageID.French, mon.Language);
        // Once one of the player's own says which of the two it is, the next ones agree.
        mon.Version = GameVersion.P;
        mon.RefreshChecksum();
        save.SetBoxSlotAtIndex(mon, 0, 0, EntityImportSettings.None);
        using var session = new SaveEngineSession(save, null);
        Assert.True(new LegalizerService().Generate(session, 0, 1, Asked(Species.Bidoof)).Success);
        Assert.Equal(GameVersion.P, save.GetBoxSlotAtIndex(0, 1).Version);
    }

    /// <summary>Their only gift is Chinese; those from Pokémon GO speak every language.</summary>
    [Theory]
    [InlineData(GameVersion.GP, Species.Meltan), InlineData(GameVersion.GP, Species.Melmetal), InlineData(GameVersion.SW, Species.Meltan), InlineData(GameVersion.SW, Species.Melmetal)]
    public void One_from_elsewhere_that_speaks_the_language_is_preferred(GameVersion game, Species species)
    {
        var (outcome, mon) = Make(BlankSaveFile.Get(game, "Red", LanguageID.French), species);
        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(LanguageID.French, (LanguageID)mon.Language);
        Assert.True(new LegalityAnalysis(mon).Valid);
    }

    [Fact]
    public void A_nickname_is_never_cut_to_the_language()
    {
        var save = BlankSaveFile.Get(GameVersion.SL, "サトシ", LanguageID.Japanese);
        using var session = new SaveEngineSession(save, null);
        var outcome = new LegalizerService().GenerateFromShowdown(session, 0, 0, "Thunderbolt (Pikachu)\nLevel: 50");
        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal("Thunderbolt", save.GetBoxSlotAtIndex(0, 0).Nickname);
        Assert.True(new LegalityAnalysis(save.GetBoxSlotAtIndex(0, 0)).Valid);
    }

    /// <summary>The message says the nickname is what the game can't write.</summary>
    [Fact]
    public void A_Game_Boy_game_that_cannot_write_a_nickname_makes_it_without()
    {
        var save = BlankSaveFile.Get(GameVersion.RD, "サトシ", LanguageID.Japanese);
        using var session = new SaveEngineSession(save, null);
        var outcome = new LegalizerService().GenerateFromShowdown(session, 0, 0, "Sparky (Pikachu)\nLevel: 50");
        Assert.True(outcome.Success, outcome.Message);
        Assert.Contains("nickname", outcome.Message);
        Assert.Equal("ピカチュウ", save.GetBoxSlotAtIndex(0, 0).Nickname);
    }

    private sealed class AnyTrainer : IGenerationOwnershipSettings { public bool UseCurrentTrainerForGeneration => false; }

    /// <summary>Auto-Legality's own trainer is called ALM, which these games have no letters for.</summary>
    [Theory]
    [InlineData(GameVersion.RD), InlineData(GameVersion.C)]
    public void A_Japanese_Game_Boy_game_gets_one_whoever_the_trainer_should_be(GameVersion game)
    {
        var save = BlankSaveFile.Get(game, "サトシ", LanguageID.Japanese);
        using var session = new SaveEngineSession(save, null);
        var outcome = new LegalizerService(new AnyTrainer()).Generate(session, 0, 0, Asked(Species.Pikachu));
        Assert.True(outcome.Success, outcome.Message);
    }

    /// <summary>The French game's own trades have their French names, though real files call themselves English.</summary>
    [Fact]
    public void A_real_French_Red_gives_the_French_name_of_a_trade()
    {
        var save = BlankSaveFile.Get(GameVersion.RD, "Red", LanguageID.French);
        using var session = new SaveEngineSession(save, null);
        for (var slot = 0; slot < 2; slot++) Assert.True(new LegalizerService().Generate(session, 0, slot, Asked(Species.Bulbasaur)).Success);
        save.Language = (int)LanguageID.English;
        Assert.True(new LegalizerService().Generate(session, 0, 2, Asked(Species.Jynx)).Success);
        Assert.Equal("NINI", save.GetBoxSlotAtIndex(0, 2).Nickname, ignoreCase: true);
    }

    /// <summary>PKForge's earlier English ones outnumber the two caught in French.</summary>
    [Fact]
    public void English_ones_made_before_do_not_decide_for_an_old_save()
    {
        var save = BlankSaveFile.Get(GameVersion.E, "Red", LanguageID.French);
        using var session = new SaveEngineSession(save, null);
        for (var slot = 0; slot < 2; slot++) Assert.True(new LegalizerService().Generate(session, 0, slot, Asked(Species.Treecko)).Success);
        save.Language = (int)LanguageID.English;
        for (var slot = 2; slot < 8; slot++)
        {
            var mon = save.GetBoxSlotAtIndex(0, 0);
            mon.Language = (int)LanguageID.English;
            mon.RefreshChecksum();
            save.SetBoxSlotAtIndex(mon, 0, slot, EntityImportSettings.None);
        }
        Assert.Equal(LanguageID.French, TrainerLanguage.Of(save));
    }

    [Fact]
    public void A_save_with_no_language_says_none()
    {
        var save = BlankSaveFile.Get(GameVersion.B, "Red", LanguageID.English);
        save.Language = 0;
        Assert.Null(TrainerLanguage.Of(save));
        Assert.True(Make(save, Species.Pikachu).Outcome.Success);
    }
}
