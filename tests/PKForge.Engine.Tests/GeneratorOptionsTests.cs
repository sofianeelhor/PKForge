using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// The generator's options and the Gen 8 era: ribbons on or off, the IV modes, and Hisuian forms
/// created from the Bank's "Generation VIII" (made in Legends: Arceus, where they exist).
/// </summary>
public sealed class GeneratorOptionsTests
{
    // ── Gen 8 era: Hisuian forms ──

    [Theory]
    [InlineData((int)Species.Typhlosion)]
    [InlineData((int)Species.Voltorb)]
    [InlineData((int)Species.Growlithe)]
    [InlineData((int)Species.Zorua)]
    [InlineData((int)Species.Decidueye)]
    public void HisuianFormsAreCreatedLegalInTheGen8Era(int species)
    {
        using var session = new SaveEngine().OpenBlankSession(8);
        var forms = session.GetFormChoices(species);
        var hisui = forms.ToList().IndexOf("Hisui");
        Assert.True(hisui > 0, $"forms: [{string.Join(",", forms)}]");

        var made = new LegalizerService().GenerateData(session, Request(species, hisui));

        Assert.NotNull(made);
        Assert.Equal(species, made!.Info.Species);
        Assert.Equal(hisui, made.Info.Form);
        Assert.Equal("PA8", made.Info.Format); // Legends: Arceus, the only game with the form
        var pk = Assert.IsType<PA8>(EntityFormat.GetFromBytes(made.Data));
        Assert.True(new LegalityAnalysis(pk).Valid, new LegalityAnalysis(pk).Report());
    }

    [Fact]
    public void HisuianFormSurvivesATransferThatLeftAGen4TrainerLoaded()
    {
        // PKHeX reads Showdown form names in the context of "the trainer loaded last"; a Bank
        // transfer into HeartGold left that on Gen 4, where "Hisui" is no form at all.
        RecentTrainerCache.SetRecentTrainer(BlankSaveFile.Get(GameVersion.HG, "Lyra", LanguageID.English));
        using var session = new SaveEngine().OpenBlankSession(8);
        var hisui = session.GetFormChoices((int)Species.Typhlosion).ToList().IndexOf("Hisui");

        var made = new LegalizerService().GenerateData(session, Request((int)Species.Typhlosion, hisui));

        Assert.NotNull(made);
        Assert.Equal(hisui, made!.Info.Form);
    }

    [Fact]
    public void Gen8EraOpensTheGameThatHasTheForm()
    {
        // The Create wizard's features (abilities, moves, stats) come from this session.
        var engine = new SaveEngine();
        using var hisui = engine.OpenBlankSessionFor(8, (int)Species.Typhlosion, 1);
        using var swsh = engine.OpenBlankSessionFor(8, (int)Species.Pikachu, 0);
        using var gen7 = engine.OpenBlankSessionFor(7, (int)Species.Typhlosion, 1);
        Assert.Equal(GameVersion.PLA, ((SaveEngineSession)hisui).SaveFile.Version);
        Assert.Equal(GameVersion.SW, ((SaveEngineSession)swsh).SaveFile.Version);
        Assert.Equal(7, gen7.Generation);

        var made = new LegalizerService().GenerateData(hisui, Request((int)Species.Typhlosion, 1));
        Assert.Equal("PA8", made!.Info.Format);
        Assert.Equal(1, made.Info.Form);
    }

    [Fact]
    public void Gen8EraKeepsSwordShieldForWhatItHas()
    {
        using var session = new SaveEngine().OpenBlankSession(8);
        var made = new LegalizerService().GenerateData(session, Request((int)Species.Pikachu));
        Assert.NotNull(made);
        Assert.Equal("PK8", made!.Info.Format);
    }

    [Fact]
    public void Gen8EraMakesBrilliantDiamondOnlySpeciesThere()
    {
        // Bidoof is in neither Sword nor Shield: Brilliant Diamond / Shining Pearl has it.
        using var session = new SaveEngine().OpenBlankSession(8);
        var made = new LegalizerService().GenerateData(session, Request((int)Species.Bidoof));
        Assert.NotNull(made);
        Assert.Equal("PB8", made!.Info.Format);
        Assert.True(new LegalityAnalysis(Assert.IsType<PB8>(EntityFormat.GetFromBytes(made.Data, EntityContext.Gen8b))).Valid);
    }

    [Fact]
    public void Gen9EraMakesLegendsZaOnlySpeciesThere()
    {
        // Weedle is in neither Scarlet nor Violet: Legends: Z-A has it.
        using var session = new SaveEngine().OpenBlankSession(9);
        var made = new LegalizerService().GenerateData(session, Request((int)Species.Weedle));
        Assert.NotNull(made);
        Assert.Equal("PA9", made!.Info.Format);
        var pk = Assert.IsType<PA9>(EntityFormat.GetFromBytes(made.Data, EntityContext.Gen9a));
        Assert.True(new LegalityAnalysis(pk).Valid, new LegalityAnalysis(pk).Report());
    }

    [Fact]
    public void Gen9EraKeepsScarletVioletForWhatItHas()
    {
        var engine = new SaveEngine();
        using var session = engine.OpenBlankSession(9);
        var made = new LegalizerService().GenerateData(session, Request((int)Species.Pikachu));
        Assert.NotNull(made);
        Assert.Equal("PK9", made!.Info.Format);

        using var weedle = engine.OpenBlankSessionFor(9, (int)Species.Weedle, 0);
        using var pikachu = engine.OpenBlankSessionFor(9, (int)Species.Pikachu, 0);
        Assert.Equal(GameVersion.ZA, ((SaveEngineSession)weedle).SaveFile.Version);
        Assert.Equal(GameVersion.VL, ((SaveEngineSession)pikachu).SaveFile.Version);
    }

    [Fact]
    public void Gen9EraNeverRoutesAMegaToLegendsZa()
    {
        // Z-A's data lists Mega forms, but a Mega only exists in battle: nothing is rerouted.
        Assert.Null(SaveEngine.BlankGameFor(9, (ushort)Species.Charizard, 1));
        Assert.Equal(GameVersion.ZA, SaveEngine.BlankGameFor(9, (ushort)Species.Weedle, 0));
    }

    [Fact]
    public void ARealSwordShieldSaveIsNeverRerouted()
    {
        // Only the Bank's blank era session stands for several games; an open save is itself.
        var engine = new SaveEngine();
        using var session = engine.OpenBlankSession(GameVersion.SW);
        var hisui = session.GetFormChoices((int)Species.Typhlosion).ToList().IndexOf("Hisui");
        Assert.Null(new LegalizerService().GenerateData(session, Request((int)Species.Typhlosion, hisui)));
    }

    // ── Ribbons ──

    [Fact]
    public void RibbonsAreAddedByDefaultAndCanBeTurnedOff()
    {
        var legalizer = new LegalizerService();
        using var on = (SaveEngineSession)new SaveEngine().OpenBlankSession(3);
        Assert.True(legalizer.Generate(on, 0, 0, Request((int)Species.Zigzagoon)).Success);
        Assert.Contains(on.GetRibbons(0, 0), r => !r.IsReadOnly && r.Value > 0);

        using var off = (SaveEngineSession)new SaveEngine().OpenBlankSession(3);
        var outcome = legalizer.Generate(off, 0, 0, Request((int)Species.Zigzagoon) with { AddRibbons = false });
        Assert.True(outcome.Success, outcome.Message);
        Assert.DoesNotContain(off.GetRibbons(0, 0), r => r.Value > 0);
        Assert.True(new LegalityAnalysis(off.SaveFile.GetBoxSlotAtIndex(0, 0)).Valid);
    }

    [Fact]
    public void RibbonsOffFollowsTheSettingAndKeepsRequiredOnes()
    {
        // A Gen 9 Pokémon generated with the setting OFF: no awarded ribbons, still legal.
        var legalizer = new LegalizerService(new Settings(addRibbons: false));
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(9);
        var outcome = legalizer.Generate(session, 0, 0, Request((int)Species.Pikachu));
        Assert.True(outcome.Success, outcome.Message);
        var pk = session.SaveFile.GetBoxSlotAtIndex(0, 0);
        Assert.True(new LegalityAnalysis(pk).Valid);
        // Whatever stays is required: removing it again changes nothing.
        Assert.Equal(0, session.RemoveAllRibbons(0, 0));
    }

    // ── IVs ──

    [Fact]
    public void PerfectStaysTheDefault()
    {
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(7);
        Assert.True(new LegalizerService().Generate(session, 0, 0, Request((int)Species.Pikipek)).Success);
        Assert.All(Ivs(session), iv => Assert.Equal(31, iv));
    }

    [Theory]
    [InlineData(3, (int)Species.Zigzagoon)] // Emerald: PID and IVs from one seed
    [InlineData(4, (int)Species.Bidoof)]    // Platinum: same
    [InlineData(7, (int)Species.Pikipek)]
    [InlineData(9, (int)Species.Lechonk)]
    public void RandomIvsAreRandomAndLegal(int generation, int species)
    {
        var legalizer = new LegalizerService(new Settings(ivs: GeneratedIvMode.Random));
        var seen = new HashSet<string>();
        for (var i = 0; i < 3; i++)
        {
            using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(generation);
            var outcome = legalizer.Generate(session, 0, 0, Request(species));
            Assert.True(outcome.Success, outcome.Message);
            var pk = session.SaveFile.GetBoxSlotAtIndex(0, 0);
            Assert.True(new LegalityAnalysis(pk).Valid, new LegalityAnalysis(pk).Report());
            var ivs = Ivs(session);
            Assert.False(ivs.All(iv => iv == 31), $"Gen {generation}: six perfect IVs in Random mode");
            seen.Add(string.Join("/", ivs));
        }
        Assert.True(seen.Count > 1, "Random IVs came out identical three times");
    }

    [Theory]
    [InlineData(3, (int)Species.Zigzagoon)]
    [InlineData(7, (int)Species.Pikipek)]
    [InlineData(9, (int)Species.Lechonk)]
    public void LegalMinimumIvsAreLowAndLegal(int generation, int species)
    {
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(generation);
        var outcome = new LegalizerService().Generate(session, 0, 0, Request(species) with { Ivs = GeneratedIvMode.LegalMinimum });
        Assert.True(outcome.Success, outcome.Message);
        Assert.True(new LegalityAnalysis(session.SaveFile.GetBoxSlotAtIndex(0, 0)).Valid);
        var ivs = Ivs(session);
        if (generation >= 5)
            Assert.All(ivs, iv => Assert.Equal(0, iv)); // IVs apart from the PID: all zero
        else
            Assert.True(ivs.Sum() < 6 * 16, $"Gen {generation} minimum: {string.Join("/", ivs)}");
    }

    [Fact]
    public void RandomIvsRespectAnEncountersGuaranteedPerfectOnes()
    {
        // Sun/Moon's Tapu Koko always has three perfect IVs.
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(7);
        var outcome = new LegalizerService().Generate(session, 0, 0, Request((int)Species.TapuKoko) with { Ivs = GeneratedIvMode.Random });
        Assert.True(outcome.Success, outcome.Message);
        Assert.True(new LegalityAnalysis(session.SaveFile.GetBoxSlotAtIndex(0, 0)).Valid);
        Assert.True(Ivs(session).Count(iv => iv == 31) >= 3);

        using var low = (SaveEngineSession)new SaveEngine().OpenBlankSession(7);
        Assert.True(new LegalizerService().Generate(low, 0, 0, Request((int)Species.TapuKoko) with { Ivs = GeneratedIvMode.LegalMinimum }).Success);
        var ivs = Ivs(low);
        Assert.Equal(3, ivs.Count(iv => iv == 31));
        Assert.Equal(3, ivs.Count(iv => iv == 0));
    }

    private static GenerationRequest Request(int species, int form = 0) =>
        new(species, null, Shiny: false, Nature: null, Ability: null, Ball: null, Moves: null, Form: form);

    private static int[] Ivs(SaveEngineSession session)
    {
        var pk = session.SaveFile.GetBoxSlotAtIndex(0, 0);
        return [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE];
    }

    private sealed class Settings(bool addRibbons = true, GeneratedIvMode ivs = GeneratedIvMode.Perfect) : IGenerationOwnershipSettings
    {
        public bool UseCurrentTrainerForGeneration => true;
        public bool AddRibbonsToGenerated => addRibbons;
        public GeneratedIvMode GeneratedIvs => ivs;
    }
}
