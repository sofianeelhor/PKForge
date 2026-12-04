using PKHeX.Core;
using PKForge.Domain;
using PKForge.Engine;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Regressions from 3.2.0: a Gen 5 burn read as sleep, a species edit missing from the Pokédex, BDSP IV
/// edits that never reached the stats the game shows, and Gen 1/2 Pokémon all taken for one.
/// </summary>
public sealed class SaveEditRegressionTests
{
    // ── Status condition ──

    [Theory]
    [InlineData(GameVersion.RD, 0x10, PartyStatus.Burn)]
    [InlineData(GameVersion.C, 0x10, PartyStatus.Burn)]
    [InlineData(GameVersion.C, 0x03, PartyStatus.Sleep)]
    [InlineData(GameVersion.E, 0x10, PartyStatus.Burn)]
    [InlineData(GameVersion.E, 0x80, PartyStatus.Toxic)]
    [InlineData(GameVersion.Pt, 0x40, PartyStatus.Paralysis)]
    [InlineData(GameVersion.HG, 0x05, PartyStatus.Sleep)]
    [InlineData(GameVersion.W, 4, PartyStatus.Burn)] // was shown as sleep
    [InlineData(GameVersion.W, 2, PartyStatus.Sleep)]
    [InlineData(GameVersion.B2, 5, PartyStatus.Poison)]
    [InlineData(GameVersion.X, 1, PartyStatus.Paralysis)]
    [InlineData(GameVersion.US, 3, PartyStatus.Freeze)]
    [InlineData(GameVersion.SW, 4, PartyStatus.Burn)]
    [InlineData(GameVersion.BD, 4, PartyStatus.Burn)]
    [InlineData(GameVersion.SL, 2, PartyStatus.Sleep)]
    public void PartyStatusIsDecodedForTheSavesFormat(GameVersion version, int raw, PartyStatus expected)
    {
        var save = BlankSaveFile.Get(version, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        var pk = Mon(save, 1, 30);
        pk.Status_Condition = raw;
        session.SetEntity(-1, 0, pk);

        var detail = session.ReadEntity(-1, 0);
        Assert.Equal(raw, detail.StatusCondition);
        Assert.Equal(expected, detail.Status);
        Assert.Equal(raw, PartyStatusCodec.Encode(expected, detail.StatusFormat, sleepTurns: raw & 7));
    }

    // ── Pokédex on species edits ──

    [Theory]
    [InlineData(GameVersion.RD)]
    [InlineData(GameVersion.C)]
    [InlineData(GameVersion.E)]
    [InlineData(GameVersion.FR)]
    [InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.HG)]
    [InlineData(GameVersion.W)]
    [InlineData(GameVersion.W2)]
    [InlineData(GameVersion.X)]
    [InlineData(GameVersion.OR)]
    [InlineData(GameVersion.SN)]
    [InlineData(GameVersion.SW)]
    [InlineData(GameVersion.BD)]
    [InlineData(GameVersion.SL)]
    public void ASpeciesEditRegistersTheNewSpeciesSeenAndCaught(GameVersion version)
    {
        var save = BlankSaveFile.Get(version, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        session.SetEntity(0, 0, Mon(save, 1, 20));
        session.SetEntity(-1, 0, Mon(save, 4, 20));
        Assert.False(session.GetDexEntry(2).Caught);
        Assert.False(session.GetDexEntry(5).Caught);

        session.ApplyEdit(0, 0, new EntityEdit(Species: 2));
        session.ApplyEdit(-1, 0, new EntityEdit(Species: 5));

        Assert.Equal(new DexEntryState(true, true), session.GetDexEntry(2));
        Assert.Equal(new DexEntryState(true, true), session.GetDexEntry(5));
    }

    [Fact]
    public void GurdurrEditedIntoConkeldurrIsInTheWhitePokedexAfterReload()
    {
        var save = BlankSaveFile.Get(GameVersion.W, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        session.SetEntity(-1, 0, Mon(save, (ushort)Species.Gurdurr, 40));

        session.ApplyEdit(-1, 0, new EntityEdit(Species: (int)Species.Conkeldurr));

        Assert.True(SaveUtil.TryGetSaveFile(session.Serialize().ToArray(), out var reopened));
        using var reloaded = new SaveEngineSession(reopened!, null);
        Assert.Equal(new DexEntryState(true, true), reloaded.GetDexEntry((int)Species.Conkeldurr));
    }

    [Fact]
    public void ASpeciesEditRenamesAnUnnicknamedPokemonAndKeepsARealNickname()
    {
        var save = BlankSaveFile.Get(GameVersion.W, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        session.SetEntity(-1, 0, Mon(save, (ushort)Species.Gurdurr, 40));
        var named = Mon(save, (ushort)Species.Gurdurr, 40);
        named.SetNickname("Beams");
        session.SetEntity(-1, 1, named);

        // The editor echoes the name it shows along with the new species.
        var shown = session.ReadEntity(-1, 0).Nickname;
        session.ApplyEdit(-1, 0, new EntityEdit(Species: (int)Species.Conkeldurr, Nickname: shown));
        session.ApplyEdit(-1, 1, new EntityEdit(Species: (int)Species.Conkeldurr, Nickname: "Beams"));

        Assert.Equal("Conkeldurr", session.ReadEntity(-1, 0).Nickname, ignoreCase: true);
        Assert.False(session.GetEntity(-1, 0).IsNicknamed);
        Assert.Equal("Beams", session.ReadEntity(-1, 1).Nickname);
    }

    [Fact]
    public void AnEditThatKeepsTheSpeciesLeavesThePokedexAlone()
    {
        var save = BlankSaveFile.Get(GameVersion.W, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        session.SetEntity(-1, 0, Mon(save, (ushort)Species.Gurdurr, 40));

        session.ApplyEdit(-1, 0, new EntityEdit(Level: 41));

        Assert.Equal(new DexEntryState(false, false), session.GetDexEntry((int)Species.Gurdurr));
    }

    [Fact]
    public void AFormChangeRegistersTheSpecies()
    {
        var save = BlankSaveFile.Get(GameVersion.SW, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        session.SetEntity(0, 0, Mon(save, (ushort)Species.Rotom, 30));

        MonFieldService.SetForm(session, 0, 0, 1);

        Assert.Equal(new DexEntryState(true, true), session.GetDexEntry((int)Species.Rotom));
    }

    // ── BDSP stored stats ──

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void BdspIvEditsReachTheStoredStatsAfterReload(int box)
    {
        var save = BlankSaveFile.Get(GameVersion.BD, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        var turtwig = Mon(save, (ushort)Species.Turtwig, 30);
        turtwig.SetIVs([0, 0, 0, 0, 0, 0]);
        turtwig.ResetPartyStats();
        session.SetEntity(box, 0, turtwig);
        var oldAtk = session.GetEntity(box, 0).Stat_ATK;

        session.ApplyEdit(box, 0, new EntityEdit(IVs: [31, 31, 31, 0, 31, 31], EVs: [0, 252, 0, 0, 0, 252], Nature: (int)Nature.Adamant));

        Assert.True(SaveUtil.TryGetSaveFile(session.Serialize().ToArray(), out var reopened));
        using var reloaded = new SaveEngineSession(reopened!, null);
        var stored = reloaded.GetEntity(box, 0);
        var expected = stored.Clone();
        expected.ResetPartyStats();
        Assert.Equal(31, stored.IV_ATK);
        Assert.True(stored.Stat_ATK > oldAtk);
        Assert.Equal([expected.Stat_HPMax, expected.Stat_ATK, expected.Stat_DEF, expected.Stat_SPA, expected.Stat_SPD, expected.Stat_SPE],
            new[] { stored.Stat_HPMax, stored.Stat_ATK, stored.Stat_DEF, stored.Stat_SPA, stored.Stat_SPD, stored.Stat_SPE });
        Assert.Equal(stored.Stat_HPMax, stored.Stat_HPCurrent);
    }

    [Fact]
    public void AStatEditKeepsDamageAndStatus()
    {
        var save = BlankSaveFile.Get(GameVersion.BD, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        var turtwig = Mon(save, (ushort)Species.Turtwig, 30);
        turtwig.SetIVs([0, 0, 0, 0, 0, 0]);
        turtwig.ResetPartyStats();
        turtwig.Stat_HPCurrent = (ushort)(turtwig.Stat_HPMax - 10);
        turtwig.Status_Condition = 4; // burned
        session.SetEntity(-1, 0, turtwig);

        session.ApplyEdit(-1, 0, new EntityEdit(IVs: [31, 31, 31, 31, 31, 31]));

        var stored = session.GetEntity(-1, 0);
        Assert.Equal(stored.Stat_HPMax - 10, stored.Stat_HPCurrent);
        Assert.Equal(PartyStatus.Burn, session.ReadEntity(-1, 0).Status);
    }

    [Fact]
    public void BdspBatchIvEditsReachTheStoredStats()
    {
        var save = BlankSaveFile.Get(GameVersion.BD, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        var turtwig = Mon(save, (ushort)Species.Turtwig, 30);
        turtwig.SetIVs([0, 0, 0, 0, 0, 0]);
        turtwig.ResetPartyStats();
        session.SetEntity(0, 0, turtwig);

        session.BatchApplySlots([(0, 0)], [".iv_atk=31"]);

        var stored = session.GetEntity(0, 0);
        var expected = stored.Clone();
        expected.ResetPartyStats();
        Assert.Equal(expected.Stat_ATK, stored.Stat_ATK);
    }

    [Fact]
    public void Gen5BoxEditsKeepTheStoredRecordWithoutStats()
    {
        // Box records of the older formats carry no stats: nothing to recompute there.
        var save = BlankSaveFile.Get(GameVersion.W, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        session.SetEntity(0, 0, Mon(save, (ushort)Species.Gurdurr, 40));
        Assert.False(session.CarriesStats(0));
        Assert.True(session.CarriesStats(-1));
        session.ApplyEdit(0, 0, new EntityEdit(IVs: [31, 31, 31, 31, 31, 31]));
        Assert.Equal(31, session.GetEntity(0, 0).IV_ATK);
    }

    // ── Gen 1/2 identity ──

    [Fact]
    public void Gen2PokemonOfOneTrainerHaveTheirOwnIdentity()
    {
        var save = BlankSaveFile.Get(GameVersion.C, "PKForge", LanguageID.English);
        var first = (PK2)Mon(save, (ushort)Species.Pidgey, 10);
        var second = (PK2)Mon(save, (ushort)Species.Pidgey, 10);
        first.DV16 = 0x1234;
        second.DV16 = 0xABCD;

        Assert.NotEqual(PokemonHistoryService.Soul(first), PokemonHistoryService.Soul(second));
        Assert.False(ParkIdentity.IsSharedGameBoyLegacy(PokemonHistoryService.Soul(first)));
    }

    [Fact]
    public void Gen2PokemonKeepsItsIdentityThroughPlayAndACopySharesIt()
    {
        var save = BlankSaveFile.Get(GameVersion.C, "PKForge", LanguageID.English);
        var mon = (PK2)Mon(save, (ushort)Species.Pidgey, 10);
        mon.DV16 = 0x1234;
        var soul = PokemonHistoryService.Soul(mon);

        var copy = (PK2)mon.Clone();
        Assert.Equal(soul, PokemonHistoryService.Soul(copy));

        copy.Species = (ushort)Species.Pidgeotto;
        copy.CurrentLevel = 30;
        copy.Move1 = (ushort)Move.Gust;
        Assert.Equal(soul, PokemonHistoryService.Soul(copy));
    }

    [Fact]
    public void Gen1PokemonOfOneTrainerHaveTheirOwnIdentity()
    {
        var save = BlankSaveFile.Get(GameVersion.RD, "PKForge", LanguageID.English);
        var first = (PK1)Mon(save, (ushort)Species.Rattata, 5);
        var second = (PK1)Mon(save, (ushort)Species.Rattata, 5);
        first.DV16 = 0x0F0F;
        second.DV16 = 0xF0F0;

        Assert.NotEqual(PokemonHistoryService.Soul(first), PokemonHistoryService.Soul(second));
    }

    [Fact]
    public void TheCloneAuditTellsGen2PokemonApartAndStillFindsACopy()
    {
        var save = BlankSaveFile.Get(GameVersion.C, "PKForge", LanguageID.English);
        using var session = new SaveEngineSession(save, null);
        var a = (PK2)Mon(save, (ushort)Species.Pidgey, 10); a.DV16 = 0x1234;
        var b = (PK2)Mon(save, (ushort)Species.Pidgey, 10); b.DV16 = 0x4321;
        session.SetEntity(0, 0, a);
        session.SetEntity(0, 1, b);
        session.SetEntity(0, 2, a.Clone());

        var extras = BulkBoxActions.FindCloneExtras(session, [(0, 0), (0, 1), (0, 2)]);

        Assert.Equal([(0, 2)], extras);
    }

    private static PKM Mon(SaveFile save, ushort species, byte level)
    {
        var pk = save.BlankPKM;
        pk.Species = species;
        pk.CurrentLevel = level;
        pk.OriginalTrainerName = save.OT;
        pk.TID16 = save.TID16;
        pk.SID16 = save.SID16;
        pk.Language = (int)LanguageID.English;
        pk.Version = save.Version;
        pk.Move1 = (ushort)Move.Tackle;
        pk.Move1_PP = 35;
        if (pk.Format >= 3) pk.PID = (uint)Random.Shared.Next() | 1u << 30;
        if (pk.Format >= 6) pk.EncryptionConstant = (uint)Random.Shared.Next();
        pk.SetIVs([10, 10, 10, 10, 10, 10]);
        pk.ClearNickname();
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        return pk;
    }
}
