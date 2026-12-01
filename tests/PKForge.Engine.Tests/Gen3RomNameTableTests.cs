using PKForge.Engine.Roms;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Finding a Gen 3 ROM's species-name table by content (<see cref="Gen3SpeciesNameTable"/>).
/// The synthetic ROMs run on CI. <see cref="RealRomsWhenProvided"/> reads real ROMs only from the
/// folder named by PKFORGE_ROM_DIR (never part of the repository) and is a no-op without it.
/// </summary>
public sealed class Gen3RomNameTableTests
{
    private static readonly string[] Vanilla =
    [
        "??????????", "BULBASAUR", "IVYSAUR", "VENUSAUR", "CHARMANDER", "CHARMELEON", "CHARIZARD",
        "SQUIRTLE", "WARTORTLE", "BLASTOISE", "CATERPIE", "METAPOD", "BUTTERFREE",
    ];

    [Fact]
    public void FindsABareElevenByteTable()
    {
        var rom = new byte[0x8000];
        Write(rom, 0x1230, 11, [.. Vanilla, "", "REDMON"]);

        var table = Gen3SpeciesNameTable.Find(rom);

        Assert.NotNull(table);
        Assert.Equal(0x1230, table.Offset);
        Assert.Equal(11, table.Stride);
        Assert.Equal("BULBASAUR", table.NameOf(1));
        Assert.Null(table.NameOf(13));          // a blank entry: unnamed, not an error
        Assert.Equal("REDMON", table.NameOf(14)); // the hack's own species, read as the game names it
        Assert.Null(table.NameOf(5000));
    }

    [Fact]
    public void FindsNamesInsideLargerSpeciesRecords()
    {
        // pokeemerald-expansion: the name opens a per-species record of other data.
        var rom = new byte[0x8000];
        string[] names = ["??????????", "Bulbasaur", "Ivysaur", "Venusaur", "Redmon"];
        Write(rom, 0x400, 208, names, filler: 0x37);

        var table = Gen3SpeciesNameTable.Find(rom);

        Assert.NotNull(table);
        Assert.Equal((0x400, 208), (table.Offset, table.Stride));
        Assert.Equal("Redmon", table.NameOf(4));
    }

    [Fact]
    public void AnchorsOnOtherSpeciesWhenTheFirstWereRenamed()
    {
        var rom = new byte[0x8000];
        var renamed = Vanilla.ToArray();
        renamed[1] = "REDMON";
        renamed[2] = "BLUEMON";
        Write(rom, 0x2000, 11, renamed);

        var table = Gen3SpeciesNameTable.Find(rom);

        Assert.NotNull(table);
        Assert.Equal(0x2000, table.Offset);
        Assert.Equal("REDMON", table.NameOf(1));
    }

    [Fact]
    public void PrefersTheLongerTableAndStopsAtOtherData()
    {
        var rom = new byte[0x8000];
        Write(rom, 0x100, 11, Vanilla);                               // a vanilla table left behind
        Write(rom, 0x3000, 11, [.. Vanilla, "REDMON", "BLUEMON"]);    // the hack's longer one
        rom[0x3000 + 15 * 11] = 0x01;                                 // then data that is not a name
        rom[0x3000 + 15 * 11 + 1] = 0x99;

        var table = Gen3SpeciesNameTable.Find(rom);

        Assert.NotNull(table);
        Assert.Equal(0x3000, table.Offset);
        Assert.Equal(15, table.Count);
    }

    [Fact]
    public void FindsATableWhoseEverySpeciesWasRenamed()
    {
        // No vanilla name to anchor on (Pokémon Clover): species 0's "??????????" starts the table.
        var rom = new byte[0x8000];
        Write(rom, 0x2400, 11, ["??????????", "Grasshole", "Analgae", "Rectreem", "Arabomb", "", "Pikotton"]);

        var table = Gen3SpeciesNameTable.Find(rom);

        Assert.NotNull(table);
        Assert.Equal((0x2400, 11), (table.Offset, table.Stride));
        Assert.Equal("Grasshole", table.NameOf(1));
        Assert.Equal("Pikotton", table.NameOf(6));
    }

    [Fact]
    public void NoTableMeansNull()
    {
        var rom = new byte[0x8000];
        Write(rom, 0x100, 11, ["??????????", "BULBASAUR"]); // one name is no run
        Assert.Null(Gen3SpeciesNameTable.Find(rom));
    }

    [Fact]
    public void RealRomsWhenProvided()
    {
        if (Environment.GetEnvironmentVariable("PKFORGE_ROM_DIR") is not { Length: > 0 } dir || !Directory.Exists(dir))
            return;
        foreach (var path in Directory.EnumerateFiles(dir, "*.gba"))
        {
            var table = Gen3SpeciesNameTable.Find(File.ReadAllBytes(path));
            var file = Path.GetFileName(path);
            Assert.True(table is not null, $"no name table in {file}");
            // Spot checks on the hacks this was proven on, when they are the ones provided.
            if (file.Contains("Clover", StringComparison.OrdinalIgnoreCase))
            {
                // Every species renamed: found from the "??????????" entry of species 0.
                Assert.Equal("Grasshole", table.NameOf(1));
                Assert.Equal("Somboludo", table.NameOf(90));
                continue;
            }
            Assert.Equal("BULBASAUR", table.NameOf(1)?.ToUpperInvariant());
            if (file.Contains("Mariomon", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal("PIRANHA P.", table.NameOf(906));
                Assert.Equal("GOOMBA", table.NameOf(915));
            }
            else if (file.Contains("Seaglass", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal("Treecko", table.NameOf(252)); // national order, unlike vanilla's 277
            }
            else if (file.Contains("Emerald", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal("TREECKO", table.NameOf(277));
                Assert.Equal("CHIMECHO", table.NameOf(411));
            }
        }
    }

    private static void Write(byte[] rom, int offset, int stride, string[] names, byte filler = 0)
    {
        for (var i = 0; i < names.Length; i++)
        {
            var at = offset + i * stride;
            if (filler != 0)
                rom.AsSpan(at, stride).Fill(filler);
            if (names[i].Length == 0)
            {
                rom.AsSpan(at, Math.Min(stride, 13)).Clear();
                continue;
            }
            for (var c = 0; c < names[i].Length; c++)
                rom[at + c] = StringConverter3.SetG3Char(names[i][c], (int)LanguageID.English);
            rom[at + names[i].Length] = 0xFF;
            for (var pad = names[i].Length + 1; pad < Math.Min(stride, 13); pad++)
                rom[at + pad] = 0; // the game pads short names
        }
    }
}
