using System.Text.RegularExpressions;

namespace PKForge.Domain;

/// <summary>
/// The region a game is played in, by the game's own name as the shelf knows it (never a name the player gave).
/// A ROM hack is placed only when its name says which one it is; any other one has no region.
/// </summary>
public static partial class GameRegions
{
    // The first match counts: hacks and remakes come before the games whose names they carry.
    private static readonly (string Words, string Region)[] Names =
    [
        ("Unbound", "Borrius"), ("Radical Red|Recharged Yellow|Fire Red Extended", "Kanto"),
        ("GS Chronicles|Soul Gold|Origin HeartGold|Crystal Advance Redux", "Johto"),
        ("Boundless Black 2", "Unova"), ("Elite Redux|Quetzal|Emerald Enhanced", "Hoenn"),
        ("Colosseum|XD", "Orre"), ("Battle Revolution", "Poketopia"), ("Omega Ruby|Alpha Sapphire", "Hoenn"),
        ("Brilliant Diamond|Shining Pearl|Diamond|Pearl|Platinum", "Sinnoh"), ("Arceus", "Hisui"), ("Z-A", "Kalos"),
        ("HeartGold|SoulSilver|Gold|Silver|Crystal", "Johto"), ("Ruby|Sapphire|Emerald", "Hoenn"),
        ("Black|White|Black 2|White 2", "Unova"), ("Ultra Sun|Ultra Moon|Sun|Moon", "Alola"),
        ("Sword|Shield", "Galar"), ("Scarlet|Violet", "Paldea"), ("X|Y", "Kalos"),
        ("FireRed|LeafGreen|Let's Go|Red|Blue|Green|Yellow", "Kanto"),
    ];

    private static readonly (Regex Words, string Region)[] Known =
        [.. Names.Select(n => (new Regex($@"(?<![\w-])(?:{n.Words})(?![\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), n.Region))];

    [GeneratedRegex(@"\bhack\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Hack();

    /// <summary>"Hoenn" for "Pokémon Emerald"; empty when the name does not say.</summary>
    public static string Of(string? game)
    {
        if (string.IsNullOrWhiteSpace(game)) return "";
        // "Emerald-based ROM hack" says what it was made from, not where it takes place.
        if (Hack().IsMatch(game)) return "";
        foreach (var (words, region) in Known)
            if (words.IsMatch(game)) return region;
        return "";
    }
}
