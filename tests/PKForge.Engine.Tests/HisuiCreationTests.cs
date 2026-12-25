using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// The forms and species of Hisui, made for the Bank and in a Legends: Arceus save: the only game of
/// generation 8 that has them.
/// </summary>
public sealed class HisuiCreationTests
{
    public static TheoryData<Species, int> Hisui => new()
    {
        { Species.Growlithe, 1 }, { Species.Arcanine, 1 }, { Species.Voltorb, 1 }, { Species.Electrode, 1 }, { Species.Typhlosion, 1 }, { Species.Qwilfish, 1 },
        { Species.Sneasel, 1 }, { Species.Samurott, 1 }, { Species.Lilligant, 1 }, { Species.Zorua, 1 }, { Species.Zoroark, 1 }, { Species.Braviary, 1 },
        { Species.Sliggoo, 1 }, { Species.Goodra, 1 }, { Species.Avalugg, 1 }, { Species.Decidueye, 1 },
        { Species.Wyrdeer, 0 }, { Species.Kleavor, 0 }, { Species.Ursaluna, 0 }, { Species.Basculegion, 0 }, { Species.Basculegion, 1 }, { Species.Sneasler, 0 },
        { Species.Overqwil, 0 }, { Species.Enamorus, 0 }, { Species.Enamorus, 1 }, { Species.Dialga, 1 }, { Species.Palkia, 1 }, { Species.Basculin, 2 },
    };

    /// <summary>What Legends: Arceus has in no usual form.</summary>
    private static readonly (Species Species, byte Form)[] NeverUsual =
    [
        (Species.Growlithe, 1), (Species.Arcanine, 1), (Species.Voltorb, 1), (Species.Electrode, 1), (Species.Typhlosion, 1), (Species.Qwilfish, 1), (Species.Samurott, 1),
        (Species.Lilligant, 1), (Species.Basculin, 2), (Species.Zorua, 1), (Species.Zoroark, 1), (Species.Braviary, 1), (Species.Sliggoo, 1), (Species.Goodra, 1), (Species.Avalugg, 1), (Species.Decidueye, 1),
    ];

    private static GenerationRequest Asked(Species species, int form = 0) => new((int)species, null, false, null, null, null, null, form);

    private static SaveFile Arceus()
    {
        var save = BlankSaveFile.Get(GameVersion.PLA, "Rei", LanguageID.French);
        (save.TID16, save.SID16) = (12345, 54321);
        return save;
    }

    private static (GenerationOutcome Outcome, PKM Made, SaveFile Save) InArceus(GenerationRequest request)
    {
        var save = Arceus();
        using var session = new SaveEngineSession(save, null);
        return (new LegalizerService().Generate(session, 0, 0, request), save.GetBoxSlotAtIndex(0, 0), save);
    }

    private static PKM Read(GeneratedEntity? made)
    {
        Assert.NotNull(made);
        return EntityFormat.GetFromBytes(made.Data, made.Info.Format switch { "PK9" => EntityContext.Gen9, "PA8" => EntityContext.Gen8a, "PB8" => EntityContext.Gen8b, _ => EntityContext.Gen8 })!;
    }

    private static void FromHisui(PKM pk, Species species, int form)
    {
        Assert.IsType<PA8>(pk);
        Assert.Equal(((ushort)species, (byte)form, GameVersion.PLA), (pk.Species, pk.Form, pk.Version));
        Assert.True(new LegalityAnalysis(pk).Valid, new LegalityAnalysis(pk).Report());
    }

    [Theory]
    [MemberData(nameof(Hisui))]
    public void The_Bank_offers_it_and_makes_it_in_Legends_Arceus(Species species, int form)
    {
        var place = PokemonForms.AcrossGames((int)species).Single(games => games[0].Form.Stored == form && games[0].Form.Note.Length == 0).Single(game => game.Game == "Legends: Arceus");
        using var session = place.Open();
        var made = Read(new LegalizerService().GenerateData(session, Asked(species, place.Form.Stored) with { Look = place.Form }));
        FromHisui(made, species, form);
        Assert.Equal(("PKForge", (int)LanguageID.English), (made.OriginalTrainerName, made.Language));
    }

    [Theory]
    [MemberData(nameof(Hisui))]
    public void Generation_8_makes_it_in_Legends_Arceus(Species species, int form)
    {
        using var session = new SaveEngine().OpenBlankSession(8);
        FromHisui(Read(new LegalizerService().GenerateData(session, Asked(species, form))), species, form);
    }

    [Theory]
    [MemberData(nameof(Hisui))]
    public void A_Legends_Arceus_save_makes_it_its_players_own(Species species, int form)
    {
        var (outcome, made, save) = InArceus(Asked(species, form));
        Assert.Equal((true, GenerationOutcome.MadeLegal), (outcome.Success, outcome.Message));
        FromHisui(made, species, form);
        Assert.True(save.IsFromTrainer(made));
        Assert.Equal((int)LanguageID.French, made.Language);
    }

    [Theory]
    [InlineData("Typhlosion-Hisui", Species.Typhlosion, 1)]
    [InlineData("Voltorb-Hisui", Species.Voltorb, 1)]
    [InlineData("Basculin-White-Striped", Species.Basculin, 2)]
    [InlineData("Basculegion", Species.Basculegion, 0)]
    [InlineData("Basculegion-F", Species.Basculegion, 1)]
    [InlineData("Enamorus-Therian", Species.Enamorus, 1)]
    [InlineData("Dialga-Origin", Species.Dialga, 1)]
    public void A_pasted_set_makes_it_in_generation_8(string text, Species species, int form)
    {
        using var session = new SaveEngine().OpenBlankSession(8);
        FromHisui(Read(new LegalizerService().GenerateDataFromShowdown(session, text)), species, form);
    }

    [Theory]
    [InlineData(Species.Typhlosion, 1)]
    [InlineData(Species.Voltorb, 1)]
    [InlineData(Species.Zoroark, 1)]
    [InlineData(Species.Ursaluna, 0)]
    [InlineData(Species.Basculegion, 1)]
    public void Every_choice_is_kept(Species species, int form)
    {
        foreach (var ball in new[] { Ball.LAPoke, Ball.LAGreat, Ball.LAUltra, Ball.LAFeather, Ball.LAWing, Ball.LAJet, Ball.LAHeavy, Ball.LALeaden, Ball.LAGigaton })
        {
            var (outcome, made, save) = InArceus(Asked(species, form) with { Level = 80, Shiny = true, Nature = (int)Nature.Jolly, Ball = (int)ball });
            Assert.Equal((true, GenerationOutcome.MadeLegal), (outcome.Success, outcome.Message));
            FromHisui(made, species, form);
            Assert.Equal((80, true, Nature.Jolly, ball), (made.CurrentLevel, made.IsShiny, made.Nature, (Ball)made.Ball));
            Assert.True(save.IsFromTrainer(made));
        }
    }

    /// <summary>The balls Hisui makes in its own way share their names with the older ones.</summary>
    [Theory]
    [InlineData(Ball.Poke, Ball.LAPoke)]
    [InlineData(Ball.Great, Ball.LAGreat)]
    [InlineData(Ball.Ultra, Ball.LAUltra)]
    [InlineData(Ball.Heavy, Ball.LAHeavy)]
    public void A_ball_is_Hisuis_own(Ball asked, Ball given)
    {
        var (outcome, made, _) = InArceus(Asked(Species.Voltorb, 1) with { Ball = (int)asked });
        Assert.Equal(GenerationOutcome.MadeLegal, outcome.Message);
        FromHisui(made, Species.Voltorb, 1);
        Assert.Equal(given, (Ball)made.Ball);
    }

    /// <summary>A ball Hisui doesn't have, on one that can come from a game that does.</summary>
    [Theory]
    [InlineData(Species.Voltorb, 1, Ball.Dusk)]
    [InlineData(Species.Typhlosion, 1, Ball.Beast)]
    [InlineData(Species.Dialga, 1, Ball.Dusk)]
    public void A_ball_Hisui_lacks_comes_from_another_game(Species species, int form, Ball ball)
    {
        var (outcome, made, save) = InArceus(Asked(species, form) with { Ball = (int)ball });
        Assert.StartsWith(GenerationOutcome.MadeLegal + " It comes from ", outcome.Message);
        Assert.DoesNotContain("Ball", outcome.Message);
        Assert.Equal(((ushort)species, (byte)form, ball), (made.Species, made.Form, (Ball)made.Ball));
        Assert.True(new LegalityAnalysis(made).Valid, new LegalityAnalysis(made).Report());
        Assert.True(TrainerInfoExtensions.IsFromTrainerNoVersion(save, made));
    }

    /// <summary>The first catch or gift found can't be in every ball a hatched one can.</summary>
    [Theory]
    [InlineData(GameVersion.SL, Species.Sprigatito, Ball.Love)]
    [InlineData(GameVersion.VL, Species.Fuecoco, Ball.Luxury)]
    [InlineData(GameVersion.SW, Species.Grookey, Ball.Moon)]
    [InlineData(GameVersion.BD, Species.Turtwig, Ball.Dream)]
    [InlineData(GameVersion.BD, Species.Eevee, Ball.Safari)]
    public void A_ball_only_a_hatched_one_can_have_is_kept(GameVersion game, Species species, Ball ball)
    {
        using var session = new SaveEngine().OpenBlankSession(game);
        foreach (var request in new[] { Asked(species), Asked(species) with { Level = 50, Shiny = true, Nature = (int)Nature.Timid } })
        {
            var made = Read(new LegalizerService().GenerateData(session, request with { Ball = (int)ball }, out var outcome));
            Assert.Equal((true, GenerationOutcome.MadeLegal), (outcome.Success, outcome.Message));
            Assert.True(new LegalityAnalysis(made).Valid, new LegalityAnalysis(made).Report());
            Assert.Equal((ball, game, "PKForge", request.Shiny), ((Ball)made.Ball, made.Version, made.OriginalTrainerName, made.IsShiny));
            if (request.Level is { } level) Assert.Equal((level, Nature.Timid), (made.CurrentLevel, made.StatAlignment));
        }
    }

    /// <summary>A ball is only called impossible when it is legal on none of PKHeX's own encounters, from any game.</summary>
    [Theory]
    [InlineData(GameVersion.SL, Species.Sprigatito)]
    [InlineData(GameVersion.SW, Species.Grookey)]
    [InlineData(GameVersion.BD, Species.Gible)]
    [InlineData(GameVersion.PLA, Species.Enamorus)]
    [InlineData(GameVersion.UM, Species.Rowlet)]
    [InlineData(GameVersion.Pt, Species.Turtwig)]
    [InlineData(GameVersion.Pt, Species.Eevee)]
    [InlineData(GameVersion.E, Species.Mudkip)]
    public void A_ball_called_impossible_is(GameVersion game, Species species)
    {
        var save = BlankSaveFile.Get(game, "Rei", LanguageID.French);
        (save.TID16, save.SID16) = (12345, 54321);
        using var session = new SaveEngineSession(save, null);
        var names = GameInfo.GetStrings("en").balllist;
        var impossible = 0;
        for (var ball = Ball.Master; ball <= (Ball)Math.Min(save.MaxBallID, (int)Ball.Beast); ball++)
        {
            var outcome = new LegalizerService().Generate(session, 0, 0, Asked(species) with { Ball = (int)ball });
            Assert.True(outcome.Success, outcome.Message);
            var made = save.GetBoxSlotAtIndex(0, 0);
            Assert.True(new LegalityAnalysis(made).Valid);
            if (names[made.Ball] == names[(int)ball])
            {
                Assert.DoesNotContain("Ball", outcome.Message);
                continue;
            }
            Assert.EndsWith($" {names[made.Ball]}.", outcome.Message);
            if (!outcome.Message.Contains("It can't come in a", StringComparison.Ordinal))
            {
                Assert.Contains("PKForge couldn't make it in a", outcome.Message);
                continue;
            }
            impossible++;
            Assert.False(LegalIn(save, species, ball), $"{species} can be in a {names[(int)ball]}");
        }
        Assert.True(impossible > 0);
    }

    private static bool LegalIn(SaveFile save, Species species, Ball ball)
    {
        var blank = EntityBlank.GetBlank(save);
        (blank.Species, blank.CurrentLevel) = ((ushort)species, 100);
        var games = GameUtil.GetVersionsWithinRange(blank, save.Context).Where(game => game is GameVersion.GO || game.Generation >= 3).ToArray();
        foreach (var met in EncounterSearch.Find(blank, save, default, met => met.Species == (ushort)species, int.MaxValue, games))
        {
            var pk = met.ConvertToPKM(save);
            if (pk.IsEgg) pk.ForceHatchPKM(save);
            if (EntityConverter.ConvertToType(pk, blank.GetType(), out _) is not { } brought) continue;
            brought.Ball = (byte)ball;
            brought.RefreshChecksum();
            // Platinum's own have no room for HeartGold's balls: PKHeX writes a Poké Ball instead.
            if (brought.Ball == (byte)ball && new LegalityAnalysis(brought).Valid) return true;
        }
        return false;
    }

    /// <summary>A shiny one is given in a Cherish Ball: that ball isn't impossible, but a plain one can't have it.</summary>
    [Fact]
    public void A_ball_the_other_choices_rule_out_is_not_called_impossible()
    {
        using var session = new SaveEngine().OpenBlankSession(GameVersion.SW);
        var made = Read(new LegalizerService().GenerateData(session, Asked(Species.Zacian) with { Ball = (int)Ball.Cherish }, out var outcome));
        Assert.False(made.IsShiny);
        Assert.StartsWith(GenerationOutcome.MadeLegal + " PKForge couldn't make it in a Cherish Ball, so it's in a", outcome.Message);

        made = Read(new LegalizerService().GenerateData(session, Asked(Species.Zacian) with { Ball = (int)Ball.Cherish, Shiny = true }, out outcome));
        Assert.Equal((Ball.Cherish, true, GenerationOutcome.MadeLegal + " Its trainer is the event's."), ((Ball)made.Ball, made.IsShiny, outcome.Message));
    }

    /// <summary>Legends: Arceus's own gift, with a stranger's trainer, fits these levels first; Violet has the player's.</summary>
    [Theory]
    [InlineData(Species.Growlithe)]
    [InlineData(Species.Arcanine)]
    public void The_players_own_comes_before_a_gift(Species species)
    {
        for (var level = 25; level <= 29; level++)
        {
            var (outcome, made, save) = InArceus(Asked(species, 1) with { Level = level });
            Assert.True(outcome.Success, outcome.Message);
            Assert.DoesNotContain("the event's", outcome.Message);
            Assert.Equal(((ushort)species, (byte)1, level), (made.Species, made.Form, (int)made.CurrentLevel));
            Assert.True(new LegalityAnalysis(made).Valid);
            Assert.True(TrainerInfoExtensions.IsFromTrainerNoVersion(save, made));
        }
    }

    /// <summary>Under the levels Hisui has it at, it comes from another game, legal and the player's own, and that is said.</summary>
    [Theory]
    [InlineData(Species.Voltorb, 1, 5, false)]
    [InlineData(Species.Typhlosion, 1, 20, false)]
    [InlineData(Species.Dialga, 1, 100, true)]
    public void What_Hisui_cannot_give_says_where_it_comes_from(Species species, int form, int level, bool shiny)
    {
        var (outcome, made, save) = InArceus(Asked(species, form) with { Level = level, Shiny = shiny });
        Assert.StartsWith(GenerationOutcome.MadeLegal + " It comes from ", outcome.Message);
        Assert.Equal(((ushort)species, (byte)form, level, shiny), (made.Species, made.Form, (int)made.CurrentLevel, made.IsShiny));
        Assert.True(new LegalityAnalysis(made).Valid);
        Assert.NotEqual(GameVersion.PLA, made.Version);
        Assert.True(TrainerInfoExtensions.IsFromTrainerNoVersion(save, made));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void What_stops_it_is_told(int form)
    {
        using var session = new SaveEngineSession(Arceus(), null);
        var (legalizer, request) = (new LegalizerService(), Asked(Species.Typhlosion, form) with { Level = 5 });
        var outcome = legalizer.Generate(session, 0, 0, request);
        Assert.True(outcome is { Success: false, Searched: true });
        Assert.Equal(new GenerationRefusal(BirthChoice.Level, "must be at least level 15."), legalizer.WhyNot(session, request));

        request = Asked(Species.Typhlosion, form) with { Moves = [(int)Move.Surf] };
        Assert.True(legalizer.Generate(session, 0, 0, request) is { Success: false, Searched: true });
        Assert.Equal(new GenerationRefusal(BirthChoice.Moves, "can't know Surf in this game."), legalizer.WhyNot(session, request));
    }

    /// <summary>HOME gives a shiny Enamorus at level 50, under the one of the story.</summary>
    [Theory]
    [InlineData(50)]
    [InlineData(69)]
    public void Enamorus_is_shiny_only_when_asked(int level)
    {
        foreach (var shiny in new[] { false, true })
        {
            var (outcome, made, _) = InArceus(Asked(Species.Enamorus) with { Level = level, Shiny = shiny });
            Assert.True(outcome.Success, outcome.Message);
            Assert.Equal((level, shiny), (made.CurrentLevel, made.IsShiny));
            Assert.True(new LegalityAnalysis(made).Valid);
        }
    }

    /// <summary>A name alone (a pasted set, a species missing from the Pokédex, a random team) is the form the game has.</summary>
    [Fact]
    public void A_name_alone_is_the_form_the_game_has()
    {
        var save = Arceus();
        using var session = new SaveEngineSession(save, null);
        var legalizer = new LegalizerService();
        var filled = legalizer.FillSpecies(session, [.. NeverUsual.Select(x => (int)x.Species)]);
        Assert.Equal((true, $"Generated {NeverUsual.Length} legal Pokémon into empty slots."), (filled.Success, filled.Message));
        for (var i = 0; i < NeverUsual.Length; i++)
        {
            var (species, form) = NeverUsual[i];
            FromHisui(save.GetBoxSlotAtIndex(i), species, form);
            Assert.True(legalizer.Generate(session, 5, 0, Asked(species)).Success);
            FromHisui(save.GetBoxSlotAtIndex(5, 0), species, form);
            Assert.Equal(form, legalizer.ReadSet(session, GameInfo.GetStrings("en").specieslist[(int)species])!.Form);
        }
    }

    /// <summary>Everywhere else the usual form exists: nothing asked by its name alone changes there.</summary>
    [Fact]
    public void Only_Legends_Arceus_lacks_usual_forms()
    {
        (Species, byte)[] Lacking(GameVersion game)
        {
            var save = BlankSaveFile.Get(game, "PKForge", LanguageID.English);
            return [.. Enumerable.Range(1, save.MaxSpeciesID).Select(id => ((Species)id, PokemonForms.UsualIn(save, (ushort)id))).Where(x => x.Item2 != 0)];
        }
        Assert.Equal(NeverUsual, Lacking(GameVersion.PLA));
        foreach (var game in new[] { GameVersion.C, GameVersion.E, GameVersion.Pt, GameVersion.B2, GameVersion.AS, GameVersion.UM, GameVersion.GP, GameVersion.SW, GameVersion.BD, GameVersion.SL, GameVersion.ZA })
            Assert.Empty(Lacking(game));
    }

    [Fact]
    public void The_other_games_make_what_they_made()
    {
        var legalizer = new LegalizerService();
        var engine = new SaveEngine();
        foreach (var (game, species, form, type) in new[]
                 {
                     (GameVersion.SW, Species.Pikachu, 0, typeof(PK8)), (GameVersion.SW, Species.Growlithe, 0, typeof(PK8)), (GameVersion.BD, Species.Voltorb, 0, typeof(PB8)),
                     (GameVersion.BD, Species.Typhlosion, 0, typeof(PB8)), (GameVersion.SL, Species.Voltorb, 1, typeof(PK9)), (GameVersion.VL, Species.Typhlosion, 0, typeof(PK9)), (GameVersion.VL, Species.Typhlosion, 1, typeof(PK9)),
                 })
        {
            using var session = engine.OpenBlankSession(game);
            var made = Read(legalizer.GenerateData(session, Asked(species, form)));
            Assert.IsType(type, made);
            Assert.Equal(((ushort)species, (byte)form), (made.Species, made.Form));
            Assert.True(new LegalityAnalysis(made).Valid);
        }
    }

    /// <summary>Looking for a ball narrows PKHeX's search for the whole app: an egg asked for meanwhile found none.</summary>
    [Fact]
    public async Task ASearchMadeWhileABallIsLookedForMissesNothing()
    {
        var save = BlankSaveFile.Get(GameVersion.VL, "Sof", LanguageID.English);
        int Known() => EncounterDatabase.Enumerate(save, (int)Species.Sprigatito, 0, GameVersion.SL).Count;
        var all = Known();
        using var stop = new CancellationTokenSource();
        var balls = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested) LegalizerService.SourcesOf(save, (ushort)Species.Sprigatito, 0, Ball.Love);
        });
        try { for (var i = 0; i < 200; i++) Assert.Equal(all, Known()); }
        finally { stop.Cancel(); await balls; }
    }
}
