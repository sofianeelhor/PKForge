using PKForge.Domain;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>A repair must not hang, give back another Pokémon, or refuse one that only needs a word changed.</summary>
public sealed class LegalizeEdgeTests
{
    private static SaveEngineSession Blank(GameVersion game) => new(BlankSaveFile.Get(game, "Red", LanguageID.English), null);

    private static (SaveEngineSession Session, PKM Pk) Made(GameVersion game, Species species, int level = 50, byte form = 0)
    {
        var session = Blank(game);
        var outcome = new LegalizerService().Generate(session, 0, 0, new GenerationRequest((int)species, level, false, null, null, null, null) { Form = form });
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

    private static PKM Legal((GenerationOutcome Outcome, PKM Pk) repaired)
    {
        Assert.True(repaired.Outcome.Success, repaired.Outcome.Message);
        Assert.True(new LegalityAnalysis(repaired.Pk).Valid, new LegalityAnalysis(repaired.Pk).Report());
        return repaired.Pk;
    }

    private static async Task<T> Soon<T>(Func<T> work)
    {
        var task = Task.Run(work);
        Assert.Same(task, await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(40))));
        return await task;
    }

    [Theory]
    [InlineData(GameVersion.RD)]
    [InlineData(GameVersion.C)]
    public async Task A_shiny_of_the_first_games_never_hangs(GameVersion game)
    {
        var session = Blank(game);
        var pk = session.SaveFile.BlankPKM;
        (pk.Species, pk.CurrentLevel, pk.OriginalTrainerName, pk.TID16) = ((ushort)Species.Mew, 5, "Red", 12345);
        (pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA) = (10, 10, 10, 10);
        pk.SetMoves([(ushort)Move.Splash]);
        pk.RefreshChecksum();
        Assert.True(pk.IsShiny);

        Assert.NotEmpty((await Soon(() => Legalize(session, pk))).Outcome.Message);
        Assert.True(await Soon(() => ShinySwitch.TurnOff(pk)));
        Assert.False(pk.IsShiny);
    }

    [Theory]
    [InlineData(Species.Charizard)]
    [InlineData(Species.Eevee)]
    [InlineData(Species.Onix)]
    [InlineData(Species.Dragonair)]
    public void A_partner_raised_to_the_top_stays_there(Species species)
    {
        var (session, pk) = Made(GameVersion.GP, species, 40);
        foreach (var nature in new[] { Nature.Adamant, Nature.Modest, Nature.Timid, Nature.Hardy })
        {
            var raised = pk.Clone();
            raised.Nature = raised.StatAlignment = nature;
            raised.CurrentLevel = 100;

            Assert.Equal(100, Legal(Legalize(session, raised)).CurrentLevel);
        }
    }

    [Theory]
    [InlineData(GameVersion.C)]
    [InlineData(GameVersion.E)]
    [InlineData(GameVersion.HG)]
    [InlineData(GameVersion.B2)]
    [InlineData(GameVersion.AS)]
    [InlineData(GameVersion.US)]
    [InlineData(GameVersion.SW)]
    [InlineData(GameVersion.BD)]
    [InlineData(GameVersion.SL)]
    public void An_egg_with_one_thing_wrong_stays_that_egg(GameVersion game)
    {
        var session = Blank(game);
        var species = game is GameVersion.E ? Species.Wynaut : game is GameVersion.C ? Species.Pichu : Species.Riolu;
        var egg = EggService.CreateEgg(session.SaveFile, (ushort)species, 0, EncounterCriteria.Unrestricted, out _);
        Assert.NotNull(egg);
        Assert.True(new LegalityAnalysis(egg).Valid, new LegalityAnalysis(egg).Report());
        var faults = new (string What, Action<PKM> Do)[]
        {
            ("move", pk => pk.SetMove(3, (ushort)Move.Surf)),
            ("level", pk => pk.CurrentLevel = 40),
            ("name", pk => pk.Nickname = "Omelette"),
        };
        foreach (var (what, fault) in faults)
        {
            var broken = egg.Clone();
            fault(broken);
            broken.RefreshChecksum();
            if (new LegalityAnalysis(broken).Valid) continue;

            var (outcome, after) = Legalize(session, broken);

            Assert.True(outcome.Success, $"{game} {what}: {outcome.Message}");
            Assert.True(after.IsEgg && after.Species == egg.Species && after.PID == egg.PID, $"{game} {what}");
        }
    }

    [Theory]
    [InlineData(GameVersion.Pt, 1)]
    [InlineData(GameVersion.SW, 2)]
    public void An_appliance_stays_in_its_rotom(GameVersion game, byte form)
    {
        var (session, pk) = Made(game, Species.Rotom, 60, form);
        Assert.Equal(form, pk.Form);
        pk.SetShiny();
        if (new LegalityAnalysis(pk).Valid) return;

        var after = Legal(Legalize(session, pk));

        Assert.True(after.IsShiny);
        Assert.Equal(form, after.Form);
    }

    [Theory]
    [InlineData(GameVersion.Pt, Species.Bidoof)]
    [InlineData(GameVersion.HG, Species.Rattata)]
    [InlineData(GameVersion.E, Species.Zigzagoon)]
    public void A_traded_one_turned_shiny_keeps_its_trainer(GameVersion game, Species species)
    {
        var (session, pk) = Made(game, species, 20);
        (pk.OriginalTrainerName, pk.TID16, pk.SID16) = ("Blue", 4242, 1717);
        pk.SetShiny();

        var after = Legal(Legalize(session, pk));

        Assert.True(after.IsShiny);
        Assert.Equal(("Blue", (ushort)4242, (ushort)1717), (after.OriginalTrainerName, after.TID16, after.SID16));
    }

    [Theory]
    [InlineData(Species.Entei)]
    [InlineData(Species.Togetic)]
    [InlineData(Species.Sneasel)]
    public void A_shadow_pokemon_brought_to_Platinum_keeps_its_trainer(Species species)
    {
        var session = Blank(GameVersion.Pt);
        var wes = new SimpleTrainerInfo(GameVersion.CXD) { OT = "Wes", TID16 = 4242, SID16 = 1717, Language = 2 };
        var caught = EncounterSearch.Find(new CK3 { Species = (ushort)species, CurrentLevel = 100, Version = GameVersion.CXD }, wes, Array.Empty<ushort>(), e => e is not IEncounterEgg, 4, GameVersion.CXD)
            .Select(e => EntityConverter.ConvertToType(e.ConvertToPKM(wes, EncounterCriteria.Unrestricted), typeof(PK4), out _))
            .FirstOrDefault(pk => pk is not null && new LegalityAnalysis(pk).Valid);
        Assert.NotNull(caught);
        caught.SetShiny();

        var after = Legal(Legalize(session, caught));

        Assert.True(after.IsShiny);
        Assert.Equal(("Wes", (ushort)4242, (ushort)1717), (after.OriginalTrainerName, after.TID16, after.SID16));
    }

    [Theory]
    [InlineData(Species.Garchomp)]
    [InlineData(Species.Gardevoir)]
    [InlineData(Species.Emboar)]
    [InlineData(Species.Lucario)]
    public void A_level_too_low_in_Lumiose_never_makes_it_another_one(Species species)
    {
        var (session, pk) = Made(GameVersion.ZA, species, 100);
        var low = pk.Clone();
        low.CurrentLevel = 3;

        var after = Legal(Legalize(session, low));

        Assert.Equal((pk.PID, pk.MetLocation, pk.Ball, pk.Version), (after.PID, after.MetLocation, after.Ball, after.Version));
    }

    [Theory]
    [InlineData(Species.Gardevoir)]
    [InlineData(Species.Swampert)]
    [InlineData(Species.Alakazam)]
    public void One_without_a_nickname_never_takes_its_young_ones_name(Species species)
    {
        var (session, pk) = Made(GameVersion.E, species, 60);
        Assert.False(pk.IsNicknamed);
        (pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE) = (31, 31, 31, 31, 31, 31);
        pk.RefreshChecksum();
        if (new LegalityAnalysis(pk).Valid) return;

        var after = Legal(Legalize(session, pk));

        Assert.False(after.IsNicknamed, after.Nickname);
    }

    [Theory]
    [InlineData(GameVersion.X)]
    [InlineData(GameVersion.SW)]
    public void A_meowstic_looks_like_its_gender(GameVersion game)
    {
        var (session, pk) = Made(game, Species.Meowstic, 50);
        pk.Gender = (byte)(1 - pk.Gender);

        var after = Legal(Legalize(session, pk));

        // A raid decides the gender with everything else: there, it is the change that goes.
        Assert.Equal(after.Gender, after.Form);
        Assert.Equal(pk.PID, after.PID);
    }

    [Fact]
    public void A_letter_of_unown_turned_shiny_does_not_take_half_a_minute()
    {
        var session = Blank(GameVersion.FR);
        PKM? pk = null;
        foreach (var slot in EncounterSearch.Find(new PK3 { Species = (int)Species.Unown, Form = 13, Version = GameVersion.FR }, session.SaveFile, Array.Empty<ushort>(), e => e.Form == 13, 1, GameVersion.FR))
            pk = slot.ConvertToPKM(session.SaveFile, EncounterCriteria.Unrestricted);
        if (pk is null) return;
        pk.SetShiny();
        pk.RefreshChecksum();
        if (new LegalityAnalysis(pk).Valid) return;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Legalize(session, pk);

        Assert.True(clock.Elapsed.TotalSeconds < 28, $"{clock.Elapsed.TotalSeconds:0} s");
    }
}
