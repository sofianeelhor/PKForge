using PKForge.Engine.Roms;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// A Gen 3 Pokémon's summary through its ROM's data (<see cref="Gen3RomSummary"/>). Checked against
/// PKHeX's own maths for a vanilla Pokémon, and, with PKFORGE_ROM_DIR, against the level and stats
/// the game itself stored for Pokémon Clover's party.
/// </summary>
public sealed class Gen3RomSummaryTests
{
    [Fact]
    public void LevelStatsAndGenderMatchPkhexForAVanillaPokemon()
    {
        var pk = new PK3 { Species = (ushort)Species.Bulbasaur, PID = 0x1234_5678, ID32 = 0x0BAD_F00D, Language = 2,
            Nickname = "BULBASAUR", OriginalTrainerName = "TEST", EXP = 21_000 };
        pk.IVs = [31, 20, 10, 5, 25, 15];
        pk.EV_ATK = 100; pk.EV_SPE = 252; pk.EV_HP = 40;
        pk.RefreshChecksum();
        var bytes = new byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(bytes);
        var record = Gen3RomRecord.Read(bytes, "PK3")!;
        var pack = VanillaPack();

        var summary = Gen3RomSummary.Apply(record, pack, baseSummary: null, nationalSpecies: 1)!;

        var personal = PersonalTable.E[(int)Species.Bulbasaur];
        Assert.Equal(pk.CurrentLevel, summary.Level);
        Span<ushort> stats = stackalloc ushort[6];
        pk.LoadStats(personal, stats); // HP, Atk, Def, Spe, SpA, SpD
        Assert.Equal([stats[0], stats[1], stats[2], stats[4], stats[5], stats[3]], summary.Stats.Select(s => (ushort)s));
        Assert.Equal(pk.Gender, summary.Gender);
        Assert.Equal(["Grass", "Poison"], summary.TypeNames);
        Assert.Equal([11, 3], summary.Types);                 // standard ids
        Assert.Equal("OVERGROW", summary.AbilityName);
        Assert.Null(summary.Legal);
    }

    [Fact]
    public void ATypeWithNoStandardIdIsShownByItsName()
    {
        var pack = VanillaPack() with { TypeNames = [.. VanillaPack().TypeNames.Select((n, i) => i == 9 ? "AETHER" : n)] };
        Assert.Null(pack.StandardType(9));
        Assert.Equal("Aether", pack.TypeDisplayName(9));
        Assert.Equal(12, pack.StandardType(13));             // ELECTR → Electric
    }

    [Fact]
    public void CloverPartyMatchesWhatTheGameStored()
    {
        if (Environment.GetEnvironmentVariable("PKFORGE_ROM_DIR") is not { Length: > 0 } dir || !Directory.Exists(dir))
            return;
        var savePath = Directory.EnumerateFiles(dir, "*Clover*.sav").FirstOrDefault();
        var romPath = Directory.EnumerateFiles(dir, "*Clover*.gba").FirstOrDefault();
        if (savePath is null || romPath is null)
            return;
        var pack = Gen3RomPack.Extract(File.ReadAllBytes(romPath));
        using var session = new SaveEngine().OpenSession(File.ReadAllBytes(savePath), "clover.sav");
        var checkedCount = 0;
        for (var slot = 0; slot < 6; slot++)
        {
            if (session.ReadEntity(-1, slot).IsEmpty) continue;
            var export = session.ExportSlot(-1, slot);
            var stored = (PK3)EntityBytes.Parse(export.Data, export.Format)!; // party data: the game's own level and stats
            var summary = Gen3RomSummary.Apply(Gen3RomRecord.Read(export.Data, export.Format)!, pack, null)!;
            Assert.Equal(stored.Stat_Level, summary.Level);
            // The game recomputes stored stats only at certain moments (a level up): EVs earned
            // since then are in the record but not yet in the stored stat, so the true stat may be
            // a point or two higher, never lower (Clover's Batterex: Attack 166 computed, 165 stored).
            int[] gameStats = [stored.Stat_HPMax, stored.Stat_ATK, stored.Stat_DEF, stored.Stat_SPA, stored.Stat_SPD, stored.Stat_SPE];
            for (var i = 0; i < 6; i++)
                Assert.InRange(summary.Stats[i] - gameStats[i], 0, 2);
            // Its category and description come from Clover's own Pokédex.
            Assert.False(string.IsNullOrWhiteSpace(summary.Category));
            Assert.False(string.IsNullOrWhiteSpace(summary.DexText));
            checkedCount++;
        }
        Assert.True(checkedCount > 0);
    }

    [Fact]
    public void APackSurvivesBeingKeptAsJson()
    {
        // The app keeps packs as JSON by SHA-1; a Bank summary reads them back much later.
        var pack = VanillaPack();
        var json = System.Text.Json.JsonSerializer.Serialize(pack);
        var back = System.Text.Json.JsonSerializer.Deserialize<Gen3RomPack>(json)!;

        Assert.Equal(pack.Sha1, back.Sha1);
        Assert.Equal(pack.SpeciesData(1)!.BaseStats, back.SpeciesData(1)!.BaseStats);
        Assert.Equal(pack.SpeciesData(1)! with { BaseStats = [] }, back.SpeciesData(1)! with { BaseStats = [] });
        Assert.Null(back.SpeciesData(0));
        Assert.Equal("OVERGROW", back.AbilityName(65));
        Assert.Equal(12, back.StandardType(13));

        if (Environment.GetEnvironmentVariable("PKFORGE_ROM_DIR") is { Length: > 0 } dir
            && Directory.EnumerateFiles(dir, "*Clover*.gba").FirstOrDefault() is { } clover)
        {
            var real = Gen3RomPack.Extract(File.ReadAllBytes(clover));
            var kept = System.Text.Json.JsonSerializer.Deserialize<Gen3RomPack>(System.Text.Json.JsonSerializer.Serialize(real))!;
            Assert.Equal(real.SpeciesData(37)!.BaseStats, kept.SpeciesData(37)!.BaseStats); // Semdrop
            Assert.Equal("Fairy", kept.TypeName(23));
        }
    }

    /// <summary>A pack holding vanilla Emerald's data for Bulbasaur, from PKHeX's tables.</summary>
    private static Gen3RomPack VanillaPack()
    {
        var p = PersonalTable.E[(int)Species.Bulbasaur];
        var bulbasaur = new Gen3SpeciesData([p.HP, p.ATK, p.DEF, p.SPE, p.SPA, p.SPD], 12, 3, p.CatchRate, p.BaseEXP, p.Gender,
            p.HatchCycles, p.BaseFriendship, p.EXPGrowth, p.EggGroup1, p.EggGroup2, p.Ability1, 0);
        string?[] types = ["NORMAL", "FIGHT", "FLYING", "POISON", "GROUND", "ROCK", "BUG", "GHOST", "STEEL", "???",
            "FIRE", "WATER", "GRASS", "ELECTR", "PSYCHC", "ICE", "DRAGON", "DARK"];
        var abilities = new string?[78];
        abilities[65] = "OVERGROW";
        return new Gen3RomPack(1, "SHA", null, [null, "BULBASAUR"], [null, bulbasaur], types, abilities, [], []);
    }
}
