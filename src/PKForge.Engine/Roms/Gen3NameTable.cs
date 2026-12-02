namespace PKForge.Engine.Roms;

/// <summary>Which of a Gen 3 game's name tables to find.</summary>
public enum Gen3NameKind
{
    Types,
    Abilities,
    Moves,
    Items,
}

/// <summary>
/// A Gen 3 ROM's own names for types, abilities, moves or items, found the way the species names
/// are (<see cref="Gen3SpeciesNameTable"/>): a run of well-known names at a constant spacing, in
/// vanilla's upper case or pokeemerald-expansion's title case, bare (vanilla: types 7 bytes,
/// abilities and moves 13) or inside a larger record (an item's name opens its 44-byte record;
/// expansion's type, ability and item records). A hack's own additions past the anchors (Pokémon
/// Clover's type 23 and ability 204) read as the game names them, and the ids are the game's own:
/// the same numbers the species data and the Pokémon's record use.
/// </summary>
public sealed class Gen3NameTable
{
    private readonly string[] _names;

    /// <summary>Where entry 0 starts in the ROM.</summary>
    public int Offset { get; }

    /// <summary>Bytes from one entry to the next.</summary>
    public int Stride { get; }

    /// <summary>How many entries were read.</summary>
    public int Count => _names.Length;

    private Gen3NameTable(int offset, int stride, string[] names)
    {
        Offset = offset;
        Stride = stride;
        _names = names;
    }

    /// <summary>The game's name for id <paramref name="id"/>, or null when it has none.</summary>
    public string? NameOf(int id) => (uint)id < (uint)_names.Length && _names[id].Length > 0 ? _names[id] : null;

    /// <summary>Three consecutive entries and the id of the first, per kind and spelling.</summary>
    private static (int Id, string[] Names)[] AnchorsOf(Gen3NameKind kind) => kind switch
    {
        // Vanilla abbreviates to 6 letters (FIGHT, ELECTR); newer expansion puts "None" at 0,
        // which Find detects and numbers from.
        Gen3NameKind.Types => [(0, ["NORMAL", "FIGHT", "FLYING"]), (0, ["Normal", "Fighting", "Flying"]),
            (0, ["NORMAL", "FIGHTING", "FLYING"]), (3, ["POISON", "GROUND", "ROCK"]), (3, ["Poison", "Ground", "Rock"])],
        Gen3NameKind.Abilities => [(1, ["STENCH", "DRIZZLE", "SPEED BOOST"]), (1, ["Stench", "Drizzle", "Speed Boost"]),
            (4, ["BATTLE ARMOR", "STURDY", "DAMP"]), (4, ["Battle Armor", "Sturdy", "Damp"])],
        Gen3NameKind.Moves => [(1, ["POUND", "KARATE CHOP", "DOUBLESLAP"]), (1, ["Pound", "Karate Chop", "Double Slap"]),
            (1, ["POUND", "KARATE CHOP", "DOUBLE SLAP"]), (5, ["MEGA PUNCH", "PAY DAY", "FIRE PUNCH"]), (5, ["Mega Punch", "Pay Day", "Fire Punch"])],
        _ => [(1, ["MASTER BALL", "ULTRA BALL", "GREAT BALL"]), (1, ["Master Ball", "Ultra Ball", "Great Ball"]),
            (4, ["SAFARI BALL", "NET BALL", "DIVE BALL"]), (4, ["Safari Ball", "Net Ball", "Dive Ball"])],
    };

    /// <summary>The longest name field per kind, terminator included (expansion's are the longer).</summary>
    private static int MaxNameBytes(Gen3NameKind kind) => kind switch
    {
        Gen3NameKind.Types => 13,
        Gen3NameKind.Items => 21,
        _ => 17,
    };

    private const int MaxStride = 0x200;

    /// <summary>The ROM's <paramref name="kind"/> names, or null when no run of known names is found.
    /// When several candidates exist, the one with the most names wins.</summary>
    public static Gen3NameTable? Find(ReadOnlySpan<byte> rom, Gen3NameKind kind)
    {
        var width = MaxNameBytes(kind);
        var seen = new HashSet<(int, int)>();
        Gen3NameTable? best = null;
        foreach (var (id, names) in AnchorsOf(kind))
        {
            var first = Gen3SpeciesNameTable.Encode(names[0]);
            var second = Gen3SpeciesNameTable.Encode(names[1]);
            var third = Gen3SpeciesNameTable.Encode(names[2]);
            for (var at = rom.IndexOf(first); at >= 0;)
            {
                for (var stride = first.Length; stride <= MaxStride; stride++)
                {
                    if (!Gen3SpeciesNameTable.Matches(rom, at + stride, second) || !Gen3SpeciesNameTable.Matches(rom, at + 2 * stride, third))
                        continue;
                    var offset = at - id * stride;
                    if (offset < 0 || !seen.Add((offset, stride)))
                        continue;
                    var read = Gen3SpeciesNameTable.ReadNames(rom, offset, stride, width);
                    if (best is null || Gen3SpeciesNameTable.Named(read) > Gen3SpeciesNameTable.Named(best._names))
                        best = new Gen3NameTable(offset, stride, read);
                }
                var next = rom[(at + 1)..].IndexOf(first);
                at = next < 0 ? -1 : at + 1 + next;
            }
        }
        if (best is not null && kind == Gen3NameKind.Types)
            best = NumberedFromNone(rom, best, width);
        return best;
    }

    /// <summary>
    /// Newer pokeemerald-expansion numbers types from a "None" entry before Normal (its Grass is
    /// 13, vanilla's 12): when that entry is there, the table starts at it, so a type id from the
    /// species data names the right type.
    /// </summary>
    private static Gen3NameTable NumberedFromNone(ReadOnlySpan<byte> rom, Gen3NameTable table, int width)
    {
        var before = table.Offset - table.Stride;
        if (before < 0)
            return table;
        var read = Gen3SpeciesNameTable.ReadNames(rom, before, table.Stride, width);
        return read.Length > 0 && string.Equals(read[0], "None", StringComparison.OrdinalIgnoreCase)
            ? new Gen3NameTable(before, table.Stride, read)
            : table;
    }
}
