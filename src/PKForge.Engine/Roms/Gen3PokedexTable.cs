using System.Buffers.Binary;
using PKHeX.Core;

namespace PKForge.Engine.Roms;

/// <summary>
/// One species' Pokédex entry as its game shows it: the category ("Seed", shown as "Seed Pokémon"),
/// height and weight (decimetres and hectograms; null where the layout keeps them elsewhere), and
/// the description.
/// </summary>
public sealed record Gen3DexEntry(string Category, int? Height, int? Weight, string? Description);

/// <summary>
/// The Pokédex entries of a Gen 3 GBA ROM, per raw species id.
/// <list type="bullet">
/// <item>Vanilla-style ROMs keep one entry per Pokédex number (Emerald: 32 bytes at 0x56B5B0,
/// FireRed: 36 at 0x44E8B0): a 12-byte category, height, weight and a pointer to the
/// description; species reach them through a species → Pokédex number list (Treecko, species
/// 277, is number 252). Hacks leave old copies behind when they move these (Pokémon Odyssey), so
/// among the candidates the one the game's code points to most is used: the real tables are
/// referenced, leftovers are not.</item>
/// <item>Newer pokeemerald-expansion keeps the category in the species record, right before the
/// name, and a pointer to the description after it (Emerald Seaglass: 32 bytes after the name).</item>
/// </list>
/// </summary>
public sealed class Gen3PokedexTable
{
    private const uint RomBase = 0x0800_0000;
    // A table must also be pointed to by the game's code, so a short one is accepted: Super
    // Mariomon's "Tattledex" holds only its own 107 species.
    private const int MinEntries = 60;
    private const int MaxBadInARow = 3;
    private const int MinDescription = 8;

    private readonly Gen3DexEntry?[] _bySpecies;

    /// <summary>How this ROM keeps its Pokédex, for diagnostics.</summary>
    public string Layout { get; }

    private Gen3PokedexTable(Gen3DexEntry?[] bySpecies, string layout)
    {
        _bySpecies = bySpecies;
        Layout = layout;
    }

    /// <summary>The Pokédex entry of raw species id <paramref name="species"/>, or null.</summary>
    public Gen3DexEntry? EntryOf(int species) => (uint)species < (uint)_bySpecies.Length ? _bySpecies[species] : null;

    /// <summary>The ROM's Pokédex entries, or null when they are not found. <paramref name="names"/>
    /// is the species-name table (its records hold expansion's entries; its length bounds the species).</summary>
    public static Gen3PokedexTable? Find(byte[] rom, Gen3SpeciesNameTable? names)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (names is { Stride: >= 64 })
            return InRecords(rom, names);
        return InTables(rom, names?.Count ?? 412);
    }

    // ── Vanilla-style: a Pokédex table and a species → Pokédex number list ──

    private static Gen3PokedexTable? InTables(byte[] rom, int speciesCount)
    {
        // Runs of entries; bytes just before a table can look like entries too, so every entry
        // boundary in a run is a candidate start, and the code's references decide.
        var runs = new List<(int Offset, int Stride, int Count, EntryLayout Layout)>();
        foreach (var (stride, layout) in new[] { (32, Vanilla), (36, Vanilla), (36, Expansion13) })
        {
            for (var at = 0; at + stride * MinEntries <= rom.Length; at += 4)
            {
                if (!IsEntry(rom, at, stride, layout))
                    continue;
                // A run carries on over a few odd entries in a row (Pokémon Clover has a category
                // with a line break, a one-letter one, a 13-letter description): they are kept
                // without data, and the run ends at the last good entry.
                int count = 1, good = 1, bad = 0;
                for (var next = 1; at + (next + 1) * stride <= rom.Length && bad <= MaxBadInARow; next++)
                {
                    if (IsEntry(rom, at + next * stride, stride, layout))
                    {
                        good++;
                        bad = 0;
                        count = next + 1;
                    }
                    else bad++;
                }
                if (good >= MinEntries)
                    runs.Add((at, stride, count, layout));
                at += (count - 1) * stride / 4 * 4;
            }
        }
        // A species → Pokédex number list numbers its species 1, 2, 3 … somewhere: at species 1 in
        // vanilla, after 905 zeros in Super Mariomon (only its own species are in its Tattledex).
        // Its start is wherever the code points, at or before that run.
        var lists = SpeciesToDexCandidates(rom);
        var starts = runs.SelectMany(r => Enumerable.Range(0, r.Count - MinEntries + 1).Select(k => r.Offset + k * r.Stride));
        var references = References(rom, [.. starts, .. lists.Select(l => l.Start)]);

        (int Offset, int Stride, int Count, int References, EntryLayout Layout)? dex = null;
        foreach (var (offset, stride, runCount, layout) in runs)
        {
            for (var k = 0; k <= runCount - MinEntries; k++)
            {
                var start = offset + k * stride;
                var refs = references.GetValueOrDefault(start);
                if (dex is null || (refs, runCount - k).CompareTo((dex.Value.References, dex.Value.Count)) > 0)
                    dex = (start, stride, runCount - k, refs, layout);
            }
        }
        if (dex is not { References: > 0 } table)
            return null;
        // Vanilla keeps other lists numbering 1, 2, 3 … (Emerald's Hoenn list, from Treecko, with
        // Bulbasaur at 203 before it), so the species before the run must have no entry (0). Of
        // those, the one the code points to most is used; on a tie, the one leaving species out on
        // purpose (Super Mariomon's national list, Bulbasaur at 1, is pointed to as often as its
        // Tattledex list).
        var numbers = lists
            .Where(c => references.GetValueOrDefault(c.Start) > 0)
            .OrderByDescending(c => references.GetValueOrDefault(c.Start))
            .ThenByDescending(c => c.Run - c.Start).ThenByDescending(c => c.Start)
            .Select(c => (int?)c.Start).FirstOrDefault();
        if (numbers is null)
            return null;
        var bySpecies = new Gen3DexEntry?[Math.Max(speciesCount, 1)];
        for (var species = 1; species < bySpecies.Length; species++)
        {
            var at = numbers.Value + (species - 1) * 2;
            if (at + 2 > rom.Length) break;
            var number = BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at));
            if (number == 0 || number >= table.Count) continue;
            var entry = table.Offset + number * table.Stride;
            if (IsEntry(rom, entry, table.Stride, table.Layout))
                bySpecies[species] = ReadEntry(rom, entry, table.Layout);
        }
        return new Gen3PokedexTable(bySpecies,
            $"Pokédex table at 0x{table.Offset:X} ({table.Stride}-byte entries, {table.Layout.CategoryBytes}-byte categories), species list at 0x{numbers:X}");
    }

    /// <summary>The most species a list may have before its numbering starts (Super Mariomon: 905).</summary>
    private const int MaxLeadingSpecies = 2048;

    /// <summary>Where a species → Pokédex number list may start: at each run of 16-bit numbers
    /// 1, 2, 3 … 20, or at any of the zeros (species without an entry) right before it.</summary>
    private static List<(int Start, int Run)> SpeciesToDexCandidates(byte[] rom)
    {
        var first = new byte[40];
        for (var i = 0; i < 20; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(first.AsSpan(i * 2), (ushort)(i + 1));
        var found = new List<(int Start, int Run)>();
        for (var at = rom.AsSpan().IndexOf(first); at >= 0;)
        {
            if (at % 2 == 0)
                for (var k = 0; k <= MaxLeadingSpecies && at - 2 * k >= 0; k++)
                {
                    if (k > 0 && BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at - 2 * k)) != 0) break;
                    found.Add((at - 2 * k, at));
                }
            var next = rom.AsSpan(at + 1).IndexOf(first);
            at = next < 0 ? -1 : at + 1 + next;
        }
        return found;
    }

    /// <summary>How many word-aligned 4-byte addresses in the ROM point at each of <paramref name="offsets"/>, in one pass.</summary>
    private static Dictionary<int, int> References(byte[] rom, IReadOnlyCollection<int> offsets)
    {
        var counts = new Dictionary<int, int>();
        if (offsets.Count == 0)
            return counts;
        var wanted = offsets.ToHashSet();
        for (var at = 0; at + 4 <= rom.Length; at += 4)
        {
            var value = BinaryPrimitives.ReadUInt32LittleEndian(rom.AsSpan(at));
            if (value < RomBase || value - RomBase >= (uint)rom.Length)
                continue;
            var target = (int)(value - RomBase);
            if (wanted.Contains(target))
                counts[target] = counts.GetValueOrDefault(target) + 1;
        }
        return counts;
    }

    /// <summary>Where an entry keeps its fields: vanilla's 12-byte category with the description
    /// pointer at +16, or older pokeemerald-expansion's 13-byte one with it at +20 (Super
    /// Mariomon's "Tattledex": 36-byte entries).</summary>
    private readonly record struct EntryLayout(int CategoryBytes, int HeightAt, int WeightAt, int DescriptionAt);

    private static readonly EntryLayout Vanilla = new(12, 12, 14, 16);
    private static readonly EntryLayout Expansion13 = new(13, 14, 16, 20);

    /// <summary>A Pokédex entry: a category of text (its terminator optional when the field is
    /// full), then height, weight and a pointer to the description's text.</summary>
    private static bool IsEntry(byte[] rom, int at, int stride, EntryLayout layout)
    {
        // Cheapest test first: this runs at every word of the ROM.
        if (at + stride > rom.Length || Pointer(rom, at + layout.DescriptionAt) is not { } text)
            return false;
        return IsCategory(rom.AsSpan(at, layout.CategoryBytes)) && IsTextAt(rom, text);
    }

    /// <summary>The bytes of a category: text PKHeX's Gen 3 table decodes (a line break allowed),
    /// not starting with a space.</summary>
    private static bool IsCategory(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0xFF);
        var text = end < 0 ? field : field[..end];
        if (text.Length == 0 || text[0] == 0x00)
            return false;
        foreach (var b in text)
            if (!TextBytes[b]) return false;
        return true;
    }

    private static Gen3DexEntry ReadEntry(byte[] rom, int at, EntryLayout layout) => new(
        Category(rom.AsSpan(at, layout.CategoryBytes))!,
        BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at + layout.HeightAt)),
        BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(at + layout.WeightAt)),
        Pointer(rom, at + layout.DescriptionAt) is { } text ? Description(rom, text) : null);

    // ── Newer pokeemerald-expansion: in the species record ──

    private static Gen3PokedexTable? InRecords(byte[] rom, Gen3SpeciesNameTable names)
    {
        var stride = names.Stride;
        const int categoryField = 13; // categoryName[13], right before speciesName
        // The description pointer: the field after the name whose pointers lead to text.
        int? descriptionField = null;
        for (var rel = 0; rel < stride && descriptionField is null; rel++)
        {
            if ((names.Offset + rel) % 4 != 0) continue;
            var texts = 0;
            for (var s = 1; s <= 30; s++)
                if (Pointer(rom, names.Offset + s * stride + rel) is { } p && IsTextAt(rom, p)) texts++;
            if (texts >= 27) descriptionField = rel;
        }
        var bySpecies = new Gen3DexEntry?[names.Count];
        var found = 0;
        for (var s = 1; s < names.Count; s++)
        {
            var name = names.Offset + s * stride;
            if (name - categoryField < 0 || Category(rom.AsSpan(name - categoryField, categoryField)) is not { } category)
                continue;
            var description = descriptionField is { } field && Pointer(rom, name + field) is { } p ? Description(rom, p) : null;
            bySpecies[s] = new Gen3DexEntry(category, null, null, description);
            found++;
        }
        return found < MinEntries ? null : new Gen3PokedexTable(bySpecies,
            $"species records: category before the name, description at +{descriptionField?.ToString() ?? "?"}");
    }

    // ── Text ──

    private static string? Category(ReadOnlySpan<byte> field)
    {
        if (!IsCategory(field))
            return null;
        var end = field.IndexOf((byte)0xFF);
        return Decode(end < 0 ? field : field[..end]).Replace('\n', ' ').Trim();
    }

    /// <summary>A description: lines split at the Gen 3 line and page breaks (0xFE, 0xFA, 0xFB), up to the terminator.</summary>
    private static string? Description(byte[] rom, int at)
    {
        var end = rom.AsSpan(at, Math.Min(512, rom.Length - at)).IndexOf((byte)0xFF);
        if (end < 0) return null;
        var lines = new List<string>();
        var start = at;
        for (var i = at; i <= at + end; i++)
        {
            if (i < at + end && rom[i] is not (0xFE or 0xFA or 0xFB))
                continue;
            if (i > start) lines.Add(Decode(rom.AsSpan(start, i - start)).Trim());
            start = i + 1;
        }
        var text = string.Join(" ", lines.Where(l => l.Length > 0));
        return text.Length == 0 ? null : text;
    }

    private static string Decode(ReadOnlySpan<byte> text)
    {
        var bytes = new byte[text.Length + 1];
        text.CopyTo(bytes);
        bytes[^1] = 0xFF;
        return StringConverter3.GetString(bytes, (int)LanguageID.English);
    }

    /// <summary>True when <paramref name="at"/> holds text: at least 8 characters before the
    /// terminator, every byte one PKHeX's Gen 3 table decodes (descriptions use "(" and ")", 0x5C
    /// and 0x5D) or a line or page break.</summary>
    private static bool IsTextAt(byte[] rom, int at)
    {
        var window = rom.AsSpan(at, Math.Min(300, rom.Length - at));
        var end = window.IndexOf((byte)0xFF);
        if (end < MinDescription) return false;
        foreach (var b in window[..end])
            if (!TextBytes[b])
                return false;
        return true;
    }

    private static readonly bool[] TextBytes = BuildTextBytes();

    private static bool[] BuildTextBytes()
    {
        var text = new bool[256];
        for (var b = 0; b < 0xFF; b++)
            text[b] = StringConverter3.GetG3Char((byte)b, (int)LanguageID.English) != (char)0xFF;
        text[0xFA] = text[0xFB] = text[0xFE] = true;
        return text;
    }

    private static int? Pointer(byte[] rom, int at)
    {
        if (at < 0 || at + 4 > rom.Length) return null;
        var value = BinaryPrimitives.ReadUInt32LittleEndian(rom.AsSpan(at));
        return value >= RomBase && value - RomBase < (uint)rom.Length ? (int)(value - RomBase) : null;
    }
}
