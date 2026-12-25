namespace PKForge.Domain;

/// <summary>A day of restore points: its name and the points made that day, as places in the list they came from.</summary>
public sealed record RestoreDay(string Name, IReadOnlyList<int> Points);

/// <summary>
/// The restore points of a save as the blades of a shutter: packed on a game's edge, one thin
/// blade a point, or spread over a page with one of them open. Newest first, as they are kept.
/// </summary>
public static class RestoreBlades
{
    /// <summary>How many blades the edge holds; the number beside it tells how many there are.</summary>
    public const int Most = 28;

    /// <summary>How wide the packed blades may stand, in all.</summary>
    public const int Widest = 64;

    /// <summary>The points that stand on the edge: the newest, and every kept one that is older.</summary>
    public static IReadOnlyList<int> Packed(IReadOnlyList<BackupInfo> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count <= Most) return [.. Enumerable.Range(0, points.Count)];
        // The kept ones first in line for a place, the newest of the others after them.
        return
        [
            .. Enumerable.Range(0, points.Count).OrderByDescending(i => points[i].Pinned).ThenBy(i => i).Take(Most).Order(),
        ];
    }

    /// <summary>Where each packed blade begins: two units a blade, one more between two days while there is room for it.</summary>
    public static IReadOnlyList<float> Offsets(IReadOnlyList<BackupInfo> points, IReadOnlyList<int> packed, TimeSpan zone)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(packed);
        var gaps = Math.Max(0, Widest - packed.Count * 2);
        var at = new float[packed.Count];
        for (var i = 1; i < packed.Count; i++)
        {
            var parted = gaps > 0 && DayOf(points[packed[i]], zone) != DayOf(points[packed[i - 1]], zone);
            if (parted) gaps--;
            at[i] = at[i - 1] + (parted ? 3 : 2);
        }
        return at;
    }

    /// <summary>The points of a list by the day they were made, the last day first.</summary>
    /// <param name="shown">The points that are shown, as places in <paramref name="points"/>.</param>
    public static IReadOnlyList<RestoreDay> Days(IReadOnlyList<BackupInfo> points, IReadOnlyList<int> shown, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(shown);
        return [.. shown.GroupBy(i => DayOf(points[i], now.Offset)).Select(day => new RestoreDay(RestorePoints.Day(points[day.First()].CreatedUtc, now), [.. day]))];
    }

    /// <summary>
    /// The point another day begins with: the next day's first one, or this day's own first one
    /// when going back from the middle of it, then the day before's.
    /// </summary>
    public static int Turn(IReadOnlyList<RestoreDay> days, int from, int by)
    {
        ArgumentNullException.ThrowIfNull(days);
        var day = days.ToList().FindIndex(d => d.Points.Contains(from));
        if (day < 0) return from;
        if (by < 0 && days[day].Points[0] != from) return days[day].Points[0];
        return days[Math.Clamp(day + by, 0, days.Count - 1)].Points[0];
    }

    /// <summary>Which blades are spread when there are more than fit: those around the open one.</summary>
    public static (int First, int Count) Window(int count, int open, int most)
    {
        if (count <= most) return (0, count);
        return (Math.Clamp(open - most / 2, 0, count - most), most);
    }

    private static DateTime DayOf(BackupInfo point, TimeSpan zone) => point.CreatedUtc.ToOffset(zone).Date;
}
