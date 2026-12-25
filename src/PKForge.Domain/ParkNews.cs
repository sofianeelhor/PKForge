namespace PKForge.Domain;

/// <summary>A face in a piece of news: a Pokémon's portrait, and the resident to go and see (none
/// for a wild Pokémon or one that has left).</summary>
public sealed record ParkNewsFace(int Species, int Form = 0, bool Shiny = false, string? Id = null, string Emotion = "Normal");

/// <summary>What a piece of news with nobody in it shows instead of a face.</summary>
public enum ParkNewsMark { Park, Night, Rain }

/// <summary>Something that happened at the park, as the news tells it.</summary>
public sealed record ParkNewsItem(string Id, DateTimeOffset At, string Text, IReadOnlyList<ParkNewsFace> Faces,
    ParkNewsMark Mark = ParkNewsMark.Park, bool Kept = false);

/// <summary>
/// The park's news: what happened over the last week, newest first, and the pieces the player
/// kept, which stay for good. Pure: the store and the clock live outside.
/// </summary>
public static class ParkNews
{
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);

    /// <summary>The most news a week keeps, so a crowded park never makes the book heavy.</summary>
    public const int MaximumWeek = 300;

    /// <summary>The book with new pieces in it: each id once (a kept one stays kept), the others
    /// gone after a week.</summary>
    public static ParkNewsItem[] Add(IReadOnlyList<ParkNewsItem> book, IEnumerable<ParkNewsItem> news, DateTimeOffset now)
    {
        var byId = book.ToDictionary(n => n.Id);
        foreach (var item in news)
            byId[item.Id] = byId.TryGetValue(item.Id, out var known) ? item with { Kept = known.Kept || item.Kept } : item;
        return Trim(byId.Values, now);
    }

    /// <summary>Keeps a piece of news for good, or lets it go with the week again. A piece the book
    /// does not have yet (one from the park's journal) comes in with it.</summary>
    public static ParkNewsItem[] Keep(IReadOnlyList<ParkNewsItem> book, ParkNewsItem item, bool kept, DateTimeOffset now) =>
        Trim(book.Where(n => n.Id != item.Id).Append(item with { Kept = kept }), now);

    /// <summary>The last week's news, newest first: the book's and the journal's, each once.</summary>
    public static ParkNewsItem[] ThisWeek(IReadOnlyList<ParkNewsItem> book, IEnumerable<ParkNewsItem> journal, DateTimeOffset now)
    {
        var ids = book.Select(n => n.Id).ToHashSet();
        return book.Concat(journal.Where(n => ids.Add(n.Id)))
            .Where(n => now - n.At < Week && n.At <= now + TimeSpan.FromMinutes(5))
            .OrderByDescending(n => n.At).Take(MaximumWeek).ToArray();
    }

    /// <summary>The kept pieces, newest first.</summary>
    public static ParkNewsItem[] KeptOnes(IReadOnlyList<ParkNewsItem> book) =>
        book.Where(n => n.Kept).OrderByDescending(n => n.At).ToArray();

    /// <summary>The day a piece of news is filed under: Today, Yesterday, the weekday in the last
    /// week, else its date.</summary>
    public static string Day(DateTime at, DateTime now) => (now.Date - at.Date).Days switch
    {
        <= 0 => "Today",
        1 => "Yesterday",
        < 7 => at.DayOfWeek.ToString(),
        _ => at.Year == now.Year ? at.ToString("MMMM d", System.Globalization.CultureInfo.InvariantCulture)
            : at.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)
    };

    private static ParkNewsItem[] Trim(IEnumerable<ParkNewsItem> items, DateTimeOffset now)
    {
        var all = items.OrderByDescending(n => n.At).ToArray();
        var week = all.Where(n => !n.Kept && now - n.At < Week).Take(MaximumWeek);
        return all.Where(n => n.Kept).Concat(week).OrderByDescending(n => n.At).ToArray();
    }
}
