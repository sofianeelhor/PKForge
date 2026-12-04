using PKForge.Chrome;

namespace PKForge.App.Services;

/// <summary>
/// The player's color scheme: the default blues or one of the type themes. A player setting in
/// Settings > Misc, applied before the first page is built.
/// </summary>
public static class ColorThemeSetting
{
    private const string Key = "color_theme";

    /// <summary>
    /// The stored scheme, or the default when none is stored, or when the stored one is an
    /// achievement reward this book has not earned (an archive brought the setting without the
    /// unlock, say). The setting itself is kept: once the reward is earned the scheme comes back.
    /// </summary>
    public static ColorTheme Stored
    {
        get
        {
            var theme = ColorThemes.ById(Preferences.Default.Get<string?>(Key, null));
            if (RewardGate.IsUnlocked(theme)) return theme;
            AppLog.Info("theme", $"The {theme.Id} color scheme is locked here: the default is used until it is earned");
            return ColorThemes.Default;
        }
    }

    /// <summary>Applies the stored scheme. Call before any page reads a chrome color.</summary>
    public static void ApplyStored() => ColorTheme.Apply(Stored);

    public static void Set(ColorTheme theme)
    {
        Preferences.Default.Set(Key, theme.Id);
        ColorTheme.Apply(theme);
    }
}
