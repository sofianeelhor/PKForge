using PKHeX.Core;

namespace PKForge.Engine.Roms;

/// <summary>
/// The species-name table of a Gen 3 GBA ROM, found by its content rather than by knowing the
/// hack: every Gen 3 game, vanilla or hacked, keeps one name per species in fixed-width entries
/// of the game's own text encoding. Vanilla and binary hacks use bare 11-byte entries;
/// pokeemerald-expansion keeps the name inside a larger per-species record. Either way the
/// distance from one species' name to the next is constant, so a run of well-known names at a
/// constant spacing reveals the table's start and entry size. Hacks keep enough vanilla names to
/// anchor on (several anchors are tried, in upper and title case), and every entry past them,
/// fakemon included, then reads as the game itself names it.
/// </summary>
public sealed class Gen3SpeciesNameTable
{
    /// <summary>Where entry 0 (SPECIES_NONE) starts in the ROM.</summary>
    public int Offset { get; }

    /// <summary>Bytes from one species' entry to the next (11 for a bare name table).</summary>
    public int Stride { get; }

    private readonly string[] _names;

    /// <summary>How many consecutive entries read as names (blank entries included).</summary>
    public int Count => _names.Length;

    private Gen3SpeciesNameTable(int offset, int stride, string[] names)
    {
        Offset = offset;
        Stride = stride;
        _names = names;
    }

    /// <summary>The name the game gives raw species id <paramref name="species"/>, or null when the
    /// table has no name for it (out of range, or a blank entry the hack left unused).</summary>
    public string? NameOf(int species) =>
        (uint)species < (uint)_names.Length && _names[species].Length > 0 ? _names[species] : null;

    private HashSet<string>? _nameSet;

    /// <summary>True when some species in this game is called <paramref name="name"/> (case and
    /// surrounding spaces ignored): a nickname that is one is a species name, not a free one.</summary>
    public bool IsSpeciesName(string name)
    {
        _nameSet ??= new HashSet<string>(_names.Where(n => n.Length > 0).Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
        return _nameSet.Contains(name.Trim());
    }

    /// <summary>A name is at most 12 characters plus its terminator (pokeemerald-expansion);
    /// vanilla names are 10 plus the terminator.</summary>
    private const int MaxNameBytes = 13;

    /// <summary>Longest entry spacing considered: an expansion species record is a few hundred bytes.</summary>
    private const int MaxStride = 0x400;

    /// <summary>More entries than any hack defines; reading stops at the first non-name anyway.</summary>
    private const int MaxEntries = 4096;

    /// <summary>
    /// Blank entries in a row after which the table is taken to have ended: empty ROM space reads
    /// as blank entries too. Hacks leave long unused ranges (Super Mariomon: 519 blank ids between
    /// Deoxys and its first fakemon), so the limit sits well above that.
    /// </summary>
    private const int MaxBlankRun = 1024;

    private const byte Terminator = 0xFF;

    /// <summary>Three consecutive species and the raw id of the first, in vanilla and national order alike.</summary>
    private static readonly (int Id, string[] Names)[] Anchors =
    [
        (1, ["Bulbasaur", "Ivysaur", "Venusaur"]),
        (4, ["Charmander", "Charmeleon", "Charizard"]),
        (7, ["Squirtle", "Wartortle", "Blastoise"]),
        (10, ["Caterpie", "Metapod", "Butterfree"]),
        (16, ["Pidgey", "Pidgeotto", "Pidgeot"]),
    ];

    /// <summary>
    /// The ROM's species-name table, or null when no run of known names at a constant spacing is
    /// found. When several candidates exist, the one with the most named entries wins (a hack may
    /// leave the vanilla table behind after moving to a larger one).
    /// </summary>
    public static Gen3SpeciesNameTable? Find(ReadOnlySpan<byte> rom)
    {
        var seen = new HashSet<(int Offset, int Stride)>();
        Gen3SpeciesNameTable? best = null;
        foreach (var (id, names) in Anchors)
        {
            foreach (var spelled in new[] { names, names.Select(n => n.ToUpperInvariant()).ToArray() })
            {
                var first = Encode(spelled[0]);
                var second = Encode(spelled[1]);
                var third = Encode(spelled[2]);
                for (var at = rom.IndexOf(first); at >= 0;)
                {
                    for (var stride = first.Length; stride <= MaxStride; stride++)
                    {
                        if (!Matches(rom, at + stride, second) || !Matches(rom, at + 2 * stride, third))
                            continue;
                        var offset = at - id * stride;
                        if (offset < 0 || !seen.Add((offset, stride)))
                            continue;
                        var read = ReadNames(rom, offset, stride);
                        if (best is null || Named(read) > Named(best._names))
                            best = new Gen3SpeciesNameTable(offset, stride, read);
                    }
                    var next = rom[(at + 1)..].IndexOf(first);
                    at = next < 0 ? -1 : at + 1 + next;
                }
            }
        }

        // A hack that renamed every species (Pokémon Clover) keeps no vanilla name to anchor on,
        // but every Gen 3 game names species 0 (SPECIES_NONE) "??????????": the table starts there,
        // at the spacing where the next entries read as names.
        var none = Encode("??????????");
        for (var at = rom.IndexOf(none); at >= 0;)
        {
            for (var stride = none.Length; stride <= MaxStride; stride++)
            {
                if (!IsName(rom, at + stride, stride) || !IsName(rom, at + 2 * stride, stride) || !IsName(rom, at + 3 * stride, stride))
                    continue;
                if (!seen.Add((at, stride)))
                    continue;
                var read = ReadNames(rom, at, stride);
                if (best is null || Named(read) > Named(best._names))
                    best = new Gen3SpeciesNameTable(at, stride, read);
            }
            var next = rom[(at + 1)..].IndexOf(none);
            at = next < 0 ? -1 : at + 1 + next;
        }
        return best;
    }

    /// <summary>
    /// True when a whole species name of two or more characters starts at <paramref name="at"/>:
    /// right after the previous entry's terminator or padding, and not with a space. A wrong
    /// spacing lands mid-name ("ASAUR" of "BULBASAUR") or on padding before one, and fails.
    /// </summary>
    private static bool IsName(ReadOnlySpan<byte> rom, int at, int stride)
    {
        var width = Math.Min(stride, MaxNameBytes);
        if (at < 1 || at + width > rom.Length)
            return false;
        if (rom[at - 1] is not (Terminator or 0x00) || rom[at] == 0x00)
            return false;
        var entry = rom.Slice(at, width);
        var end = entry.IndexOf(Terminator);
        return end >= 2 && IsText(entry[..end]);
    }

    internal static bool Matches(ReadOnlySpan<byte> rom, int at, ReadOnlySpan<byte> expected) =>
        at >= 0 && at + expected.Length <= rom.Length && rom.Slice(at, expected.Length).SequenceEqual(expected);

    /// <summary>A name as the game stores it: Gen 3 international text, then the terminator.</summary>
    internal static byte[] Encode(string name)
    {
        var bytes = new byte[name.Length + 1];
        for (var i = 0; i < name.Length; i++)
            bytes[i] = StringConverter3.SetG3Char(name[i], (int)LanguageID.English);
        bytes[^1] = Terminator;
        return bytes;
    }

    internal static int Named(string[] names) => names.Count(name => name.Length > 0);

    /// <summary>Every consecutive entry from entry 0 that reads as a name, a blank entry being an
    /// empty one, up to the last named entry. <paramref name="maxNameBytes"/> is the longest name
    /// field, terminator included (13 for species).</summary>
    internal static string[] ReadNames(ReadOnlySpan<byte> rom, int offset, int stride, int maxNameBytes = MaxNameBytes)
    {
        var width = Math.Min(stride, maxNameBytes);
        var names = new List<string>();
        var blankRun = 0;
        for (var index = 0; index < MaxEntries && blankRun < MaxBlankRun; index++)
        {
            var at = offset + index * stride;
            if (at + width > rom.Length)
                break;
            var entry = rom.Slice(at, width);
            if (entry.IndexOfAnyExcept((byte)0) < 0)
            {
                names.Add(string.Empty); // a species slot the game leaves unnamed
                blankRun++;
                continue;
            }
            var end = entry.IndexOf(Terminator);
            if (end < 0 || !IsText(entry[..end]))
                break;
            names.Add(StringConverter3.GetString(entry[..(end + 1)], (int)LanguageID.English).Trim());
            blankRun = 0;
        }
        // Trailing blanks are the empty space after the table, not species.
        var last = names.FindLastIndex(name => name.Length > 0);
        return [.. names.Take(last + 1)];
    }

    /// <summary>
    /// Bytes a species name can hold in Gen 3 international text: space and accented letters
    /// (0x00-0x2F), and digits, punctuation, ♂/♀, letters, colon and umlauts (0xA1-0xF6).
    /// Anything else means the entry is other data, so the table has ended.
    /// </summary>
    internal static bool IsText(ReadOnlySpan<byte> text)
    {
        foreach (var b in text)
        {
            if (b is not (< 0x30 or (>= 0xA1 and <= 0xF6)))
                return false;
        }
        return true;
    }
}
