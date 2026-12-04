namespace PKForge.Domain.Achievements;

/// <summary>
/// Every achievement PKForge has. Ids are kebab-case and never renamed or reused; one that is
/// no longer earned is marked <see cref="AchievementDefinition.Retired"/>, never removed. A new
/// one takes <see cref="Version"/> + 1 as its <see cref="AchievementDefinition.Since"/>.
/// </summary>
public static class AchievementCatalog
{
    /// <summary>The newest <see cref="AchievementDefinition.Since"/> in the catalog.</summary>
    public const int Version = 3;

    public const int Unown = 201, Mew = 151, Gyarados = 130, Arceus = 493;

    public const int Gengar = 94, Mimikyu = 778, Groudon = 383, Kyogre = 382, Rayquaza = 384, Necrozma = 800, Eternatus = 890,
        Lugia = 249, HoOh = 250, Raikou = 243, Entei = 244, Suicune = 245, Altaria = 334, Enamorus = 905, Umbreon = 197;

    /// <summary>Held items, by national item id: the Red and Blue Orbs (HeartGold onward) and the Gengarite (X and Y onward).</summary>
    public const int RedOrb = 534, BlueOrb = 535, Gengarite = 656;

    /// <summary>Rayquaza's signature move (Omega Ruby and Alpha Sapphire onward).</summary>
    public const int DragonAscent = 620;

    /// <summary>
    /// Every generation's starter trio, I to IX, by the first stage of each line. Every line is three
    /// species numbered one after the other, so a line is its first stage and the next two.
    /// </summary>
    public static readonly IReadOnlyList<int> Starters =
    [
        1, 4, 7, 152, 155, 158, 252, 255, 258, 387, 390, 393, 495, 498, 501,
        650, 653, 656, 722, 725, 728, 810, 813, 816, 906, 909, 912,
    ];

    /// <summary>The share of the National Pokédex the percent achievements ask for, as a species count (rounded up).</summary>
    public static int DexShare(int percent) => (CollectionDex.MaxSpecies * percent + 99) / 100;

    /// <summary>The Arceus plates, by modern item id: Flame to Iron (298-313) and Pixie (644).</summary>
    public static readonly IReadOnlyList<int> Plates = [.. Enumerable.Range(298, 16), 644];

    /// <summary>Balls 1 (Master Ball) to 26 (Beast Ball), the ones every main series game knows.</summary>
    public const int LastClassicBall = 26;

    public const int CourseSteps = 1_000, LongWalk = 10_000;

    /// <summary>The item sprite a badge shows when its own <see cref="AchievementDefinition.Icon"/> is missing.</summary>
    public const string FallbackIcon = "poke-ball";

    private static AchievementDefinition A(string id, AchievementCategory category, AchievementTier tier, AchievementKind kind,
        string title, string description, long target, Func<AchievementFacts, long> progress, string icon, bool secret = false,
        int since = 1) =>
        new(id, category, tier, kind, title, description, secret, target, progress, icon, since);

    // Catalog version 2: the Pokémon that unlock a theme, the starters, and shares of the National Pokédex.
    private const int V2 = 2;

    // Catalog version 3: late nights and real weather in the park, the Bank's languages, the Game Boy pair, the purses.
    private const int V3 = 3;

    /// <summary>The Night Owl's nights, and how many game languages the Globetrotter asks for.</summary>
    public const int OwlNights = 30, Languages = 10;

    private const AchievementCategory Collection = AchievementCategory.Collection, Shiny = AchievementCategory.Shiny,
        Champion = AchievementCategory.Champion, Walker = AchievementCategory.Pokewalker, Park = AchievementCategory.Pokepark,
        Explorer = AchievementCategory.Explorer, Bank = AchievementCategory.Bank, Secrets = AchievementCategory.Secrets;
    private const AchievementTier B = AchievementTier.Bronze, S = AchievementTier.Silver, G = AchievementTier.Gold, P = AchievementTier.Platinum;
    private const AchievementKind C = AchievementKind.Collection, Act = AchievementKind.Activity;

    public static IReadOnlyList<AchievementDefinition> All { get; } =
    [
        // ── Collection ──
        A("dex-caught-50", Collection, B, C, "Pokédex Starter", "Catch 50 species in your Pokédex.", 50, f => f.DexCaught.Count, "pokedex"),
        A("dex-kanto", Collection, S, C, "Kanto Complete", "Catch every Pokémon from #1 to #151.", 151, f => Within(f.DexCaught, 1, 151), "pokedex"),
        A("dex-caught-500", Collection, S, C, "Halfway Professor", "Catch 500 species in your Pokédex.", 500, f => f.DexCaught.Count, "pokedex"),
        A("dex-one-region", Collection, S, C, "Regional Expert", "Catch every Pokémon of one generation.", 100, BestRegionPercent, "town-map"),
        A("dex-national", Collection, P, C, "Gotta Catch 'Em All", "Catch every Pokémon from #1 to #1025.", CollectionDex.MaxSpecies, f => Within(f.DexCaught, 1, CollectionDex.MaxSpecies), "pokedex"),
        A("bank-species-100", Collection, B, C, "Living Room", "Keep 100 different species in the Bank.", 100, f => f.BankSpecies.Count, "storage-key"),
        A("bank-living-kanto", Collection, S, C, "Living Kanto", "Keep every Pokémon from #1 to #151 in the Bank.", 151, f => Within(f.BankSpecies, 1, 151), "storage-key"),
        A("bank-living-dex", Collection, P, C, "Living Legend", "Keep every Pokémon from #1 to #1025 in the Bank.", CollectionDex.MaxSpecies, f => Within(f.BankSpecies, 1, CollectionDex.MaxSpecies), "storage-key"),
        A("forms-50", Collection, S, C, "Form Fanatic", "Hold 50 alternate forms, in any game or the Bank.", 50, f => f.FormsHeld.Count, "silph-scope"),
        A("unown-all", Collection, G, C, "Unown Alphabet", "Hold all 28 Unown forms.", 28, UnownForms, "silph-scope"),
        A("legends-10", Collection, S, C, "Myth Hunter", "Keep 10 Legendary species in the Bank.", 10, f => f.BankSpecies.Count(SpeciesCategories.Legendary.Contains), "master-ball"),
        A("mythical-all", Collection, G, C, "Mythical Archive", "Keep every Mythical Pokémon in the Bank.", SpeciesCategories.Mythical.Count, f => f.BankSpecies.Count(SpeciesCategories.Mythical.Contains), "master-ball"),
        A("balls-10", Collection, B, C, "Ball Connoisseur", "Keep Pokémon caught in 10 different balls.", 10, f => f.Balls.Count(ball => ball > 0), "poke-ball"),
        A("balls-all", Collection, G, C, "Every Ball in the Bag", "Keep a Pokémon in every ball from Master to Beast.", LastClassicBall, f => Within(f.Balls, 1, LastClassicBall), "great-ball"),
        A("event-first", Collection, B, C, "Wonder Card", "Keep a fateful-encounter Pokémon in the Bank.", 1, f => f.EventSpecies.Count, "mystery-egg"),
        A("event-25", Collection, G, C, "Event Archivist", "Keep 25 event species in the Bank.", 25, f => f.EventSpecies.Count, "mystery-egg"),
        A("ribbon-champion", Collection, B, C, "Champion Ribbon", "Keep a Pokémon with a Champion ribbon in the Bank.", 1, f => f.ChampionRibbon ? 1 : 0, "hall-of-fame"),
        A("ribbon-master", Collection, G, C, "Ribbon Master", "Keep a Pokémon with 40 ribbons and marks.", 40, f => f.MostRibbons, "hall-of-fame"),
        A("dex-share-10", Collection, B, C, "A Tenth of the World", "Catch 10% of the National Pokédex.", DexShare(10), f => Within(f.DexCaught, 1, CollectionDex.MaxSpecies), "pokedex", since: V2),
        A("dex-share-50", Collection, S, C, "Half the World", "Catch 50% of the National Pokédex.", DexShare(50), f => Within(f.DexCaught, 1, CollectionDex.MaxSpecies), "pokedex", since: V2),

        // ── Shiny ──
        A("shiny-first", Shiny, B, C, "Something Sparkles", "Keep a shiny Pokémon in the Bank.", 1, f => f.BankShinies, "shiny-charm"),
        A("shiny-25", Shiny, S, C, "Shiny Shelf", "Keep 25 shiny Pokémon in the Bank.", 25, f => f.BankShinies, "shiny-charm"),
        A("shiny-100", Shiny, G, C, "Star Collector", "Keep 100 shiny Pokémon in the Bank.", 100, f => f.BankShinies, "shiny-charm"),
        A("shiny-legend", Shiny, S, C, "Gleaming Legend", "Keep a shiny Legendary in the Bank.", 1, f => f.BankShinySpecies.Any(SpeciesCategories.Legendary.Contains) ? 1 : 0, "shiny-charm"),
        A("shiny-kanto", Shiny, P, C, "Shiny Kanto", "Keep a shiny of every Pokémon from #1 to #151.", 151, f => Within(f.BankShinySpecies, 1, 151), "shiny-charm"),
        A("shiny-gengar-gengarite", Shiny, G, C, "Shadow Grin", "Keep a shiny Gengar holding a Gengarite in the Bank.", 1, f => f.BankShinyHolding.Contains(AchievementFacts.Pair(Gengar, Gengarite)) ? 1 : 0, "spell-tag", since: V2),
        A("shiny-mimikyu", Shiny, S, C, "Faded Disguise", "Keep a shiny Mimikyu in the Bank.", 1, f => f.BankShinySpecies.Contains(Mimikyu) ? 1 : 0, "silph-scope", since: V2),
        A("shiny-rayquaza", Shiny, G, C, "Midnight Sky", "Keep a shiny Rayquaza in the Bank.", 1, f => f.BankShinySpecies.Contains(Rayquaza) ? 1 : 0, "shiny-charm", since: V3),
        A("shiny-altaria", Shiny, S, C, "Golden Cloud", "Keep a shiny Altaria in the Bank.", 1, f => f.BankShinySpecies.Contains(Altaria) ? 1 : 0, "shiny-charm", since: V3),
        A("shiny-umbreon", Shiny, S, C, "Blue Rings", "Keep a shiny Umbreon in the Bank.", 1, f => f.BankShinySpecies.Contains(Umbreon) ? 1 : 0, "shiny-charm", since: V3),
        A("starters-all-shiny", Shiny, G, C, "Shiny First Partners", "Keep a shiny of every starter line, Gen I to IX.", Starters.Count, f => StarterLines(f.BankShinySpecies), "shiny-charm", since: V2),
        A("shiny-visitor", Shiny, G, Act, "Lucky Visitor", "Befriend a shiny visitor in the Poképark.", 1, f => f.ShinyBefriended, "park-ball"),

        // ── Champion ──
        A("champ-first", Champion, B, C, "Champion", "Enter the Hall of Fame in a playthrough.", 1, f => f.Playthroughs.Count(p => p.Champion), "hall-of-fame"),
        A("champ-5-games", Champion, S, C, "Champion of Many Lands", "Become Champion in 5 different games.", 5, ChampionGames, "hall-of-fame"),
        A("champ-every-gen", Champion, P, C, "Champion of Every Era", "Become Champion in every generation, I to IX.", 9, ChampionGenerations, "hall-of-fame"),
        A("badges-8", Champion, B, C, "Badge Case", "Earn 8 badges in one playthrough.", 8, MostBadges, "hall-of-fame"),
        A("badges-16", Champion, S, C, "Two Regions", "Earn 16 badges in one playthrough.", 16, MostBadges, "hall-of-fame"),
        A("badges-64", Champion, G, C, "Gym Tourist", "Earn 64 badges across your playthroughs.", 64, f => f.Playthroughs.Sum(p => (long)p.Badges), "hall-of-fame"),
        A("frontier-50", Champion, G, C, "Frontier Streak", "Hold a battle facility record streak of 50.", 50, f => f.Playthroughs.Select(p => p.BestStreak).DefaultIfEmpty().Max(), "vs-recorder"),
        A("money-100k", Champion, B, C, "Copper Purse", "Have 100,000 money in a save PKForge has never written.", 100_000, f => f.BestPurse, "pass", since: V3),
        A("money-999k", Champion, S, C, "Silver Purse", "Have 999,999 money in a save PKForge has never written.", 999_999, f => f.BestPurse, "card-key", since: V3),
        A("money-7m", Champion, S, C, "Ruby Purse", "Have 7,777,777 money, unedited. Gen V on, Colosseum and XD only.", 7_777_777, f => f.BestPurse, "member-card", since: V3),
        A("money-9m", Champion, G, C, "Gold Purse", "Have 9,999,999 money, unedited. Gen V on, Colosseum and XD only.", 9_999_999, f => f.BestPurse, "member-card", since: V3),
        A("money-77m", Champion, G, C, "Emerald Purse", "Have 77,777,777 money across your playthroughs, each read unedited.", 77_777_777, f => f.PurseTotal, "fashion-case", since: V3),
        A("money-99m", Champion, P, C, "Diamond Purse", "Have 99,999,999 money across your playthroughs, each read unedited.", 99_999_999, f => f.PurseTotal, "fashion-case", since: V3),

        // ── Pokéwalker ──
        A("walker-first", Walker, B, Act, "First Stroll", "Bring a Pokémon home from a Pokéwalker walk.", 1, f => f.Walks, "power-anklet"),
        A("walker-steps-10k", Walker, B, Act, "10,000 Steps", "Walk 10,000 steps with the Pokéwalker.", 10_000, f => f.Steps, "power-anklet"),
        A("walker-steps-100k", Walker, S, Act, "Long-Distance Trainer", "Walk 100,000 steps with the Pokéwalker.", 100_000, f => f.Steps, "power-anklet"),
        A("walker-steps-1m", Walker, G, Act, "Million-Step Trainer", "Walk 1,000,000 steps with the Pokéwalker.", 1_000_000, f => f.Steps, "power-anklet"),
        A("walker-steps-2m", Walker, P, Act, "Walked to Johto and Back", "Walk 2,000,000 steps with the Pokéwalker.", 2_000_000, f => f.Steps, "power-anklet"),
        A("walker-long-walk", Walker, S, Act, "The Long Way Round", "Walk 10,000 steps in a single walk.", LongWalk, f => f.LongestWalk, "town-map"),
        A("walker-radar-25", Walker, S, Act, "Radar Ace", "Catch 25 Pokémon with the Poké Radar.", 25, f => f.RadarCatches, "poke-radar"),
        A("walker-every-course", Walker, P, Act, "Every Route", "Walk 1,000 steps on every one of the 20 courses.", WalkerCourses.All.Count, f => f.CoursesWalked.Count, "town-map"),

        // ── Poképark ──
        A("park-day-1", Park, B, Act, "Good Day", "Finish all three of the park's daily goals.", 1, f => f.ParkDays, "park-ball"),
        A("park-days-30", Park, S, Act, "Regular", "Finish every daily goal on 30 days.", 30, f => f.ParkDays, "park-ball"),
        A("park-days-100", Park, G, Act, "Park Ranger", "Finish every daily goal on 100 days.", 100, f => f.ParkDays, "park-ball"),
        A("park-days-365", Park, P, Act, "A Year in the Park", "Finish every daily goal on 365 days.", 365, f => f.ParkDays, "park-ball"),
        A("park-purist", Park, G, Act, "Purist", "Finish every daily goal on 30 days in Hardcore mode.", 30, f => f.HardcoreParkDays, "park-ball"),
        A("park-best-friends", Park, S, Act, "Best Friends", "Bring a resident to five hearts.", 5, f => f.BestBond, "oval-charm"),
        A("park-inner-circle", Park, G, Act, "Inner Circle", "Bring six residents to five hearts.", 6, f => f.FiveHeartResidents, "oval-charm"),
        A("park-befriend-1", Park, B, Act, "New Friend", "Befriend a wild visitor in the Poképark.", 1, f => f.Befriended, "oran-berry"),
        A("park-befriend-25", Park, S, Act, "Wild Whisperer", "Befriend 25 wild visitors in the Poképark.", 25, f => f.Befriended, "oran-berry"),
        A("park-archaeologist", Park, G, Act, "Archaeologist", "Dig up every treasure the park hides.", ParkLoot.Treasures.Count, f => ParkLoot.Treasures.Count(f.Treasures.Contains), "dowsing-machine"),
        A("park-night-owl", Park, G, Act, "Night Owl", "Visit the park 3 minutes between midnight and 4 AM on 30 nights.", OwlNights, f => f.NightOwlDays, "timer-ball", since: V3),
        A("park-weather-watcher", Park, S, Act, "Weather Watcher", "See real sun, rain, snow and a storm over the Poképark.", 4, f => f.RealSkies.Count, "scope-lens", since: V3),

        // ── Explorer ──
        A("explore-gens-3", Explorer, B, C, "Time Traveller", "Have saves from 3 generations on the shelf.", 3, f => f.ShelfGenerations.Count, "town-map"),
        A("explore-gens-9", Explorer, G, C, "Every Era", "Have saves from all 9 generations on the shelf.", 9, f => Within(f.ShelfGenerations, 1, 9), "town-map"),
        A("explore-platforms-5", Explorer, S, C, "Handheld History", "Have saves from 5 consoles on the shelf.", 5, f => f.ShelfPlatforms.Count, "town-map"),
        A("explore-romhack", Explorer, B, C, "Off the Beaten Path", "Have a ROM hack save on the shelf.", 1, f => f.ShelfRomHack ? 1 : 0, "explorer-kit"),
        A("explore-old-soul", Explorer, S, C, "Old Soul", "Keep a Pokémon 5 generations older than its format.", 5, f => f.OldestGap, "vs-seeker"),
        A("explore-retro-soul", Explorer, B, C, "Retro Soul", "Have a Game Boy and a Game Boy Color save on the shelf.", 2, f => Within(f.ShelfGenerations, 1, 2), "pal-pad", since: V3),

        // ── Bank ──
        A("bank-1000", Bank, S, C, "Box Full of Memories", "Keep 1,000 Pokémon in the Bank.", 1_000, f => f.BankTotal, "storage-key"),
        A("bank-many-games", Bank, S, C, "Many Hands", "Keep Pokémon from 10 different games in the Bank.", 10, f => f.BankSources.Count, "storage-key"),
        A("items-100", Bank, S, C, "Pack Rat", "Keep 100 kinds of items in the Item Bank.", 100, f => f.ItemKeys.Count, "tm-case"),
        A("bank-gengar", Bank, B, C, "Shadow Friend", "Keep a Gengar in the Bank.", 1, f => f.BankSpecies.Contains(Gengar) ? 1 : 0, "spell-tag", since: V2),
        A("bank-mimikyu", Bank, B, C, "In Disguise", "Keep a Mimikyu in the Bank.", 1, f => f.BankSpecies.Contains(Mimikyu) ? 1 : 0, "silph-scope", since: V2),
        A("bank-groudon-red-orb", Bank, S, C, "Primal Ground", "Keep a Groudon holding the Red Orb in the Bank.", 1, f => f.BankHolding.Contains(AchievementFacts.Pair(Groudon, RedOrb)) ? 1 : 0, "master-ball", since: V2),
        A("bank-kyogre-blue-orb", Bank, S, C, "Primal Sea", "Keep a Kyogre holding the Blue Orb in the Bank.", 1, f => f.BankHolding.Contains(AchievementFacts.Pair(Kyogre, BlueOrb)) ? 1 : 0, "master-ball", since: V2),
        A("bank-rayquaza-dragon-ascent", Bank, S, C, "Sky Pillar", "Keep a Rayquaza that knows Dragon Ascent in the Bank.", 1, f => f.BankMoves.Contains(AchievementFacts.Pair(Rayquaza, DragonAscent)) ? 1 : 0, "tm-case", since: V2),
        A("bank-necrozma", Bank, S, C, "Blinding Prism", "Keep a Necrozma in the Bank.", 1, f => f.BankSpecies.Contains(Necrozma) ? 1 : 0, "scope-lens", since: V2),
        A("bank-eternatus", Bank, S, C, "Darkest Day", "Keep an Eternatus in the Bank.", 1, f => f.BankSpecies.Contains(Eternatus) ? 1 : 0, "master-ball", since: V2),
        A("starters-all", Bank, S, C, "First Partners", "Keep a Pokémon of every starter line, Gen I to IX.", Starters.Count, f => StarterLines(f.BankSpecies), "poke-ball", since: V2),
        A("ultra-beasts-all", Bank, G, C, "Ultra Wormhole", "Keep every Ultra Beast in the Bank.", SpeciesCategories.UltraBeast.Count, f => f.BankSpecies.Count(SpeciesCategories.UltraBeast.Contains), "quick-ball", since: V2),
        A("bank-tin-tower", Bank, S, C, "Tin Tower", "Keep Ho-Oh, Entei, Suicune and Raikou in the Bank.", 4, f => new[] { HoOh, Entei, Suicune, Raikou }.Count(f.BankSpecies.Contains), "ss-ticket", since: V2),
        A("bank-shadow-lugia", Bank, G, C, "Shadow Lugia", "Keep XD's Shadow Lugia, purified, in the Bank.", 1, f => f.XdShadowLugia ? 1 : 0, "card-key", since: V2),
        A("bank-cloud-pair", Bank, S, C, "Above the Clouds", "Keep an Altaria and an Enamorus in the Bank.", 2, f => new[] { Altaria, Enamorus }.Count(f.BankSpecies.Contains), "air-mail", since: V2),
        A("bank-globetrotter", Bank, S, C, "Globetrotter", "Keep Pokémon from 10 game languages in the Bank (Gen III on).", Languages, f => f.BankLanguages.Count(BankMonFacts.IsGameLanguage), "air-mail", since: V3),

        // ── Secrets ──
        A("secret-legend", Secrets, G, Act, "Legends Walk Among Us", "Witness a legend in the Poképark.", 1, f => f.Legends.Count, "eon-ticket", secret: true),
        A("secret-all-legends", Secrets, P, Act, "Keeper of Legends", "Witness all 7 legends in the Poképark.", Enum.GetValues<ParkLegend>().Length, f => f.Legends.Count, "eon-ticket", secret: true),
        A("secret-old-friend", Secrets, S, Act, "Old Friend", "A Pokémon you released visits the park 5 times.", 5, f => f.FriendVisits, "letter", secret: true),
        A("secret-best-buddy", Secrets, G, Act, "Best Buddies", "Walk 10,000 steps with a resident at five hearts.", 1, f => f.BuddyWalk ? 1 : 0, "power-anklet", secret: true),
        A("secret-truck", Secrets, G, C, "Under the Truck", "Keep a Mew from a Generation I game in the Bank.", 1, f => f.GenOneMew ? 1 : 0, "ss-ticket", secret: true),
        A("secret-red-gyarados", Secrets, S, C, "Lake of Rage", "Keep a shiny Gyarados from HeartGold or SoulSilver.", 1, f => f.HgssShinyGyarados ? 1 : 0, "shiny-charm", secret: true),
        A("secret-hall-of-origin", Secrets, G, C, "Hall of Origin", "Keep Arceus in the Bank and all 17 plates in the Item Bank.", Plates.Count + 1, HallOfOrigin, "member-card", secret: true),
    ];

    private static readonly Dictionary<string, AchievementDefinition> ById = All.ToDictionary(a => a.Id, StringComparer.Ordinal);

    /// <summary>The achievement with that id, or null.</summary>
    public static AchievementDefinition? Find(string id) => ById.GetValueOrDefault(id);

    /// <summary>The achievements of one shelf, in catalog order.</summary>
    public static IReadOnlyList<AchievementDefinition> In(AchievementCategory category) => [.. All.Where(a => a.Category == category)];

    /// <summary>How many of <paramref name="set"/> fall within <paramref name="first"/>..<paramref name="last"/>.</summary>
    private static long Within(IReadOnlySet<int> set, int first, int last)
    {
        if (set.Count == 0) return 0;
        var count = 0;
        // The smaller side drives the loop: a full National Pokédex against a 151 range is 151 lookups.
        if (set.Count < last - first + 1)
        {
            foreach (var n in set) if (n >= first && n <= last) count++;
        }
        else
        {
            for (var n = first; n <= last; n++) if (set.Contains(n)) count++;
        }
        return count;
    }

    /// <summary>The best generation's share caught, in percent, 100 only when it is complete.</summary>
    private static long BestRegionPercent(AchievementFacts facts)
    {
        long best = 0;
        foreach (var (_, first, last) in CollectionDex.GenRanges)
        {
            var size = last - first + 1;
            best = Math.Max(best, Within(facts.DexCaught, first, last) * 100 / size);
        }
        return best;
    }

    /// <summary>Unown A is the species itself; B to Z, ! and ? are its forms 1 to 27.</summary>
    private static long UnownForms(AchievementFacts facts) =>
        (facts.DexCaught.Contains(Unown) ? 1 : 0) +
        Enumerable.Range(1, 27).Count(form => facts.FormsHeld.Contains(SaveDexDigest.FormKey(Unown, form)));

    private static long ChampionGames(AchievementFacts facts) =>
        facts.Playthroughs.Where(p => p.Champion && p.Game.Length > 0).Select(p => p.Game).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    private static long ChampionGenerations(AchievementFacts facts) =>
        facts.Playthroughs.Where(p => p.Champion && p.Generation is >= 1 and <= 9).Select(p => p.Generation).Distinct().Count();

    private static long MostBadges(AchievementFacts facts) => facts.Playthroughs.Select(p => p.Badges).DefaultIfEmpty().Max();

    /// <summary>How many starter lines have a member in <paramref name="species"/>.</summary>
    private static long StarterLines(IReadOnlySet<int> species) =>
        Starters.Count(first => species.Contains(first) || species.Contains(first + 1) || species.Contains(first + 2));

    private static long HallOfOrigin(AchievementFacts facts) =>
        (facts.BankSpecies.Contains(Arceus) ? 1 : 0) + Plates.Count(plate => facts.ItemKeys.Contains(ItemBankKeys.Item(plate)));
}
