using PKForge.Domain.Achievements;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Facts from each source: the National Pokédex, the Bank and its byte facts, the shelf,
/// the Item Bank and the park's stores, each with what counts and what does not.</summary>
public sealed class AchievementSourcesTests
{
    private static readonly DateTimeOffset Day1 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static BankEntry Entry(int species, bool shiny = false, string source = "HeartGold", int form = 0) =>
        new(Guid.NewGuid(), 0, 0, new BankEntryInfo(species, form, shiny, $"Mon{species}", 50, 4, source, "PK4"), Day1);

    private static BankMonFacts Mon(int ball = 4, bool egg = false, bool fateful = false, int origin = 4, int format = 4, int version = 7,
        int ribbons = 0, bool champion = false) => new(egg, ball, fateful, origin, format, version, ribbons, champion, "Lyra");

    [Fact]
    public void The_dex_counts_every_game_but_the_ones_left_out()
    {
        var book = new NationalDexBook();
        NationalDex.Merge(book, new("g1|RED|1", "Red", 1), SaveDexDigest.From([], [1, 2], [(201, 3)]), Day1);
        NationalDex.Merge(book, new("g2|GOLD|2", "Gold", 2), SaveDexDigest.From([], [152], [(201, 5)]), Day1);
        NationalDex.Merge(book, new("g3|MAY|3", "Ruby", 3), SaveDexDigest.From([300], [], []), Day1);
        NationalDex.Exclude(book, "g2|GOLD|2");

        var facts = AchievementSources.WithDex(AchievementFacts.Empty, book);
        Assert.Equal([1, 2, 201], facts.DexCaught.Order()); // seen is not caught; Gold was left out
        Assert.Equal([SaveDexDigest.FormKey(201, 3)], facts.FormsHeld);
    }

    [Fact]
    public void The_bank_counts_species_shinies_and_sources_and_leaves_eggs_out()
    {
        var pikachu = Entry(25, shiny: true);
        var egg = Entry(133, source: "Emerald");
        var mewtwo = Entry(150, source: "Red");
        var facts = AchievementSources.WithBank(AchievementFacts.Empty, [pikachu, egg, mewtwo],
            new Dictionary<Guid, BankMonFacts> { [pikachu.Id] = Mon(), [egg.Id] = Mon(egg: true), [mewtwo.Id] = Mon(ball: 1) });

        Assert.Equal(3, facts.BankTotal);
        Assert.Equal([25, 150], facts.BankSpecies.Order());
        Assert.Equal((1, true), (facts.BankShinies, facts.BankShinySpecies.SetEquals([25])));
        Assert.Equal(["HeartGold", "Red"], facts.BankSources.Order());
        Assert.Equal([1, 4], facts.Balls.Order());
    }

    [Fact]
    public void Byte_facts_give_events_ribbons_origins_and_the_secrets()
    {
        var mew = Entry(151);
        var oldMew = Entry(151, source: "Pokémon Bank");
        var gyarados = Entry(130, shiny: true);
        var plainGyarados = Entry(130, shiny: true, source: "Platinum");
        var stored = new Dictionary<Guid, BankMonFacts>
        {
            [mew.Id] = Mon(fateful: true, origin: 3, format: 3, version: 2),
            [oldMew.Id] = Mon(origin: 1, format: 7, version: 35, ribbons: 12, champion: true),
            [gyarados.Id] = Mon(version: BankMonFacts.SoulSilver, ribbons: 41),
            [plainGyarados.Id] = Mon(version: 12),
        };
        var facts = AchievementSources.WithBank(AchievementFacts.Empty, [mew, oldMew, gyarados, plainGyarados], stored);

        Assert.Equal([151], facts.EventSpecies);
        Assert.Equal((true, 41, 6), (facts.ChampionRibbon, facts.MostRibbons, facts.OldestGap));
        Assert.True(facts.GenOneMew);
        Assert.True(facts.HgssShinyGyarados);
    }

    [Fact]
    public void Byte_facts_give_held_items_and_moves_by_species()
    {
        var gengar = Entry(94, shiny: true);
        var groudon = Entry(383);
        var oldGroudon = Entry(383, source: "Ruby");
        var rayquaza = Entry(384);
        var egg = Entry(94, shiny: true);
        var stored = new Dictionary<Guid, BankMonFacts>
        {
            [gengar.Id] = Mon(format: 6, origin: 6) with { HeldItem = AchievementCatalog.Gengarite },
            [groudon.Id] = Mon(format: 4) with { HeldItem = AchievementCatalog.RedOrb },
            // A Gen 3 format's item number is the game's own: it never counts as a national one.
            [oldGroudon.Id] = Mon(format: 3, origin: 3) with { HeldItem = AchievementCatalog.BlueOrb },
            [rayquaza.Id] = Mon(format: 6, origin: 6) with { Move1 = 337, Move3 = AchievementCatalog.DragonAscent },
            [egg.Id] = Mon(egg: true, format: 6) with { HeldItem = 1, Move1 = 33 },
        };
        var facts = AchievementSources.WithBank(AchievementFacts.Empty, [gengar, groudon, oldGroudon, rayquaza, egg], stored);

        Assert.Equal([AchievementFacts.Pair(94, 656), AchievementFacts.Pair(383, 534)], facts.BankHolding.OrderBy(k => k & 0xFFFF));
        Assert.Equal([AchievementFacts.Pair(94, 656)], facts.BankShinyHolding);
        Assert.Equal([AchievementFacts.Pair(384, 337), AchievementFacts.Pair(384, 620)], facts.BankMoves.Order());
        Assert.False(facts.XdShadowLugia);
    }

    [Theory]
    [InlineData(249, BankMonFacts.ColosseumXD, 3, true, true)]   // XD's Shadow Lugia, purified, in any later format
    [InlineData(249, BankMonFacts.ColosseumXD, 3, false, false)] // no fateful encounter: not proven
    [InlineData(249, 1, 3, true, false)]                          // the 10th anniversary Lugia (Ruby, fateful)
    [InlineData(249, 7, 4, true, false)]                          // a HeartGold Lugia
    [InlineData(250, BankMonFacts.ColosseumXD, 3, true, false)]   // another species from the same disc
    public void Only_XD_s_Shadow_Lugia_is_taken_for_it(int species, int version, int origin, bool fateful, bool expected)
    {
        var lugia = Entry(species, source: "Pokémon XD");
        var facts = AchievementSources.WithBank(AchievementFacts.Empty, [lugia],
            new Dictionary<Guid, BankMonFacts> { [lugia.Id] = Mon(fateful: fateful, origin: origin, format: 8, version: version) });
        Assert.Equal(expected, facts.XdShadowLugia);
    }

    [Fact]
    public void Without_their_byte_facts_the_secrets_stay_hidden()
    {
        var mew = Entry(151);
        var gyarados = Entry(130, shiny: true);
        var facts = AchievementSources.WithBank(AchievementFacts.Empty, [mew, gyarados],
            new Dictionary<Guid, BankMonFacts> { [mew.Id] = Mon(origin: 3, format: 3), [gyarados.Id] = Mon(version: 12) });

        Assert.False(facts.GenOneMew);
        Assert.False(facts.HgssShinyGyarados);
        Assert.Empty(facts.EventSpecies);
        Assert.Equal(0, facts.OldestGap);
        // An entry the cache could not read counts in the index's facts, never in the byte ones.
        var unread = AchievementSources.WithBank(AchievementFacts.Empty, [Entry(25)], new Dictionary<Guid, BankMonFacts>());
        Assert.Equal([25], unread.BankSpecies);
        Assert.Empty(unread.Balls);
    }

    private static DetectedSave Save(string label, int generation, bool copy = false, bool hidden = false, SaveFormat format = SaveFormat.Auto) =>
        new($"doc:{label}", $"{label}.sav", label, EmulatorKind.RetroArch, false, Day1, generation, IsCopy: copy,
            Guess: new SaveIdentityGuess(label, SaveLayoutFamily.Other, format),
            Identity: hidden ? new ResolvedSaveIdentity(label, label, null, null, format, false, IsHidden: true) : null);

    [Fact]
    public void The_shelf_counts_generations_consoles_and_hacks_but_not_copies_or_hidden_saves()
    {
        var facts = AchievementSources.WithShelf(AchievementFacts.Empty,
        [
            Save("Pokémon Red", 1), Save("Pokémon Emerald", 3), Save("Pokémon Platinum", 4), Save("Pokémon X", 6),
            Save("Pokémon Let's Go, Pikachu!", 7), Save("Pokémon Black", 5, copy: true), Save("Pokémon Sword", 8, hidden: true),
            Save("Unbound", 3, format: SaveFormat.Unbound),
        ]);

        Assert.Equal([1, 3, 4, 6, 7], facts.ShelfGenerations.Order());
        Assert.Equal(["3DS", "DS", "GBA", "Game Boy", "Switch"], facts.ShelfPlatforms.Order(StringComparer.Ordinal));
        Assert.True(facts.ShelfRomHack);
        Assert.False(AchievementSources.WithShelf(AchievementFacts.Empty, [Save("Pokémon Red", 1)]).ShelfRomHack);
    }

    [Theory]
    [InlineData(3, 3, 1, 1)]     // a Japanese Ruby Pokémon, still a PK3
    [InlineData(4, 8, 11, 11)]   // Latin American Spanish (Legends: Z-A), in a later format
    [InlineData(1, 1, 2, 0)]     // Generation I: no language is kept
    [InlineData(2, 2, 1, 0)]     // Generation II: Japanese or not is a guess
    [InlineData(1, 7, 2, 0)]     // a Virtual Console transfer: the language was filled in on the way
    [InlineData(2, 8, 5, 0)]
    [InlineData(5, 5, 0, 0)]     // none recorded
    [InlineData(5, 5, 6, 0)]     // the unused 6
    [InlineData(9, 9, 12, 0)]    // past the known languages
    public void Only_a_language_the_bytes_can_be_trusted_on_counts(int origin, int format, int language, int expected)
    {
        var mon = Entry(25);
        var facts = AchievementSources.WithBank(AchievementFacts.Empty, [mon],
            new Dictionary<Guid, BankMonFacts> { [mon.Id] = Mon(origin: origin, format: format) with { Language = language } });
        Assert.Equal(expected == 0 ? [] : [expected], facts.BankLanguages.Order());
    }

    [Fact]
    public void Globetrotter_counts_each_language_once_and_leaves_eggs_and_unread_bytes_out()
    {
        var entries = new List<BankEntry>();
        var stored = new Dictionary<Guid, BankMonFacts>();
        foreach (var language in new[] { 1, 2, 3, 4, 5, 7, 8, 9, 10, 2, 2 })
        {
            var entry = Entry(25);
            entries.Add(entry);
            stored[entry.Id] = Mon(origin: 6, format: 7) with { Language = language };
        }
        var egg = Entry(25);
        entries.Add(egg);
        stored[egg.Id] = Mon(egg: true, origin: 9, format: 9) with { Language = 11 };
        entries.Add(Entry(25)); // bytes not read yet: nothing

        var globetrotter = AchievementCatalog.Find("bank-globetrotter")!;
        var facts = AchievementSources.WithBank(AchievementFacts.Empty, entries, stored);
        Assert.Equal(9, AchievementRules.Value(globetrotter, facts));

        var zA = Entry(25);
        entries.Add(zA);
        stored[zA.Id] = Mon(origin: 9, format: 9) with { Language = 11 };
        Assert.Equal(10, AchievementRules.Value(globetrotter, AchievementSources.WithBank(AchievementFacts.Empty, entries, stored)));
    }

    [Fact]
    public void Retro_soul_asks_for_both_game_boys_on_the_shelf_and_copies_do_not_count()
    {
        var retro = AchievementCatalog.Find("explore-retro-soul")!;
        AchievementFacts Shelf(params DetectedSave[] saves) => AchievementSources.WithShelf(AchievementFacts.Empty, saves);

        Assert.Equal(2, AchievementRules.Value(retro, Shelf(Save("Pokémon Red", 1), Save("Pokémon Crystal", 2))));
        Assert.Equal(1, AchievementRules.Value(retro, Shelf(Save("Pokémon Red", 1), Save("Pokémon Crystal", 2, copy: true))));
        Assert.Equal(1, AchievementRules.Value(retro, Shelf(Save("Pokémon Yellow", 1), Save("Pokémon Gold", 2, hidden: true))));
        Assert.Equal(1, AchievementRules.Value(retro, Shelf(Save("Pokémon Gold", 2), Save("Pokémon Silver", 2), Save("Pokémon Emerald", 3))));
    }

    [Fact]
    public void The_item_bank_counts_kinds_with_something_banked()
    {
        var items = new ItemBank([new(ItemBankKeys.Item(298), "Flame Plate", 1, []), new(ItemBankKeys.Item(1), "Master Ball", 0, [])]);
        Assert.Equal([ItemBankKeys.Item(298)], AchievementSources.WithItems(AchievementFacts.Empty, items).ItemKeys);
    }

    [Fact]
    public void The_park_gives_its_treasures_and_the_most_faithful_friend()
    {
        ParkWildFriend Friend(int visits) => new($"k{visits}", "Eevee", 133, 0, false, [], ParkPersonality.Bold, "Lyra", "HeartGold", Day1, 3, visits);
        var facts = AchievementSources.WithPark(AchievementFacts.Empty, ["a Nugget", "a worm", " "], [Friend(2), Friend(6)]);

        Assert.Equal(["a Nugget", "a worm"], facts.Treasures.Order());
        Assert.Equal(6, facts.FriendVisits);
        Assert.Equal(1, AchievementRules.Value(AchievementCatalog.Find("park-archaeologist")!, facts));
        Assert.Equal(0, AchievementSources.WithPark(AchievementFacts.Empty, [], []).FriendVisits);
    }

    [Fact]
    public void Each_source_replaces_only_its_own_facts()
    {
        var facts = AchievementFacts.Empty with { Steps = 5, DexCaught = new HashSet<int> { 1 }, ShelfRomHack = true };
        var after = AchievementSources.WithBank(facts, [], new Dictionary<Guid, BankMonFacts>());
        Assert.Equal((5L, 1, true), (after.Steps, after.DexCaught.Count, after.ShelfRomHack));
    }
}
