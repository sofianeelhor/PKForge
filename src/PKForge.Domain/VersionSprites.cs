namespace PKForge.Domain;

/// <summary>
/// The Pokémon as each main-series game drew it, Red/Blue to Champions: the games, where PokeAPI's
/// sprites repository keeps their art, and which game a Pokémon comes from. The Bank's Sprites
/// tab lets a player pick one of these for a Pokémon; they are downloaded on demand.
/// </summary>
public static class VersionSprites
{
    /// <param name="Key">Stable id, stored with a player's choice.</param>
    /// <param name="Short">The tile's label.</param>
    /// <param name="Folder">Under PokeAPI's "sprites/pokemon/versions/".</param>
    /// <param name="Transparent">Gen 1-2 art comes in a "transparent/" variant without the white box.</param>
    /// <param name="Extension">The files' format: the 3D games' are animated pictures (their first frame shows).</param>
    public sealed record Game(string Key, string Name, string Short, int Generation, string Folder, bool Transparent = false, string Extension = "png")
    {
        /// <summary>Gen 1 has no shinies; Gen 3 draws no gender differences.</summary>
        public bool HasShiny => Generation >= 2;
        public bool HasFemale => Generation >= 4;

        /// <summary>Whether this game has a front sprite for this Pokémon id (every one from its generation on, for the older games).</summary>
        internal bool Holds(string stem, bool female) =>
            !VersionSpriteCoverage.Ranges.TryGetValue(Key, out var ranges)
            || (int.TryParse(stem, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
                && InRanges(female ? ranges.Female : ranges.Front, id));

        private static bool InRanges(string ranges, int id)
        {
            foreach (var part in ranges.Split(','))
            {
                var dash = part.IndexOf('-');
                var (low, high) = dash < 0 ? (int.Parse(part, System.Globalization.CultureInfo.InvariantCulture), int.Parse(part, System.Globalization.CultureInfo.InvariantCulture))
                    : (int.Parse(part[..dash], System.Globalization.CultureInfo.InvariantCulture), int.Parse(part[(dash + 1)..], System.Globalization.CultureInfo.InvariantCulture));
                if (id >= low && id <= high) return true;
            }
            return false;
        }
    }

    public static readonly IReadOnlyList<Game> Games =
    [
        new("rb", "Red / Blue", "RB", 1, "generation-i/red-blue", true),
        new("yellow", "Yellow", "Y", 1, "generation-i/yellow", true),
        new("gold", "Gold", "G", 2, "generation-ii/gold", true),
        new("silver", "Silver", "S", 2, "generation-ii/silver", true),
        new("crystal", "Crystal", "C", 2, "generation-ii/crystal", true),
        new("rs", "Ruby / Sapphire", "RS", 3, "generation-iii/ruby-sapphire"),
        new("emerald", "Emerald", "E", 3, "generation-iii/emerald"),
        new("frlg", "FireRed / LeafGreen", "FRLG", 3, "generation-iii/firered-leafgreen"),
        new("dp", "Diamond / Pearl", "DP", 4, "generation-iv/diamond-pearl"),
        new("pt", "Platinum", "Pt", 4, "generation-iv/platinum"),
        new("hgss", "HeartGold / SoulSilver", "HGSS", 4, "generation-iv/heartgold-soulsilver"),
        new("bw", "Black / White", "BW", 5, "generation-v/black-white"),
        new("xy", "X / Y", "XY", 6, "generation-vi/x-y"),
        new("oras", "Omega Ruby / Alpha Sapphire", "ORAS", 6, "generation-vi/omega-ruby-alpha-sapphire"),
        new("usum", "Ultra Sun / Ultra Moon", "USUM", 7, "generation-vii/ultra-sun-ultra-moon", Extension: "gif"),
        new("lgpe", "Let's Go", "LGPE", 7, "generation-vii/lets-go-pikachu-lets-go-eevee", Extension: "gif"),
        new("swsh", "Sword / Shield", "SwSh", 8, "generation-viii/sword-shield", Extension: "webp"),
        new("bdsp", "Brilliant Diamond / Shining Pearl", "BDSP", 8, "generation-viii/brilliant-diamond-shining-pearl", Extension: "webp"),
        new("pla", "Legends: Arceus", "PLA", 8, "generation-viii/legends-arceus", Extension: "webp"),
        new("sv", "Scarlet / Violet", "SV", 9, "generation-ix/scarlet-violet", Extension: "webp"),
        new("za", "Legends: Z-A", "Z-A", 9, "generation-ix/legends-za", Extension: "webp"),
        new("champions", "Champions", "Champ.", 9, "generation-ix/champions", Extension: "webp"),
    ];

    public static Game? ByKey(string? key) => Games.FirstOrDefault(g => g.Key == key);

    /// <summary>The generation a national dex number first appears in.</summary>
    public static int FirstGeneration(int species) => species switch
    {
        <= 151 => 1,
        <= 251 => 2,
        <= 386 => 3,
        <= 493 => 4,
        <= 649 => 5,
        <= 721 => 6,
        <= 809 => 7,
        <= 905 => 8,
        _ => 9,
    };

    /// <summary>The games that may have art for this look (a form missing from one is found out by asking).</summary>
    public static IReadOnlyList<Game> For(SpriteLook look)
    {
        if (look.Traits.Own is not null) return []; // only its hack has it
        var first = FirstGeneration(look.Species);
        var stem = Stem(look);
        return [.. Games.Where(g => g.Generation >= first && (!look.Shiny || g.HasShiny) && g.Holds(stem, female: false))];
    }

    private static readonly Dictionary<string, int> Years = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Red"] = 1996, ["Blue"] = 1996, ["Green"] = 1996, ["Yellow"] = 1998, ["Gold"] = 1999, ["Silver"] = 1999, ["Crystal"] = 2000,
        ["Ruby"] = 2002, ["Sapphire"] = 2002, ["Emerald"] = 2004, ["FireRed"] = 2004, ["LeafGreen"] = 2004,
        ["Diamond"] = 2006, ["Pearl"] = 2006, ["Platinum"] = 2008, ["HeartGold"] = 2009, ["SoulSilver"] = 2009,
        ["Black"] = 2010, ["White"] = 2010, ["Black 2"] = 2012, ["White 2"] = 2012, ["X"] = 2013, ["Y"] = 2013,
        ["Omega Ruby"] = 2014, ["Alpha Sapphire"] = 2014, ["Sun"] = 2016, ["Moon"] = 2016, ["Ultra Sun"] = 2017, ["Ultra Moon"] = 2017,
        ["Let's Go, Pikachu!"] = 2018, ["Let's Go, Eevee!"] = 2018, ["Sword"] = 2019, ["Shield"] = 2019,
        ["Brilliant Diamond"] = 2021, ["Shining Pearl"] = 2021, ["Legends: Arceus"] = 2022, ["Scarlet"] = 2022, ["Violet"] = 2022, ["Legends: Z-A"] = 2025,
    };

    /// <summary>The year a main-series game first came out; null for any other name (a ROM hack's).</summary>
    public static int? YearOf(string name) => Years.TryGetValue(name.Split(" / ")[0], out var year) ? year : null;

    // The game that stands for its generation on a trip between two others.
    private static readonly string[] Milestones = ["yellow", "gold", "rs", "pt", "bw", "xy", "usum", "swsh", "sv"];

    /// <summary>
    /// The way from one game to another: the two games themselves, and between them one game per
    /// generation, forward or back in time. Both ends are always there, whatever they drew.
    /// </summary>
    public static IReadOnlyList<Game> Route(Game from, Game to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        var way = Math.Sign(to.Generation - from.Generation);
        var route = new List<Game> { from };
        for (var generation = from.Generation + way; way != 0 && generation != to.Generation; generation += way)
            route.Add(ByKey(Milestones[generation - 1])!);
        route.Add(to);
        return route;
    }

    /// <summary>
    /// The PokeAPI file stem of a look: the species, or the form's own Pokémon id. A first form can
    /// have an id of its own too: Maushold's plain 925 is the family of four, its first form the three.
    /// </summary>
    public static string Stem(SpriteLook look) =>
        SpriteCatalog.Entries.TryGetValue(SpriteCatalog.TableKey(look), out var entry) && entry.HomeStem is { } stem
        && (look.Form != 0 || stem.All(char.IsAsciiDigit))
            ? stem
            : look.Species.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Whether the species draws its females apart (HOME's art says so for every game that does).</summary>
    public static bool HasFemaleArt(SpriteLook look) =>
        SpriteCatalog.Entries.TryGetValue(SpriteCatalog.TableKey(look), out var entry) && entry.Home.HasFlag(SpriteCatalog.Variants.Female);

    /// <summary>The file under "sprites/pokemon/versions/", and its name in the on-device cache.</summary>
    public static (string Path, string CacheName) File(Game game, SpriteLook look)
    {
        var stem = Stem(look);
        var shiny = look.Shiny && game.HasShiny;
        var female = look.Traits.Female && game.HasFemale && HasFemaleArt(look) && game.Holds(stem, female: true);
        var path = $"{game.Folder}/{(game.Transparent ? "transparent/" : "")}{(shiny ? "shiny/" : "")}{(female ? "female/" : "")}{stem}.{game.Extension}";
        return (path, $"{game.Key}-{stem}{(female ? "-f" : "")}{(shiny ? "-s" : "")}.{game.Extension}");
    }

    /// <summary>
    /// The game a Pokémon comes from, by the name of the game it was caught or kept in; ROM hacks
    /// fall back to their generation's main game.
    /// </summary>
    public static Game? Own(string? sourceName, int generation)
    {
        var name = sourceName ?? "";
        bool Has(string word) => name.Contains(word, StringComparison.OrdinalIgnoreCase);
        var key =
            Has("Brilliant") || Has("Shining") ? "bdsp"
            : Has("Arceus") ? "pla"
            : Has("Z-A") ? "za"
            : Has("Let's Go") ? "lgpe"
            : Has("Champions") ? "champions"
            : Has("Scarlet") || Has("Violet") ? "sv"
            : Has("Sword") || Has("Shield") ? "swsh"
            : Has("Sun") || Has("Moon") ? "usum"
            : Has("Omega") || Has("Alpha") ? "oras"
            : Has("X / Y") || name.Equals("X", StringComparison.OrdinalIgnoreCase) || name.Equals("Y", StringComparison.OrdinalIgnoreCase) ? "xy"
            : Has("FireRed") || Has("LeafGreen") ? "frlg"
            : Has("HeartGold") || Has("SoulSilver") ? "hgss"
            : Has("Yellow") ? "yellow"
            : Has("Red") || Has("Blue") || Has("Green") ? "rb"
            : Has("Crystal") ? "crystal"
            : Has("Gold") ? "gold"
            : Has("Silver") ? "silver"
            : Has("Emerald") ? "emerald"
            : Has("Ruby") || Has("Sapphire") ? "rs"
            : Has("Platinum") ? "pt"
            : Has("Diamond") || Has("Pearl") ? "dp"
            : Has("Black") || Has("White") ? "bw"
            : null;
        // Radical Red, Elite Redux, Soul Gold and Crystal Advance are Generation 3 hacks, whatever their name holds.
        if (generation is >= 3 and <= 6 && key is "rb" or "yellow" or "crystal" or "gold" or "silver") key = null;
        key ??= generation switch
        {
            1 => "rb",
            2 => "crystal",
            3 => "emerald",
            4 => "pt",
            5 => "bw",
            6 => "oras",
            7 => "usum",
            8 => "swsh",
            9 => "sv",
            _ => null,
        };
        return ByKey(key);
    }
}
