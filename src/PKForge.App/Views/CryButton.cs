using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The cry button shared by the summary, the Bank's panel and the lower screen's inspector:
/// whether it shows, its pixel speaker, and playing a cry through <see cref="CryService"/> with
/// a word when it stays silent. The chip itself is painted by <see cref="CryChipPaint"/>.
/// </summary>
internal static class CryButton
{
    /// <summary>How long the chip shows its sound waves once a cry starts.</summary>
    public const int WavesMs = 500;

    /// <summary>The chip's label size in the summary's design pixels (the level chip's).</summary>
    public const float TextSize = 28;

    private static readonly Dictionary<string, SKImage?> Icons = new();
    private static readonly Dictionary<float, SKFont> Fonts = new();

    private static CryService? Service => IPlatformApplication.Current?.Services.GetService<CryService>();

    /// <summary>True when a cry button belongs on this Pokémon: cries on, not an egg, a species with a cry.</summary>
    public static bool Shows(int species, int form, int generation, bool gigantamax, bool egg) =>
        Service?.HasCry(species, form, generation, gigantamax, egg) == true;

    /// <summary>The white px_cry speaker (px_cry_waves while <paramref name="playing"/>), tinted when painted.</summary>
    public static SKImage? Icon(bool playing)
    {
        var name = playing ? "cry_waves" : "cry";
        if (Icons.TryGetValue(name, out var image)) return image;
        try
        {
            using var bitmap = SKBitmap.Decode(PksmIcons.GetPng(name, PksmIcons.White));
            image = bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or FileNotFoundException or ArgumentException) { image = null; }
        Icons[name] = image;
        return image;
    }

    /// <summary>The label's pixel font at a size (cached; UI thread).</summary>
    public static SKFont Font(float size)
    {
        if (!Fonts.TryGetValue(size, out var font) || !ReferenceEquals(font.Typeface, PixelFont.Face))
            Fonts[size] = font = new SKFont(PixelFont.Face, size) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        return font;
    }

    /// <summary>
    /// Plays the cry now (a cry already playing restarts as this one, never two at once).
    /// <paramref name="notice"/> hears why it stayed silent. True when the chip should show its
    /// sound waves: the cry started and the interface may move (the Animations setting).
    /// </summary>
    public static async Task<bool> PlayAsync(int species, int form, int generation, bool gigantamax, bool egg, Action<string> notice)
    {
        if (Service is not { } cries) return false;
        var outcome = await cries.PlayNowAsync(species, form, generation, gigantamax, egg);
        if (Explain(outcome) is { } why) notice(why);
        return outcome == CryOutcome.Played && MotionSetting.Any;
    }

    /// <summary>A short line for a cry that stayed silent; null when there is nothing to say.</summary>
    internal static string? Explain(CryOutcome outcome) => outcome switch
    {
        CryOutcome.Unavailable => "Couldn't download this cry. Check the connection and try again.",
        CryOutcome.Muted => "No cry: the media volume is at zero.",
        CryOutcome.Silent => "No cry: the cries' volume is at 0 in Settings.",
        CryOutcome.Broken => "This cry could not be played. Try again.",
        _ => null,
    };
}
