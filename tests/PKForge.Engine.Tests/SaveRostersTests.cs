using PKForge.Domain;
using PKHeX.Core;
using Xunit;
using Xunit.Abstractions;

namespace PKForge.Engine.Tests;

/// <summary>Who is in a save, for comparing it with another: everyone once, each with an identity that holds from the team to a box and from one file to the next.</summary>
public sealed class SaveRostersTests(ITestOutputHelper output)
{
    public static TheoryData<GameVersion> Games => [GameVersion.RD, GameVersion.C, GameVersion.E, GameVersion.Pt, GameVersion.B, GameVersion.X, GameVersion.SN, GameVersion.SW, GameVersion.SL];

    private static SaveMeeting Meet(ISaveEngineSession first, ISaveEngineSession second) =>
        SaveMatch.Meet(SaveRosters.Read(first), SaveRosters.Read(second), SaveRosters.SameFamily);

    /// <summary>
    /// One that has only gone from the team to a box is missing from neither save: a nickname that is
    /// only its species' name reads as none in both places.
    /// </summary>
    [Theory]
    [MemberData(nameof(Games))]
    public void OneInTheTeamHereAndInABoxThereIsInBoth(GameVersion game)
    {
        var first = BlankSaveFile.Get(game, "ASH", LanguageID.English);
        var second = BlankSaveFile.Get(game, "ASH", LanguageID.English);
        first.SetPartySlotAtIndex(Mon(first, 25, 12), 0, EntityImportSettings.None);
        first.SetBoxSlotAtIndex(Mon(first, 16, 5), 0, 0, EntityImportSettings.None);
        second.SetPartySlotAtIndex(Mon(second, 16, 7), 0, EntityImportSettings.None);
        second.SetBoxSlotAtIndex(Mon(second, 25, 12), 1, 0, EntityImportSettings.None);
        using var here = new SaveEngineSession(first, null);
        using var there = new SaveEngineSession(second, null);

        Assert.All(here.Snapshot.Slots.Concat(there.Snapshot.Slots).Where(slot => slot.Species is not null), slot => Assert.Null(slot.Nickname));
        var meeting = Meet(here, there);
        Assert.Empty(meeting.OnlyInFirst);
        Assert.Empty(meeting.OnlyInSecond);
        Assert.Equal([25, 16], meeting.InBoth.Select(pair => pair.First.Slot.Species!.Value));
        Assert.True(meeting.InBoth[0].First.InTeam);
        Assert.False(meeting.InBoth[0].Second.InTeam);

        // Nor are Hardcore players warned about a Pokémon that never left.
        Assert.True(RestoreResurrection.Detect(here.Snapshot.Slots, there.Snapshot.Slots, []).IsSafe);
    }

    [Fact]
    public void ATeamMembersOwnNicknameIsStillRead()
    {
        var save = BlankSaveFile.Get(GameVersion.B, "ASH", LanguageID.English);
        var mon = Mon(save, 25, 12);
        (mon.Nickname, mon.IsNicknamed) = ("SPARKY", true);
        mon.RefreshChecksum();
        save.SetPartySlotAtIndex(mon, 0, EntityImportSettings.None);
        using var session = new SaveEngineSession(save, null);
        Assert.Equal("SPARKY", session.Snapshot.Slots.Single(slot => slot is { Box: -1, Species: 25 }).Nickname);
    }

    [Fact]
    public void EggsStayOutAndTheTeamComesFirst()
    {
        var save = BlankSaveFile.Get(GameVersion.B, "ASH", LanguageID.English);
        var egg = Mon(save, 133, 1);
        egg.IsEgg = true;
        egg.RefreshChecksum();
        save.SetBoxSlotAtIndex(Mon(save, 4, 5), 2, 3, EntityImportSettings.None);
        save.SetBoxSlotAtIndex(Mon(save, 7, 5), 0, 8, EntityImportSettings.None);
        save.SetBoxSlotAtIndex(egg, 0, 1, EntityImportSettings.None);
        save.SetPartySlotAtIndex(Mon(save, 1, 9), 0, EntityImportSettings.None);
        save.SetPartySlotAtIndex(Mon(save, 25, 9), 1, EntityImportSettings.None);
        using var session = new SaveEngineSession(save, null);
        Assert.Equal([1, 25, 7, 4], SaveRosters.Read(session).Select(mon => mon.Slot.Species!.Value));
    }

    [Fact]
    public void LetsGosTeamIsCountedOnceAtItsPlaceInTheTeam()
    {
        using var here = new SaveEngine().OpenSession(LetsGoPartyTests.File(2, 1, 4, 7));
        using var there = new SaveEngine().OpenSession(LetsGoPartyTests.File(1, 1, 4, 7));
        var mons = SaveRosters.Read(here);
        Assert.Equal([true, true, false, false], mons.Select(mon => mon.InTeam));
        Assert.Equal([0, 1], mons.Take(2).Select(mon => mon.Place.Slot));
        var meeting = Meet(here, there);
        Assert.Equal(4, meeting.InBoth.Count);
        Assert.Empty(meeting.OnlyInFirst);
        Assert.Empty(meeting.OnlyInSecond);
    }

    [Fact]
    public void AnEvolvedOneIsKnownAndAStrangerOfTheSameSpeciesIsNot()
    {
        var first = BlankSaveFile.Get(GameVersion.Pt, "ASH", LanguageID.English);
        var second = BlankSaveFile.Get(GameVersion.Pt, "ASH", LanguageID.English);
        first.SetBoxSlotAtIndex(Mon(first, 448, 61, seed: 77), 1, 4, EntityImportSettings.None);
        first.SetBoxSlotAtIndex(Mon(first, 129, 5, seed: 1), 0, 0, EntityImportSettings.None);
        second.SetBoxSlotAtIndex(Mon(second, 447, 22, seed: 77), 0, 0, EntityImportSettings.None);
        second.SetBoxSlotAtIndex(Mon(second, 129, 5, seed: 2), 0, 1, EntityImportSettings.None);
        using var here = new SaveEngineSession(first, null);
        using var there = new SaveEngineSession(second, null);
        var meeting = Meet(here, there);
        Assert.Empty(meeting.InBoth);
        Assert.Equal((2, 2), (meeting.OnlyInFirst.Count, meeting.OnlyInSecond.Count));
        var grown = Assert.Single(meeting.Changed);
        Assert.Equal((448, 447), (grown.First.Slot.Species, grown.Second.Slot.Species));
    }

    [Theory]
    [InlineData("thor/nds/Pokemon - Version Noire (France) (NDSi Enhanced).sav"), InlineData("thor/nds/Pokemon - Platinum Version (Europe).sav")]
    [InlineData("thor/retroarch/mGBA/Pokemon Fire Red.sav"), InlineData("thor/retroarch/mGBA/Radical-red-champ.sav")]
    [InlineData("thor/retroarch/mGBA/POKEMON_EMER_BPEJ_00_trimmed.sav"), InlineData("thor/retroarch/mGBA/Pokémon Unbound (v2.1.1.1).srm")]
    [InlineData("romhacks/quetzal-9.1.sav"), InlineData("romhacks/boundless-black-2-issue98.sav"), InlineData("romhacks/recharged-yellow.sav")]
    [InlineData("romhacks/batch-2026-11-12/saves/saves/Pokemon - Elite Redux.sav"), InlineData("romhacks/soulgold.sav")]
    public void ARealSaveHoldsNobodyThatItselfDoesNot(string file)
    {
        if (CfruPk3ConversionTests.TestData(file) is not { } bytes) return;
        using var here = new SaveEngine().OpenSession(bytes, file);
        using var there = new SaveEngine().OpenSession(bytes, file);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var mons = SaveRosters.Read(here);
        output.WriteLine($"{here.Snapshot.Format}: {mons.Count} Pokémon in {clock.ElapsedMilliseconds} ms, {mons.Count(mon => mon.Identity is null)} without an identity");
        var meeting = Meet(here, there);
        Assert.Empty(meeting.OnlyInFirst);
        Assert.Empty(meeting.OnlyInSecond);
        Assert.Empty(meeting.Changed);
        Assert.Equal(mons.Count, meeting.InBoth.Count);
        Assert.All(meeting.InBoth, pair => Assert.Equal(pair.First.Place, pair.Second.Place));
    }

    private static PKM Mon(SaveFile save, ushort species, byte level, uint seed = 5)
    {
        var mon = save.BlankPKM;
        (mon.Species, mon.CurrentLevel, mon.OriginalTrainerName, mon.TID16, mon.Move1, mon.Language) = (species, level, save.OT, save.TID16, 33, (int)LanguageID.English);
        if (mon is GBPKM gb) gb.DV16 = (ushort)(0x1230 + seed);
        else (mon.PID, mon.EncryptionConstant) = (0x51A0_0000 + seed * 97, 0x7300_0000 + seed);
        mon.Nickname = SpeciesName.GetSpeciesNameGeneration(species, (int)LanguageID.English, save.Generation);
        mon.RefreshChecksum();
        return mon;
    }
}
