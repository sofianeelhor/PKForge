using System.Buffers.Binary;
using PKForge.Engine.Roms;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Finding a Gen 3 ROM's box icons (<see cref="Gen3IconTable"/>). Synthetic ROMs in both layouts
/// run on CI; <see cref="RealRomsWhenProvided"/> reads the ROMs in PKFORGE_ROM_DIR (never in the
/// repository) and, with PKFORGE_ICON_OUT set, writes the icons it decodes there to look at.
/// </summary>
public sealed class Gen3IconTableTests
{
    private const uint RomBase = 0x0800_0000;

    [Fact]
    public void FindsAVanillaStylePointerTableAndItsPaletteIndices()
    {
        var rom = new byte[0x80000];
        var palettes = WritePalettes(rom, 0x100, count: 3);
        const int species = 300, table = 0x1000, icons = 0x10000;
        for (var s = 0; s < species; s++)
        {
            if (s is >= 260 and < 280) continue; // unused ids: null entries, as Super Mariomon leaves them
            WriteIcon(rom, icons + s * 0x400, (byte)(s % 15 + 1));
            BinaryPrimitives.WriteUInt32LittleEndian(rom.AsSpan(table + s * 4), RomBase + (uint)(icons + s * 0x400));
        }
        var indices = table + species * 4;
        for (var s = 0; s < species; s++)
            rom[indices + s] = (byte)(s < Gen3IconTable.VanillaIndices.Length ? Gen3IconTable.VanillaIndices[s] - '0' : 0);

        var found = Gen3IconTable.Find(rom, names: null);

        Assert.NotNull(found);
        Assert.Contains("0x1000", found.Layout);
        var bulbasaur = found.IconOf(1)!;
        Assert.Equal(palettes[1], bulbasaur.Palette);               // Bulbasaur uses palette 1 in vanilla
        Assert.Equal(2, bulbasaur.Pixels[0]);                       // its own picture (pattern 1 % 15 + 1)
        Assert.Null(found.IconOf(265));                             // an unused id
        Assert.Null(found.IconOf(5000));
    }

    [Fact]
    public void FindsIconsInsideExpansionSpeciesRecords()
    {
        var rom = new byte[0x80000];
        var palettes = WritePalettes(rom, 0x100, count: 6);
        const int records = 0x1000, stride = 64, iconField = 36, paletteField = 41, icons = 0x10000;
        string[] names = ["??????????", "Bulbasaur", "Ivysaur", "Venusaur"];
        for (var s = 0; s < 252; s++)
        {
            var record = records + s * stride;
            var name = s < names.Length ? names[s] : $"MON{s}";
            for (var c = 0; c < name.Length; c++)
                rom[record + c] = StringConverter3.SetG3Char(name[c], (int)LanguageID.English);
            rom[record + name.Length] = 0xFF;
            WriteIcon(rom, icons + s * 0x400, (byte)(s % 15 + 1));
            BinaryPrimitives.WriteUInt32LittleEndian(rom.AsSpan(record + iconField), RomBase + (uint)(icons + s * 0x400));
            // A 3-bit index sharing its byte with the female icon's (set here to prove the masking).
            rom[record + paletteField] = (byte)(Gen3IconTable.ExpansionIndices[s] - '0' | 0x28);
        }
        var nameTable = Gen3SpeciesNameTable.Find(rom);
        Assert.NotNull(nameTable);
        Assert.Equal(stride, nameTable.Stride);

        var found = Gen3IconTable.Find(rom, nameTable);

        Assert.NotNull(found);
        Assert.Contains($"+{iconField}", found.Layout);
        Assert.Contains($"+{paletteField}", found.Layout);
        Assert.Equal(palettes[4], found.IconOf(1)!.Palette); // Bulbasaur uses palette 4 in the expansion scheme
    }

    [Fact]
    public void RecolouredIconsAreFoundFromTheLayoutBeforeThePalettes()
    {
        // No palette-index list matches (every species recoloured, as in Pokémon Clover), but the
        // pokeemerald layout holds: icon table, one index per species, then the palette table.
        var rom = new byte[0x80000];
        const int species = 300, table = 0x4000, icons = 0x10000;
        for (var s = 0; s < species; s++)
        {
            WriteIcon(rom, icons + s * 0x400, (byte)(s % 15 + 1));
            BinaryPrimitives.WriteUInt32LittleEndian(rom.AsSpan(table + s * 4), RomBase + (uint)(icons + s * 0x400));
        }
        var indices = table + species * 4;
        for (var s = 0; s < species; s++)
            rom[indices + s] = (byte)((s + 1) % 3); // nothing like either known scheme
        var palettes = WritePalettes(rom, indices + species, count: 3);

        var found = Gen3IconTable.Find(rom, names: null);

        Assert.NotNull(found);
        Assert.Contains("before the palettes", found.Layout);
        Assert.Equal(palettes[2], found.IconOf(1)!.Palette);
        Assert.Equal(palettes[0], found.IconOf(2)!.Palette);
        Assert.Equal(6, found.IconOf(5)!.Pixels[0]);
    }

    [Fact]
    public void NoIconPalettesMeansNoIcons()
    {
        Assert.Null(Gen3IconTable.Find(new byte[0x10000], names: null));
    }

    [Fact]
    public void AnIconBecomesAnIndexedPngWithATransparentBackdrop()
    {
        var pixels = new byte[32 * 32];
        pixels[33] = 5;
        var png = new Gen3Icon(pixels, [.. Enumerable.Range(0, 16).Select(i => (uint)(i * 0x111111))]).ToPng();

        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
        Assert.Equal(3, png[25]);                              // colour type 3: indexed
        Assert.True(png.AsSpan().IndexOf("tRNS"u8) > 0);        // colour 0 transparent
        Assert.True(png.Length < 600);
    }

    [Fact]
    public void RealRomsWhenProvided()
    {
        if (Environment.GetEnvironmentVariable("PKFORGE_ROM_DIR") is not { Length: > 0 } dir || !Directory.Exists(dir))
            return;
        var output = Environment.GetEnvironmentVariable("PKFORGE_ICON_OUT");
        foreach (var path in Directory.EnumerateFiles(dir, "*.gba"))
        {
            var rom = File.ReadAllBytes(path);
            var file = Path.GetFileName(path);
            var icons = Gen3IconTable.Find(rom, Gen3SpeciesNameTable.Find(rom));
            Assert.True(icons is not null, $"no icons in {file}");
            int[] wanted = file.Contains("Mariomon", StringComparison.OrdinalIgnoreCase) ? [1, 25, 906, 915, 943, 1056]
                : file.Contains("Seaglass", StringComparison.OrdinalIgnoreCase) ? [1, 4, 25, 252, 700, 956]
                : [1, 4, 7, 25, 277, 280];
            foreach (var s in wanted)
            {
                var icon = icons.IconOf(s);
                Assert.True(icon is not null, $"{file}: no icon for {s} ({icons.Layout})");
                Assert.Contains(icon.Pixels, p => p != 0); // something is drawn
                if (output is { Length: > 0 })
                {
                    Directory.CreateDirectory(output);
                    File.WriteAllBytes(Path.Combine(output, $"{file[..Math.Min(12, file.Length)]}-{s:0000}.png"), icon.ToPng());
                }
            }
            // Bulbasaur's palette where it was checked by eye: 1 in vanilla Emerald, 4 in Super
            // Mariomon and Seaglass (expansion's scheme). Clover recoloured its icons: no reference
            // list matches, so its icons are found from the layout before the palettes.
            if (file.Contains("Emerald (U)", StringComparison.Ordinal))
                Assert.Equal(1, icons.PaletteIndexOf(1));
            else if (file.Contains("Mariomon", StringComparison.OrdinalIgnoreCase) || file.Contains("Seaglass", StringComparison.OrdinalIgnoreCase))
                Assert.Equal(4, icons.PaletteIndexOf(1));
            else if (file.Contains("Clover", StringComparison.OrdinalIgnoreCase))
                Assert.Contains("before the palettes", icons.Layout);
        }
    }

    private static uint[][] WritePalettes(byte[] rom, int table, int count)
    {
        var palettes = new uint[count][];
        var data = table + count * 8 + 0x40;
        for (var k = 0; k < count; k++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(rom.AsSpan(table + k * 8), RomBase + (uint)(data + k * 32));
            BinaryPrimitives.WriteUInt16LittleEndian(rom.AsSpan(table + k * 8 + 4), (ushort)(56000 + k));
            palettes[k] = new uint[16];
            for (var c = 0; c < 16; c++)
            {
                var bgr = (ushort)((k * 5 + c) & 0x7FFF);
                BinaryPrimitives.WriteUInt16LittleEndian(rom.AsSpan(data + k * 32 + c * 2), bgr);
                palettes[k][c] = (uint)((bgr & 31) * 255 / 31) << 16 | (uint)((bgr >> 5 & 31) * 255 / 31) << 8 | (uint)((bgr >> 10 & 31) * 255 / 31);
            }
        }
        return palettes;
    }

    /// <summary>An icon whose every pixel is colour <paramref name="colour"/> (both nibbles of each byte).</summary>
    private static void WriteIcon(byte[] rom, int at, byte colour) =>
        rom.AsSpan(at, 0x400).Fill((byte)(colour | colour << 4));
}
