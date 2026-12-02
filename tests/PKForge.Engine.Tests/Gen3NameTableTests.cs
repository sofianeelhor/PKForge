using PKForge.Engine.Roms;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// A Gen 3 ROM's own type, ability, move and item names (<see cref="Gen3NameTable"/>). Synthetic
/// ROMs run on CI; PKFORGE_ROM_DIR checks the real ROMs they were proven on.
/// </summary>
public sealed class Gen3NameTableTests
{
    [Fact]
    public void ReadsABareTableAndAHacksOwnAdditions()
    {
        var rom = new byte[0x4000];
        Write(rom, 0x200, 7, ["NORMAL", "FIGHT", "FLYING", "POISON", "GROUND", "ROCK", "BUG", "GHOST", "STEEL", "???",
            "FIRE", "WATER", "GRASS", "ELECTR", "PSYCHC", "ICE", "DRAGON", "DARK", "SOUND", "FAIRY"]);

        var types = Gen3NameTable.Find(rom, Gen3NameKind.Types);

        Assert.NotNull(types);
        Assert.Equal("GRASS", types.NameOf(12));
        Assert.Equal("FAIRY", types.NameOf(19));                 // a hack's own type
    }

    [Fact]
    public void NumbersTypesFromNoneWhenTheGameDoes()
    {
        // Newer pokeemerald-expansion: "None" first, inside 40-byte records; Grass is then 13.
        var rom = new byte[0x4000];
        Write(rom, 0x400, 40, ["None", "Normal", "Fighting", "Flying", "Poison", "Ground", "Rock", "Bug", "Ghost", "Steel",
            "Mystery", "Fire", "Water", "Grass"]);

        var types = Gen3NameTable.Find(rom, Gen3NameKind.Types);

        Assert.NotNull(types);
        Assert.Equal("None", types.NameOf(0));
        Assert.Equal("Grass", types.NameOf(13));
    }

    [Fact]
    public void ReadsAbilitiesFromTheirFirstEntries()
    {
        var rom = new byte[0x4000];
        Write(rom, 0x100, 13, ["-------", "STENCH", "DRIZZLE", "SPEED BOOST", "BATTLE ARMOR", "WHITE FLAMES"]);

        var abilities = Gen3NameTable.Find(rom, Gen3NameKind.Abilities);

        Assert.NotNull(abilities);
        Assert.Equal("STENCH", abilities.NameOf(1));
        Assert.Equal("WHITE FLAMES", abilities.NameOf(5));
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
            var types = Gen3NameTable.Find(rom, Gen3NameKind.Types);
            var abilities = Gen3NameTable.Find(rom, Gen3NameKind.Abilities);
            Assert.True(types is not null && abilities is not null, $"{file}: types or abilities not found");

            if (file.Contains("Emerald (U)", StringComparison.Ordinal) || file.Contains("FireRed Version", StringComparison.Ordinal))
            {
                Assert.Equal("GRASS", types.NameOf(12));
                Assert.Equal("OVERGROW", abilities.NameOf(65));
                Assert.Equal("POUND", Gen3NameTable.Find(rom, Gen3NameKind.Moves)!.NameOf(1));
                Assert.Equal("MASTER BALL", Gen3NameTable.Find(rom, Gen3NameKind.Items)!.NameOf(1));
            }
            else if (file.Contains("Clover", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal("Fairy", types.NameOf(23));         // Clover's own type (Pikotton is Electric/Fairy)
                Assert.Equal("Insomnia", abilities.NameOf(15));  // Semdrop's first ability
            }
            else if (file.Contains("Seaglass", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal("None", types.NameOf(0));
                Assert.Equal("Grass", types.NameOf(13));         // the numbering its species data uses
            }
        }
    }

    private static void Write(byte[] rom, int offset, int stride, string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            var at = offset + i * stride;
            for (var c = 0; c < names[i].Length; c++)
                rom[at + c] = StringConverter3.SetG3Char(names[i][c], (int)LanguageID.English);
            rom[at + names[i].Length] = 0xFF;
        }
    }
}
