namespace PKForge.Engine.Roms;

/// <summary>
/// Everything PKForge reads from one Gen 3 ROM to show its Pokémon as that game does: species names
/// and data, and the type, ability, move and item names, all by the game's own ids. Extracted once
/// and kept by the ROM's SHA-1, so Bank entries stamped with that SHA-1 show correctly long after
/// the ROM is gone. Entries a table lacks are null; a table the ROM's layout hides is empty (newer
/// pokeemerald-expansion's move and item names, kept through pointers).
/// </summary>
public sealed record Gen3RomPack(
    int Version,
    string Sha1,
    string? Title,
    string?[] SpeciesNames,
    Gen3SpeciesData?[] Species,
    string?[] TypeNames,
    string?[] AbilityNames,
    string?[] MoveNames,
    string?[] ItemNames,
    Gen3DexEntry?[]? Dex = null)
{
    /// <summary>Bumped whenever extraction changes, so packs made by an older build are made again.
    /// 2: Pokédex entries (category, height, weight, description). 3: Pokédexes of only the
    /// game's own species (Super Mariomon's Tattledex).</summary>
    public const int CurrentVersion = 3;

    /// <summary>The species' Pokédex entry in this game, or null.</summary>
    public Gen3DexEntry? DexEntry(int id) => Dex is { } dex && (uint)id < (uint)dex.Length ? dex[id] : null;

    /// <summary>Reads every table this pack holds from <paramref name="rom"/>.</summary>
    public static Gen3RomPack Extract(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        var names = Gen3SpeciesNameTable.Find(rom);
        var data = Gen3SpeciesDataTable.Find(rom, names);
        var dex = Gen3PokedexTable.Find(rom, names);
        var speciesCount = Math.Max(names?.Count ?? 0, data?.Count ?? 0);
        return new Gen3RomPack(CurrentVersion, RomIdentity.Sha1(rom), RomIdentity.HeaderTitle(rom),
            names is null ? [] : [.. Enumerable.Range(0, names.Count).Select(names.NameOf)],
            data is null ? [] : [.. Enumerable.Range(0, data.Count).Select(data.DataOf)],
            All(Gen3NameTable.Find(rom, Gen3NameKind.Types)),
            All(Gen3NameTable.Find(rom, Gen3NameKind.Abilities)),
            All(Gen3NameTable.Find(rom, Gen3NameKind.Moves)),
            All(Gen3NameTable.Find(rom, Gen3NameKind.Items)),
            dex is null ? null : [.. Enumerable.Range(0, speciesCount).Select(dex.EntryOf)]);
    }

    private static string?[] All(Gen3NameTable? table) =>
        table is null ? [] : [.. Enumerable.Range(0, table.Count).Select(table.NameOf)];

    public string? SpeciesName(int id) => At(SpeciesNames, id);
    public Gen3SpeciesData? SpeciesData(int id) => (uint)id < (uint)Species.Length ? Species[id] : null;
    public string? TypeName(int id) => At(TypeNames, id);
    public string? AbilityName(int id) => id == 0 ? null : At(AbilityNames, id);
    public string? MoveName(int id) => id == 0 ? null : At(MoveNames, id);
    public string? ItemName(int id) => id == 0 ? null : At(ItemNames, id);

    private static string? At(string?[] names, int id) => (uint)id < (uint)names.Length ? names[id] : null;

    /// <summary>
    /// The standard type id (0 Normal … 17 Fairy, as PKForge numbers types) of the game's type
    /// <paramref name="id"/>, matched by name, since each game numbers types its own way (vanilla
    /// puts "???" at 9, newer pokeemerald-expansion "None" at 0). Null for a type with no standard
    /// counterpart ("???", or a hack's own such as Odyssey's "Aether").
    /// </summary>
    public int? StandardType(int id) => TypeName(id) is { } name ? Gen3TypeNames.Standard(name) : null;

    /// <summary>The game's name for type <paramref name="id"/>, readable: vanilla's capitals and
    /// abbreviations ("ELECTR") become the usual name ("Electric").</summary>
    public string? TypeDisplayName(int id) => TypeName(id) is { } name ? Gen3TypeNames.Display(name) : null;
}

/// <summary>Type names as Gen 3 games spell them, matched to PKForge's standard types.</summary>
public static class Gen3TypeNames
{
    private static readonly string[] Standard18 =
        ["Normal", "Fighting", "Flying", "Poison", "Ground", "Rock", "Bug", "Ghost", "Steel",
         "Fire", "Water", "Grass", "Electric", "Psychic", "Ice", "Dragon", "Dark", "Fairy"];

    // Vanilla's 6-letter names.
    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["FIGHT"] = "Fighting",
        ["ELECTR"] = "Electric",
        ["PSYCHC"] = "Psychic",
    };

    /// <summary>The standard type id a game's type name stands for, or null.</summary>
    public static int? Standard(string name)
    {
        var full = Abbreviations.GetValueOrDefault(name.Trim(), name.Trim());
        var index = Array.FindIndex(Standard18, n => n.Equals(full, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : null;
    }

    /// <summary>A readable form of a game's type name: the standard name when it has one, else title case.</summary>
    public static string Display(string name)
    {
        if (Standard(name) is { } standard)
            return Standard18[standard];
        var trimmed = name.Trim();
        return trimmed.Length == 0 ? trimmed : char.ToUpperInvariant(trimmed[0]) + trimmed[1..].ToLowerInvariant();
    }
}
