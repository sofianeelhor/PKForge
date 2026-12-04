namespace PKForge.Domain.Achievements;

/// <summary>The shelf an achievement sits on in the achievements screen.</summary>
public enum AchievementCategory { Collection, Shiny, Champion, Pokewalker, Pokepark, Explorer, Bank, Secrets }

/// <summary>How hard an achievement is, Bronze to Platinum.</summary>
public enum AchievementTier { Bronze, Silver, Gold, Platinum }

/// <summary>
/// Where an achievement comes from. A Collection one is read from saves and the Bank, so an edit
/// can fake it. An Activity one is credited only while PKForge runs (real steps, park days,
/// bonds, park events), never read back from a total in a file.
/// </summary>
public enum AchievementKind { Collection, Activity }

/// <summary>
/// One achievement. <paramref name="Id"/> is a stable kebab-case key: never renamed, never reused.
/// <paramref name="Progress"/> reads the facts and says how far along the player is; the
/// achievement unlocks once it reaches <paramref name="Target"/>.
/// </summary>
/// <param name="Icon">The item sprite it shows (Resources/UI/items), "pokedex", "shiny-charm"...</param>
/// <param name="Since">The catalog version it arrived in: a later one can still unlock on what was done before.</param>
/// <param name="Retired">No longer earned; still shown when it was.</param>
public sealed record AchievementDefinition(
    string Id,
    AchievementCategory Category,
    AchievementTier Tier,
    AchievementKind Kind,
    string Title,
    string Description,
    bool Secret,
    long Target,
    Func<AchievementFacts, long> Progress,
    string Icon,
    int Since = 1,
    bool Retired = false);

/// <summary>One achievement as the screen shows it: how far along, and when it was earned.</summary>
/// <param name="Value">Progress now, clamped to the target (the target itself once unlocked).</param>
/// <param name="UnlockedAt">When it was earned, or null while locked.</param>
/// <param name="Hardcore">Earned while Hardcore mode was on.</param>
public sealed record AchievementProgress(AchievementDefinition Definition, long Value, DateTimeOffset? UnlockedAt, bool Hardcore)
{
    public bool Unlocked => UnlockedAt is not null;

    public long Target => Definition.Target;

    /// <summary>0 to 1, for a progress bar.</summary>
    public double Fraction => Target <= 0 ? 1 : Math.Clamp((double)Value / Target, 0, 1);
}

/// <summary>An achievement just earned.</summary>
public sealed record AchievementUnlocked(AchievementDefinition Definition, DateTimeOffset At, bool Hardcore);

/// <summary>
/// What one evaluation brought: the achievements just earned, and how many arrived with a newer
/// catalog (with how many of those were already earned by what the player did before).
/// </summary>
/// <param name="FirstRun">The first evaluation on this book: everything earned so far, said once as a summary.</param>
public sealed record AchievementEvaluation(IReadOnlyList<AchievementUnlocked> Unlocked, int NewInCatalog, int NewAlreadyEarned, bool FirstRun)
{
    public static AchievementEvaluation None { get; } = new([], 0, 0, false);

    /// <summary>The rewards these unlocks completed (<see cref="AchievementRewards.CompletedBy"/>), in table order.</summary>
    public IReadOnlyList<AchievementReward> Rewards { get; init; } = [];

    public bool IsEmpty => Unlocked.Count == 0 && NewInCatalog == 0;
}
