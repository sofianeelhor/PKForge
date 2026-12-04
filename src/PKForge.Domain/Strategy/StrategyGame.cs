namespace PKForge.Domain.Strategy;

/// <summary>
/// The battle helper's view of a game: its generation (the type chart), its key in the pack
/// ("9", "7b" for Let's Go, "8b" for Brilliant Diamond / Shining Pearl) and the formats it
/// reads usage from, default first.
/// </summary>
public sealed record StrategyGame(string Key, int Generation, string Name, IReadOnlyList<string> Formats)
{
    public string DefaultFormat => Formats.Count > 0 ? Formats[0] : "";

    /// <summary>Let's Go keeps AVs instead of EVs: no EV maths for it.</summary>
    public bool UsesEVs => Key != "7b";

    /// <summary>
    /// The game for a PKHeX entity context name ("Gen9", "Gen7b", "Gen8a"...), or null where
    /// the helper says nothing: Legends: Arceus and Legends: Z-A (no Smogon format, other
    /// battle rules), and anything unknown. ROM hacks never reach this: their sessions are
    /// turned away before (their type charts and Pokémon tables are their own).
    /// </summary>
    public static StrategyGame? ForContext(string context) => context switch
    {
        "Gen1" => new("1", 1, "Red, Blue and Yellow", ["gen1ou"]),
        "Gen2" => new("2", 2, "Gold, Silver and Crystal", ["gen2ou"]),
        "Gen3" => new("3", 3, "Generation 3", ["gen3ou"]),
        "Gen4" => new("4", 4, "Generation 4", ["gen4ou"]),
        "Gen5" => new("5", 5, "Generation 5", ["gen5ou"]),
        "Gen6" => new("6", 6, "Generation 6", ["gen6ou"]),
        "Gen7" => new("7", 7, "Generation 7", ["gen7ou"]),
        "Gen7b" => new("7b", 7, "Let's Go", ["gen7letsgoou"]),
        "Gen8" => new("8", 8, "Sword and Shield", ["gen8ou"]),
        "Gen8b" => new("8b", 8, "Brilliant Diamond and Shining Pearl", ["gen8bdspou"]),
        "Gen9" => new("9", 9, "Scarlet and Violet", ["gen9ou", "gen9vgc2026"]),
        _ => null,
    };
}
