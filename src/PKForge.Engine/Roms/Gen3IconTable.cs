using System.Buffers.Binary;
using System.IO.Compression;

namespace PKForge.Engine.Roms;

/// <summary>
/// The box icons of a Gen 3 GBA ROM: the small Pokémon shown in the PC boxes, as the game itself
/// draws them (a ROM hack's own species included). An icon is 32×32, 4 bits per pixel, two
/// animation frames (0x400 bytes), uncompressed; its colours come from one of a few shared
/// palettes (3 in vanilla, 6 in pokeemerald-expansion), which each species names by index.
///
/// Found by structure, without knowing the hack:
/// <list type="bullet">
/// <item>the palettes sit in a small table tagged 56000, 56001, … (POKE_ICON_BASE_PAL_TAG);</item>
/// <item>vanilla-style ROMs keep one pointer per species (null for unused ids), with the palette
/// indices right after the table (Emerald, Super Mariomon);</item>
/// <item>pokeemerald-expansion keeps the icon pointer and a 3-bit palette index in each species
/// record, near the name (Emerald Seaglass).</item>
/// </list>
/// The palette indices are pinned by agreement with a known list for species 1-251, in either the
/// vanilla or the expansion palette scheme: the right position matches almost all of them (Super
/// Mariomon 192/251, Seaglass 250/251), any other far fewer. Those lists are palette numbers, not art.
/// </summary>
public sealed class Gen3IconTable
{
    private const uint RomBase = 0x0800_0000;
    private const int IconBytes = 0x400;
    private const ushort PaletteTag = 56000;
    private const int MinAgreement = 150; // of 251

    // Which icon palette species 0-251 use: vanilla Emerald's gMonIconPaletteIndices, and the
    // pokeemerald-expansion scheme (six palettes). Ids 1-251 are numbered the same everywhere.
    internal const string VanillaIndices =
        "011100002211012200021002220222222220021002210000022211121200000222020111221110000001222222222222212200011122122110010000220121022002220000002201000002201111112222222001022000122002001221111221110022200001022200200120020022000020000000212211111020101011";
    internal const string ExpansionIndices =
        "044400002211022200022002220220022220053002240000222211101233000222020111001123300001220222222222220000012222022110020000220121022002220230002223200002201113330002222001022010100110001001111221110020200001020000200100020022000120000000212211000222124011";

    private readonly byte[] _rom;
    private readonly uint[][] _palettes;
    private readonly Func<int, (int Icon, int Palette)?> _locate;

    /// <summary>How this ROM keeps its icons, for diagnostics ("table at 0x7FC70C", "record fields +76/+90").</summary>
    public string Layout { get; }

    private Gen3IconTable(byte[] rom, uint[][] palettes, Func<int, (int Icon, int Palette)?> locate, string layout)
    {
        _rom = rom;
        _palettes = palettes;
        _locate = locate;
        Layout = layout;
    }

    /// <summary>
    /// The ROM's box icons, or null when they cannot be found with confidence. <paramref name="names"/>
    /// is the ROM's species-name table: pokeemerald-expansion keeps icons in the same records.
    /// </summary>
    public static Gen3IconTable? Find(byte[] rom, Gen3SpeciesNameTable? names)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (Palettes(rom) is not ({ } paletteTable, { } palettes))
            return null;
        if (names is { Stride: >= 32 } && InRecords(rom, palettes, names) is { } records)
            return records;
        return InTables(rom, palettes) ?? BeforePalettes(rom, paletteTable, palettes);
    }

    /// <summary>Which shared palette raw species id <paramref name="species"/> uses, or null when it has no icon.</summary>
    public int? PaletteIndexOf(int species) => species >= 0 && _locate(species) is { } at ? at.Palette : null;

    /// <summary>The icon of raw species id <paramref name="species"/> (first frame), or null when the ROM has none.</summary>
    public Gen3Icon? IconOf(int species)
    {
        if (species < 0 || _locate(species) is not { } at)
            return null;
        if (at.Icon < 0 || at.Icon + IconBytes > _rom.Length || at.Palette >= _palettes.Length)
            return null;
        var pixels = new byte[32 * 32];
        for (var tile = 0; tile < 16; tile++)
        {
            int tileX = tile % 4 * 8, tileY = tile / 4 * 8;
            for (var i = 0; i < 32; i++)
            {
                var b = _rom[at.Icon + tile * 32 + i];
                int y = tileY + i / 4, x = tileX + i % 4 * 2;
                pixels[y * 32 + x] = (byte)(b & 0xF);
                pixels[y * 32 + x + 1] = (byte)(b >> 4);
            }
        }
        return new Gen3Icon(pixels, _palettes[at.Palette]);
    }

    // ── The shared palettes ──

    /// <summary>The icon palette table and its palettes: {u32 pointer, u16 56000+i, u16} entries, at least three.</summary>
    private static (int Table, uint[][] Palettes)? Palettes(byte[] rom)
    {
        Span<byte> tag = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(tag, PaletteTag);
        for (var at = rom.AsSpan().IndexOf(tag); at >= 0;)
        {
            var table = at - 4;
            if (table >= 0 && table % 4 == 0)
            {
                var count = 0;
                while (table + count * 8 + 8 <= rom.Length
                       && BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(table + count * 8 + 4)) == PaletteTag + count)
                    count++;
                if (count is >= 3 and <= 16 && ReadPalettes(rom, table, count) is { } palettes)
                    return (table, palettes);
            }
            var next = rom.AsSpan(at + 1).IndexOf(tag);
            at = next < 0 ? -1 : at + 1 + next;
        }
        return null;
    }

    private static uint[][]? ReadPalettes(byte[] rom, int table, int count)
    {
        var palettes = new uint[count][];
        for (var k = 0; k < count; k++)
        {
            if (Pointer(rom, table + k * 8) is not { } colours || colours + 32 > rom.Length)
                return null;
            palettes[k] = new uint[16];
            for (var c = 0; c < 16; c++)
            {
                var bgr = BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(colours + c * 2));
                palettes[k][c] = Rgb(bgr);
            }
        }
        return palettes;
    }

    /// <summary>A GBA colour (15-bit BGR) as 0xRRGGBB.</summary>
    private static uint Rgb(ushort bgr)
    {
        uint r = (uint)(bgr & 31) * 255 / 31, g = (uint)(bgr >> 5 & 31) * 255 / 31, b = (uint)(bgr >> 10 & 31) * 255 / 31;
        return r << 16 | g << 8 | b;
    }

    // ── Vanilla-style: a pointer table, then the palette indices ──

    private static Gen3IconTable? InTables(byte[] rom, uint[][] palettes)
    {
        (int Score, int Table, int Indices)? best = null;
        foreach (var table in PointerRuns(rom, minimum: 200))
        {
            // The table runs on over pointers and nulls (unused ids); the indices follow it.
            var end = table;
            while (end + 4 <= rom.Length && (Word(rom, end) == 0 || Pointer(rom, end) is not null))
                end += 4;
            // Leading zero indices read as nulls, so the true start may sit a few words earlier.
            for (var indices = end; indices >= Math.Max(table + 4 * 252, end - 64); indices -= 4)
            {
                var score = Agreement(s => indices + s < rom.Length ? rom[indices + s] : -1);
                if (score >= MinAgreement && (best is null || score > best.Value.Score))
                    best = (score, table, indices);
            }
        }
        if (best is not { } found)
            return null;
        var count = (found.Indices - found.Table) / 4;
        return new Gen3IconTable(rom, palettes, species =>
        {
            if (species >= count || Pointer(rom, found.Table + species * 4) is not { } icon)
                return null; // an unused id, or past the table
            return (icon, rom[found.Indices + species] % palettes.Length);
        }, $"table at 0x{found.Table:X}, palette indices at 0x{found.Indices:X}");
    }

    /// <summary>
    /// The pokeemerald layout read backwards, for a ROM whose icon palettes were recoloured so no
    /// palette-index list matches (Pokémon Clover): the icon table, one palette index per species
    /// and the palette table follow each other (Emerald: 440 pointers at 0x57BCA8, 440 indices,
    /// the palettes at 0x57C540). The longest table that fits is the one: a longer guess would
    /// read the table's last pointers as palette indices, which are never that small.
    /// </summary>
    private static Gen3IconTable? BeforePalettes(byte[] rom, int paletteTable, uint[][] palettes)
    {
        var indexValues = Enumerable.Range(0, palettes.Length).Select(i => (byte)i).ToArray();
        for (var count = 4096; count >= 252; count--)
        {
            for (var pad = 0; pad < 4; pad++)
            {
                var indices = paletteTable - pad - count;
                var table = indices - 4 * count;
                if (table < 0 || table % 4 != 0)
                    continue;
                if (rom.AsSpan(indices + count, pad).IndexOfAnyExcept((byte)0) >= 0)
                    continue; // alignment padding is zero
                if (rom.AsSpan(indices, count).IndexOfAnyExcept(indexValues) >= 0)
                    continue;
                var used = 0;
                var ok = true;
                for (var s = 0; s < count && ok; s++)
                {
                    if (Pointer(rom, table + s * 4) is not null) used++;
                    else ok = Word(rom, table + s * 4) == 0 && s > 3; // nulls only for unused ids, never the first species
                }
                if (!ok || used * 5 < count)
                    continue;
                return new Gen3IconTable(rom, palettes, species =>
                    species < count && Pointer(rom, table + species * 4) is { } icon ? (icon, rom[indices + species]) : null,
                    $"table at 0x{table:X}, palette indices at 0x{indices:X} (laid out before the palettes)");
            }
        }
        return null;
    }

    /// <summary>Starts of runs of at least <paramref name="minimum"/> consecutive ROM pointers.</summary>
    private static IEnumerable<int> PointerRuns(byte[] rom, int minimum)
    {
        var start = -1;
        for (var at = 0; at + 4 <= rom.Length; at += 4)
        {
            if (Pointer(rom, at) is not null)
            {
                if (start < 0) start = at;
                continue;
            }
            if (start >= 0 && (at - start) / 4 >= minimum)
                yield return start;
            start = -1;
        }
    }

    // ── pokeemerald-expansion: fields of each species record ──

    private static Gen3IconTable? InRecords(byte[] rom, uint[][] palettes, Gen3SpeciesNameTable names)
    {
        var stride = names.Stride;
        int At(int species, int field) => names.Offset + species * stride + field;
        if (At(252, stride) > rom.Length)
            return null;

        // The palette index: a 3-bit field (the byte also packs the female icon's) whose values
        // for species 1-251 match a known list.
        (int Score, int Field)? palette = null;
        for (var field = 0; field < stride; field++)
        {
            var score = Agreement(s => rom[At(s, field)] & 7);
            if (score >= MinAgreement && (palette is null || score > palette.Value.Score))
                palette = (score, field);
        }
        if (palette is not { Field: var paletteField })
            return null;

        // The icon pointer: the nearest field before it whose targets are distinct, uncompressed data.
        for (var field = paletteField - 1; field >= Math.Max(-stride / 2, paletteField - 64); field--)
        {
            if ((names.Offset + field) % 4 != 0)
                continue;
            var targets = new HashSet<int>();
            var ok = true;
            for (var s = 1; s <= 60 && ok; s++)
                ok = Pointer(rom, At(s, field)) is { } p && p + IconBytes <= rom.Length && !IsCompressedPicture(rom, p) && targets.Add(p);
            if (!ok)
                continue;
            var iconField = field;
            return new Gen3IconTable(rom, palettes, species =>
            {
                if (At(species, stride) > rom.Length || Pointer(rom, At(species, iconField)) is not { } icon)
                    return null;
                return (icon, (rom[At(species, paletteField)] & 7) % palettes.Length);
            }, $"species records: icon field +{iconField}, palette field +{paletteField}");
        }
        return null;
    }

    // ── Shared ──

    /// <summary>How many of species 1-251 a palette-index reading agrees with, in the better-matching scheme.</summary>
    private static int Agreement(Func<int, int> indexOf)
    {
        int vanilla = 0, expansion = 0;
        for (var s = 1; s <= 251; s++)
        {
            var value = indexOf(s);
            if (value < 0 || value > 7) return 0;
            if (value == VanillaIndices[s] - '0') vanilla++;
            if (value == ExpansionIndices[s] - '0') expansion++;
        }
        return Math.Max(vanilla, expansion);
    }

    private static uint Word(byte[] rom, int at) => BinaryPrimitives.ReadUInt32LittleEndian(rom.AsSpan(at));

    /// <summary>True when <paramref name="at"/> holds LZ77 data of a battle picture or palette
    /// (header 0x10, then 0x800/0x1000 or 0x20 bytes): the record's other pointers, not an icon.</summary>
    private static bool IsCompressedPicture(byte[] rom, int at) =>
        rom[at] == 0x10 && (rom[at + 1] | rom[at + 2] << 8 | rom[at + 3] << 16) is 0x20 or 0x800 or 0x1000;

    /// <summary>The ROM offset a GBA pointer at <paramref name="at"/> names, or null when it is not one.</summary>
    private static int? Pointer(byte[] rom, int at)
    {
        if (at < 0 || at + 4 > rom.Length) return null;
        var value = Word(rom, at);
        return value >= RomBase && value - RomBase < (uint)rom.Length ? (int)(value - RomBase) : null;
    }
}

/// <summary>One box icon, first frame: 32×32 palette indices (0 is transparent) and the 16 colours (0xRRGGBB).</summary>
public sealed record Gen3Icon(byte[] Pixels, uint[] Palette)
{
    /// <summary>The icon as an indexed PNG with colour 0 transparent (a few hundred bytes).</summary>
    public byte[] ToPng()
    {
        using var output = new MemoryStream();
        output.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, 32);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 32);
        header[8] = 8; // bit depth
        header[9] = 3; // indexed colour
        Chunk(output, "IHDR", header);
        var palette = new byte[16 * 3];
        for (var c = 0; c < 16; c++)
        {
            palette[c * 3] = (byte)(Palette[c] >> 16);
            palette[c * 3 + 1] = (byte)(Palette[c] >> 8);
            palette[c * 3 + 2] = (byte)Palette[c];
        }
        Chunk(output, "PLTE", palette);
        Chunk(output, "tRNS", [0]); // colour 0 is the transparent backdrop
        var rows = new byte[32 * 33];
        for (var y = 0; y < 32; y++)
            Pixels.AsSpan(y * 32, 32).CopyTo(rows.AsSpan(y * 33 + 1)); // filter byte 0 per row
        using (var compressed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(rows);
            Chunk(output, "IDAT", compressed.ToArray());
        }
        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void Chunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        var typed = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type, typed);
        data.CopyTo(typed.AsSpan(4));
        output.Write(typed);
        BinaryPrimitives.WriteUInt32BigEndian(word, Crc32(typed));
        output.Write(word);
    }

    private static uint[]? _crcTable;

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var table = _crcTable ??= Enumerable.Range(0, 256).Select(n =>
        {
            var c = (uint)n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            return c;
        }).ToArray();
        var crc = 0xFFFFFFFFu;
        foreach (var b in data) crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}
