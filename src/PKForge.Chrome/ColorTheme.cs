namespace PKForge.Chrome;

/// <summary>
/// One color theme: a value for every chrome role (<see cref="ColorThemes"/>). Colors with a meaning in the games (types, HP, legality,
/// gender, shiny, status) are not roles and never change with the theme; a light theme only
/// deepens a few of them so they stay readable on its pale fills.
/// </summary>
public sealed partial record ColorTheme
{
    /// <summary>The stored preference value.</summary>
    public required string Id { get; init; }

    /// <summary>The name the picker shows.</summary>
    public required string Name { get; init; }

    /// <summary>
    /// The theme's own pixel scene behind the grid pages (an asset name), or null for the logo's
    /// grid. Its top rows must be the <see cref="Sky"/> color: a tall page shows more of it.
    /// </summary>
    public string? Backdrop { get; init; }

    /// <summary>
    /// A backdrop that follows the year: one scene per season, the asset named after
    /// <see cref="Backdrop"/> and the season (<see cref="PKForge.Domain.ThemeSeasons"/>).
    /// </summary>
    public bool Seasonal { get; init; }

    /// <summary>The backdrop asset to paint in <paramref name="month"/> (1 to 12): the season's for a
    /// <see cref="Seasonal"/> scheme, else <see cref="Backdrop"/>.</summary>
    public string? BackdropIn(int month) =>
        Seasonal && Backdrop is not null ? PKForge.Domain.ThemeSeasons.Backdrop(Backdrop, month) : Backdrop;

    /// <summary>
    /// The colour above the scene, where a page taller than the art shows it: the art's own
    /// ground, for a theme whose panels (<see cref="Deck"/>) are not the scene's colour. Null for
    /// <see cref="Deck"/>.
    /// </summary>
    public SkiaSharp.SKColor? BackdropSky { get; init; }

    /// <summary>The colour above the scene: <see cref="BackdropSky"/>, or the deck.</summary>
    public SkiaSharp.SKColor Sky => BackdropSky ?? Deck;

    /// <summary>
    /// The achievement reward that unlocks this theme (<c>PKForge.Domain.Achievements.AchievementRewards</c>),
    /// or null for a theme every player has. Only new themes are gated: the ones PKForge already had stay free.
    /// </summary>
    public string? RewardKey { get; init; }

    /// <summary>
    /// A light theme: dark ink on pale fills. The chrome every theme keeps dark (the void title
    /// bar and pager keys, the accent key discs, type plates) then takes pale ink, dark text
    /// wears a pale drop, and the signals take their deep shades (see <see cref="Pksm"/>).
    /// False for the dark themes, which this changes in nothing.
    /// </summary>
    public bool Light { get; init; }

    // The theme's own signal shades, for fills the shared ones are not tuned for (the shared
    // light shades are tuned for white). Null keeps the shared shade (see Pksm); the hue never
    // changes, only how deep it is.

    /// <summary>The legal green, or null for the shared one.</summary>
    public SkiaSharp.SKColor? SignalLegal { get; init; }

    /// <summary>The illegal red (also the cursor and destructive red), or null for the shared one.</summary>
    public SkiaSharp.SKColor? SignalIllegal { get; init; }

    /// <summary>The shiny gold, or null for the shared one.</summary>
    public SkiaSharp.SKColor? SignalGold { get; init; }

    /// <summary>The female pink, or null for the shared one.</summary>
    public SkiaSharp.SKColor? SignalFemale { get; init; }

    /// <summary>The male blue (also the blue marking and four IV stars), or null for the shared one.</summary>
    public SkiaSharp.SKColor? SignalMale { get; init; }

    /// <summary>
    /// The pale chrome on the panels (the menu icons, hairlines: <see cref="Pksm.PanelWhite"/>), or
    /// null for white (the ink in a light theme). For a theme whose artist drew its icons tinted.
    /// </summary>
    public SkiaSharp.SKColor? IconInk { get; init; }

    /// <summary>The theme every chrome color reads now.</summary>
    // Resolved on first read, not in a field initializer: building the themes in ColorThemes.All
    // can run this type's static initializer (Android does), and All is not assigned yet then.
    public static ColorTheme Current => _current ??= ColorThemes.Default;

    private static ColorTheme? _current;

    /// <summary>Bumped on every change: caches of themed pixels key on it.</summary>
    public static int Version { get; private set; }

    /// <summary>Raised after <see cref="Current"/> changes, for caches to drop themed pixels.</summary>
    public static event Action? Changed;

    /// <summary>Makes <paramref name="theme"/> the current theme; nothing happens when it already is.</summary>
    public static void Apply(ColorTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        if (ReferenceEquals(theme, Current)) return;
        _current = theme;
        Version++;
        Changed?.Invoke();
    }
}

public static partial class ColorThemes
{
    /// <summary>The app's own blues.</summary>
    public static ColorTheme Default => All[0];

    /// <summary>The theme stored under <paramref name="id"/>, or the default when none is.</summary>
    public static ColorTheme ById(string? id)
    {
        foreach (var theme in All)
            if (theme.Id == id) return theme;
        return Default;
    }
}
