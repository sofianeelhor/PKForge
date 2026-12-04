namespace PKForge.Domain.Achievements;

/// <summary>
/// The achievements as kept on disk (<c>achievements/achievements.json</c>): what was earned and
/// when, the catalog version last seen, and the activity ledger. It only grows: an unlock is never
/// taken back, and two copies merge as a union (<see cref="AchievementRules.Union"/>).
/// Mutable on purpose, like the National Pokédex: the store changes it under its own lock.
/// </summary>
public sealed class AchievementBook
{
    public int Version { get; set; } = 1;

    /// <summary>Every achievement earned, by id.</summary>
    public Dictionary<string, AchievementUnlock> Unlocks { get; set; } = [];

    /// <summary>The newest catalog version this book was evaluated against (0 before the first evaluation).</summary>
    public int CatalogSeen { get; set; }

    public ActivityLedger Ledger { get; set; } = new();
}

/// <summary>When an achievement was earned (unix seconds), whether Hardcore mode was on, and the catalog of the day.</summary>
public sealed class AchievementUnlock
{
    public long At { get; set; }
    public bool Hardcore { get; set; }
    public int CatalogVersion { get; set; }
}

/// <summary>
/// What PKForge saw the player do, credited only at the moment it happened, never read back from
/// another file's totals. Every part merges without loss: per-device counters take the larger
/// side, keyed records are idempotent, sets are unions, highs take the higher value.
/// </summary>
public sealed class ActivityLedger
{
    /// <summary>Real steps credited, per device (summed for the total).</summary>
    public Dictionary<string, long> Steps { get; set; } = [];

    /// <summary>Walks brought home, by homecoming key (<see cref="WalkerPendingHome.Key"/>): a key counts once.</summary>
    public Dictionary<string, AchievementWalk> Walks { get; set; } = [];

    /// <summary>Days with every park goal done ("yyyy-MM-dd"), true when done in Hardcore mode.</summary>
    public Dictionary<string, bool> ParkDays { get; set; } = [];

    /// <summary>The park legends witnessed (<see cref="ParkLegend"/> names).</summary>
    public List<string> Legends { get; set; } = [];

    /// <summary>Wild visitors befriended, per device.</summary>
    public Dictionary<string, int> Befriended { get; set; } = [];

    /// <summary>Shiny wild visitors befriended, per device.</summary>
    public Dictionary<string, int> ShinyBefriended { get; set; } = [];

    /// <summary>The most hearts each resident ever reached, by resident id.</summary>
    public Dictionary<string, int> BondHigh { get; set; } = [];

    /// <summary>Every playthrough read, by its key (<see cref="NationalDex.GameKey"/>): the best of each value.</summary>
    public Dictionary<string, AchievementPlaythroughRecord> Playthroughs { get; set; } = [];

    /// <summary>Nights ("yyyy-MM-dd") the park was in front at least 3 minutes between 00:00 and 04:00 local time.</summary>
    public List<string> NightDays { get; set; } = [];

    /// <summary>The real-weather skies (<see cref="RealSky"/> names) the park showed while in front.</summary>
    public List<string> RealSkies { get; set; } = [];
}

/// <summary>One walk brought home: its course, steps, Radar catches, Dowsing finds, and the walker's hearts.</summary>
public sealed class AchievementWalk
{
    public int Course { get; set; }
    public int Steps { get; set; }
    public int Catches { get; set; }
    public int Finds { get; set; }
    public int Hearts { get; set; }
    public long At { get; set; }
}

/// <summary>One playthrough in the ledger: every value is the highest ever read, and champion stays champion.</summary>
public sealed class AchievementPlaythroughRecord
{
    public string Game { get; set; } = "";
    public int Generation { get; set; }
    public int Badges { get; set; }
    public bool Champion { get; set; }
    public int BestStreak { get; set; }

    /// <summary>The most money read on opening a save of this playthrough that PKForge had never written.</summary>
    public long Money { get; set; }

    /// <summary>PKForge has written a save of this playthrough: its money is no longer read (it stays at what it was).</summary>
    public bool Edited { get; set; }
}
