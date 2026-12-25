using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Why a Pokémon could not be made, and what a pasted set asks for.</summary>
public sealed class CreationRefusalTests
{
    private static GenerationRequest Asked(Species species, int? level = null, bool shiny = false, int? nature = null, int? ability = null, int? ball = null, IReadOnlyList<int>? moves = null) =>
        new((int)species, level, shiny, nature, ability, ball, moves);

    [Theory]
    [InlineData(5, Species.Charizard, 36)]
    [InlineData(4, Species.Garchomp, 48)]
    [InlineData(5, Species.Hydreigon, 64)]
    public void A_level_under_the_least_one_says_which_it_is(int generation, Species species, int least)
    {
        using var session = new SaveEngine().OpenBlankSession(generation);
        var why = new LegalizerService().WhyNot(session, Asked(species, level: 5, nature: 3));
        Assert.Equal(BirthChoice.Level, why?.Choice);
        Assert.Equal($"must be at least level {least}.", why?.Message);
    }

    [Fact]
    public void A_level_it_can_have_is_not_blamed()
    {
        using var session = new SaveEngine().OpenBlankSession(5);
        var why = new LegalizerService().WhyNot(session, Asked(Species.Charizard, level: 60, nature: 3));
        Assert.NotNull(why);
        Assert.Null(why.Choice);
    }

    [Fact]
    public void The_only_thing_asked_is_what_stops_it()
    {
        using var session = new SaveEngine().OpenBlankSession(5);
        var legalizer = new LegalizerService();
        Assert.Equal(BirthChoice.Shiny, legalizer.WhyNot(session, Asked(Species.Victini, shiny: true))?.Choice);
        var moves = legalizer.WhyNot(session, Asked(Species.Magikarp, moves: [(int)Move.Surf]));
        Assert.Equal((BirthChoice.Moves, "can't know Surf in this game."), (moves?.Choice, moves?.Message));
        Assert.Null(legalizer.WhyNot(session, Asked(Species.Charizard)));
    }

    [Fact]
    public void A_pasted_set_is_read_for_what_it_settles()
    {
        using var session = new SaveEngine().OpenBlankSession(5);
        var set = new LegalizerService().ReadSet(session, "Garchomp @ Choice Scarf\nAbility: Sand Veil\nLevel: 78\nShiny: Yes\nBall: Dusk Ball\nJolly Nature\n- Earthquake\n- Outrage");
        Assert.NotNull(set);
        Assert.Equal(((int)Species.Garchomp, 78, true, "Dusk Ball"), (set.Species, set.Level, set.Shiny, set.Ball));
        Assert.Equal((int)Nature.Jolly, set.Nature);
        Assert.Equal([(int)Move.Earthquake, (int)Move.Outrage], set.Moves);
        Assert.True(set.Settled.SetEquals([BirthChoice.Level, BirthChoice.Nature, BirthChoice.Ability, BirthChoice.Item, BirthChoice.Moves, BirthChoice.Ball]));
    }

    [Fact]
    public void A_short_set_leaves_the_rest_open()
    {
        using var session = new SaveEngine().OpenBlankSession(5);
        var legalizer = new LegalizerService();
        var set = legalizer.ReadSet(session, "Pikachu\n- Thunderbolt");
        Assert.True(set?.Settled.SetEquals([BirthChoice.Level, BirthChoice.Moves]));
        Assert.Null(legalizer.ReadSet(session, "nothing of the kind"));
    }

    [Fact]
    public void A_species_the_game_lacks_is_said_as_such_and_no_choice_is_blamed()
    {
        using var session = new SaveEngineSession(BlankSaveFile.Get(GameVersion.E, "PKForge", LanguageID.English), null);
        var legalizer = new LegalizerService();
        Assert.Null(legalizer.GenerateDataFromShowdown(session, "Sprigatito\nLevel: 5", false, out var outcome));
        Assert.False(outcome.Searched);
        Assert.Contains("does not exist in this generation", outcome.Message);
    }

    [Fact]
    public void A_search_that_finds_nothing_says_that_it_searched()
    {
        using var session = new SaveEngineSession(BlankSaveFile.Get(GameVersion.B, "PKForge", LanguageID.English), null);
        Assert.Null(new LegalizerService().GenerateData(session, Asked(Species.Charizard, level: 5), out var outcome));
        Assert.True(outcome is { Success: false, Searched: true });
    }

    [Theory]
    [InlineData("Pikachu\n- Thunderbolt", false, false)]
    [InlineData("Pikachu\nLevel: 100\n- Thunderbolt", true, false)]
    [InlineData("Pikachu\nLevel: 12", true, false)]
    [InlineData("Charizard-Gmax\nLevel: 50", true, true)]
    public void A_pasted_level_counts_only_when_the_set_has_one(string text, bool level, bool gigantamax)
    {
        using var session = new SaveEngineSession(BlankSaveFile.Get(GameVersion.SW, "PKForge", LanguageID.English), null);
        var set = new LegalizerService().ReadSet(session, text);
        Assert.Equal((level, gigantamax), (set!.SaysLevel, set.Gigantamax));
    }

    [Fact]
    public void Luminescent_Platinum_reads_its_least_levels_as_Brilliant_Diamond_does()
    {
        var retail = BlankSaveFile.Get(GameVersion.BD, "PKForge", LanguageID.English);
        var hack = new SAV8BSLuminescent(retail.Data.ToArray());
        Assert.NotNull(LegalizerService.LeastLevel(hack, (ushort)Species.Garchomp, 0));
        Assert.Equal(LegalizerService.LeastLevel(retail, (ushort)Species.Garchomp, 0), LegalizerService.LeastLevel(hack, (ushort)Species.Garchomp, 0));
    }

    /// <summary>The least level is looked for in every game without failing: Pikachu, or what evolves into it, is met low everywhere.</summary>
    [Theory]
    [InlineData(GameVersion.RD), InlineData(GameVersion.C), InlineData(GameVersion.E), InlineData(GameVersion.FR), InlineData(GameVersion.Pt), InlineData(GameVersion.HG)]
    [InlineData(GameVersion.B), InlineData(GameVersion.B2), InlineData(GameVersion.X), InlineData(GameVersion.OR), InlineData(GameVersion.SN), InlineData(GameVersion.US)]
    [InlineData(GameVersion.GP), InlineData(GameVersion.SW), InlineData(GameVersion.BD), InlineData(GameVersion.PLA), InlineData(GameVersion.SL), InlineData(GameVersion.ZA)]
    public void Every_game_gives_a_least_level(GameVersion game)
    {
        var least = LegalizerService.LeastLevel(BlankSaveFile.Get(game, "PKForge", LanguageID.English), (ushort)Species.Raichu, 0);
        Assert.InRange(least ?? 0, 1, 50);
    }

    [Theory]
    [InlineData(GameVersion.RD), InlineData(GameVersion.C), InlineData(GameVersion.E), InlineData(GameVersion.Pt), InlineData(GameVersion.B), InlineData(GameVersion.X)]
    [InlineData(GameVersion.US), InlineData(GameVersion.GP), InlineData(GameVersion.SW), InlineData(GameVersion.BD), InlineData(GameVersion.PLA), InlineData(GameVersion.SL)]
    public void Made_in_the_party_it_has_the_stats_of_its_level(GameVersion game)
    {
        var save = BlankSaveFile.Get(game, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        var made = new LegalizerService().Generate(session, -1, 0, Asked(Species.Pikachu));
        Assert.True(made.Success, made.Message);
        var mon = save.GetPartySlotAtIndex(0);
        Assert.Equal((int)Species.Pikachu, mon.Species);
        var due = mon.Clone();
        due.ResetPartyStats();
        Assert.Equal((due.Stat_HPMax, due.Stat_HPMax, due.Stat_ATK, due.Stat_SPE, due.CurrentLevel), (mon.Stat_HPMax, mon.Stat_HPCurrent, mon.Stat_ATK, mon.Stat_SPE, mon.Stat_Level));
    }

}
