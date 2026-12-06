using PKForge.Domain;
using PKForge.Engine.BoundlessBlack2;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;
using Xunit;
using Xunit.Abstractions;

namespace PKForge.Engine.Tests;

/// <summary>
/// Pokémon going between Boundless Black 2 and the official games, both ways, directly or through the
/// Bank. Out of the hack, a Pokémon Generation 5 has whole is a Black 2 PK5 and takes the official routes;
/// any other is read whole and fitted. Into it, Generation 3 and 4 take Poké Transfer, Generation 5 comes
/// as it is, and a later one is fitted to Black 2's record: what the hack's tables lack is refused, what
/// Generation 5 has no room for is told.
/// </summary>
public sealed class BoundlessBlack2TransferTests(ITestOutputHelper output)
{
    private const ushort Lucario = (ushort)Species.Lucario, Sylveon = (ushort)Species.Sylveon;

    private static BoundlessBlack2Data Data => BoundlessBlack2Data.Instance;

    private static BoundlessBlack2EngineSession Hack() => new(BoundlessBlack2Format.BlankImage(), "Boundless Black 2");

    private static SaveEngineSession Game(GameVersion version) => new(BlankSaveFile.Get(version, "Sof", LanguageID.English), null);

    /// <summary>The record the hack stored, read back from the save.</summary>
    private static BoundlessBlack2Mon Landed(ISaveEngineSession hack, int box, int slot) =>
        BoundlessBlack2Mon.FromPlain(hack.ExportSlot(box, slot).Data);

    /// <summary>What a game's own export of the Pokémon gives (decrypted party bytes and the format's name).</summary>
    private static SlotExport Export(PKM pk)
    {
        var data = new byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(data);
        return new SlotExport(data, "mon", pk.GetType().Name);
    }

    /// <summary>A shiny Jolly Lucario with its hidden ability, everything a Black 2 record holds set.</summary>
    private static PK5 Black2Lucario()
    {
        const ushort low = 0x00C8; // over Lucario's ratio: male
        var pk = new PK5
        {
            Species = Lucario, TID16 = 12345, SID16 = 54321, PID = (uint)(12345 ^ 54321 ^ low) << 16 | low,
            EXP = Experience.GetEXP(50, PersonalTable.B2W2[Lucario].EXPGrowth), Nature = Nature.Jolly, HiddenAbility = true,
            Ability = (int)Ability.Justified, HeldItem = 270, Language = (int)LanguageID.English, OriginalTrainerName = "Sof",
            Version = GameVersion.B2, MetLocation = 117, MetLevel = 5, MetDate = new DateOnly(2026, 12, 6), Ball = (int)Ball.Dusk,
            OriginalTrainerFriendship = 200, FatefulEncounter = false, PokerusStrain = 1, PokerusDays = 2,
            ContestCool = 10, ContestSheen = 3, RibbonEffort = true, RibbonClassic = true,
            IV_HP = 31, IV_ATK = 30, IV_DEF = 29, IV_SPA = 28, IV_SPD = 27, IV_SPE = 26,
            EV_HP = 4, EV_ATK = 252, EV_DEF = 0, EV_SPA = 0, EV_SPD = 0, EV_SPE = 252,
        };
        pk.Gender = EntityGender.GetFromPID(Lucario, pk.PID);
        pk.SetMarking(0, true);
        pk.SetMarking(5, true);
        pk.SetMoves([(ushort)Move.AuraSphere, (ushort)Move.CloseCombat, (ushort)Move.ExtremeSpeed, (ushort)Move.MeteorMash]);
        pk.Move1_PPUps = 3;
        pk.HealPP();
        pk.ClearNickname();
        pk.RefreshChecksum();
        Assert.True(pk.IsShiny);
        return pk;
    }

    /// <summary>A Scarlet Sylveon with what Generation 5 has no room for: a mint, a Tera Type, a Gen 6+ shiny
    /// value (8 to 15), a Scarlet met place, Moonblast.</summary>
    private static PK9 ScarletSylveon()
    {
        var pk = new PK9
        {
            Species = Sylveon, TID16 = 1000, SID16 = 2000, EncryptionConstant = 0xCAFE_F00D, Nature = Nature.Modest, StatAlignment = Nature.Timid,
            Ability = (int)Ability.Pixilate, AbilityNumber = 4, HeldItem = 234, Language = (int)LanguageID.French, OriginalTrainerName = "Sofiane",
            Version = GameVersion.SL, MetLocation = 6, MetLevel = 20, MetDate = new DateOnly(2026, 11, 1), Ball = (int)Ball.Beast,
            EXP = Experience.GetEXP(60, PersonalTable.SV[Sylveon].EXPGrowth), OriginalTrainerFriendship = 160, TeraTypeOriginal = MoveType.Fairy,
            IV_HP = 31, IV_ATK = 0, IV_DEF = 31, IV_SPA = 31, IV_SPD = 31, IV_SPE = 31, EV_SPA = 252, EV_SPE = 252, EV_HP = 4,
            Gender = 1, IsNicknamed = true, Nickname = "Ruban",
        };
        const uint low = 0x0005; // under Sylveon's ratio (31): female in Generation 5
        pk.PID = (uint)(1000 ^ 2000 ^ low ^ 10) << 16 | low; // shiny value 10: shiny from Generation 6 on, not in 5
        pk.SetMoves([(ushort)Move.Moonblast, (ushort)Move.HyperVoice, (ushort)Move.CalmMind, (ushort)Move.DrainingKiss]);
        pk.HealPP();
        pk.SetMarking(1, MarkingColor.Pink);
        pk.RefreshChecksum();
        Assert.True(pk.IsShiny);
        return pk;
    }

    // ── Out of the hack ──

    [Fact]
    public void AnOfficialBlack2PokemonComesBackByteForByte()
    {
        var lucario = Black2Lucario();
        var export = Export(lucario);
        using var hack = Hack();
        var adjustments = new List<string>();
        Assert.Null(HackEntity.Arrival(export.Data, export.Format, hack.Snapshot.Format, adjustments));
        Assert.Empty(adjustments);
        Assert.True(hack.ImportSlot(3, 7, export.Data, export.Format));

        var stored = Landed(hack, 3, 7);
        Assert.Equal(lucario.Data[..BoundlessBlack2Mon.StoredSize].ToArray(), stored.Plain()); // a Black 2 record already
        var back = hack.ExportSlot(3, 7);
        using var game = Game(GameVersion.B2);
        Assert.NotNull(game.ImportSlotWithReport(0, 0, back.Data, out var why, back.Format));
        Assert.Null(why);
        Assert.Equal(lucario.Data[..BoundlessBlack2Mon.StoredSize].ToArray(), game.GetEntity(0, 0).Data[..BoundlessBlack2Mon.StoredSize].ToArray());
    }

    [Theory]
    [InlineData(GameVersion.HG)]
    [InlineData(GameVersion.B2)]
    [InlineData(GameVersion.AS)]
    [InlineData(GameVersion.US)]
    [InlineData(GameVersion.SH)]
    [InlineData(GameVersion.BD)]
    [InlineData(GameVersion.SL)]
    public void AHackPokemonGenerationFiveHasGoesToEveryGameWithEverything(GameVersion version)
    {
        using var hack = Hack();
        var lucario = Black2Lucario();
        Assert.True(hack.ImportSlot(0, 0, Export(lucario).Data, "PK5"));
        var export = hack.ExportSlot(0, 0);
        using var game = Game(version);
        Assert.NotNull(game.ImportSlotWithReport(0, 0, export.Data, out var why, export.Format));
        Assert.Null(TransferCompatibility.ExplainRefusal(export.Data, "It", game.Snapshot.Format, game.Snapshot.Generation, "it", export.Format));
        var pk = game.GetEntity(0, 0);
        Assert.Equal(Lucario, pk.Species);
        Assert.Equal(50, pk.CurrentLevel);
        if (version is not GameVersion.HG) // going back to Generation 4 needs a new PID: shininess is a matter of luck there
            Assert.True(pk.IsShiny);
        Assert.Equal(Nature.Jolly, pk.Nature);
        Assert.Equal("Sof", pk.OriginalTrainerName);
        Assert.Equal((12345, 54321), (pk.TID16, pk.SID16));
        Assert.Equal([31, 30, 29, 26, 28, 27], [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA, pk.IV_SPD]);
        // The moves an official Black 2 Lucario arrives with: HOME teaches Brilliant Diamond's and Scarlet's own.
        using var direct = Game(version);
        Assert.NotNull(direct.ImportSlotWithReport(0, 0, Export(lucario).Data, out _, "PK5"));
        var official = direct.GetEntity(0, 0);
        Assert.Equal(new[] { official.Move1, official.Move2, official.Move3, official.Move4 }, new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 });
        if (version is not (GameVersion.BD or GameVersion.SL))
            Assert.Equal([(ushort)Move.AuraSphere, (ushort)Move.CloseCombat, (ushort)Move.ExtremeSpeed, (ushort)Move.MeteorMash],
                new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 });
        if (version is not GameVersion.HG) // Generation 4 has no hidden ability: the converter says so
            Assert.Equal((int)Ability.Justified, pk.Ability);
        Assert.Equal((int)Ball.Dusk, pk.Ball);
    }

    [Fact]
    public void AHackPokemonOfALaterGenerationIsReadWholeAndRefusedWhereItCannotBe()
    {
        using var hack = Hack();
        Assert.True(hack.ImportSlot(0, 0, Export(ScarletSylveon()).Data, "PK9"));
        var export = hack.ExportSlot(0, 0);

        using var black2 = Game(GameVersion.B2);
        Assert.Null(black2.ImportSlotWithReport(0, 0, export.Data, out var why, export.Format));
        Assert.Contains("Sylveon", why);
        Assert.Contains("Sylveon", TransferCompatibility.ExplainRefusal(export.Data, "It", black2.Snapshot.Format, black2.Snapshot.Generation, "it", export.Format));

        using var scarlet = Game(GameVersion.SL);
        Assert.NotNull(scarlet.ImportSlotWithReport(0, 0, export.Data, out why, export.Format));
        var pk = scarlet.GetEntity(0, 0);
        Assert.Equal(Sylveon, pk.Species);
        Assert.Equal(60, pk.CurrentLevel);
        Assert.Equal(Nature.Timid, pk.Nature); // what its stats had
        Assert.Equal((int)Ability.Pixilate, pk.Ability);
        Assert.Equal("Ruban", pk.Nickname);
        Assert.Equal(1, pk.Gender);
        Assert.True(pk.IsShiny);
        Assert.Equal([(ushort)Move.Moonblast, (ushort)Move.HyperVoice, (ushort)Move.CalmMind, (ushort)Move.DrainingKiss],
            new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 });
    }

    [Fact]
    public void TheBankGivesTheHackItsOwnRecordBack()
    {
        using var hack = Hack();
        Assert.True(hack.ImportSlot(0, 0, Export(ScarletSylveon()).Data, "PK9"));
        var deposit = hack.ExportSlot(0, 0);
        Assert.Equal(BoundlessBlack2Entity.Format, deposit.Format);
        var info = HackEntity.Describe(deposit.Data, deposit.Format!, "Boundless Black 2");
        Assert.Equal((Sylveon, 60, true), (info!.Species, info.Level, info.Shiny));

        using var other = Hack();
        Assert.Null(TransferCompatibility.ExplainRefusal(deposit.Data, "It", other.Snapshot.Format, 5, "it", deposit.Format));
        Assert.True(other.ImportSlot(39, 29, deposit.Data, deposit.Format));
        Assert.Equal(deposit.Data, other.ExportSlot(39, 29).Data);
        var preview = new TransferPreviewService().Preview(Hack(), 0, 0, deposit.Data, deposit.Format);
        Assert.Equal(["It goes back into its own game exactly as it was stored."], preview!.Changes);
    }

    // ── Into the hack ──

    [Fact]
    public void ALaterPokemonIsFittedToBlack2sRecordAndSaysWhat()
    {
        var sylveon = ScarletSylveon();
        var export = Export(sylveon);
        using var hack = Hack();
        var adjustments = new List<string>();
        Assert.Null(HackEntity.Arrival(export.Data, export.Format, hack.Snapshot.Format, adjustments));
        foreach (var line in adjustments) output.WriteLine(line);
        Assert.True(hack.ImportSlot(0, 0, export.Data, export.Format));

        var mon = Landed(hack, 0, 0);
        Assert.Equal(Sylveon, Data.NationalIdOf(mon.Species));
        Assert.Equal((int)Nature.Timid, mon.Nature); // the mint's: what its stats were
        Assert.True(mon.IsShiny); // the shiny value moved under 8
        Assert.Equal(1, mon.Gender);
        Assert.Equal(1, BoundlessBlack2EngineSession.GenderFromPid(mon.Pid, Data.GenderRatio(mon.Species)));
        Assert.True(mon.HiddenAbility);
        Assert.Equal((int)Ability.Pixilate, Data.AbilityToNational(mon.Ability));
        Assert.Equal([(int)Move.Moonblast, (int)Move.HyperVoice, (int)Move.CalmMind, (int)Move.DrainingKiss], mon.Moves);
        Assert.Equal([Data.MoveBasePp((int)Move.Moonblast), Data.MoveBasePp((int)Move.HyperVoice), Data.MoveBasePp((int)Move.CalmMind), Data.MoveBasePp((int)Move.DrainingKiss)], mon.Pp);
        Assert.Equal(234, Data.ItemToNational(mon.HeldItem));
        Assert.Equal((int)Ball.Poke, mon.Ball);
        Assert.Equal("Ruban", mon.Nickname);
        Assert.True(mon.IsNicknamed);
        Assert.Equal("Sofiane", mon.OriginalTrainerName);
        Assert.Equal((int)LanguageID.French, mon.Language);
        Assert.Equal((1000, 2000), (mon.TrainerId, mon.SecretId));
        Assert.Equal([31, 0, 31, 31, 31, 31], mon.Ivs);
        Assert.Equal([4, 0, 0, 252, 0, 252], mon.Evs);
        Assert.Equal(160, mon.Friendship);
        Assert.Equal((int)GameVersion.B2, mon.Version);
        Assert.Equal(Locations.LinkTrade5, mon.MetLocation);
        Assert.Equal(20, mon.MetLevel);
        Assert.Equal((26, 11, 1), mon.MetDate);
        Assert.Equal(60, hack.ReadEntity(0, 0).Level);
        Assert.True(mon.ChecksumValid);

        Assert.Contains(adjustments, l => l.Contains("Timid") && l.Contains("mint"));
        Assert.Contains(adjustments, l => l.Contains("Beast Ball") && l.Contains("Poké Ball"));
        Assert.Contains(adjustments, l => l.Contains("Origin game") && l.Contains("Black 2"));
        Assert.Contains(adjustments, l => l.StartsWith("Met location", StringComparison.Ordinal));
        Assert.Contains(adjustments, l => l.Contains("Tera Type"));
        Assert.Contains(adjustments, l => l.Contains("PID"));
        Assert.True(hack.GetDexEntry(Sylveon).Caught); // registered as a trade is

        var preview = new TransferPreviewService().Preview(Hack(), 0, 0, export.Data, export.Format);
        Assert.Equal(adjustments, preview!.Warnings);
        Assert.Equal(["Everything else arrives as it is."], preview.Changes);
    }

    [Fact]
    public void AGeneration4PokemonTakesPokeTransferAndKeepsItsColours()
    {
        const ushort garchomp = (ushort)Species.Garchomp;
        var pk = new PK4
        {
            Species = garchomp, TID16 = 12345, SID16 = 54321, Language = (int)LanguageID.English, OriginalTrainerName = "Lyra",
            Version = GameVersion.HG, MetLocation = 182, MetLevel = 40, EXP = Experience.GetEXP(48, PersonalTable.HGSS[garchomp].EXPGrowth),
            Ball = (int)Ball.Ultra, HeldItem = 234, IV_HP = 31, IV_ATK = 31, IV_DEF = 20, IV_SPA = 10, IV_SPD = 25, IV_SPE = 31,
        };
        pk.PID = (uint)(12345 ^ 54321 ^ 0x0042) << 16 | 0x0042;
        pk.Gender = EntityGender.GetFromPID(garchomp, pk.PID);
        pk.Ability = pk.PersonalInfo.GetAbilityAtIndex((int)(pk.PID & 1));
        pk.SetMoves([(ushort)Move.DragonClaw, (ushort)Move.Earthquake, (ushort)Move.StoneEdge, (ushort)Move.SwordsDance]);
        pk.HealPP();
        pk.ClearNickname();
        pk.RefreshChecksum();
        Assert.True(pk.IsShiny);

        var export = Export(pk);
        using var hack = Hack();
        var adjustments = new List<string>();
        Assert.Null(HackEntity.Arrival(export.Data, export.Format, hack.Snapshot.Format, adjustments));
        Assert.True(hack.ImportSlot(-1, 0, export.Data, export.Format)); // into the party: the game's stats

        var official = (PK5)EntityConverter.ConvertToType(pk, typeof(PK5), out _)!; // what Black 2 itself receives
        var mon = Landed(hack, -1, 0);
        Assert.Equal(official.Data[..BoundlessBlack2Mon.StoredSize].ToArray(), mon.Plain()[..BoundlessBlack2Mon.StoredSize]
            .Select((b, i) => i is 6 or 7 || i is >= 0x30 and < 0x34 ? official.Data[i] : b).ToArray()); // PP refilled, checksum
        Assert.True(mon.IsShiny);
        Assert.Equal(Locations.Transfer4, mon.MetLocation);
        Assert.Contains(adjustments, l => l.Contains("Poké Transfer"));
        Assert.Equal(48, hack.ReadEntity(-1, 0).Level);
    }

    [Fact]
    public void AGeneration3AndAVirtualConsolePokemonComeToo()
    {
        var emerald = new PK3
        {
            Species = (ushort)Species.Blaziken, TID16 = 1, SID16 = 2, PID = 0x1234_5678, Language = (int)LanguageID.Japanese,
            OriginalTrainerName = "ユウキ", Version = GameVersion.E, MetLocation = 16, MetLevel = 5, Ball = (int)Ball.Poke,
            EXP = Experience.GetEXP(36, PersonalTable.E[(ushort)Species.Blaziken].EXPGrowth),
        };
        emerald.Ability = emerald.PersonalInfo.GetAbilityAtIndex((int)(emerald.PID & 1));
        emerald.SetMoves([(ushort)Move.BlazeKick, 0, 0, 0]);
        emerald.HealPP();
        emerald.ClearNickname();
        emerald.RefreshChecksum();
        var yellow = new PK1 { Species = (ushort)Species.Pikachu, TID16 = 777, OriginalTrainerName = "YELLOW", EXP = 1000 };
        yellow.SetMoves([(ushort)Move.ThunderShock, (ushort)Move.Growl, 0, 0]);
        yellow.ClearNickname();

        using var hack = Hack();
        Assert.True(hack.ImportSlot(0, 0, Export(emerald).Data, "PK3"));
        var blaziken = Landed(hack, 0, 0);
        Assert.Equal((int)Species.Blaziken, Data.NationalIdOf(blaziken.Species));
        Assert.Equal((int)(emerald.PID % 25), blaziken.Nature);
        Assert.Equal(Locations.Transfer4, blaziken.MetLocation);
        Assert.Equal((int)LanguageID.Japanese, blaziken.Language);
        Assert.Equal("ユウキ", blaziken.OriginalTrainerName);

        using var red = Game(GameVersion.YW);
        red.SaveFile.SetBoxSlotAtIndex(yellow, 0, 0);
        var fromYellow = red.ExportSlot(0, 0);
        var adjustments = new List<string>();
        Assert.Null(HackEntity.Arrival(fromYellow.Data, fromYellow.Format, hack.Snapshot.Format, adjustments));
        Assert.True(hack.ImportSlot(0, 1, fromYellow.Data, fromYellow.Format));
        var pikachu = Landed(hack, 0, 1);
        Assert.Equal((int)Species.Pikachu, Data.NationalIdOf(pikachu.Species));
        Assert.Equal("YELLOW", pikachu.OriginalTrainerName);
        Assert.Equal((int)GameVersion.B2, pikachu.Version);
        Assert.Equal([(int)Move.ThunderShock, (int)Move.Growl, 0, 0], pikachu.Moves);
        Assert.Contains(adjustments, l => l.Contains("Origin game"));
    }

    [Fact]
    public void WhatTheHackLacksIsRefusedWithItsReasonAndNothingLands()
    {
        var spiky = new PK4 { Species = (ushort)Species.Pichu, Form = 1, PID = 0x10, TID16 = 1, Language = 2, OriginalTrainerName = "Sof", Version = GameVersion.HG, EXP = 100, Ball = 4 };
        spiky.SetMoves([(ushort)Move.ThunderShock, 0, 0, 0]);
        spiky.RefreshChecksum();
        var tera = ScarletSylveon();
        tera.Move4 = 875; // a Paldea move the hack never got
        tera.RefreshChecksum();
        var item = ScarletSylveon();
        item.HeldItem = 1862; // an item the hack has not
        item.RefreshChecksum();
        var egg = ScarletSylveon();
        egg.IsEgg = true;
        egg.RefreshChecksum();

        using var hack = Hack();
        var before = hack.Serialize().ToArray();
        foreach (var (pk, why) in new (PKM, string)[]
                 {
                     (spiky, "in a form Boundless Black 2 does not have"),
                     (tera, $"knows {GameInfo.Strings.movelist[875]}, a move Boundless Black 2 does not have"),
                     (item, "which Boundless Black 2 does not have"),
                     (egg, "hatch it first"),
                 })
        {
            var export = Export(pk);
            Assert.False(hack.ImportSlot(0, 0, export.Data, export.Format));
            var refusal = TransferCompatibility.ExplainRefusal(export.Data, "It", hack.Snapshot.Format, 5, "Boundless Black 2", export.Format);
            output.WriteLine(refusal);
            Assert.Contains(why, refusal);
            Assert.StartsWith("It cannot go to Boundless Black 2. ", refusal);
            Assert.Null(new TransferPreviewService().Preview(Hack(), 0, 0, export.Data, export.Format));
        }
        Assert.Equal(before, hack.Serialize().ToArray());
    }

    /// <summary>A HeartGold Pokémon of <paramref name="species"/> with the ability of its <paramref name="slot"/>.</summary>
    private static PK4 HeartGold(Species species, int slot)
    {
        var pk = new PK4
        {
            Species = (ushort)species, TID16 = 1000, SID16 = 2000, Language = (int)LanguageID.English, OriginalTrainerName = "Lyra",
            Version = GameVersion.HG, MetLocation = 182, MetLevel = 30, Ball = (int)Ball.Poke, PID = 0x2468_0AC0u | (uint)slot,
            EXP = Experience.GetEXP(40, PersonalTable.HGSS[(ushort)species].EXPGrowth),
        };
        pk.Gender = EntityGender.GetFromPID((ushort)species, pk.PID);
        pk.Ability = pk.PersonalInfo.GetAbilityAtIndex(slot);
        pk.SetMoves([(ushort)Move.Tackle, 0, 0, 0]);
        pk.HealPP();
        pk.ClearNickname();
        pk.RefreshChecksum();
        return pk;
    }

    /// <summary>
    /// The hack gives the species the newest games' abilities: Gengar has Cursed Body and Shiftry Wind Rider.
    /// Each game then gets the ability it gives the species in that slot, and says when it is another.
    /// </summary>
    [Fact]
    public void AnAbilityOfTheNewestGamesIsTheOneEachGameGivesTheSpecies()
    {
        using var hack = Hack();
        var adjustments = new List<string>();
        foreach (var (pk, slot) in new[] { (HeartGold(Species.Gengar, 0), 0), (HeartGold(Species.Shiftry, 1), 1) })
        {
            var export = Export(pk);
            Assert.Null(HackEntity.Arrival(export.Data, export.Format, hack.Snapshot.Format, adjustments));
            Assert.True(hack.ImportSlot(0, slot, export.Data, export.Format));
        }
        Assert.Equal(Data.AbilityFromNational((int)Ability.CursedBody), Landed(hack, 0, 0).Ability);
        Assert.Equal(Data.AbilityFromNational((int)Ability.WindRider), Landed(hack, 0, 1).Ability);
        Assert.Contains("Its ability Levitate becomes Cursed Body: Gengar cannot have it in Boundless Black 2.", adjustments);
        Assert.Contains("Its ability Early Bird becomes Wind Rider: Shiftry cannot have it in Boundless Black 2.", adjustments);

        foreach (var (version, gengar, shiftry) in new[]
                 {
                     (GameVersion.B2, Ability.Levitate, Ability.EarlyBird), (GameVersion.AS, Ability.Levitate, Ability.EarlyBird),
                     (GameVersion.US, Ability.CursedBody, Ability.EarlyBird), (GameVersion.SH, Ability.CursedBody, Ability.EarlyBird),
                     (GameVersion.SL, Ability.CursedBody, Ability.WindRider),
                 })
        {
            using var game = Game(version);
            foreach (var (slot, ability, own) in new[] { (0, gengar, Ability.CursedBody), (1, shiftry, Ability.WindRider) })
            {
                var export = hack.ExportSlot(0, slot);
                var preview = new TransferPreviewService().Preview(game, 0, slot, export.Data, export.Format);
                Assert.NotNull(preview);
                Assert.NotNull(game.ImportSlotWithReport(0, slot, export.Data, out _, export.Format));
                Assert.Equal((int)ability, game.GetEntity(0, slot).Ability);
                if (ability != own)
                    Assert.Contains(preview.Warnings, line => line.StartsWith($"Its ability {GameInfo.Strings.abilitylist[(int)own]} becomes {GameInfo.Strings.abilitylist[(int)ability]}: "));
            }
        }
    }

    [Fact]
    public void AnAbilityTheHackDoesNotGiveTheSpeciesTakesTheSameSlot()
    {
        var pk = ScarletSylveon();
        pk.Ability = (int)Ability.Levitate; // no Sylveon has it
        pk.AbilityNumber = 1;
        pk.RefreshChecksum();
        var export = Export(pk);
        using var hack = Hack();
        var adjustments = new List<string>();
        Assert.Null(HackEntity.Arrival(export.Data, export.Format, hack.Snapshot.Format, adjustments));
        Assert.True(hack.ImportSlot(0, 0, export.Data, export.Format));
        var mon = Landed(hack, 0, 0);
        Assert.Equal((int)Ability.CuteCharm, Data.AbilityToNational(mon.Ability));
        Assert.False(mon.HiddenAbility);
        Assert.Contains(adjustments, l => l.Contains("Levitate") && l.Contains("Cute Charm"));
    }

    [Fact]
    public void AnotherHacksPokemonComesAsOfficialBlack2ReadsIt()
    {
        var heatran = RadicalRedHeatran();
        using var hack = Hack();
        var adjustments = new List<string>();
        Assert.Null(HackEntity.Arrival(heatran, CfruHack.RadicalRed.Format, hack.Snapshot.Format, adjustments));
        Assert.True(hack.ImportSlot(0, 0, heatran, CfruHack.RadicalRed.Format));
        var mon = Landed(hack, 0, 0);
        Assert.Equal((int)Species.Heatran, Data.NationalIdOf(mon.Species));
        Assert.Equal([(int)Move.MagmaStorm, (int)Move.EarthPower, 0, 0], mon.Moves);
        foreach (var line in adjustments) output.WriteLine(line);
    }

    private static byte[] RadicalRedHeatran()
    {
        var hack = CfruHack.RadicalRed;
        var species = hack.SpeciesFromNational((int)Species.Heatran);
        Assert.True(RadicalRedMon.TryStoreBall((int)Ball.Quick, out var ball));
        var mon = new RadicalRedMon(new byte[RadicalRedFormat.PcMonSize], 0, false)
        {
            Species = species, Pid = 0x1234_5678, Otid = 0xD431_3039, Nickname = hack.SpeciesName(species), Language = 2, SanityFlags = 2,
            Experience = hack.ExperienceAtLevel(species, 50), Friendship = 70, Ball = ball, MetInfo = 0x8000 | 12, IVs = [31, 31, 31, 31, 31, 31],
        };
        mon.Moves = [hack.MoveFromNational((int)Move.MagmaStorm), hack.MoveFromNational((int)Move.EarthPower), 0, 0];
        return mon.Buffer;
    }

    // ── Real saves ──

    /// <summary>Every Pokémon of the real official saves into the hack and back to its own game: a Black
    /// one comes back byte for byte; a Generation 3 or 4 one comes back as Black 2 would have received it.</summary>
    [Theory]
    [InlineData("thor/nds/Pokemon - Version Noire (France) (NDSi Enhanced).sav")]
    [InlineData("thor/nds/Pokemon - Platinum Version (Europe).sav")]
    [InlineData("thor/nds/Pokemon - HeartGold Version (axekin.com).sav")]
    [InlineData("thor/nds/Pokemon - Version Or HeartGold (France).sav")]
    [InlineData("thor/retroarch/mGBA/Pokemon Fire Red.sav")]
    [InlineData("thor/retroarch/mGBA/POKEMON_EMER_BPEJ_00_trimmed.sav")]
    public void EveryPokemonOfTheRealSavesGoesInAndComesBack(string file)
    {
        if (CfruPk3ConversionTests.TestData(file) is not { } bytes) return;
        var engine = new SaveEngine();
        using var game = Assert.IsType<SaveEngineSession>(engine.OpenSession(bytes));
        var slots = game.Snapshot.Slots.Where(s => s.Species is > 0).ToList();
        Assert.NotEmpty(slots);
        int landed = 0, refused = 0;
        foreach (var slot in slots)
        {
            var export = game.ExportSlot(slot.Box, slot.Slot);
            var source = game.GetEntity(slot.Box, slot.Slot);
            using var hack = Hack();
            var refusal = TransferCompatibility.ExplainRefusal(export.Data, "It", hack.Snapshot.Format, 5, "it", export.Format);
            if (!hack.ImportSlot(0, 0, export.Data, export.Format))
            {
                Assert.NotNull(refusal);
                output.WriteLine($"{SpeciesName.GetSpeciesName(source.Species, 2)}: {refusal}");
                refused++;
                continue;
            }
            Assert.Null(refusal);
            landed++;
            var mon = Landed(hack, 0, 0);
            Assert.Equal(source.Species, Data.NationalIdOf(mon.Species));
            Assert.Equal(source.IsShiny, mon.IsShiny);
            Assert.Equal(source.IsEgg, mon.IsEgg);
            Assert.Equal(source.Gender, mon.Gender);
            Assert.Equal((int)source.Nature, mon.Nature);
            if (!source.IsEgg) Assert.Equal(source.CurrentLevel, hack.ReadEntity(0, 0).Level);

            // And back: Black 2 reads it as the PK5 it would have received.
            var back = hack.ExportSlot(0, 0);
            using var black2 = Game(GameVersion.B2);
            Assert.True(black2.ImportSlotWithReport(0, 0, back.Data, out var why, back.Format) is not null, why);
            var expected = source is PK5 ? source : EntityConverter.ConvertToType(source, typeof(PK5), out _)!;
            var returned = black2.GetEntity(0, 0);
            Assert.Equal(expected.Species, returned.Species);
            Assert.Equal(expected.PID, returned.PID);
            Assert.Equal(expected.Nickname, returned.Nickname);
            Assert.Equal(expected.OriginalTrainerName, returned.OriginalTrainerName);
            Assert.Equal(expected.HeldItem, returned.HeldItem);
            Assert.Equal(expected.Ability, returned.Ability);
            Assert.Equal(expected.MetLocation, returned.MetLocation);
            Assert.Equal(new[] { expected.Move1, expected.Move2, expected.Move3, expected.Move4 }, new[] { returned.Move1, returned.Move2, returned.Move3, returned.Move4 });
            if (source is PK5) // a Black Pokémon is unchanged, but for its PP refilled and so its checksum
                Assert.Equal([.. source.Data[..6], .. source.Data[8..0x30], .. source.Data[0x34..0x88]], [.. returned.Data[..6], .. returned.Data[8..0x30], .. returned.Data[0x34..0x88]]);
        }
        output.WriteLine($"{landed} landed, {refused} refused");
        Assert.True(landed > 0);
    }

    /// <summary>The #98 save's own Pokémon, out to every game that has them and back into the hack.</summary>
    [Fact]
    public void TheSamplesPokemonGoOutAndComeBack()
    {
        if (CfruPk3ConversionTests.TestData("romhacks/boundless-black-2-issue98.sav") is not { } bytes) return;
        using var sample = new BoundlessBlack2EngineSession(bytes, "Boundless Black 2");
        foreach (var slot in sample.Snapshot.Slots.Where(s => s.Species is > 0))
        {
            var export = sample.ExportSlot(slot.Box, slot.Slot);
            foreach (var version in new[] { GameVersion.B2, GameVersion.US, GameVersion.SH, GameVersion.SL })
            {
                using var game = Game(version);
                if (game.ImportSlotWithReport(0, 0, export.Data, out var why, export.Format) is null)
                {
                    output.WriteLine($"{slot.Nickname} → {version}: {why}");
                    continue;
                }
                var pk = game.GetEntity(0, 0);
                Assert.Equal(slot.Species, pk.Species);
                Assert.Equal(slot.IsShiny, pk.IsShiny);
                var home = game.ExportSlot(0, 0);
                using var back = Hack();
                var adjustments = new List<string>();
                Assert.Null(HackEntity.Arrival(home.Data, home.Format, back.Snapshot.Format, adjustments));
                Assert.True(back.ImportSlot(0, 0, home.Data, home.Format));
                var mon = Landed(back, 0, 0);
                Assert.Equal(slot.Species, Data.NationalIdOf(mon.Species));
                Assert.Equal(slot.IsShiny, mon.IsShiny);
                output.WriteLine($"{slot.Nickname} → {version} → back: {string.Join(" | ", adjustments)}");
            }
        }
    }
}
