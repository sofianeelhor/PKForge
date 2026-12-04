using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Ownership quality-of-life: generated mons use the save identity, and
/// Make Mine rewrites ownership without silently making the result illegal.</summary>
public sealed class TrainerOwnershipTests
{
    private sealed class OwnershipSettings(bool enabled) : IGenerationOwnershipSettings
    {
        public bool UseCurrentTrainerForGeneration { get; } = enabled;
    }

    private static SaveEngineSession BlankGen5()
    {
        var engine = new SaveEngine();
        var session = (SaveEngineSession)engine.OpenBlankSession(5);
        session.SetTrainer(new TrainerInfo("Alice", 111, 222, 12345, 1));
        return session;
    }

    [Fact]
    public void GenerationUsesTheOpenSaveTrainerIdentity()
    {
        using var session = BlankGen5();
        var legalizer = new LegalizerService(new OwnershipSettings(enabled: true));

        var outcome = legalizer.Generate(session, 0, 0, new GenerationRequest(25, 20, Shiny: false,
            Nature: null, Ability: null, Ball: null, Moves: null));

        Assert.True(outcome.Success, outcome.Message);
        var mon = session.GetEntity(0, 0);
        Assert.Equal("Alice", mon.OriginalTrainerName);
        Assert.Equal(111, mon.TID16);
        Assert.Equal(222, mon.SID16);
        Assert.Equal(1, mon.OriginalTrainerGender);
        Assert.True(TrainerInfoExtensions.IsFromTrainerNoVersion(session.SaveFile, mon),
            "Generated OT identity did not match the save");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void MakeMineMatchesTheSaveIdentityAcrossGenerations(int generation)
    {
        var engine = new SaveEngine();
        using var raw = engine.OpenBlankSession(generation);
        var session = (SaveEngineSession)raw;
        // Every blank is international (Gen 1 is Red, no longer Japanese Blue): Latin names fit.
        var initialName = $"Gen{generation}";
        var ownerName = "Owner";
        session.SetTrainer(new TrainerInfo(initialName, 100 + generation, 200 + generation, 0, generation % 2));
        Assert.Equal(initialName, session.GetTrainer().Name);
        var legalizer = new LegalizerService(new OwnershipSettings(enabled: true));
        Assert.True(legalizer.Generate(session, 0, 0, new GenerationRequest(25, 20, Shiny: false,
            Nature: null, Ability: null, Ball: null, Moves: null)).Success);
        var generated = session.GetEntity(0, 0);
        Assert.True(TrainerInfoExtensions.IsFromTrainerNoVersion(session.SaveFile, generated),
            $"gen {generation}: generated mon used OT {generated.OriginalTrainerName}/{generated.ID32}, save {session.SaveFile.OT}/{session.SaveFile.ID32}");

        session.SetTrainer(new TrainerInfo(ownerName, 333, 444, 0, 0));
        Assert.Equal(ownerName, session.GetTrainer().Name);
        var outcome = session.MakeMine(0, 0);
        Assert.True(outcome.Success, $"gen {generation}: {outcome.Message}");
        var mon = session.GetEntity(0, 0);
        Assert.Equal(ownerName, mon.OriginalTrainerName);
        Assert.Equal(333, mon.TID16);
        if (mon.Format >= 3 && !mon.VC)
            Assert.Equal(444, mon.SID16);
        Assert.True(TrainerInfoExtensions.IsFromTrainerNoVersion(session.SaveFile, mon),
            $"gen {generation}: OT identity did not match the save");
    }

    [Fact]
    public void MakeMinePreservesShinyStateWhenIdsChange()
    {
        using var session = BlankGen5();
        var legalizer = new LegalizerService(new OwnershipSettings(enabled: true));
        Assert.True(legalizer.Generate(session, 0, 0, new GenerationRequest(25, 20, Shiny: true,
            Nature: null, Ability: null, Ball: null, Moves: null)).Success);
        var before = session.GetEntity(0, 0);
        Assert.True(before.IsShiny);

        session.SetTrainer(new TrainerInfo("Bob", 333, 444, 12345, 0));
        var outcome = session.MakeMine(0, 0);

        Assert.True(outcome.Success, outcome.Message);
        var after = session.GetEntity(0, 0);
        Assert.True(after.IsShiny);
        Assert.True(new LegalityAnalysis(after).Valid);
    }

    [Fact]
    public void MakeMineUsesTheCurrentSaveTrainerAndStaysLegal()
    {
        using var session = BlankGen5();
        var legalizer = new LegalizerService(new OwnershipSettings(enabled: true));
        Assert.True(legalizer.Generate(session, 0, 0, new GenerationRequest(25, 20, Shiny: false,
            Nature: null, Ability: null, Ball: null, Moves: null)).Success);

        session.SetTrainer(new TrainerInfo("Bob", 333, 444, 12345, 0));
        var outcome = session.MakeMine(0, 0);

        Assert.True(outcome.Success, outcome.Message);
        var mon = session.GetEntity(0, 0);
        Assert.Equal("Bob", mon.OriginalTrainerName);
        Assert.Equal(333, mon.TID16);
        Assert.Equal(444, mon.SID16);
        Assert.Equal(0, mon.OriginalTrainerGender);
        Assert.True(session.SaveFile.IsFromTrainer(mon));
        Assert.True(new LegalityAnalysis(mon).Valid);
    }

    [Fact]
    public void TrainerProfileCanBeAppliedToAMon()
    {
        using var session = BlankGen5();
        var legalizer = new LegalizerService(new OwnershipSettings(enabled: true));
        Assert.True(legalizer.Generate(session, 0, 0, new GenerationRequest(25, 20, Shiny: false,
            Nature: null, Ability: null, Ball: null, Moves: null)).Success);
        var profile = new TrainerProfile("profile-1", "Champion", "Carol", 555, 666, 0);

        var outcome = session.MakeMine(0, 0, profile);

        Assert.True(outcome.Success, outcome.Message);
        var mon = session.GetEntity(0, 0);
        Assert.Equal("Carol", mon.OriginalTrainerName);
        Assert.Equal(555, mon.TID16);
        Assert.Equal(666, mon.SID16);
        Assert.Equal(0, mon.OriginalTrainerGender);
        Assert.True(new LegalityAnalysis(mon).Valid);
    }

    [Fact]
    public void FixedOtEventGiftIsRefusedInsteadOfBeingCorrupted()
    {
        var engine = new SaveEngine();
        using var session = engine.OpenBlankSession(5);
        var service = new EventDatabaseService();
        var gifts = service.GetGifts(session);
        Assert.NotEmpty(gifts);
        var giftId = gifts[0].Id;

        Assert.True(service.Receive(session, giftId, 0, 0).Success);

        var outcome = session.MakeMine(0, 0);

        Assert.False(outcome.Success);
        Assert.Contains("fixed", outcome.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Issue 93: since Gen 7 the games show six digits, which PKForge wrote as a 16-bit half.</summary>
    [Theory]
    [InlineData(GameVersion.OR, false)]
    [InlineData(GameVersion.SN, true)]
    [InlineData(GameVersion.GP, true)]
    [InlineData(GameVersion.SW, true)]
    [InlineData(GameVersion.BD, true)]
    [InlineData(GameVersion.PLA, true)]
    [InlineData(GameVersion.SL, true)]
    [InlineData(GameVersion.ZA, true)]
    public void TheTrainersIdsAreThoseTheGameShows(GameVersion version, bool sixDigits)
    {
        var save = BlankSaveFile.Get(version, "Sof", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        var trainer = session.GetTrainer();
        Assert.Equal(sixDigits, trainer.SixDigitIds);
        var ids = trainer.Ids.WithShownSid(1234).WithShownTid(sixDigits ? 567890 : 56789);
        session.SetTrainer(trainer.With(ids));
        Assert.Equal((sixDigits ? 567890u : 56789u, 1234u), (save.DisplayTID, save.DisplaySID));
        Assert.Equal(ids, session.GetTrainer().Ids);
    }

    /// <summary>A Pokémon's follow the game it comes from, not the one it is in.</summary>
    [Theory]
    [InlineData(GameVersion.SN, true)]
    [InlineData(GameVersion.OR, false)]
    public void APokemonsIdsFollowItsOriginGame(GameVersion origin, bool sixDigits)
    {
        var save = BlankSaveFile.Get(GameVersion.US, "Sof", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        save.SetBoxSlotAtIndex(new PK7 { Species = 25, Version = origin, CurrentLevel = 5, OriginalTrainerName = "Sof" }, 0, 0);
        var met = session.GetMetInfo(0, 0);
        Assert.Equal(sixDigits, met.SixDigitIds);
        var ids = met.Ids.WithShownSid(1234).WithShownTid(sixDigits ? 567890 : 56789);
        session.ApplyMetEdit(0, 0, new MetEdit(TID: ids.Tid, SID: ids.Sid));
        var pk = save.GetBoxSlotAtIndex(0, 0);
        Assert.Equal((sixDigits ? 567890u : 56789u, 1234u), (pk.DisplayTID, pk.DisplaySID));
        Assert.Equal(ids.TidText, session.GetMetInfo(0, 0).Ids.TidText);
    }
}
