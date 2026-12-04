using PKForge.Chrome;
using PKForge.Domain.Achievements;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>
/// Whether an achievement reward is unlocked (<see cref="AchievementRewards"/>), read from the
/// achievement book. The earned ids are read once and kept until the book changes
/// (<see cref="AchievementStore.Changed"/>), so asking is a set lookup: the theme picker asks for
/// every tile on every frame. Safe from any thread. When the book cannot be read, nothing gated
/// is unlocked, and nothing breaks.
/// </summary>
public static class RewardGate
{
    private static readonly Lock Gate = new();
    private static AchievementStore? _store;
    private static IReadOnlySet<string>? _earned;

    /// <summary>Whether the reward under <paramref name="key"/> is unlocked. A null key gates nothing.</summary>
    public static bool IsUnlocked(string? key) => key is null || AchievementRewards.IsUnlocked(key, Earned().Contains);

    /// <summary>Whether <paramref name="theme"/> can be used: a free theme always, a reward theme once earned.</summary>
    public static bool IsUnlocked(ColorTheme theme) => IsUnlocked(theme.RewardKey);

    /// <summary>Whether the achievement <paramref name="id"/> is earned.</summary>
    public static bool IsEarned(string id) => Earned().Contains(id);

    /// <summary>
    /// What a locked reward asks for, in one short line for a notice: the first achievement it still
    /// needs, by title and description ("Shadow Friend: Keep a Gengar in the Bank."), or that a
    /// secret opens it. Null when the key gates nothing or is already unlocked.
    /// </summary>
    public static string? Requirement(string? key)
    {
        if (AchievementRewards.Find(key) is not { } reward || reward.IsEarned(IsEarned)) return null;
        var missing = reward.Requires.Select(AchievementCatalog.Find).FirstOrDefault(a => a is not null && !IsEarned(a.Id));
        if (missing is null) return null;
        return missing.Secret ? "A secret achievement opens it." : $"{missing.Title}: {missing.Description}";
    }

    /// <summary>The achievements earned, as the book says now (cached until it changes).</summary>
    private static IReadOnlySet<string> Earned()
    {
        lock (Gate)
        {
            if (_earned is { } known) return known;
            var store = Store();
            if (store is null) return new HashSet<string>(); // not cached: the store may come up later
            try
            {
                return _earned = store.Read().Unlocks.Keys.ToHashSet(StringComparer.Ordinal);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                AppLog.Warn("rewards", $"The achievement book could not be read: {error.Message}");
                return new HashSet<string>();
            }
        }
    }

    // The app's store, found once; listening to it drops the cache on every change.
    private static AchievementStore? Store()
    {
        if (_store is not null) return _store;
        var store = IPlatformApplication.Current?.Services.GetService<AchievementStore>();
        if (store is null) return null;
        store.Changed += () =>
        {
            lock (Gate) _earned = null;
        };
        return _store = store;
    }
}
