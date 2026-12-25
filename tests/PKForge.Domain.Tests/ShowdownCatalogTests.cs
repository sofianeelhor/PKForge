using System.Buffers.Binary;
using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class ShowdownCatalogTests
{
    [Theory]
    [InlineData(6, 0, false, "showdown/front/charizard.png")]
    [InlineData(6, 1, true, "showdown/front-shiny/charizard-megax.png")]
    [InlineData(201, 2, false, "showdown/front/unown-c.png")]
    [InlineData(201, 26, false, "showdown/front/unown-exclamation.png")]
    [InlineData(172, 1, false, "showdown/front/pichu-spikyeared.png")]
    [InlineData(978, 3, true, "showdown/front-shiny/tatsugiri-curlymega.png")]
    public void FrontsResolveToTheFormsOwnSprite(int species, int form, bool shiny, string path) =>
        Assert.Equal(path, ShowdownCatalog.FrontPath(new SpriteLook(species, form, shiny)));

    [Fact]
    public void AFormShowdownDoesNotKnowReturnsNullSoPkhexArtIsUsed() =>
        Assert.Null(ShowdownCatalog.FrontPath(new SpriteLook(6, 99, false)));

    /// <summary>Twenty Megas, the cosplay Pikachu and six females have a large picture like the others.</summary>
    [Fact]
    public void EveryFormHasALargePictureNormalAndShiny()
    {
        var bare = ShowdownCatalog.Entries.Where(pair => pair.Value is not { Front: true, ShinyFront: true }).Select(pair => pair.Key).ToArray();
        Assert.Empty(bare);
        // Every form anyone has drawn is in the table (nobody has Koraidon's and Miraidon's riding builds, which no game stores).
        var unknown = SpriteCatalog.Entries.Where(pair => pair.Value.HomeStem is not null && pair.Key.Split('-') is [_, var form] && int.TryParse(form, out _))
            .Select(pair => pair.Key).Except(ShowdownCatalog.Entries.Keys);
        Assert.Empty(unknown);
    }

    [Fact]
    public void IconCellsFollowTheSheetGrid()
    {
        // Pikachu is icon 25: row 2, column 1 of the 12-wide sheet.
        Assert.Equal(new SheetCell(40, 60, 40, 30), ShowdownCatalog.IconCell(new SpriteLook(25, 0, false)));
        // Mega Charizard X has its own icon, not Charizard's.
        Assert.Equal(1321, ShowdownCatalog.For(new SpriteLook(6, 1, false))!.Icon);
    }

    /// <summary>Showdown's plain Vivillon and Minior icons are the Meadow Pattern and the Red Core,
    /// not the forms PKHeX numbers 0.</summary>
    [Theory]
    [InlineData(666, 0, 1111)] // Icy Snow
    [InlineData(666, 6, 666)]  // Meadow
    [InlineData(774, 0, 1177)] // Red Meteor
    [InlineData(774, 7, 774)]  // Red Core
    public void TheFirstFormHasItsOwnIconWhenShowdownsPlainIconIsAnotherForm(int species, int form, int icon) =>
        Assert.Equal(icon, ShowdownCatalog.For(new SpriteLook(species, form, false))!.Icon);

    [Fact]
    public void UnknownFormsHaveNoIconSoPkhexArtIsUsed() =>
        Assert.Null(ShowdownCatalog.IconCell(new SpriteLook(6, 99, false)));

    /// <summary>A Gigantamax Pokémon (a ROM hack's held-item form, a dex's Gigantamax entry) is not drawn as its plain form.</summary>
    [Theory]
    [InlineData(6, 0, "charizard-gmax", 1370)]
    [InlineData(849, 1, "toxtricity-gmax", 1389)] // Low Key looks like Amped
    [InlineData(869, 5, "alcremie-gmax", 1393)]   // so does every Alcremie
    [InlineData(892, 0, "urshifu-gmax", 1402)]
    [InlineData(892, 1, "urshifu-rapidstrike-gmax", 1403)]
    public void AGigantamaxHasItsOwnPictureAndIcon(int species, int form, string stem, int icon)
    {
        var look = new SpriteLook(species, form, false, new SpriteTraits(Gigantamax: true));
        Assert.Equal($"showdown/front/{stem}.png", ShowdownCatalog.FrontPath(look));
        Assert.Equal(icon, ShowdownCatalog.For(look)!.Icon);
    }

    [Fact]
    public void PkhexDrawsAGigantamaxTooWhenItIsAskedTo() =>
        Assert.Equal("sprites/b_6-gmax.png", SpriteCatalog.BundledCandidates(new SpriteLook(6, 0, false, new SpriteTraits(Gigantamax: true)))[0].Path);

    /// <summary>A ROM hack's Pokémon PKForge cannot name looked like an empty slot.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnnamedPokemonIsAQuestionMark(bool shiny)
    {
        var look = new SpriteLook(0, 0, shiny);
        Assert.Equal(new SheetCell(0, 0, 40, 30), ShowdownCatalog.IconCell(look));
        Assert.Equal(new SpriteCandidate(ShowdownCatalog.UnknownPath, SpriteFidelity.Unknown), Assert.Single(SpriteCatalog.BundledCandidates(look)));
    }

    [Fact]
    public void CostumesFemalesAndToppingsKeepTheirOwnLook()
    {
        static SheetCell? Cell(int species, int form, SpriteTraits traits) => ShowdownCatalog.IconCell(new SpriteLook(species, form, false, traits));
        // The Gen 6 Rock Star shares its number with the Original Cap.
        Assert.NotEqual(Cell(25, 1, default), Cell(25, 1, new(Cosplay: true)));
        Assert.Equal("showdown/front/pikachu-rockstar.png", ShowdownCatalog.FrontPath(new SpriteLook(25, 1, false, new(Cosplay: true))));
        Assert.NotEqual(Cell(521, 0, default), Cell(521, 0, new(Female: true)));
        // PKHeX draws the icons the sheet has not: female Hippowdon, an Alcremie with a berry.
        Assert.Null(Cell(450, 0, new(Female: true)));
        Assert.Null(Cell(869, 2, new(FormArgument: 1)));
        // Most females share the male's icon; the large picture shows the difference.
        Assert.Equal(Cell(25, 0, default), Cell(25, 0, new(Female: true)));
        Assert.Equal("showdown/front/pikachu-f.png", ShowdownCatalog.FrontPath(new SpriteLook(25, 0, false, new(Female: true))));
    }

    [Theory]
    [InlineData(0, 0, "alcremie")]
    [InlineData(0, 1, "alcremie-berry")]
    [InlineData(3, 3, "alcremie-mintcream-star")]
    [InlineData(8, 6, "alcremie-rainbowswirl-ribbon")]
    public void EveryAlcremieWearsItsSweet(int cream, int sweet, string stem)
    {
        var look = new SpriteLook(SpriteCatalog.Alcremie, cream, false, new SpriteTraits(FormArgument: sweet));
        Assert.Equal($"showdown/front/{stem}.png", ShowdownCatalog.FrontPath(look));
        Assert.Equal($"showdown/front-shiny/{stem}.png", ShowdownCatalog.FrontPath(look with { Shiny = true }));
    }

    [Fact]
    public void AHacksOwnPictureComesFirstAndNeverBecomesAnotherPokemon()
    {
        var look = new SpriteLook(714, 0, true, new SpriteTraits(Own: "rr866"));
        Assert.Equal("showdown/front-shiny/rr866.png", ShowdownCatalog.FrontPath(look));
        Assert.Equal(new SpriteCandidate("showdown/front-shiny/rr866.png", SpriteFidelity.Exact), Assert.Single(SpriteCatalog.BundledCandidates(look)));
        Assert.Empty(BdspIcons.Candidates(look));
        Assert.Empty(VersionSprites.For(look));
        Assert.NotEqual(look.CacheKey, (look with { Traits = default }).CacheKey);
        // Nobody drew this one's shiny: its own picture stays, and says it is not the shiny one.
        var plain = new SpriteLook(593, 0, true, new SpriteTraits(Own: "er2127"));
        Assert.Equal(new SpriteCandidate("showdown/front/er2127.png", SpriteFidelity.ShinyMissing), Assert.Single(SpriteCatalog.BundledCandidates(plain)));
    }

    [Fact]
    public void ABankEntryKeepsItsHackPictureAndOldOnesStillRead()
    {
        var traits = new SpriteTraits(Female: true, Own: "er1026");
        Assert.Equal(traits, System.Text.Json.JsonSerializer.Deserialize<SpriteTraits>(System.Text.Json.JsonSerializer.Serialize(traits)));
        Assert.DoesNotContain("Own", System.Text.Json.JsonSerializer.Serialize(new SpriteTraits(Female: true)), StringComparison.Ordinal);
        Assert.Equal(new SpriteTraits(Female: true), System.Text.Json.JsonSerializer.Deserialize<SpriteTraits>("""{"Female":true,"FormArgument":0,"Cosplay":false,"Gigantamax":false}"""));
    }

    [Fact]
    public void CommentsAndMalformedRowsAreSkipped()
    {
        var map = ShowdownCatalog.Parse(new StringReader("# header\n\n1-0\tbulbasaur\t3\t1\nbroken\trow\n"));
        Assert.Single(map);
        Assert.Equal(new ShowdownCatalog.Entry("bulbasaur", true, true, 1), map["1-0"]);
    }

    [Fact]
    public void EveryCatalogSpriteIsBundledWithTheExactName()
    {
        // Android asset names are case-sensitive and a missing file only shows as PKHeX's art,
        // so a table and folder that drift apart would go unnoticed on the phone.
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "PKForge.sln"))) root = Path.GetDirectoryName(root)!;
        var assets = Path.Combine(root, "src/PKForge.App/Resources/Showdown");
        using var table = new StreamReader(Path.Combine(root, "src/PKForge.Domain/Resources/showdownsprites.tsv"));
        var entries = ShowdownCatalog.Parse(table);
        var fronts = Directory.GetFiles(Path.Combine(assets, "front")).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        var shinies = Directory.GetFiles(Path.Combine(assets, "front-shiny")).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, entry) in entries.Concat(ShowdownCatalog.HackEntries))
        {
            if (entry.Front) Assert.True(fronts.Contains(entry.Stem + ".png"), $"{key}: front/{entry.Stem}.png");
            if (entry.ShinyFront) Assert.True(shinies.Contains(entry.Stem + ".png"), $"{key}: front-shiny/{entry.Stem}.png");
        }

        // The sheet must hold the last icon the table points at (a PNG's size sits at bytes 16-23).
        var header = File.ReadAllBytes(Path.Combine(assets, "icons.png"))[16..24];
        Assert.Equal(ShowdownCatalog.SheetColumns * ShowdownCatalog.IconWidth, BinaryPrimitives.ReadInt32BigEndian(header));
        var rows = entries.Values.Concat(ShowdownCatalog.HackEntries.Values).Max(e => e.Icon) / ShowdownCatalog.SheetColumns + 1;
        Assert.True(rows * ShowdownCatalog.IconHeight <= BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4)));
    }
}
