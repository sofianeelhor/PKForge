namespace PKForge.Domain.Achievements;

/// <summary>What an achievement can give.</summary>
public enum RewardKind { Theme }

/// <summary>
/// One reward: a stable key ("theme:gengar"), its kind, the achievements that give it (every one
/// of them must be earned), the name the app shows ("Gengar theme"), and what a locked one asks
/// for, in a few words ("Have a Gengar").
/// </summary>
public sealed record AchievementReward(string Key, RewardKind Kind, IReadOnlyList<string> Requires, string Name, string Hint)
{
    /// <summary>Earned once every achievement it asks for is: <paramref name="earned"/> says which are.</summary>
    public bool IsEarned(Func<string, bool> earned)
    {
        ArgumentNullException.ThrowIfNull(earned);
        return Requires.All(earned);
    }

    /// <summary>A secret: one of its achievements is a secret, so a locked one says nothing about it.</summary>
    public bool Secret => Requires.Any(id => AchievementCatalog.Find(id)?.Secret == true);
}

/// <summary>
/// Every reward the achievements give, by key. Keys are kebab-case after their kind ("theme:…"),
/// never renamed or reused, like achievement ids. Only new things are gated: what PKForge already
/// had stays free. Collection achievements (which an edit can fake) gate Bronze to Gold rewards
/// only; a Platinum reward asks for an Activity achievement.
/// </summary>
public static class AchievementRewards
{
    public const string ThemePrefix = "theme:";

    /// <summary>The key of a theme's reward.</summary>
    public static string Theme(string themeId) => ThemePrefix + themeId;

    public static IReadOnlyList<AchievementReward> All { get; } =
    [
        // Mistery's themes.
        new(Theme("gengar"), RewardKind.Theme, ["bank-gengar"], "Gengar theme", "Have a Gengar"),
        new(Theme("gengar-shiny-mega"), RewardKind.Theme, ["shiny-gengar-gengarite"], "Shiny Mega Gengar theme", "Shiny Gengar + Gengarite"),
        new(Theme("delta"), RewardKind.Theme, ["bank-rayquaza-dragon-ascent"], "Delta theme", "Rayquaza + Dragon Ascent"),
        new(Theme("delta-shiny"), RewardKind.Theme, ["shiny-rayquaza"], "Shiny Delta theme", "Have a shiny Rayquaza"),
        new(Theme("cloudy-shiny"), RewardKind.Theme, ["shiny-altaria"], "Shiny Cloudy theme", "Have a shiny Altaria"),
        new(Theme("moonlight-shiny"), RewardKind.Theme, ["shiny-umbreon"], "Shiny Moonlight theme", "Have a shiny Umbreon"),
        // Collections, park days, walks and friendship.
        new(Theme("pokeball"), RewardKind.Theme, ["starters-all"], "Poké Ball theme", "Every starter line"),
        new(Theme("masterball"), RewardKind.Theme, ["starters-all-shiny"], "Master Ball theme", "Every starter, shiny"),
        new(Theme("rainbow"), RewardKind.Theme, ["bank-tin-tower"], "Rainbow theme", "Ho-Oh and the three beasts"),
        new(Theme("cloudy"), RewardKind.Theme, ["bank-cloud-pair"], "Cloudy theme", "Altaria + Enamorus"),
        new(Theme("seasons"), RewardKind.Theme, ["park-days-30"], "Seasons theme", "30 park days of goals"),
        new(Theme("pokewalker"), RewardKind.Theme, ["walker-every-course"], "Pokéwalker theme", "Walk every course"),
        new(Theme("kindred"), RewardKind.Theme, ["park-inner-circle"], "Kindred theme", "Six five-heart residents"),
        // The one Platinum reward a collection achievement gates alone: catching every Pokémon is
        // the app's crowning collection, and an edit that fakes it fakes 1,025 entries.
        new(Theme("arceus"), RewardKind.Theme, ["dex-national"], "Arceus theme", "Complete the National Dex"),
        // Two of these answer secret achievements, so a locked one shows only "???".
        new(Theme("sparkle"), RewardKind.Theme, ["shiny-100"], "Sparkle theme", "100 shinies in the Bank"),
        new(Theme("underground"), RewardKind.Theme, ["park-archaeologist"], "Underground theme", "Every park treasure"),
        new(Theme("origin"), RewardKind.Theme, ["secret-hall-of-origin"], "Origin theme", "Arceus and the 17 plates"),
        new(Theme("best-friend"), RewardKind.Theme, ["secret-best-buddy"], "Best Friend theme", "10,000 steps together"),
        new(Theme("moonlight"), RewardKind.Theme, ["park-night-owl"], "Moonlight theme", "30 nights in the park"),
        new(Theme("postcard"), RewardKind.Theme, ["bank-globetrotter"], "Postcard theme", "Pokémon in 10 languages"),
        new(Theme("forecast"), RewardKind.Theme, ["park-weather-watcher"], "Forecast theme", "Sun, rain, snow and storm"),
        new(Theme("pocket-color"), RewardKind.Theme, ["explore-retro-soul"], "Pocket Color theme", "A GB and a GBC save"),
        // Palette-only themes: Bronze rewards, so the first achievements give something.
        new(Theme("sakura"), RewardKind.Theme, ["park-day-1"], "Sakura theme", "A good day in the park"),
        new(Theme("mint"), RewardKind.Theme, ["park-befriend-1"], "Mint theme", "Befriend a park visitor"),
        new(Theme("sepia"), RewardKind.Theme, ["explore-gens-3"], "Sepia theme", "Saves from 3 generations"),
        new(Theme("ocean"), RewardKind.Theme, ["event-first"], "Ocean theme", "A Wonder Card Pokémon"),
        new(Theme("lavender-town"), RewardKind.Theme, ["bank-mimikyu"], "Lavender Town theme", "Have a Mimikyu"),
        new(Theme("viridian"), RewardKind.Theme, ["dex-caught-50"], "Viridian theme", "Catch 50 species"),
        new(Theme("hacker"), RewardKind.Theme, ["explore-romhack"], "Hacker theme", "A ROM hack on the shelf"),
        new(Theme("pumpkin"), RewardKind.Theme, ["shiny-first"], "Pumpkin theme", "A shiny in the Bank"),
    ];

    /// <summary>
    /// Platinum rewards a collection achievement gates alone, against the rule that a Platinum
    /// reward asks for an activity: listed by key so the exception is deliberate and visible.
    /// </summary>
    public static IReadOnlySet<string> CollectionPlatinum { get; } = new HashSet<string>(StringComparer.Ordinal) { Theme("arceus") };

    private static readonly Dictionary<string, AchievementReward> ByKey = All.ToDictionary(r => r.Key, StringComparer.Ordinal);

    /// <summary>The reward with that key, or null.</summary>
    public static AchievementReward? Find(string? key) => key is null ? null : ByKey.GetValueOrDefault(key);

    /// <summary>The rewards an achievement takes part in (alone or with others).</summary>
    public static IReadOnlyList<AchievementReward> For(string achievementId) =>
        [.. All.Where(r => r.Requires.Contains(achievementId, StringComparer.Ordinal))];

    /// <summary>
    /// Whether the reward under <paramref name="key"/> is earned, given which achievements are. A key
    /// the table does not know is never earned: a gate that names nothing real stays shut.
    /// </summary>
    public static bool IsUnlocked(string key, Func<string, bool> earned) => Find(key)?.IsEarned(earned) == true;

    /// <summary>
    /// The rewards that <paramref name="justEarned"/> completed: each asks for one of them, and
    /// every achievement it asks for is now in <paramref name="earned"/>. In table order, each once.
    /// </summary>
    public static IReadOnlyList<AchievementReward> CompletedBy(IEnumerable<string> justEarned, Func<string, bool> earned)
    {
        ArgumentNullException.ThrowIfNull(justEarned);
        ArgumentNullException.ThrowIfNull(earned);
        var just = justEarned.ToHashSet(StringComparer.Ordinal);
        return [.. All.Where(r => r.Requires.Any(just.Contains) && r.IsEarned(earned))];
    }
}
