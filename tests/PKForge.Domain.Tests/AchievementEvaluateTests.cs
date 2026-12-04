using System.Diagnostics;
using PKForge.Domain.Achievements;
using Xunit;
using Xunit.Abstractions;

namespace PKForge.Domain.Tests;

/// <summary>Evaluating facts against the catalog: thresholds, unlocks that never go back, a newer
/// catalog unlocking on what was done before, and one fact that earns and one that just misses
/// for every rule of the catalog.</summary>
public sealed class AchievementEvaluateTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Day1 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day2 = Day1.AddDays(1);

    private static HashSet<int> S(IEnumerable<int> items) => [.. items];
    private static HashSet<string> N(IEnumerable<string> items) => [.. items];
    private static HashSet<int> R(int first, int last) => [.. Enumerable.Range(first, last - first + 1)];
    private static HashSet<int> Except(HashSet<int> set, int gone) { set.Remove(gone); return set; }
    private static HashSet<string> Names(int count, string stem = "Game") => [.. Enumerable.Range(1, count).Select(i => $"{stem} {i}")];
    private static HashSet<int> Forms(int species, int first, int last) => [.. Enumerable.Range(first, last - first + 1).Select(form => SaveDexDigest.FormKey(species, form))];
    private static AchievementPlaythrough Run(string game, int generation, int badges = 0, bool champion = false, int streak = 0) =>
        new($"{game}|{generation}|{badges}", game, generation, badges, champion, streak);
    private static readonly AchievementFacts E = AchievementFacts.Empty;

    private static readonly int[] Legends = [.. SpeciesCategories.Legendary.Order()];
    private static readonly int[] Mythicals = [.. SpeciesCategories.Mythical.Order()];
    private static readonly int[] UltraBeasts = [.. SpeciesCategories.UltraBeast.Order()];
    private static int P(int species, int other) => AchievementFacts.Pair(species, other);
    // Each starter line by one stage: the first, the middle or the last, in turn.
    private static HashSet<int> StarterStages(int skip = -1) =>
        [.. AchievementCatalog.Starters.Where((_, i) => i != skip).Select((first, i) => first + i % 3)];

    /// <summary>For every achievement: facts that earn it, and facts that just miss it.</summary>
    private static readonly Dictionary<string, (AchievementFacts Earns, AchievementFacts Misses)> Fixtures = new()
    {
        ["dex-caught-50"] = (E with { DexCaught = R(1, 50) }, E with { DexCaught = R(1, 49) }),
        ["dex-kanto"] = (E with { DexCaught = R(1, 151) }, E with { DexCaught = Except(R(1, 400), 151) }),
        ["dex-caught-500"] = (E with { DexCaught = R(1, 500) }, E with { DexCaught = R(1, 499) }),
        ["dex-one-region"] = (E with { DexCaught = R(152, 251) }, E with { DexCaught = Except(Except(R(1, 250), 151), 2) }),
        ["dex-national"] = (E with { DexCaught = R(1, 1025) }, E with { DexCaught = Except(R(1, 1025), 1025) }),
        ["bank-species-100"] = (E with { BankSpecies = R(1, 100) }, E with { BankSpecies = R(1, 99), DexCaught = R(1, 500) }),
        ["bank-living-kanto"] = (E with { BankSpecies = R(1, 151) }, E with { BankSpecies = R(2, 400), DexCaught = R(1, 151) }),
        ["bank-living-dex"] = (E with { BankSpecies = R(1, 1025) }, E with { BankSpecies = Except(R(1, 1025), 1), DexCaught = R(1, 1025) }),
        ["forms-50"] = (E with { FormsHeld = Forms(201, 1, 27).Concat(Forms(869, 1, 23)).ToHashSet() }, E with { FormsHeld = Forms(201, 1, 27).Concat(Forms(869, 1, 22)).ToHashSet() }),
        ["unown-all"] = (E with { DexCaught = S([201]), FormsHeld = Forms(201, 1, 27) }, E with { FormsHeld = Forms(201, 1, 27) }),
        ["legends-10"] = (E with { BankSpecies = S([.. Legends.Take(10)]) }, E with { BankSpecies = S([.. Legends.Take(9), .. R(1, 100)]), DexCaught = S([.. Legends]) }),
        ["mythical-all"] = (E with { BankSpecies = S([.. Mythicals]) }, E with { BankSpecies = S([.. Mythicals.Skip(1)]), DexCaught = S([.. Mythicals]) }),
        ["balls-10"] = (E with { Balls = R(1, 10) }, E with { Balls = S([0, .. R(1, 9)]) }),
        ["balls-all"] = (E with { Balls = R(1, 26) }, E with { Balls = Except(R(1, 30), 26) }),
        ["event-first"] = (E with { EventSpecies = S([151]) }, E with { BankSpecies = S([151]) }),
        ["event-25"] = (E with { EventSpecies = R(1, 25) }, E with { EventSpecies = R(1, 24) }),
        ["ribbon-champion"] = (E with { ChampionRibbon = true }, E with { MostRibbons = 39 }),
        ["ribbon-master"] = (E with { MostRibbons = 40 }, E with { MostRibbons = 39, ChampionRibbon = true }),
        ["dex-share-10"] = (E with { DexCaught = R(1, 103) }, E with { DexCaught = R(1, 102), BankSpecies = R(1, 500) }),
        ["dex-share-50"] = (E with { DexCaught = R(500, 1012) }, E with { DexCaught = R(500, 1011), BankSpecies = R(1, 1025) }),

        ["shiny-first"] = (E with { BankShinies = 1 }, E with { BankSpecies = S([25]), BankTotal = 1 }),
        ["shiny-25"] = (E with { BankShinies = 25 }, E with { BankShinies = 24 }),
        ["shiny-100"] = (E with { BankShinies = 100 }, E with { BankShinies = 99 }),
        ["shiny-legend"] = (E with { BankShinySpecies = S([150]) }, E with { BankShinySpecies = S([25, 151]), BankSpecies = S([150]) }),
        ["shiny-kanto"] = (E with { BankShinySpecies = R(1, 151) }, E with { BankShinySpecies = Except(R(1, 300), 1), BankSpecies = R(1, 151) }),
        ["shiny-gengar-gengarite"] = (E with { BankShinyHolding = S([P(94, 656)]) },
            E with { BankHolding = S([P(94, 656)]), BankShinySpecies = S([94]), BankShinyHolding = S([P(94, 1), P(65, 656), P(115, 656)]) }),
        ["shiny-mimikyu"] = (E with { BankShinySpecies = S([778]) }, E with { BankSpecies = S([778]), BankShinySpecies = S([777, 779]) }),
        ["shiny-rayquaza"] = (E with { BankShinySpecies = S([384]) }, E with { BankSpecies = S([384]), BankShinySpecies = S([382, 383]) }),
        ["shiny-altaria"] = (E with { BankShinySpecies = S([334]) }, E with { BankSpecies = S([334]), BankShinySpecies = S([333]) }),
        ["shiny-umbreon"] = (E with { BankShinySpecies = S([197]) }, E with { BankSpecies = S([197]), BankShinySpecies = S([133, 196]) }),
        ["starters-all-shiny"] = (E with { BankShinySpecies = StarterStages() },
            E with { BankShinySpecies = S([.. StarterStages(skip: 26), 915, 25, 133]), BankSpecies = StarterStages() }),
        ["shiny-visitor"] = (E with { ShinyBefriended = 1 }, E with { Befriended = 30 }),

        ["champ-first"] = (E with { Playthroughs = [Run("Red", 1, champion: true)] }, E with { Playthroughs = [Run("Red", 1, badges: 8)] }),
        ["champ-5-games"] = (E with { Playthroughs = [.. Enumerable.Range(1, 5).Select(i => Run($"Game {i}", i, champion: true))] },
            E with { Playthroughs = [Run("HeartGold", 4, champion: true), Run("heartgold", 4, champion: true), .. Enumerable.Range(1, 3).Select(i => Run($"Game {i}", i, champion: true)), Run("Emerald", 3)] }),
        ["champ-every-gen"] = (E with { Playthroughs = [.. Enumerable.Range(1, 9).Select(g => Run($"Game {g}", g, champion: true))] },
            E with { Playthroughs = [.. Enumerable.Range(1, 8).Select(g => Run($"Game {g}", g, champion: true)), Run("Scarlet", 9, badges: 8), Run("Hack", 0, champion: true)] }),
        ["badges-8"] = (E with { Playthroughs = [Run("Red", 1, badges: 8)] }, E with { Playthroughs = [Run("Red", 1, badges: 7), Run("Blue", 1, badges: 7)] }),
        ["badges-16"] = (E with { Playthroughs = [Run("HeartGold", 4, badges: 16)] }, E with { Playthroughs = [Run("HeartGold", 4, badges: 15), Run("Red", 1, badges: 8)] }),
        ["badges-64"] = (E with { Playthroughs = [.. Enumerable.Range(1, 8).Select(i => Run($"Game {i}", 3, badges: 8))] },
            E with { Playthroughs = [.. Enumerable.Range(1, 9).Select(i => Run($"Game {i}", 3, badges: 7))] }),
        ["frontier-50"] = (E with { Playthroughs = [Run("Emerald", 3, streak: 50)] }, E with { Playthroughs = [Run("Emerald", 3, streak: 49), Run("Black", 5, streak: 30)] }),

        ["money-100k"] = (E with { Playthroughs = [Run("Red", 1) with { Money = 100_000 }] },
            E with { Playthroughs = [Run("Red", 1) with { Money = 99_999 }, Run("Blue", 1) with { Money = 99_999 }] }),
        ["money-999k"] = (E with { Playthroughs = [Run("Emerald", 3) with { Money = 999_999 }] },
            E with { Playthroughs = [Run("Emerald", 3) with { Money = 999_998 }, Run("Ruby", 3) with { Money = 500_000 }] }),
        ["money-7m"] = (E with { Playthroughs = [Run("Black", 5) with { Money = 7_777_777 }] },
            E with { Playthroughs = [Run("Black", 5) with { Money = 7_777_776 }, Run("White", 5) with { Money = 7_000_000 }] }),
        ["money-9m"] = (E with { Playthroughs = [Run("X", 6) with { Money = 9_999_999 }] },
            E with { Playthroughs = [Run("X", 6) with { Money = 9_999_998 }, Run("Y", 6) with { Money = 9_999_998 }] }),
        ["money-77m"] = (E with { Playthroughs = [.. Enumerable.Range(1, 7).Select(i => Run($"Game {i}", 7) with { Money = 9_999_999 }), Run("Game 8", 7) with { Money = 7_777_784 }] },
            E with { Playthroughs = [.. Enumerable.Range(1, 7).Select(i => Run($"Game {i}", 7) with { Money = 9_999_999 }), Run("Game 8", 7) with { Money = 7_777_783 }] }),
        // Ten full purses are 99,999,990: an eleventh playthrough brings the last nine.
        ["money-99m"] = (E with { Playthroughs = [.. Enumerable.Range(1, 10).Select(i => Run($"Game {i}", 8) with { Money = 9_999_999 }), Run("Game 11", 8) with { Money = 9 }] },
            E with { Playthroughs = [.. Enumerable.Range(1, 10).Select(i => Run($"Game {i}", 8) with { Money = 9_999_999 }), Run("Game 11", 8) with { Money = 8 }] }),

        ["walker-first"] = (E with { Walks = 1 }, E with { Steps = 50_000 }),
        ["walker-steps-10k"] = (E with { Steps = 10_000 }, E with { Steps = 9_999, Walks = 5 }),
        ["walker-steps-100k"] = (E with { Steps = 100_000 }, E with { Steps = 99_999 }),
        ["walker-steps-1m"] = (E with { Steps = 1_000_000 }, E with { Steps = 999_999 }),
        ["walker-steps-2m"] = (E with { Steps = 2_000_000 }, E with { Steps = 1_999_999 }),
        ["walker-long-walk"] = (E with { LongestWalk = 10_000 }, E with { LongestWalk = 9_999, Steps = 50_000 }),
        ["walker-radar-25"] = (E with { RadarCatches = 25 }, E with { RadarCatches = 24 }),
        ["walker-every-course"] = (E with { CoursesWalked = R(0, 19) }, E with { CoursesWalked = R(0, 18) }),

        ["park-day-1"] = (E with { ParkDays = 1 }, E with { BestBond = 5 }),
        ["park-days-30"] = (E with { ParkDays = 30 }, E with { ParkDays = 29 }),
        ["park-days-100"] = (E with { ParkDays = 100 }, E with { ParkDays = 99 }),
        ["park-days-365"] = (E with { ParkDays = 365 }, E with { ParkDays = 364 }),
        ["park-purist"] = (E with { ParkDays = 30, HardcoreParkDays = 30 }, E with { ParkDays = 100, HardcoreParkDays = 29 }),
        ["park-best-friends"] = (E with { BestBond = 5 }, E with { BestBond = 4 }),
        ["park-inner-circle"] = (E with { FiveHeartResidents = 6, BestBond = 5 }, E with { FiveHeartResidents = 5, BestBond = 5 }),
        ["park-befriend-1"] = (E with { Befriended = 1 }, E with { FriendVisits = 3 }),
        ["park-befriend-25"] = (E with { Befriended = 25 }, E with { Befriended = 24 }),
        ["park-archaeologist"] = (E with { Treasures = N([.. ParkLoot.Treasures]) }, E with { Treasures = N([.. ParkLoot.Treasures.Skip(1), "a worm", "a smooth pebble", "an Oran Berry (a gift from a wild Pidgey)"]) }),

        ["park-night-owl"] = (E with { NightOwlDays = 30 }, E with { NightOwlDays = 29, ParkDays = 100 }),
        ["park-weather-watcher"] = (E with { RealSkies = Enum.GetValues<RealSky>().ToHashSet() },
            E with { RealSkies = new HashSet<RealSky> { RealSky.Sun, RealSky.Rain, RealSky.Storm }, ParkDays = 365 }),

        ["explore-retro-soul"] = (E with { ShelfGenerations = S([1, 2]) },
            E with { ShelfGenerations = S([1, 3, 4, 5, 6, 7, 8, 9]), ShelfPlatforms = N(["Game Boy", "GBA"]) }),
        ["explore-gens-3"] = (E with { ShelfGenerations = S([1, 2, 3]) }, E with { ShelfGenerations = S([3, 4]), ShelfPlatforms = N(["GBA", "DS", "Game Boy"]) }),
        ["explore-gens-9"] = (E with { ShelfGenerations = R(1, 9) }, E with { ShelfGenerations = R(1, 8) }),
        ["explore-platforms-5"] = (E with { ShelfPlatforms = N(["Game Boy", "Game Boy Color", "GBA", "DS", "3DS"]) }, E with { ShelfPlatforms = N(["Game Boy", "GBA", "DS", "3DS"]) }),
        ["explore-romhack"] = (E with { ShelfRomHack = true }, E with { ShelfGenerations = S([3]) }),
        ["explore-old-soul"] = (E with { OldestGap = 5 }, E with { OldestGap = 4 }),

        ["bank-1000"] = (E with { BankTotal = 1_000 }, E with { BankTotal = 999 }),
        ["bank-many-games"] = (E with { BankSources = Names(10) }, E with { BankSources = Names(9) }),
        ["bank-gengar"] = (E with { BankSpecies = S([94]) }, E with { BankSpecies = S([92, 93]), DexCaught = S([94]) }),
        ["bank-mimikyu"] = (E with { BankSpecies = S([778]) }, E with { BankSpecies = S([777, 779]), DexCaught = S([778]) }),
        ["bank-groudon-red-orb"] = (E with { BankHolding = S([P(383, 534)]) },
            E with { BankSpecies = S([383]), BankHolding = S([P(383, 535), P(382, 534), P(383, 0)]) }),
        ["bank-kyogre-blue-orb"] = (E with { BankHolding = S([P(382, 535)]) },
            E with { BankSpecies = S([382]), BankHolding = S([P(382, 534), P(383, 535)]) }),
        ["bank-rayquaza-dragon-ascent"] = (E with { BankMoves = S([P(384, 620)]) },
            E with { BankSpecies = S([384]), BankMoves = S([P(384, 337), P(384, 245), P(6, 620)]) }),
        ["bank-necrozma"] = (E with { BankSpecies = S([800]) }, E with { BankSpecies = S([799, 801]), DexCaught = S([800]) }),
        ["bank-eternatus"] = (E with { BankSpecies = S([890]) }, E with { BankSpecies = S([889, 891]), DexCaught = S([890]) }),
        ["starters-all"] = (E with { BankSpecies = StarterStages() }, E with { BankSpecies = S([.. StarterStages(skip: 0), 25, 133, 151]), DexCaught = StarterStages() }),
        ["ultra-beasts-all"] = (E with { BankSpecies = S([.. UltraBeasts]) }, E with { BankSpecies = S([.. UltraBeasts.Skip(1), 800, 802]), DexCaught = S([.. UltraBeasts]) }),
        ["bank-tin-tower"] = (E with { BankSpecies = S([250, 243, 244, 245]) }, E with { BankSpecies = S([249, 243, 244, 245]), DexCaught = S([250]) }),
        ["bank-shadow-lugia"] = (E with { XdShadowLugia = true }, E with { BankSpecies = S([249]), EventSpecies = S([249]) }),
        ["bank-cloud-pair"] = (E with { BankSpecies = S([334, 905]) }, E with { BankSpecies = S([333, 905, 641, 642, 645]) }),
        ["bank-globetrotter"] = (E with { BankLanguages = S([1, 2, 3, 4, 5, 7, 8, 9, 10, 11]) },
            E with { BankLanguages = S([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12]), BankSources = Names(20) }),
        ["items-100"] = (E with { ItemKeys = N([.. Enumerable.Range(1, 100).Select(ItemBankKeys.Item)]) }, E with { ItemKeys = N([.. Enumerable.Range(1, 99).Select(ItemBankKeys.Item)]) }),

        ["secret-legend"] = (E with { Legends = new HashSet<ParkLegend> { ParkLegend.LakeSpirits } }, E with { ParkDays = 10 }),
        ["secret-all-legends"] = (E with { Legends = Enum.GetValues<ParkLegend>().ToHashSet() }, E with { Legends = Enum.GetValues<ParkLegend>().Skip(1).ToHashSet() }),
        ["secret-old-friend"] = (E with { FriendVisits = 5 }, E with { FriendVisits = 4 }),
        ["secret-best-buddy"] = (E with { BuddyWalk = true }, E with { LongestWalk = 10_000, BestBond = 5 }),
        ["secret-truck"] = (E with { GenOneMew = true }, E with { BankSpecies = S([151]) }),
        ["secret-red-gyarados"] = (E with { HgssShinyGyarados = true }, E with { BankShinySpecies = S([130]) }),
        ["secret-hall-of-origin"] = (E with { BankSpecies = S([493]), ItemKeys = N([.. AchievementCatalog.Plates.Select(ItemBankKeys.Item)]) },
            E with { DexCaught = S([493]), ItemKeys = N([.. AchievementCatalog.Plates.Select(ItemBankKeys.Item)]) }),
    };

    public static TheoryData<string> Ids => [.. AchievementCatalog.All.Select(a => a.Id)];

    [Fact]
    public void Every_rule_of_the_catalog_has_a_fixture()
    {
        Assert.Equal(AchievementCatalog.All.Select(a => a.Id).Order(), Fixtures.Keys.Order());
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Each_rule_earns_on_its_facts_and_misses_just_below(string id)
    {
        var achievement = AchievementCatalog.Find(id)!;
        var (earns, misses) = Fixtures[id];

        Assert.True(AchievementRules.Value(achievement, earns) >= achievement.Target, $"{id} should be earned");
        Assert.True(AchievementRules.Value(achievement, misses) < achievement.Target, $"{id} should not be earned");

        var book = new AchievementBook();
        Assert.Contains(AchievementRules.Evaluate(book, earns, Day1, false).Unlocked, u => u.Definition.Id == id);
        var other = new AchievementBook();
        AchievementRules.Evaluate(other, misses, Day1, false);
        Assert.False(other.Unlocks.ContainsKey(id));
    }

    [Fact]
    public void Progress_is_clamped_to_the_target_and_counts_up_to_it()
    {
        var book = new AchievementBook();
        var facts = E with { Steps = 25_000 };
        var progress = AchievementRules.Progress(book, facts).ToDictionary(p => p.Definition.Id);

        Assert.Equal(10_000, progress["walker-steps-10k"].Value);
        Assert.Equal(25_000, progress["walker-steps-100k"].Value);
        Assert.Equal(.25, progress["walker-steps-100k"].Fraction, 3);
        Assert.False(progress["walker-steps-10k"].Unlocked); // not evaluated yet: progress alone earns nothing
        Assert.Equal(AchievementCatalog.All.Count, progress.Count);
    }

    [Fact]
    public void An_unlock_stays_when_its_facts_fall()
    {
        var book = new AchievementBook();
        var first = AchievementRules.Evaluate(book, E with { BankShinies = 30 }, Day1, hardcore: true);
        Assert.Equal(["shiny-first", "shiny-25"], first.Unlocked.Select(u => u.Definition.Id));
        Assert.True(first.FirstRun);

        // The shinies left the Bank: nothing is taken back, and nothing is earned again.
        var second = AchievementRules.Evaluate(book, E, Day2, hardcore: false);
        Assert.Empty(second.Unlocked);
        Assert.False(second.FirstRun);
        Assert.Equal(Day1.ToUnixTimeSeconds(), book.Unlocks["shiny-25"].At);
        Assert.True(book.Unlocks["shiny-25"].Hardcore);
        var progress = AchievementRules.Progress(book, E).Single(p => p.Definition.Id == "shiny-25");
        Assert.Equal((25, true, true), (progress.Value, progress.Unlocked, progress.Hardcore));
        Assert.Equal(AchievementCatalog.Version, book.CatalogSeen);
    }

    [Fact]
    public void Thresholds_unlock_exactly_at_the_target()
    {
        var book = new AchievementBook();
        Assert.Empty(AchievementRules.Evaluate(book, E with { Steps = 9_999 }, Day1, false).Unlocked);
        Assert.Equal(["walker-steps-10k"], AchievementRules.Evaluate(book, E with { Steps = 10_000 }, Day1, false).Unlocked.Select(u => u.Definition.Id));
        Assert.Equal(["walker-steps-100k", "walker-steps-1m"],
            AchievementRules.Evaluate(book, E with { Steps = 1_500_000 }, Day2, false).Unlocked.Select(u => u.Definition.Id));
    }

    [Fact]
    public void A_newer_catalog_unlocks_on_what_was_done_before_and_says_how_many_came()
    {
        var book = new AchievementBook();
        var facts = E with { BankShinies = 3, ParkDays = 2 };
        AchievementRules.Evaluate(book, facts, Day1, false);
        Assert.Equal(AchievementCatalog.Version, book.CatalogSeen);

        const int Next = AchievementCatalog.Version + 1;
        AchievementDefinition[] grown =
        [
            .. AchievementCatalog.All,
            new("shiny-3", AchievementCategory.Shiny, AchievementTier.Bronze, AchievementKind.Collection, "Three Sparkles", "Keep 3 shinies.", false, 3, f => f.BankShinies, "shiny-charm", Since: Next),
            new("park-days-5", AchievementCategory.Pokepark, AchievementTier.Bronze, AchievementKind.Activity, "Five Days", "Five full days.", false, 5, f => f.ParkDays, "park-ball", Since: Next),
        ];
        var result = AchievementRules.Evaluate(book, facts, Day2, false, grown);

        Assert.Equal(["shiny-3"], result.Unlocked.Select(u => u.Definition.Id));
        Assert.Equal((2, 1, false), (result.NewInCatalog, result.NewAlreadyEarned, result.FirstRun));
        Assert.Equal(Next, book.CatalogSeen);
        Assert.Equal(Next, book.Unlocks["shiny-3"].CatalogVersion);
        // Said once: the next evaluation of the same catalog says nothing.
        Assert.True(AchievementRules.Evaluate(book, facts, Day2, false, grown).IsEmpty);
    }

    [Fact]
    public void A_retired_achievement_is_no_longer_earned_but_still_shown_when_it_was()
    {
        AchievementDefinition[] catalog =
        [
            new("old-one", AchievementCategory.Bank, AchievementTier.Bronze, AchievementKind.Collection, "Old One", "Gone now.", false, 1, f => f.BankTotal, "storage-key", Retired: true),
            new("kept-one", AchievementCategory.Bank, AchievementTier.Bronze, AchievementKind.Collection, "Kept One", "Still here.", false, 1, f => f.BankTotal, "storage-key"),
        ];
        var fresh = new AchievementBook();
        AchievementRules.Evaluate(fresh, E with { BankTotal = 5 }, Day1, false, catalog);
        Assert.Equal(["kept-one"], fresh.Unlocks.Keys);
        Assert.Equal(["kept-one"], AchievementRules.Progress(fresh, E, catalog).Select(p => p.Definition.Id));

        var earnedBefore = new AchievementBook { Unlocks = { ["old-one"] = new AchievementUnlock { At = 1 } } };
        Assert.Equal(["old-one", "kept-one"], AchievementRules.Progress(earnedBefore, E, catalog).Select(p => p.Definition.Id));
    }

    [Fact]
    public void Evaluation_stays_cheap_on_a_full_collection()
    {
        var ledger = new ActivityLedger();
        for (var i = 0; i < 2_000; i++) ledger.Walks[$"walk:{i}"] = new AchievementWalk { Course = i % 20, Steps = 3_000 + i, Catches = 1, Hearts = i % 6 };
        for (var d = 0; d < 1_000; d++) ledger.ParkDays[AchievementRules.DayKey(new DateOnly(2026, 1, 1).AddDays(d))] = d % 2 == 0;
        for (var r = 0; r < 200; r++) ledger.BondHigh[$"resident-{r}"] = r % 6;
        for (var p = 0; p < 300; p++) ledger.Playthroughs[$"g{p % 9 + 1}|T|{p}"] = new AchievementPlaythroughRecord { Game = $"Game {p}", Generation = p % 9 + 1, Badges = 8, Champion = true, BestStreak = p };
        ledger.Steps["a"] = 3_000_000;
        var full = E with
        {
            DexCaught = R(1, 1025), FormsHeld = Forms(201, 1, 27), BankSpecies = R(1, 1025), BankShinySpecies = R(1, 1025), BankShinies = 5_000,
            BankTotal = 30_000, Balls = R(1, 37), EventSpecies = R(1, 1025), ItemKeys = N([.. Enumerable.Range(1, 2_000).Select(ItemBankKeys.Item)]),
            BankSources = Names(60), Treasures = N([.. ParkLoot.Treasures]),
        };

        // Warm: the first pass pays for JIT, as the app's first evaluation does.
        AchievementRules.Progress(new AchievementBook(), AchievementRules.WithLedger(full, ledger));
        var watch = Stopwatch.StartNew();
        const int Runs = 20;
        for (var i = 0; i < Runs; i++)
        {
            var facts = AchievementRules.WithLedger(full, ledger);
            AchievementRules.Evaluate(new AchievementBook(), facts, Day1, false);
            AchievementRules.Progress(new AchievementBook(), facts);
        }
        var each = watch.Elapsed.TotalMilliseconds / Runs;
        output.WriteLine($"PKF-PERF achievements.evaluate {each:0.00}ms (ledger, evaluate and progress, warm)");
        Assert.True(each < 50, $"one evaluation took {each:0.0} ms");
    }
}
