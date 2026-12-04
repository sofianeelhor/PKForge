using PKForge.Domain;
using PKForge.Engine.RadicalRed;
using PKHeX.Core;
using Xunit;
using Xunit.Abstractions;

namespace PKForge.Engine.Tests;

/// <summary>
/// ROM hack Pokémon going to official games. They all went through a PK3, so a Radical Red Heatran
/// was refused in Platinum because Generation 3 has no Heatran.
/// </summary>
public sealed class CfruTravelerTests(ITestOutputHelper output)
{
    private static readonly CfruHack Red = CfruHack.RadicalRed;

    private static byte[] Record(CfruHack hack, int species, int level = 36, string? nickname = null, uint pid = 0x1234_5678,
        bool hidden = false, int item = 0, int ball = (int)Ball.Quick, uint otid = 0xD431_3039, params Move[] moves)
    {
        Assert.True(RadicalRedMon.TryStoreBall(ball, out var storedBall));
        var mon = new RadicalRedMon(new byte[RadicalRedFormat.PcMonSize], 0, false)
        {
            Species = species, Pid = pid, Otid = otid, Nickname = nickname ?? hack.SpeciesName(species), Language = 2, SanityFlags = 2,
            HeldItem = hack.ItemFromNational(item), Experience = hack.ExperienceAtLevel(species, level), Friendship = 123,
            Ball = storedBall, MetInfo = 0x8000 | 12, HiddenAbility = hidden, PpBonuses = 0b11,
            IVs = [31, 30, 29, 28, 27, 26], EVs = [4, 8, 12, 252, 16, 20],
        };
        mon.Moves = [.. Enumerable.Range(0, 4).Select(i => i < moves.Length ? hack.MoveFromNational((int)moves[i]) : 0)];
        return mon.Buffer;
    }

    /// <summary>Luminescent Platinum has no version of its own: this stands for its save.</summary>
    private const GameVersion Luminescent = GameVersion.Any;

    private static SaveEngineSession Game(GameVersion version) => new(version == Luminescent
        ? new SAV8BSLuminescent { Version = GameVersion.BD, OT = "Sof", Language = (int)LanguageID.English }
        : BlankSaveFile.Get(version, "Sof", LanguageID.English), null);

    /// <summary>Sends it and returns what the game holds.</summary>
    private static PKM Send(byte[] record, string format, GameVersion version, out TransferConversion conversion)
    {
        using var session = Game(version);
        conversion = session.ImportSlotWithReport(0, 0, record, out var refusal, format)!;
        Assert.True(conversion is not null, refusal);
        Assert.Null(TransferCompatibility.ExplainRefusal(record, "It", session.Snapshot.Format, session.Snapshot.Generation, "it", format));
        var pk = session.GetEntity(0, 0);
        Assert.True(pk.ChecksumValid);
        return pk;
    }

    [Fact]
    public void ARadicalRedHeatranGoesToPlatinum()
    {
        var record = Record(Red, Red.SpeciesFromNational((int)Species.Heatran), hidden: true, item: 234, // Leftovers
            moves: [Move.MagmaStorm, Move.EarthPower, Move.FlashCannon, Move.HeatCrash]);
        var pk = Assert.IsType<PK4>(Send(record, Red.Format, GameVersion.Pt, out var conversion));

        Assert.Equal((ushort)Species.Heatran, pk.Species);
        Assert.Equal(36, pk.CurrentLevel);
        Assert.Equal((int)Ball.Quick, pk.Ball);
        Assert.Equal(234, pk.HeldItem);
        Assert.Equal((int)Ability.FlashFire, pk.Ability); // Flame Body is its hidden ability, which Generation 4 does not have
        Assert.Equal((Nature)(0x1234_5678 % 25), pk.Nature);
        Assert.Equal<int[]>([31, 30, 29, 28, 27, 26], [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE]);
        Assert.Equal<int[]>([4, 8, 12, 252, 16, 20], [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE]);
        Assert.Equal<Move[]>([Move.MagmaStorm, Move.EarthPower, Move.FlashCannon], [(Move)pk.Move1, (Move)pk.Move2, (Move)pk.Move3]);
        Assert.Equal(3, pk.Move1_PPUps);
        Assert.NotEqual(0, pk.Move4); // Heat Crash is Generation 5's: a move it learns in Platinum takes its place
        Assert.True(pk.Move4 <= pk.MaxMoveID);
        Assert.Contains(conversion.Warnings, w => w.Contains("Heat Crash"));
        Assert.Contains(conversion.Warnings, w => w.Contains("from Radical Red"));
        Assert.Equal(GameVersion.Pt, pk.Version);
        Assert.False(pk.IsNicknamed);
        Assert.Equal("HEATRAN", pk.Nickname);
        Assert.Equal(0xD431_3039, pk.ID32);
    }

    [Theory]
    [InlineData(GameVersion.D), InlineData(GameVersion.HG), InlineData(GameVersion.B), InlineData(GameVersion.W2), InlineData(GameVersion.X)]
    [InlineData(GameVersion.OR), InlineData(GameVersion.US), InlineData(GameVersion.SW), InlineData(GameVersion.BD), InlineData(GameVersion.SL)]
    public void ItGoesToEveryLaterGameThatHasIt(GameVersion version)
    {
        var record = Record(Red, Red.SpeciesFromNational((int)Species.Heatran), nickname: "Volcan", moves: [Move.EarthPower, Move.FlashCannon]);
        var pk = Send(record, Red.Format, version, out _);
        Assert.Equal((ushort)Species.Heatran, pk.Species);
        Assert.Equal("Volcan", pk.Nickname);
        Assert.Equal((int)Ball.Quick, pk.Ball);
        Assert.True(version == GameVersion.D ? pk.Version is GameVersion.D or GameVersion.P : pk.Version == version, $"{pk.Version}"); // a Diamond or Pearl file does not say which
        Assert.Equal((ushort)Move.EarthPower, pk.Move1);
    }

    [Fact]
    public void AShinyStaysShinyAndAGameWithoutTheSpeciesSaysSo()
    {
        // xor 12: Shiny in the hack, whose odds are doubled, and not by Platinum's own rule.
        const uint pid = 0x1234_5679;
        var otid = (pid >> 16 ^ pid & 0xFFFF ^ 12) & 0xFFFF;
        var pk = Send(Record(Red, Red.SpeciesFromNational((int)Species.Heatran), pid: pid, otid: otid), Red.Format, GameVersion.Pt, out _);
        Assert.True(pk.IsShiny);
        Assert.NotEqual(0, pk.Move1);

        using var platinum = Game(GameVersion.Pt);
        var sylveon = Record(Red, Red.SpeciesFromNational((int)Species.Sylveon));
        Assert.Null(platinum.ImportSlotWithReport(0, 0, sylveon, out var refusal, Red.Format));
        Assert.Contains("Sylveon (No. 700) does not exist in Generation 4", refusal);
        var told = TransferCompatibility.ExplainRefusal(sylveon, "Sylveon", "Gen4", 4, "Pokémon Platinum", Red.Format);
        Assert.StartsWith("Sylveon cannot go to Pokémon Platinum. Sylveon (No. 700)", told);

        // Scarlet stores every species number but has no data for a Butterfree.
        using var scarlet = Game(GameVersion.SL);
        Assert.Null(scarlet.ImportSlotWithReport(0, 0, Record(Red, Red.SpeciesFromNational((int)Species.Butterfree)), out _, Red.Format));
    }

    [Fact]
    public void AGeneration3PokemonKeepsWhatGeneration3LacksWhenTheGameHasIt()
    {
        var kirlia = Record(Red, Red.SpeciesFromNational((int)Species.Kirlia), moves: [Move.Psychic]);
        Assert.Equal((int)Ball.Quick, Send(kirlia, Red.Format, GameVersion.Pt, out _).Ball);
        // Nothing Generation 3 lacks: the official route, through Pal Park's format.
        var plain = Record(Red, Red.SpeciesFromNational((int)Species.Kirlia), ball: (int)Ball.Great, moves: [Move.Psychic]);
        var pk = Send(plain, Red.Format, GameVersion.Pt, out var conversion);
        Assert.False(conversion.Backwards);
        Assert.Equal(252, pk.EV_SPA); // its Sp. Atk and Sp. Def EVs used to be swapped
        Assert.Equal(16, pk.EV_SPD);
        Assert.False(pk.IsNicknamed);

        // A later move no longer keeps a Generation 3 species out of Generation 3.
        var blaziken = Record(Red, Red.SpeciesFromNational((int)Species.Blaziken), level: 60, moves: [Move.CloseCombat, Move.BlazeKick]);
        var pk3 = Send(blaziken, Red.Format, GameVersion.E, out var down);
        Assert.Equal((ushort)Species.Blaziken, pk3.Species);
        Assert.Equal((ushort)Move.BlazeKick, pk3.Move1);
        Assert.Contains(down.Warnings, w => w.Contains("Close Combat"));
    }

    [Fact]
    public void FormsFollowWhenTheGameHasThemAndAreNamedWhenTheyCannotLeave()
    {
        var alolan = Record(Red, CfruForms.Find(Red, (int)Species.Raichu, 1), moves: [Move.Thunderbolt]);
        Assert.Equal(1, Send(alolan, Red.Format, GameVersion.US, out _).Form);

        var sevii = Enumerable.Range(1, Red.MaxSpecies).First(i => Red.SpeciesName(i) == "Milotic-Sevii");
        var target = BlankSaveFile.Get(GameVersion.Pt, "Sof", LanguageID.English);
        var reading = CfruTraveler.For(Record(Red, sevii, moves: [Move.Surf]), Red.Format, target, out var refusal);
        Assert.Null(refusal);
        Assert.Equal(0, reading!.Entity.Form);
        Assert.Contains(reading.Notes, n => n.Contains("Milotic-Sevii") && n.Contains("regular Milotic"));

        Assert.Null(CfruTraveler.For(Record(Red, 1375), Red.Format, target, out refusal)); // Chillet, from another series
        Assert.Equal("Chillet exists only in Radical Red.", refusal);
    }

    [Fact]
    public void ThePreviewTellsWhatChangesAndWritesNothingElse()
    {
        using var scratch = Game(GameVersion.Pt);
        var record = Record(Red, Red.SpeciesFromNational((int)Species.Heatran), moves: [Move.EarthPower, Move.HeatCrash]);
        var preview = new TransferPreviewService().Preview(scratch, 0, 0, record, Red.Format)!;
        foreach (var line in preview.Warnings.Concat(preview.Changes)) output.WriteLine(line);
        Assert.Contains(preview.Warnings, w => w.Contains("Heat Crash"));
        Assert.DoesNotContain(preview.Warnings, w => w.Contains("Tera") || w.Contains("Gen 9") || w.Contains("Origin game"));
        Assert.DoesNotContain(preview.Changes, c => c.Contains("Origin game") || c.Contains("Nature"));
    }

    /// <summary>The Champion's whole Radical Red team and boxes into the real Generation 4 and 5
    /// saves: what lands reads back from the written file, and nothing else in the boxes moves.</summary>
    [Theory]
    [InlineData("thor/nds/Pokemon - Platinum Version (Europe).sav")]
    [InlineData("thor/nds/Pokemon - HeartGold Version (axekin.com).sav")]
    public void WhatLandsInARealSaveReadsBackFromItsFile(string file)
    {
        if (CfruPk3ConversionTests.TestData("thor/retroarch/mGBA/Radical-red-champ.sav") is not { } red || CfruPk3ConversionTests.TestData(file) is not { } bytes) return;
        var engine = new SaveEngine();
        using var hack = engine.OpenSession(red, "Radical Red");
        using var game = Assert.IsType<SaveEngineSession>(engine.OpenSession(bytes));
        var kept = game.Snapshot.Slots.Where(s => s.Species is > 0).ToDictionary(s => (s.Box, s.Slot), s => game.ExportSlot(s.Box, s.Slot).Data);
        var rooms = new Queue<SlotSummary>(game.Snapshot.Slots.Where(s => s.Box >= 0 && s.Species is null));
        var landed = new Dictionary<(int, int), byte[]>();
        foreach (var slot in hack.Snapshot.Slots.Where(s => s.Species is > 386 and <= 493))
        {
            if (rooms.Count == 0) break;
            var room = rooms.Dequeue();
            var export = hack.ExportSlot(slot.Box, slot.Slot);
            Assert.True(game.ImportSlotWithReport(room.Box, room.Slot, export.Data, out var why, export.Format) is not null, why);
            landed[(room.Box, room.Slot)] = game.GetEntity(room.Box, room.Slot).Data.ToArray();
        }
        output.WriteLine($"{landed.Count} Generation 4 Pokémon landed");
        Assert.NotEmpty(landed);
        using var reopened = Assert.IsType<SaveEngineSession>(engine.OpenSession(game.Serialize().ToArray()));
        Assert.All(landed, l => Assert.Equal(l.Value, reopened.GetEntity(l.Key.Item1, l.Key.Item2).Data.ToArray()));
        Assert.All(kept, k => Assert.Equal(k.Value, reopened.ExportSlot(k.Key.Box, k.Key.Slot).Data));
    }

    /// <summary>Every Pokémon of the real hack saves, into every generation: it lands with its
    /// species, level and Shininess in a save that reads back, or the game has no such species.</summary>
    [Theory]
    [MemberData(nameof(CfruPk3ConversionTests.HackSaves), MemberType = typeof(CfruPk3ConversionTests))]
    public void EveryPokemonOfTheRealSavesGoesWhereItsSpeciesExists(string file)
    {
        if (CfruPk3ConversionTests.TestData(file) is not { } bytes) return;
        using var hack = new SaveEngine().OpenSession(bytes, file);
        var exports = hack.Snapshot.Slots.Where(s => s.Species is > 0).Select(s => hack.ExportSlot(s.Box, s.Slot)).ToList();
        Assert.NotEmpty(exports);
        foreach (var version in new[] { GameVersion.E, GameVersion.Pt, GameVersion.HG, GameVersion.B2, GameVersion.AS, GameVersion.UM, GameVersion.SH, GameVersion.BD, GameVersion.PLA, GameVersion.VL, Luminescent })
        {
            using var session = Game(version);
            int landed = 0, refused = 0;
            foreach (var export in exports)
            {
                var info = CfruEntity.Describe(export.Data, export.Format!, "")!;
                if (session.ImportSlotWithReport(0, 0, export.Data, out var why, export.Format) is null)
                {
                    var personal = session.SaveFile.Personal;
                    Assert.True(info.Species > session.SaveFile.MaxSpeciesID || !personal.IsPresentInGame((ushort)info.Species, 0), $"{version} {info.Species}: {why}");
                    refused++;
                    continue;
                }
                var pk = session.GetEntity(0, 0);
                Assert.Equal(info.Species, pk.Species);
                Assert.Equal(info.Level, pk.CurrentLevel);
                Assert.True(!info.Shiny || pk.IsShiny, $"{version} {info.Species} lost its colours");
                Assert.True(pk.Move1 != 0 || new RadicalRedMon(export.Data, 0, false).Moves.All(m => m == 0)); // one old record has no move
                Assert.True(pk.Move1 <= pk.MaxMoveID && pk.Move2 <= pk.MaxMoveID && pk.Move3 <= pk.MaxMoveID && pk.Move4 <= pk.MaxMoveID);
                Assert.True(pk.HeldItem <= pk.MaxItemID && pk.Ball <= pk.MaxBallID && pk.Ability <= pk.MaxAbilityID);
                Assert.True(session.SaveFile.Personal.IsPresentInGame(pk.Species, pk.Form));
                landed++;
            }
            output.WriteLine($"{version}: {landed} land, {refused} have no such species there");
        }
    }
}
