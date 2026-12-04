namespace PKForge.Domain.Achievements;

/// <summary>
/// What the achievements are judged on: a plain snapshot of sets and counts, built offline from
/// the National Pokédex, the Bank (and its byte cache), the shelf, the Item Bank and the activity
/// ledger. Tests start from <see cref="Empty"/> and set what they need with <c>with</c>.
/// </summary>
public sealed record AchievementFacts
{
    private static readonly IReadOnlySet<int> NoNumbers = new HashSet<int>();
    private static readonly IReadOnlySet<string> NoNames = new HashSet<string>();

    public static AchievementFacts Empty { get; } = new();

    // ── Dex ──────────────────────────────────────────────────────────────────

    /// <summary>Every species the National Pokédex has caught, in any game or the Bank.</summary>
    public IReadOnlySet<int> DexCaught { get; init; } = NoNumbers;

    /// <summary>Alternate forms ever held (species | form &lt;&lt; 16, form &gt; 0), as <see cref="SaveDexDigest.FormKey"/>.</summary>
    public IReadOnlySet<int> FormsHeld { get; init; } = NoNumbers;

    // ── Bank ─────────────────────────────────────────────────────────────────

    /// <summary>How many Pokémon the Bank holds.</summary>
    public int BankTotal { get; init; }

    /// <summary>The species the Bank holds now (eggs left out).</summary>
    public IReadOnlySet<int> BankSpecies { get; init; } = NoNumbers;

    /// <summary>How many shiny Pokémon the Bank holds.</summary>
    public int BankShinies { get; init; }

    /// <summary>The species the Bank holds a shiny of.</summary>
    public IReadOnlySet<int> BankShinySpecies { get; init; } = NoNumbers;

    /// <summary>The games the Bank's Pokémon came from (their source names).</summary>
    public IReadOnlySet<string> BankSources { get; init; } = NoNames;

    /// <summary>The balls the Bank's Pokémon were caught in.</summary>
    public IReadOnlySet<int> Balls { get; init; } = NoNumbers;

    /// <summary>The species of the Bank's fateful-encounter (event) Pokémon.</summary>
    public IReadOnlySet<int> EventSpecies { get; init; } = NoNumbers;

    /// <summary>Whether a Bank Pokémon wears a Champion (Hall of Fame) ribbon.</summary>
    public bool ChampionRibbon { get; init; }

    /// <summary>The most ribbons and marks one Bank Pokémon wears.</summary>
    public int MostRibbons { get; init; }

    /// <summary>The widest gap between a Bank Pokémon's origin generation and the format it is kept in.</summary>
    public int OldestGap { get; init; }

    /// <summary>A Mew from a Generation I game sits in the Bank.</summary>
    public bool GenOneMew { get; init; }

    /// <summary>A shiny Gyarados caught in HeartGold or SoulSilver sits in the Bank.</summary>
    public bool HgssShinyGyarados { get; init; }

    /// <summary>What the Bank's Pokémon hold, as <see cref="Pair"/>(species, national item id). Only
    /// formats from Generation 4 on count: before, item numbers are the game's own.</summary>
    public IReadOnlySet<int> BankHolding { get; init; } = NoNumbers;

    /// <summary>What the Bank's shiny Pokémon hold, as <see cref="BankHolding"/>.</summary>
    public IReadOnlySet<int> BankShinyHolding { get; init; } = NoNumbers;

    /// <summary>The moves the Bank's Pokémon know, as <see cref="Pair"/>(species, move id).</summary>
    public IReadOnlySet<int> BankMoves { get; init; } = NoNumbers;

    /// <summary>XD's Shadow Lugia sits in the Bank (a Lugia of the Colosseum/XD version, met in a fateful encounter).</summary>
    public bool XdShadowLugia { get; init; }

    /// <summary>The game languages the Bank's Pokémon were caught in (<see cref="BankMonFacts.TrustedLanguage"/>; Generations I and II left out).</summary>
    public IReadOnlySet<int> BankLanguages { get; init; } = NoNumbers;

    /// <summary>A species with an item or a move, as one key of <see cref="BankHolding"/> or <see cref="BankMoves"/>.</summary>
    public static int Pair(int species, int other) => species | other << 16;

    // ── Shelf ────────────────────────────────────────────────────────────────

    /// <summary>The generations of the saves on the shelf (copies and hidden saves left out).</summary>
    public IReadOnlySet<int> ShelfGenerations { get; init; } = NoNumbers;

    /// <summary>The consoles of the saves on the shelf ("GBA", "DS"...).</summary>
    public IReadOnlySet<string> ShelfPlatforms { get; init; } = NoNames;

    /// <summary>A ROM hack save is on the shelf.</summary>
    public bool ShelfRomHack { get; init; }

    // ── Playthroughs (the playthrough ledger) ─────────────────────────────────

    public IReadOnlyList<AchievementPlaythrough> Playthroughs { get; init; } = [];

    /// <summary>The most money one playthrough held, as read from saves PKForge had never written.</summary>
    public long BestPurse => Playthroughs.Select(p => p.Money).DefaultIfEmpty().Max();

    /// <summary>Every playthrough's best purse together.</summary>
    public long PurseTotal => Playthroughs.Sum(p => p.Money);

    // ── Items ────────────────────────────────────────────────────────────────

    /// <summary>The Item Bank's item keys (<see cref="ItemBankKeys"/>) with at least one banked.</summary>
    public IReadOnlySet<string> ItemKeys { get; init; } = NoNames;

    // ── Activity (the activity ledger and the park's own stores) ─────────────

    /// <summary>Real steps credited, every device together.</summary>
    public long Steps { get; init; }

    public int Walks { get; init; }

    /// <summary>The most steps of one walk.</summary>
    public int LongestWalk { get; init; }

    public int RadarCatches { get; init; }

    /// <summary>The Pokéwalker courses walked for at least 1,000 steps in all.</summary>
    public IReadOnlySet<int> CoursesWalked { get; init; } = NoNumbers;

    /// <summary>A 10,000-step walk with a resident at five hearts.</summary>
    public bool BuddyWalk { get; init; }

    /// <summary>Days with all of the park's goals done.</summary>
    public int ParkDays { get; init; }

    /// <summary>Of those, the days done in Hardcore mode.</summary>
    public int HardcoreParkDays { get; init; }

    /// <summary>The most hearts any resident ever reached.</summary>
    public int BestBond { get; init; }

    /// <summary>How many residents ever reached five hearts.</summary>
    public int FiveHeartResidents { get; init; }

    public int Befriended { get; init; }

    public int ShinyBefriended { get; init; }

    /// <summary>The park legends witnessed.</summary>
    public IReadOnlySet<ParkLegend> Legends { get; init; } = new HashSet<ParkLegend>();

    /// <summary>The most visits one Pokémon released to the Wilds paid.</summary>
    public int FriendVisits { get; init; }

    /// <summary>The names of every treasure dug up in the park (keepsakes and gifts too: the rules match the dig table).</summary>
    public IReadOnlySet<string> Treasures { get; init; } = NoNames;

    /// <summary>Nights the park was in front at least 3 minutes between midnight and 04:00.</summary>
    public int NightOwlDays { get; init; }

    /// <summary>The real-weather skies the park showed while in front.</summary>
    public IReadOnlySet<RealSky> RealSkies { get; init; } = new HashSet<RealSky>();
}

/// <summary>One playthrough as the achievements know it: the best each value ever read.</summary>
/// <param name="Game">The game's short name ("HeartGold").</param>
/// <param name="Money">The most money read from a save of it PKForge had never written.</param>
public sealed record AchievementPlaythrough(string Key, string Game, int Generation, int Badges, bool Champion, int BestStreak, long Money = 0);
