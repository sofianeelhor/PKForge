using PKForge.Chrome;

namespace PKForge.App.Services;

/// <summary>
/// How the PC boxes show their game wallpaper: in its own colours (the default), in the color
/// scheme's tones, veiled, duotone, or horizon. A player setting in Settings.
/// </summary>
public static class BoxBackground
{
    private const string Key = "box_background";
    private static StoragePaint.WallpaperStyle? _style;

    /// <summary>Read once and kept: the boxes ask at every frame. (An import of settings asks for a restart.)</summary>
    public static StoragePaint.WallpaperStyle Style => _style ??=
        Enum.TryParse<StoragePaint.WallpaperStyle>(Preferences.Default.Get(Key, nameof(StoragePaint.WallpaperStyle.Original)), out var style)
            ? style
            : StoragePaint.WallpaperStyle.Original;

    public static void Set(StoragePaint.WallpaperStyle style)
    {
        _style = style;
        Preferences.Default.Set(Key, style.ToString());
    }

    public static string Name(StoragePaint.WallpaperStyle style) => style switch
    {
        StoragePaint.WallpaperStyle.Duotone => "Duotone",
        StoragePaint.WallpaperStyle.Horizon => "Horizon",
        StoragePaint.WallpaperStyle.Veiled => "Veiled",
        StoragePaint.WallpaperStyle.Blue => "Color scheme",
        _ => "Real colors",
    };
}
