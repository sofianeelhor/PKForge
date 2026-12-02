using System.Buffers.Binary;

namespace PKForge.Engine.Roms;

/// <summary>
/// One species' data as a Gen 3 game keeps it: what makes a ROM hack's species its own (Pokémon
/// Clover's Semdrop is Normal-type, not the Vulpix its id maps to in vanilla). Stats in the game's
/// order: HP, Attack, Defense, Speed, Sp. Atk, Sp. Def. Types and abilities are the game's own
/// numbers: vanilla puts "???" at type 9, newer pokeemerald-expansion adds "None" at 0 and shifts
/// the rest, and hacks add types and abilities of their own, so their names come from the same ROM.
/// </summary>
/// <param name="HiddenAbility">pokeemerald-expansion's third ability; 0 in vanilla-style games.</param>
public sealed record Gen3SpeciesData(
    IReadOnlyList<int> BaseStats, int Type1, int Type2, int CatchRate, int BaseExp, int GenderRatio,
    int EggCycles, int Friendship, int GrowthRate, int EggGroup1, int EggGroup2, int Ability1, int Ability2,
    int HiddenAbility = 0)
{
    /// <summary>True when the species is genderless (ratio 255).</summary>
    public bool Genderless => GenderRatio == 255;
}

/// <summary>
/// The species data of a Gen 3 GBA ROM, found by its shape rather than by knowing the hack. Three
/// layouts exist, all starting with the six stats and two types:
/// <list type="bullet">
/// <item>vanilla's 28-byte table (gBaseStats): one-byte abilities. Emerald 0x3203CC, FireRed
/// 0x254784/0x2547F4, and hacks built on them (Pokémon Clover);</item>
/// <item>older pokeemerald-expansion's 36-byte table: 16-bit base EXP and three 16-bit abilities,
/// the third hidden (Super Mariomon);</item>
/// <item>newer pokeemerald-expansion keeps the same 36-byte block at the start of each species
/// record, before the name (Emerald Seaglass: 44 bytes before it).</item>
/// </list>
/// Every field has a narrow range (no zero stat, types and egg groups below 32, growth rate 0-5),
/// so a long run of entries that all fit is the table, even in a hack that changed every species.
/// An entry with all six stats zero is no species; its other bytes may hold anything.
/// </summary>
public sealed class Gen3SpeciesDataTable
{
    private const int MinSpecies = 300;

    private enum Layout { Vanilla28, Expansion36 }

    private readonly Gen3SpeciesData?[] _species;

    /// <summary>Where entry 0 starts in the ROM.</summary>
    public int Offset { get; }

    /// <summary>Bytes from one species' entry to the next.</summary>
    public int Stride { get; }

    /// <summary>How many entries the table holds (entry 0 included).</summary>
    public int Count => _species.Length;

    private Gen3SpeciesDataTable(int offset, int stride, Gen3SpeciesData?[] species)
    {
        Offset = offset;
        Stride = stride;
        _species = species;
    }

    /// <summary>The data of raw species id <paramref name="species"/>, or null when the table has none.</summary>
    public Gen3SpeciesData? DataOf(int species) => (uint)species < (uint)_species.Length ? _species[species] : null;

    /// <summary>
    /// The ROM's species data, or null when none is found. <paramref name="names"/> is the ROM's
    /// species-name table: newer pokeemerald-expansion keeps the data in the same records.
    /// </summary>
    public static Gen3SpeciesDataTable? Find(ReadOnlySpan<byte> rom, Gen3SpeciesNameTable? names = null)
    {
        if (names is { Stride: >= 64 } && InRecords(rom, names) is { } records)
            return records;
        var vanilla = InTable(rom, 28, Layout.Vanilla28);
        var expansion = InTable(rom, 36, Layout.Expansion36);
        return (vanilla, expansion) switch
        {
            (null, var e) => e,
            (var v, null) => v,
            var (v, e) => Real(v) >= Real(e) ? v : e,
        };
    }

    private static int Real(Gen3SpeciesDataTable table) => table._species.Count(s => s is not null);

    // ── A table of its own ──

    private static Gen3SpeciesDataTable? InTable(ReadOnlySpan<byte> rom, int stride, Layout layout)
    {
        (int Offset, int Count, int Real)? best = null;
        for (var at = 0; at + stride * (MinSpecies + 1) <= rom.Length; at += 4)
        {
            // Entry 0 has no stats and entry 1 is a real species: a cheap filter before walking a run.
            if (!IsEmpty(rom.Slice(at, stride)) || !IsSpecies(rom.Slice(at + stride, stride), layout))
                continue;
            int count = 1, real = 0;
            while (at + (count + 1) * stride <= rom.Length && Plausible(rom.Slice(at + count * stride, stride), layout, out var isReal))
            {
                count++;
                if (isReal) real++;
            }
            if (real < MinSpecies)
                continue;
            if (best is null || real > best.Value.Real)
                best = (at, count, real);
            at += (count - 1) * stride / 4 * 4; // nothing inside this run can start a longer one
        }
        if (best is not { } found)
            return null;
        var species = new Gen3SpeciesData?[found.Count];
        for (var s = 1; s < found.Count; s++)
        {
            var e = rom.Slice(found.Offset + s * stride, stride);
            if (IsSpecies(e, layout))
                species[s] = Read(e, layout);
        }
        return new Gen3SpeciesDataTable(found.Offset, stride, species);
    }

    // ── Newer pokeemerald-expansion: the block at the start of each species record ──

    private static Gen3SpeciesDataTable? InRecords(ReadOnlySpan<byte> rom, Gen3SpeciesNameTable names)
    {
        var stride = names.Stride;
        (int Rel, int Real)? best = null;
        // The block sits before the name in the record; its start is word-aligned.
        for (var rel = -stride + 4; rel < 0; rel++)
        {
            if ((names.Offset + rel) % 4 != 0 || names.Offset + rel < 0)
                continue;
            int real = 0, checkedCount = 0;
            for (var s = 1; s < Math.Min(names.Count, 400); s++)
            {
                var at = names.Offset + s * stride + rel;
                if (at + 36 > rom.Length) break;
                var e = rom.Slice(at, 36);
                if (IsEmpty(e)) continue;
                checkedCount++;
                if (IsSpecies(e, Layout.Expansion36)) real++;
            }
            if (checkedCount > 0 && real * 10 >= checkedCount * 9 && real >= 200 && (best is null || real > best.Value.Real))
                best = (rel, real);
        }
        if (best is not { Rel: var offset })
            return null;
        var species = new Gen3SpeciesData?[names.Count];
        for (var s = 1; s < names.Count; s++)
        {
            var at = names.Offset + s * stride + offset;
            if (at + 36 > rom.Length) break;
            var e = rom.Slice(at, 36);
            if (IsSpecies(e, Layout.Expansion36))
                species[s] = Read(e, Layout.Expansion36);
        }
        return new Gen3SpeciesDataTable(names.Offset + offset, stride, species);
    }

    // ── Entries ──

    private static Gen3SpeciesData Read(ReadOnlySpan<byte> e, Layout layout) => layout switch
    {
        Layout.Vanilla28 => new([e[0], e[1], e[2], e[3], e[4], e[5]], e[6], e[7], e[8], e[9], e[16], e[17], e[18], e[19],
            e[20], e[21], e[22], e[23]),
        _ => new([e[0], e[1], e[2], e[3], e[4], e[5]], e[6], e[7], e[8], BinaryPrimitives.ReadUInt16LittleEndian(e[10..]),
            e[18], e[19], e[20], e[21], e[22], e[23], U16(e, 24), U16(e, 26), U16(e, 28)),
    };

    private static int U16(ReadOnlySpan<byte> e, int at) => BinaryPrimitives.ReadUInt16LittleEndian(e[at..]);

    /// <summary>An empty entry, or a plausible species (see <see cref="IsSpecies"/>).</summary>
    private static bool Plausible(ReadOnlySpan<byte> e, Layout layout, out bool real)
    {
        real = false;
        if (IsEmpty(e))
            return true;
        real = IsSpecies(e, layout);
        return real;
    }

    /// <summary>No species: all six stats zero. The other bytes may hold anything (Pokémon Clover's
    /// entry 0 sets its egg groups).</summary>
    private static bool IsEmpty(ReadOnlySpan<byte> e) => e[..6].IndexOfAnyExcept((byte)0) < 0;

    /// <summary>
    /// Every stat set, types and egg groups below 32 (room for the types and groups hacks add), a
    /// growth rate of 0-5, and (36-byte layout) abilities below 1024. Vanilla's last two bytes are
    /// padding, but hacks use them (Pokémon Clover fills them in every entry), so they are not
    /// judged; vanilla's unused ids 252-276 hold placeholder species that fit too.
    /// </summary>
    private static bool IsSpecies(ReadOnlySpan<byte> e, Layout layout)
    {
        for (var i = 0; i < 6; i++)
            if (e[i] == 0) return false;
        if (e[6] >= 32 || e[7] >= 32)
            return false;
        return layout switch
        {
            Layout.Vanilla28 => e[19] <= 5 && e[20] < 32 && e[21] < 32,
            _ => e[21] <= 5 && e[22] < 32 && e[23] < 32 && U16(e, 24) < 1024 && U16(e, 26) < 1024 && U16(e, 28) < 1024,
        };
    }
}
