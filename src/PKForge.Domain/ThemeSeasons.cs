namespace PKForge.Domain;

/// <summary>The four seasons a seasonal colour scheme dresses its backdrop for.</summary>
public enum Season { Spring, Summer, Autumn, Winter }

/// <summary>
/// Which season a month is in, for a colour scheme whose backdrop follows the year (the Seasons
/// theme). By month alone, in quarters: March to May spring, June to August summer, September to
/// November autumn, December to February winter. The device's location is never read: the
/// calendar's seasons, not the sky's, the same for every player.
/// </summary>
public static class ThemeSeasons
{
    /// <summary>The season of <paramref name="month"/> (1 to 12).</summary>
    public static Season Of(int month)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(month, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(month, 12);
        return month switch
        {
            >= 3 and <= 5 => Season.Spring,
            >= 6 and <= 8 => Season.Summer,
            >= 9 and <= 11 => Season.Autumn,
            _ => Season.Winter,
        };
    }

    /// <summary>
    /// The backdrop asset of a seasonal scheme in <paramref name="month"/>: its base name and the
    /// season, lower case ("seasons" in May: "seasons_spring").
    /// </summary>
    public static string Backdrop(string name, int month)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return $"{name}_{Of(month).ToString().ToLowerInvariant()}";
    }
}
