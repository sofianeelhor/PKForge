using PKForge.Domain;
using PKForge.Engine.GsChronicles;
using PKForge.Engine.RadicalRed;
using PKForge.Engine.Unbound;
using PKForge.Infrastructure;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Pokémon going between CFRU hacks, and Bank Pokémon of those hacks that grow. The crossing
/// went through a PK3, so nothing newer than Generation 3 could leave its own game for another
/// hack; and the Poképark daycare and the Pokéwalker wrote a hack's Pokémon back as a PK3 under
/// the hack's label, which no game read any more.
/// </summary>
public sealed class CfruCrossingTests
{
    private static readonly CfruHack Red = CfruHack.RadicalRed, Gold = CfruHack.GsChronicles, Unbound = CfruHack.Unbound;

    private static ISaveEngineSession Blank(CfruHack hack) =>
        hack == Unbound ? new UnboundEngineSession(CfruEntity.BlankImage(SaveParser.UnboundSectorSignature))
        : hack == Gold ? CfruEngineSession.Blank(GsChroniclesEngineSession.Profile, CfruEntity.BlankImage(SaveParser.GsChroniclesSectorSignature), null)
        : CfruEngineSession.Blank(RadicalRedEngineSession.Profile, CfruEntity.BlankImage(CfruEntity.RetailSignature), null);

    /// <summary>A level 60 Pokémon of <paramref name="hack"/>, every id given by its national number.</summary>
    private static byte[] Record(CfruHack hack, int national, int form = 0, uint pid = 0x1234_5679, int item = 0, bool hidden = false, params Move[] moves)
    {
        var species = CfruForms.Find(hack, national, form);
        Assert.NotEqual(0, species);
        var mon = new RadicalRedMon(new byte[RadicalRedFormat.PcMonSize], 0, false)
        {
            Species = species, Pid = pid, Otid = 0xD431_3039, Nickname = "Traveler", Language = 2, SanityFlags = 2,
            HeldItem = hack.ItemFromNational(item), Experience = hack.ExperienceAtLevel(species, 60), PpBonuses = 0b11, Friendship = 123,
            Ball = 5, Markings = 0b1010, Pokerus = 0x14, MetLocation = 88, MetInfo = 0x8000 | 12, HiddenAbility = hidden,
            IVs = [31, 30, 29, 28, 27, 26], EVs = [252, 4, 0, 252, 0, 0],
        };
        var stored = new int[4];
        for (var i = 0; i < moves.Length; i++) stored[i] = hack.MoveFromNational((int)moves[i]);
        mon.Moves = stored;
        return mon.Buffer;
    }

    private static int Ability(CfruHack hack, RadicalRedMon mon)
    {
        var (a1, a2, hidden) = hack.Abilities(mon.Species);
        return mon.HiddenAbility ? hidden : (mon.Pid & 1) == 1 && a2 != 0 ? a2 : a1;
    }

    private static CfruHack Hack(string format) => CfruHack.ByFormat(format)!;

    public static TheoryData<string, string> Pairs => new()
    {
        { CfruEntity.RadicalRed, CfruEntity.Unbound }, { CfruEntity.RadicalRed, CfruEntity.GsChronicles },
        { CfruEntity.Unbound, CfruEntity.RadicalRed }, { CfruEntity.Unbound, CfruEntity.GsChronicles },
        { CfruEntity.GsChronicles, CfruEntity.RadicalRed }, { CfruEntity.GsChronicles, CfruEntity.Unbound },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void ALaterPokemonCrossesWithEverythingItHas(string from, string to)
    {
        var (source, target) = (Hack(from), Hack(to));
        var record = Record(source, (int)Species.Lucario, item: 234 /* Leftovers */, moves: [Move.AuraSphere, Move.FlashCannon, Move.CloseCombat, Move.ExtremeSpeed]);
        var before = new RadicalRedMon(record, 0, false);

        using var session = Blank(target);
        Assert.True(session.ImportSlot(0, 0, record, from));
        var export = session.ExportSlot(0, 0);
        Assert.Equal(to, export.Format);
        var after = new RadicalRedMon(export.Data, 0, false);

        Assert.Equal((int)Species.Lucario, target.SpeciesToNational(after.Species));
        Assert.Equal([(int)Move.AuraSphere, (int)Move.FlashCannon, (int)Move.CloseCombat, (int)Move.ExtremeSpeed], after.Moves.Select(target.MoveToNational));
        Assert.Equal(234, target.ItemToNational(after.HeldItem));
        Assert.Equal(Ability(source, before), Ability(target, after));
        Assert.Equal((before.Nature, before.IsShiny, source.GenderOf(before.Pid, before.Species)), (after.Nature, after.IsShiny, target.GenderOf(after.Pid, after.Species)));
        Assert.Equal((before.Nickname, before.Otid, before.OriginalTrainerName, before.Ball, before.Friendship), (after.Nickname, after.Otid, after.OriginalTrainerName, after.Ball, after.Friendship));
        Assert.Equal((before.PpBonuses, before.Markings, before.Pokerus, before.MetInfo, before.Language), (after.PpBonuses, after.Markings, after.Pokerus, after.MetInfo, after.Language));
        Assert.Equal(before.IVs, after.IVs);
        Assert.Equal(before.EVs, after.EVs);
        Assert.Equal(CfruCrossing.InGameTradeLocation, after.MetLocation); // the number names another place in each hack's map
        Assert.Equal(60, target.LevelForExperience(after.Species, after.Experience));
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void EverySpeciesBothGamesHaveCrossesAsItself(string from, string to)
    {
        var (source, target) = (Hack(from), Hack(to));
        var crossed = 0;
        for (var national = 1; national <= (int)Species.Enamorus; national++)
        {
            if (source.SpeciesFromNational(national) is not (> 0 and var species) || target.SpeciesFromNational(national) == 0) continue;
            Assert.True(CfruForms.Cross(source, species, target) is > 0 and var landed && target.IsBase(landed) && target.SpeciesToNational(landed) == national,
                $"{source.SpeciesName(species)} lands as {target.SpeciesName(CfruForms.Cross(source, species, target))}");
            crossed++;
        }
        Assert.True(crossed > 890, $"{crossed}");
    }

    [Theory]
    [InlineData(Species.Raichu, 1)]
    [InlineData(Species.Slowking, 1)]
    [InlineData(Species.Farfetchd, 1)]
    [InlineData(Species.Lycanroc, 1)]
    [InlineData(Species.Rotom, 3)]
    [InlineData(Species.Urshifu, 1)]
    [InlineData(Species.Zoroark, 1)]
    public void AFormCrossesAsThatFormWhateverItsIdIs(Species species, int form)
    {
        foreach (var source in new[] { Red, Gold, Unbound })
        foreach (var target in new[] { Red, Gold, Unbound })
        {
            if (source == target) continue;
            var landed = CfruForms.Cross(source, CfruForms.Find(source, (int)species, form), target);
            Assert.True(landed > 0, $"{source.Name} -> {target.Name}");
            Assert.Equal(((int)species, form), (target.SpeciesToNational(landed), CfruForms.Of(target, landed).Form));
        }
    }

    [Fact]
    public void ALevelSurvivesTheLinesUnboundGrowsOnAnotherCurve()
    {
        var record = Record(Red, (int)Species.Garchomp, moves: [Move.Earthquake]);
        var crossed = CfruEntity.Arrive(record, Red.Format, Unbound.Format, out _)!;
        var mon = new RadicalRedMon(crossed, 0, false);
        Assert.NotEqual(new RadicalRedMon(record, 0, false).Experience, mon.Experience);
        Assert.Equal(60, Unbound.LevelForExperience(mon.Species, mon.Experience));

        var pk = new PK8 { Species = (ushort)Species.Garchomp, CurrentLevel = 60, Ball = 4, Language = 2, Nickname = "Garchomp", OriginalTrainerName = "Sof", Move1 = (ushort)Move.Earthquake };
        pk.Ability = pk.PersonalInfo.GetAbilityAtIndex(0);
        pk.RefreshChecksum();
        using var session = Blank(Unbound);
        Assert.True(session.ImportSlot(0, 0, pk.Data.ToArray(), "PK8"));
        Assert.Equal(60, CfruEntity.Describe(session.ExportSlot(0, 0).Data, Unbound.Format, "")!.Level);
    }

    [Fact]
    public void WhatTheOtherGameLacksIsNamedInTheRefusal()
    {
        var sprigatito = Record(Red, (int)Species.Sprigatito, moves: [Move.Leafage]);
        Assert.Equal("Leafy cannot go to Pokémon Unbound. Sprigatito does not exist in Unbound.",
            TransferCompatibility.ExplainRefusal(sprigatito, "Leafy", Unbound.SnapshotTag, 3, "Pokémon Unbound", Red.Format));
        using var session = Blank(Unbound);
        Assert.False(session.ImportSlot(0, 0, sprigatito, Red.Format));

        var sevii = Record(Red, (int)Species.Milotic, moves: [Move.Surf]);
        new RadicalRedMon(sevii, 0, false).Species = 1286; // Milotic-Sevii, Radical Red's own form
        Assert.Contains("is in a form Unbound does not have", TransferCompatibility.ExplainRefusal(sevii, "Milo", Unbound.SnapshotTag, 3, "Pokémon Unbound", Red.Format));

        // What can go is not refused: the caller keeps its own message for anything else (a full box).
        Assert.Null(TransferCompatibility.ExplainRefusal(Record(Red, (int)Species.Froslass, moves: [Move.IceBeam]), "Yuki", Unbound.SnapshotTag, 3, "Pokémon Unbound", Red.Format));
    }

    [Fact]
    public void ThePreviewSaysWhatChangesOnTheWay()
    {
        var service = new TransferPreviewService();
        var record = Record(Red, (int)Species.Snorunt, moves: [Move.IceShard]);
        using (var home = Blank(Red))
            Assert.Contains("exactly as it was stored", service.Preview(home, 0, 0, record, Red.Format)!.Changes[0]);
        using var session = Blank(Unbound);
        var preview = service.Preview(session, 0, 0, record, Red.Format);
        Assert.NotNull(preview);
        Assert.Contains("crosses with everything it has", preview.Changes[0]);
    }

    [Fact]
    public void ARetailFormLandsAsTheSpeciesTheHackGivesIt()
    {
        var pk = new PK8 { Species = (ushort)Species.Raichu, Form = 1, CurrentLevel = 40, Ball = 4, Language = 2, Nickname = "Raichu", OriginalTrainerName = "Sof", Move1 = (ushort)Move.Thunderbolt };
        pk.Ability = pk.PersonalInfo.GetAbilityAtIndex(0);
        pk.RefreshChecksum();
        foreach (var hack in new[] { Red, Gold, Unbound })
        {
            Assert.Null(CfruEntity.ImportRefusal(pk, hack.SnapshotTag));
            Assert.Empty(CfruEntity.ImportAdjustments(pk, hack.SnapshotTag)); // it keeps Surge Surfer
            using var session = Blank(hack);
            Assert.True(session.ImportSlot(0, 0, pk.Data.ToArray(), "PK8"));
            var mon = new RadicalRedMon(session.ExportSlot(0, 0).Data, 0, false);
            Assert.Equal(((int)Species.Raichu, 1), (hack.SpeciesToNational(mon.Species), CfruForms.Of(hack, mon.Species).Form));
            Assert.Equal((int)PKHeX.Core.Ability.SurgeSurfer, Ability(hack, mon));
        }
    }

    [Fact]
    public void RadicalRedsShortenedNamesFindTheirItemsAndSpecies()
    {
        Assert.Equal(259, Red.ItemToNational(225)); // "Leek Stick"
        Assert.Equal(849, Red.ItemToNational(102)); // "Ice Stone t"
        Assert.Equal(225, Red.ItemFromNational(259));
        Assert.Equal((int)Species.Aegislash, Red.SpeciesToNational(Red.SpeciesFromNational((int)Species.Aegislash)));
        Assert.NotEqual(0, CfruForms.Cross(Red, Red.SpeciesFromNational((int)Species.Aegislash), Unbound));
        Assert.Equal((int)Species.Terapagos, Red.SpeciesToNational(Red.SpeciesFromNational((int)Species.Terapagos)));
    }

    // ── Growing in the Bank ──

    [Theory]
    [InlineData(CfruEntity.RadicalRed)]
    [InlineData(CfruEntity.GsChronicles)]
    [InlineData(CfruEntity.Unbound)]
    public void GrowingInTheBankKeepsTheRecordItsOwnGameTakesBack(string format)
    {
        var hack = Hack(format);
        var record = Record(hack, (int)Species.Froslass, moves: [Move.IceShard]);
        Assert.Equal(new ParkDaycareRules(true, false), ParkDaycareService.RulesFor(record, format));
        var preview = ParkDaycareService.Preview(record, format, 50_000);
        var grown = ParkDaycareService.GrowBytes(record, format, 50_000)!.Value;
        Assert.Equal(preview, grown.Growth);
        Assert.Equal((60, 50_000u), (grown.Growth.LevelBefore, grown.Growth.ExpGained));
        Assert.True(grown.Growth.LevelAfter > 60);
        // Only the four EXP bytes changed.
        Assert.Equal(record.Length, grown.Data.Length);
        Assert.All(Enumerable.Range(0, record.Length).Where(i => i is < 0x20 or > 0x23), i => Assert.Equal(record[i], grown.Data[i]));

        var walked = WalkerService.ComeHome(grown.Data, format, new WalkerHomecoming(9_999_999, 9_999_999, 10, [], []), out _)!.Value;
        Assert.Equal(grown.Growth.LevelAfter + 1, walked.Growth.LevelAfter); // a walk gives one level at most
        Assert.Equal(133, new RadicalRedMon(walked.Data, 0, false).Friendship);
        Assert.Equal(format, new SaveEngine().TryDescribeEntity(walked.Data, "", format)?.Format);

        using var home = Blank(hack);
        Assert.True(home.ImportSlot(0, 0, walked.Data, format));
        Assert.Equal(walked.Data, home.ExportSlot(0, 0).Data);
        Assert.Equal(100, ParkDaycareService.GrowBytes(record, format, uint.MaxValue)!.Value.Growth.LevelAfter);
    }

    [Fact]
    public void AnEggOfAHackDoesNotGrow()
    {
        var record = Record(Red, (int)Species.Snorunt, moves: [Move.Leer]);
        new RadicalRedMon(record, 0, false).IsEgg = true;
        Assert.Equal(0u, ParkDaycareService.Preview(record, Red.Format, 5000).ExpGained);
        Assert.Null(WalkerService.ComeHome(record, Red.Format, new WalkerHomecoming(500, 500, 5, [], []), out _));
    }

    /// <summary>What version 3.2.0 left in the Bank: a hack's Pokémon converted to a PK3 by the
    /// daycare or a walk, still labelled as the hack's record.</summary>
    [Fact]
    public void AnEntryTheDaycareConvertedIsReadAgainAndRelabelled()
    {
        var pk3 = CfruEntity.ToPk3(Record(Unbound, (int)Species.Snorunt, moves: [Move.IceBeam]), Unbound.Format)!;
        pk3.CurrentLevel = 61;
        pk3.ResetPartyStats();
        pk3.RefreshChecksum();
        var damaged = new byte[pk3.SIZE_PARTY];
        pk3.WriteDecryptedDataParty(damaged);
        var label = new BankEntryInfo((int)Species.Snorunt, 0, false, "Traveler", 60, 3, "Unbound", Unbound.Format, 0, default(SpriteTraits));

        // Read for what it is, before any migration: the Bank lists it and every game takes it, Unbound first.
        Assert.Equal("PK3", new SaveEngine().TryDescribeEntity(damaged, "Unbound", Unbound.Format)?.Format);
        foreach (var hack in new[] { Unbound, Red, Gold })
        {
            using var session = Blank(hack);
            Assert.True(session.ImportSlot(0, 0, damaged, Unbound.Format));
            Assert.Null(TransferCompatibility.ExplainRefusal(damaged, "Traveler", hack.SnapshotTag, 3, hack.Name, Unbound.Format));
        }

        var directory = Directory.CreateTempSubdirectory("pkforge-bank").FullName;
        try
        {
            var bank = new FileBankService(directory);
            var healthy = Record(Unbound, (int)Species.Lucario, moves: [Move.AuraSphere]);
            var kept = bank.Add(healthy, CfruEntity.Describe(healthy, Unbound.Format, "Unbound")!);
            var broken = bank.Add(damaged, label);
            Assert.Equal(1, EntityBytes.MigrateBank(bank));
            var entries = bank.GetAll().ToDictionary(e => e.Id);
            Assert.Equal(("PK3", 61), (entries[broken.Id].Info.Format, entries[broken.Id].Info.Level));
            Assert.Equal(damaged, bank.GetData(broken.Id));
            Assert.Equal(Unbound.Format, entries[kept.Id].Info.Format);
            Assert.Equal(0, EntityBytes.MigrateBank(bank));
        }
        finally { Directory.Delete(directory, true); }
    }
}
