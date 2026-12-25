namespace PKForge.Domain;

/// <summary>
/// Where the subject of a game's banner stands, from its left edge (0) to its right one (1). The
/// banners are three times wider than high: a window onto one has to know where to look.
/// </summary>
public static class HeroFocus
{
    private const string Prefix = "Pokémon ";

    private static readonly Dictionary<string, float> Places = new(StringComparer.Ordinal)
    {
        ["alpha-sapphire"] = .47f, ["black"] = .85f, ["black-2"] = .83f, ["blue--int--green--jp-"] = .72f, ["blue--jp-"] = .72f,
        ["brilliant-diamond"] = .31f, ["compass"] = .36f, ["crystal"] = .65f, ["diamond"] = .42f, ["emerald"] = .52f, ["firered"] = .64f,
        ["gold"] = .73f, ["heartgold"] = .5f, ["leafgreen"] = .71f, ["legends--arceus"] = .47f, ["legends--z-a"] = .83f,
        ["let-s-go--eevee-"] = .5f, ["let-s-go--pikachu-"] = .5f, ["luminescent-platinum"] = .52f, ["moon"] = .82f, ["omega-ruby"] = .59f,
        ["pearl"] = .79f, ["platinum"] = .485f, ["red"] = .66f, ["ruby"] = .43f, ["sapphire"] = .42f, ["scarlet"] = .32f, ["shield"] = .58f,
        ["shining-pearl"] = .74f, ["silver"] = .75f, ["soulsilver"] = .42f, ["sun"] = .37f, ["sword"] = .42f, ["ultra-moon"] = .55f,
        ["ultra-sun"] = .72f, ["unbound"] = .5f, ["violet"] = .7f, ["white"] = .76f, ["white-2"] = .46f, ["x"] = .64f,
        ["xd--gale-of-darkness"] = .5f, ["y"] = .64f, ["yellow"] = .33f,
    };

    /// <summary>The middle for a game whose banner was not looked at, or that has none.</summary>
    /// <param name="artLabel">The game's name, as its pictures are asked for ("Pokémon Platinum", "FireRed / LeafGreen").</param>
    public static float Of(string? artLabel)
    {
        if (string.IsNullOrEmpty(artLabel)) return .5f;
        artLabel = BannerOf(artLabel);
        var name = artLabel.StartsWith(Prefix, StringComparison.Ordinal) ? artLabel[Prefix.Length..] : artLabel;
        // Two games the save can't tell apart show the first one's picture.
        return Places.TryGetValue(SlugOf(name), out var at) || Places.TryGetValue(SlugOf(name.Split(" / ")[0]), out at) ? at : .5f;
    }

    /// <summary>The name a game's banner is kept under: Blue and the Japanese Green had the same box, kept once.</summary>
    public static string BannerOf(string artLabel) => artLabel is "Pokémon Blue" or "Blue" ? "Pokémon Blue [INT]/Green [JP]" : artLabel;

    /// <summary>A game's name as its pictures' file is called.</summary>
    public static string SlugOf(string name) => name switch
    {
        // Names whose plain slug is awkward share one picture with their family.
        "Heart and Soul 2.0" => "heart-and-soul",
        "R.O.W.E." => "rowe",
        "Legends Arceus" => "legends--arceus",
        "Legends Z-A" => "legends--z-a",
        _ => string.Concat(name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')),
    };
}
