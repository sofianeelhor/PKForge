using PKForge.Engine.Roms;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Finding a Gen 3 ROM's species data (<see cref="Gen3SpeciesDataTable"/>). The synthetic ROM runs
/// on CI. With PKFORGE_ROM_DIR set, an unmodified Emerald or FireRed ROM is checked against PKHeX's
/// own data for every one of the 386 species, and the hacks are spot-checked.
/// </summary>
public sealed class Gen3SpeciesDataTableTests
{
    [Fact]
    public void FindsTheTableByItsShape()
    {
        var rom = new byte[0x40000];
        const int table = 0x1000;
        for (var s = 1; s <= 320; s++)
        {
            var e = rom.AsSpan(table + s * 28, 28);
            for (var i = 0; i < 6; i++) e[i] = (byte)(10 + (s + i) % 200);
            e[6] = (byte)(s % 18);
            e[7] = (byte)((s + 3) % 18);
            e[16] = 127;
            e[19] = (byte)(s % 6);
            e[20] = 1;
            e[22] = (byte)(s % 77);
        }
        rom.AsSpan(table + 300 * 28, 28).Clear(); // an unused id

        var found = Gen3SpeciesDataTable.Find(rom);

        Assert.NotNull(found);
        Assert.Equal(table, found.Offset);
        var data = found.DataOf(7)!;
        Assert.Equal([17, 18, 19, 20, 21, 22], data.BaseStats);
        Assert.Equal((7, 10, 1), (data.Type1, data.Type2, data.GrowthRate));
        Assert.Null(found.DataOf(300));
        Assert.Null(found.DataOf(5000));
    }

    [Fact]
    public void NoTableMeansNull() => Assert.Null(Gen3SpeciesDataTable.Find(new byte[0x20000]));

    [Fact]
    public void FindsAnExpansionTableWithThreeAbilities()
    {
        // Older pokeemerald-expansion: 36 bytes, 16-bit base EXP, three 16-bit abilities.
        var rom = new byte[0x40000];
        const int table = 0x2000;
        for (var s = 1; s <= 320; s++)
        {
            var e = rom.AsSpan(table + s * 36, 36);
            for (var i = 0; i < 6; i++) e[i] = (byte)(20 + (s + i) % 200);
            e[6] = 12;
            e[7] = 3;
            e[21] = 3;                                   // growth rate
            e[22] = 1; e[23] = 7;                        // egg groups
            e[24] = 65;                                  // ability 1
            e[28] = 34;                                  // hidden ability
        }

        var found = Gen3SpeciesDataTable.Find(rom);

        Assert.NotNull(found);
        Assert.Equal((table, 36), (found.Offset, found.Stride));
        Assert.Equal((65, 0, 34), (found.DataOf(1)!.Ability1, found.DataOf(1)!.Ability2, found.DataOf(1)!.HiddenAbility));
    }

    [Fact]
    public void RealRomsWhenProvided()
    {
        if (Environment.GetEnvironmentVariable("PKFORGE_ROM_DIR") is not { Length: > 0 } dir || !Directory.Exists(dir))
            return;
        foreach (var path in Directory.EnumerateFiles(dir, "*.gba"))
        {
            var file = Path.GetFileName(path);
            var rom = File.ReadAllBytes(path);
            var table = Gen3SpeciesDataTable.Find(rom, Gen3SpeciesNameTable.Find(rom));
            Assert.True(table is not null, $"no species data in {file}");

            // The hacks it was proven on: each layout, and a species whose data a hack replaced.
            if (file.Contains("Clover", StringComparison.OrdinalIgnoreCase))
            {
                var semdrop = table.DataOf(37)!;                    // Vulpix's id: Fire in vanilla
                Assert.Equal((0, 0), (semdrop.Type1, semdrop.Type2)); // Normal in Clover
                Assert.Equal([80, 35, 65, 40, 50, 75], semdrop.BaseStats);
            }
            else if (file.Contains("Mariomon", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal(36, table.Stride);                      // older expansion's 36-byte table
                Assert.Equal(34, table.DataOf(1)!.HiddenAbility);    // Bulbasaur's Chlorophyll
                Assert.NotNull(table.DataOf(915));                   // GOOMBA
            }
            else if (file.Contains("Seaglass", StringComparison.OrdinalIgnoreCase))
            {
                var bulbasaur = table.DataOf(1)!;                    // the block 44 bytes before the name
                Assert.Equal([45, 49, 49, 45, 65, 65], bulbasaur.BaseStats);
                Assert.Equal((13, 4), (bulbasaur.Type1, bulbasaur.Type2)); // Grass/Poison with "None" at type 0
            }

            // The unmodified games: every species must match PKHeX's data exactly.
            var reference = file.Contains("Emerald (U)", StringComparison.Ordinal) ? PersonalTable.E
                : file.Contains("FireRed Version", StringComparison.Ordinal) ? PersonalTable.FR : null;
            if (reference is not null)
            {
                for (ushort national = 1; national <= 386; national++)
                {
                    var expected = reference[national];
                    var data = table.DataOf(SpeciesConverter.GetInternal3(national));
                    Assert.True(data is not null, $"{file}: no data for national {national}");
                    // Two known differences, the game being right in its own terms: Deoxys is stored
                    // in the form that game uses, and the games number Air Lock 77 (they count the
                    // unused Cacophony at 76, PKHeX does not).
                    if (national == 386)
                        continue;
                    if (national == 384)
                    {
                        Assert.Equal(77, data.Ability1);
                        continue;
                    }
                    Assert.Equal([expected.HP, expected.ATK, expected.DEF, expected.SPE, expected.SPA, expected.SPD], data.BaseStats);
                    // The game numbers types with "???" at 9; PKHeX's numbering leaves it out.
                    static byte PkhexType(int game) => (byte)(game > 9 ? game - 1 : game);
                    Assert.Equal((expected.Type1, expected.Type2), (PkhexType(data.Type1), PkhexType(data.Type2)));
                    Assert.Equal((expected.Gender, expected.EXPGrowth, expected.CatchRate), ((byte)data.GenderRatio, (byte)data.GrowthRate, (byte)data.CatchRate));
                    Assert.Equal((expected.EggGroup1, expected.EggGroup2), (data.EggGroup1, data.EggGroup2));
                    // A species with one ability: the game stores 0 as the second, PKHeX repeats the first.
                    Assert.Equal((expected.Ability1, expected.Ability2), (data.Ability1, data.Ability2 == 0 ? data.Ability1 : data.Ability2));
                }
            }
        }
    }
}
