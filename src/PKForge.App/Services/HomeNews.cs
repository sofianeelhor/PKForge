using System.Text.Json;
using PKForge.Domain;
using PKForge.Domain.Achievements;

namespace PKForge.App.Services;

/// <summary>
/// What waits behind Home's tiles, for their gold tags. Each count comes from something the app
/// already keeps, and goes once the place is opened: achievements earned since the screen was
/// last open, and Pokémon that reached the Bank without the player putting them there (the
/// Poképark, the Pokéwalker, another device through the PKForge folder).
/// </summary>
public static class HomeNews
{
    private const string BankKey = "home.news.bank";
    private const string AchievementsKey = "home.news.achievements-seen";
    private static readonly object Gate = new();

    /// <summary>A count changed: Home redraws its tags.</summary>
    public static event Action? Changed;

    /// <summary>"3 new", "99+ new", or nothing.</summary>
    public static string? Text(int count) => count <= 0 ? null : count > 99 ? "99+ new" : $"{count} new";

    /// <summary>Pokémon that just reached the Bank from somewhere the player wasn't looking.</summary>
    public static void BankArrived(IEnumerable<Guid> ids)
    {
        var added = ids.Select(id => id.ToString()).ToArray();
        if (added.Length == 0) return;
        lock (Gate)
        {
            var noted = Noted();
            noted.UnionWith(added);
            Preferences.Default.Set(BankKey, JsonSerializer.Serialize(noted));
        }
        Changed?.Invoke();
    }

    /// <summary>The arrivals still in the Bank (one moved out or released no longer counts).</summary>
    /// <param name="bank">Asked for only when something arrived: making the Bank reads its whole index.</param>
    public static int BankCount(Func<IBankService?> bank)
    {
        HashSet<string> noted;
        lock (Gate) noted = Noted();
        if (noted.Count == 0) return 0;
        return bank()?.GetAll().Count(e => noted.Contains(e.Id.ToString())) ?? 0;
    }

    /// <summary>The Bank was opened: its arrivals are seen.</summary>
    public static void BankSeen()
    {
        lock (Gate)
        {
            if (!Preferences.Default.ContainsKey(BankKey)) return;
            Preferences.Default.Remove(BankKey);
        }
        Changed?.Invoke();
    }

    /// <summary>Achievements earned since the screen was last opened (none before the first count).</summary>
    public static int AchievementsCount(IReadOnlyList<AchievementProgress> all)
    {
        var seen = AchievementsSeenAt();
        return all.Count(p => p.UnlockedAt is { } at && at > seen);
    }

    /// <summary>The achievements screen was opened.</summary>
    public static void AchievementsSeen()
    {
        Preferences.Default.Set(AchievementsKey, DateTimeOffset.UtcNow.UtcTicks);
        Changed?.Invoke();
    }

    private static DateTimeOffset AchievementsSeenAt()
    {
        var ticks = Preferences.Default.Get(AchievementsKey, 0L);
        if (ticks > 0) return new DateTimeOffset(ticks, TimeSpan.Zero);
        // A first launch with these tags: what was earned before them isn't news.
        var now = DateTimeOffset.UtcNow;
        Preferences.Default.Set(AchievementsKey, now.UtcTicks);
        return now;
    }

    private static HashSet<string> Noted()
    {
        try { return JsonSerializer.Deserialize<HashSet<string>>(Preferences.Default.Get(BankKey, "")) ?? []; }
        catch (JsonException) { return []; }
    }
}
