using System.Text.RegularExpressions;
using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>A picture the app asks for by name and doesn't find is left out without a word: every name must have its file.</summary>
public sealed partial class BundledPicturesTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln"))) directory = directory.Parent;
        return directory!.FullName;
    }

    private static HashSet<string> Pictures(params string[] folder) =>
        Directory.EnumerateFiles(Path.Combine([Root, "src", "PKForge.App", "Resources", .. folder]), "*.png").Select(file => Path.GetFileNameWithoutExtension(file)!).ToHashSet(StringComparer.Ordinal);

    // ── The games ──────────────────────────────────────────────────────────

    /// <summary>What the retail games are called on the shelf.</summary>
    private static readonly string[] Retail =
    [
        "Red", "Blue", "Blue [INT]/Green [JP]", "Blue [JP]", "Yellow", "Gold", "Silver", "Crystal", "Ruby", "Sapphire", "Ruby / Sapphire", "Emerald",
        "FireRed", "LeafGreen", "FireRed / LeafGreen", "Colosseum", "XD: Gale of Darkness", "Box: Ruby & Sapphire", "Diamond", "Pearl", "Diamond / Pearl",
        "Platinum", "HeartGold", "SoulSilver", "Black", "White", "Black 2", "White 2", "X", "Y", "Omega Ruby", "Alpha Sapphire", "Sun", "Moon",
        "Ultra Sun", "Ultra Moon", "Let's Go, Pikachu!", "Let's Go, Eevee!", "Sword", "Shield", "Brilliant Diamond", "Shining Pearl",
        "Legends: Arceus", "Scarlet", "Violet", "Legends: Z-A",
    ];

    /// <summary>What the gifts call the games they are for, where it is not the shelf's name.</summary>
    private static readonly string[] Gifts = ["Let's Go Pikachu", "Let's Go Eevee", "Legends Arceus", "Legends Z-A"];

    private static readonly string[] Hacks =
    [
        "Unbound", "Radical Red", "GS Chronicles", "Recharged Yellow", "Quetzal", "Heart and Soul", "Heart and Soul 2.0", "Perfect Emerald",
        "Team Rocket Edition", "Emerald Exceeded", "Emerald Enhanced", "Lazarus", "Lucid", "Soul Gold", "Origin HeartGold", "Elite Redux", "Fire Red Extended",
        "Crystal Advance Redux", "Boundless Black 2", "Black Pearl Emerald", "Fire Emerald", "R.O.W.E.", "Luminescent Platinum", "Compass", "Emerald EX", "Emerald Seaglass",
    ];

    /// <summary>Those nobody drew a logo of: the card writes their name.</summary>
    private static readonly string[] NoLogo = ["black-pearl-emerald", "emerald-ex", "emerald-seaglass", "fire-emerald", "perfect-emerald", "soul-gold"];

    /// <summary>Those without a banner.</summary>
    private static readonly string[] NoBanner =
    [
        "black-pearl-emerald", "boundless-black-2", "box--ruby---sapphire", "colosseum", "crystal-advance-redux", "elite-redux", "emerald-enhanced", "emerald-ex",
        "emerald-exceeded", "emerald-seaglass", "fire-emerald", "fire-red-extended", "gs-chronicles", "heart-and-soul", "lazarus", "let-s-go-eevee", "let-s-go-pikachu",
        "lucid", "origin-heartgold", "perfect-emerald", "quetzal", "radical-red", "recharged-yellow", "rowe", "soul-gold", "team-rocket-edition",
    ];

    /// <summary>The files a label can be shown by, the first one there is used: a pair falls back on its first game.</summary>
    private static string[] FilesOf(string name) => name.Split(" / ") is [var first, _] ? [HeroFocus.SlugOf(name), HeroFocus.SlugOf(first)] : [HeroFocus.SlugOf(name)];

    private static void EveryGameHasIts(string folder, string[] without, Func<string, string>? named = null)
    {
        var there = Pictures(folder);
        string[][] games = [.. Retail.Concat(Gifts).Concat(Hacks).Select(name => FilesOf(named is null ? name : named(name)))];
        Assert.Equal(without.Order(StringComparer.Ordinal), games.Where(files => !files.Any(there.Contains)).Select(files => files[0]).Distinct().Order(StringComparer.Ordinal));
        // A picture no game leads to is one whose name went wrong.
        Assert.Empty(there.Except(games.SelectMany(files => files)));
    }

    [Fact]
    public void Every_game_has_its_cartridge() => EveryGameHasIts("GameArt", []);

    [Fact]
    public void Every_game_has_its_logo_but_those_known_to_have_none() => EveryGameHasIts("GameLogo", NoLogo);

    [Fact]
    public void Every_game_has_its_banner_but_those_known_to_have_none() =>
        EveryGameHasIts("GameHero", NoBanner, name => HeroFocus.BannerOf(name).Replace("Pokémon ", "", StringComparison.Ordinal));

    /// <summary>The games the player can choose for a save are all in the lists above.</summary>
    [Fact]
    public void No_choice_of_a_save_is_left_out_of_these_lists()
    {
        var known = Retail.Concat(Hacks).ToHashSet(StringComparer.Ordinal);
        // The one game without any picture.
        known.Add("Battle Revolution");
        var asked = Enum.GetValues<SaveLayoutFamily>().Where(family => family != SaveLayoutFamily.Other).SelectMany(family => SaveIdentityRules.ChoicesFor(family, ""))
            .Select(choice => choice.ArtLabel).OfType<string>().Select(label => label.Replace("Pokémon ", "", StringComparison.Ordinal));
        Assert.Empty(asked.Except(known));
    }

    // ── The icons ──────────────────────────────────────────────────────────

    [GeneratedRegex("""new\("[^"]+", "(?<file>[^"]+)\.png", """)]
    private static partial Regex CatalogEntry();

    [GeneratedRegex("""
        "(?<name>(?:art|px|gi|icon|emu)_[a-z0-9_]+)(?:\.png)?"
        """)]
    private static partial Regex IconName();

    [GeneratedRegex("""
        "(?<name>(?:key|tab|hero)_[a-z0-9_]+)"
        """)]
    private static partial Regex DesignName();

    private static IEnumerable<string> Sources() => new[] { "PKForge.App", "PKForge.Chrome" }
        .SelectMany(project => Directory.EnumerateFiles(Path.Combine(Root, "src", project), "*.cs", SearchOption.AllDirectories))
        .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [Fact]
    public void Every_icon_of_the_catalog_has_its_file()
    {
        var files = CatalogEntry().Matches(File.ReadAllText(Path.Combine(Root, "src", "PKForge.Chrome", "PksmIconCatalog.cs"))).Select(match => match.Groups["file"].Value).ToList();
        Assert.InRange(files.Count, 100, 1000);
        // The build makes the ribbon from PKHeX's art.
        Assert.Empty(files.Append("px_warning").Except(Pictures("UI", "pksm")).Except(["ribbon_award"]));
    }

    [Fact]
    public void Every_icon_and_every_key_named_in_the_code_has_its_file()
    {
        var (icons, design) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (var text in Sources().Select(File.ReadAllText))
        {
            icons.UnionWith(IconName().Matches(text).Select(match => match.Groups["name"].Value));
            design.UnionWith(DesignName().Matches(text).Select(match => match.Groups["name"].Value));
        }
        Assert.Contains("px_game", icons);
        Assert.Contains("key_a", design);
        Assert.Empty(icons.Except(Pictures("UI", "pksm")));
        Assert.Empty(design.Except(Pictures("UI", "design")));
    }
}
