using System.Globalization;
using System.Text.Json;

namespace PKForge.Domain;

/// <summary>The open save's identity: what "compatible" means for wonder cards, and the
/// game half of an injected-history key.</summary>
public sealed record EventGiftSaveProfile(int Generation, int Language, string GameLabel);

/// <summary>
/// Wonder-card gallery filters. The default (everything off/null) browses the full shelf;
/// a null save profile means no session is open and compatibility can
/// never narrow anything.
/// </summary>
public sealed record EventGiftFilter(bool CompatibleOnly = false, int? Generation = null, int? Year = null)
{
    public bool IsActive => CompatibleOnly || Generation is not null || Year is not null;
    public bool Matches(EventGift gift, EventGiftSaveProfile? profile) =>
        (!CompatibleOnly || profile is null || EventGiftRules.IsCompatible(gift, profile))
        && (Generation is not { } generation || gift.Generation == generation)
        && (Year is not { } year || gift.Year == year);
}

/// <summary>Pure compatibility rules for the event gallery.</summary>
public static class EventGiftRules
{
    /// <summary>
    /// A card fits the open save when its generation matches and its language restriction
    /// (0 = distributed in every language) is the save's language. A save with no known
    /// language (0 or negative, or no session) can never be narrowed, so it matches.
    /// </summary>
    public static bool IsCompatible(EventGift gift, EventGiftSaveProfile? profile) =>
        profile is { } save
        && gift.Generation == save.Generation
        && (gift.Language <= 0 || save.Language <= 0 || gift.Language == save.Language);
}

/// <summary>
/// The local "already injected" ledger: PKSM-style markers for cards received through this
/// app, keyed by card identity + game label. Markers are quality of life only - a recorded
/// card stays receivable. Backed by a small json in the app data directory.
/// </summary>
public sealed class InjectedGiftHistory
{
    private readonly string? _path;
    private readonly HashSet<string> _injected;
    // The day each card was received, kept beside the ledger so the ledger stays a plain list
    // (data archives and older versions read it as one). Marks from before dates were kept have none.
    private readonly Dictionary<string, DateOnly> _days;

    public InjectedGiftHistory(string? path)
    {
        _path = path;
        _injected = [.. Load<string[]>(path) ?? []];
        _days = [];
        foreach (var (key, day) in Load<Dictionary<string, string>>(DaysPath(path)) ?? [])
            if (DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) _days[key] = d;
    }

    public int Count => _injected.Count;

    public bool IsInjected(string key) => _injected.Contains(key);

    /// <summary>The day the card was received, when that is known.</summary>
    public DateOnly? ReceivedOn(string key) => _injected.Contains(key) && _days.TryGetValue(key, out var day) ? day : null;

    /// <summary>Stable identity of one received card: its distribution (generation, card
    /// number, title) plus the game it was injected into. The gallery's receive index is
    /// deliberately not part of it - archives grow, indices shift.</summary>
    public static string KeyFor(EventGift gift, EventGiftSaveProfile profile) =>
        $"{profile.GameLabel}|{gift.Generation}|{gift.CardId:0000}|{gift.Title}";

    /// <summary>What a key says after its game: the same distribution, whichever game it went to.</summary>
    private static string Card(string key) => key.IndexOf('|') is var bar and >= 0 ? key[(bar + 1)..] : key;

    /// <summary>True when the card was received in any game, or sent to the Bank from another generation's cards.</summary>
    public bool IsInjectedAnywhere(EventGift gift) => (_cards ??= [.. _injected.Select(Card)]).Contains(CardOf(gift));

    /// <summary>The last day the card was received in any game, when that is known.</summary>
    public DateOnly? ReceivedAnywhereOn(EventGift gift)
    {
        var card = CardOf(gift);
        return _days.Where(day => _injected.Contains(day.Key) && Card(day.Key) == card).Select(day => (DateOnly?)day.Value).Max();
    }

    /// <summary>The "game" of a card that went straight to the Bank.</summary>
    public const string Bank = "Bank";

    private static string CardOf(EventGift gift) => $"{gift.Generation}|{gift.CardId:0000}|{gift.Title}";
    private HashSet<string>? _cards;

    public void Record(string key, DateOnly? on = null)
    {
        // Received again: the first day stays.
        if (!_injected.Add(key)) return;
        _cards = null;
        _days[key] = on ?? DateOnly.FromDateTime(DateTime.Now);
        Save();
    }

    /// <summary>Forgets every marker. The user confirms this in the gallery's filter menu.</summary>
    public void Clear()
    {
        if (_injected.Count == 0) return;
        _injected.Clear();
        _cards = null;
        _days.Clear();
        Save();
    }

    private static string? DaysPath(string? path) => path is null ? null : Path.ChangeExtension(path, null) + "-days.json";

    private void Save()
    {
        if (_path is null) return;
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            WriteWhole(_path, JsonSerializer.Serialize(_injected.Order(StringComparer.Ordinal).ToArray()));
            WriteWhole(DaysPath(_path)!, JsonSerializer.Serialize(_days.Where(p => _injected.Contains(p.Key))
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .ToDictionary(p => p.Key, p => p.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A ledger that cannot be written must never break the wonder card menu.
        }
    }

    /// <summary>Written beside the file and flushed, then renamed over it: a crash leaves the old markers or the new ones.</summary>
    private static void WriteWhole(string path, string text)
    {
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }

    private static T? Load<T>(string? path) where T : class
    {
        try
        {
            return path is not null && File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            if (e is JsonException)
            {
                // Kept aside: the next marker writes over the file.
                try { File.Copy(path!, path + ".damaged", overwrite: true); }
                catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            }
            return null; // corrupt or locked ledger: start fresh rather than crash the shelf
        }
    }
}
