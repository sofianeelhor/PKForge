using CommunityToolkit.Mvvm.ComponentModel;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Theme;

/// <summary>
/// MAUI-facing design tokens. The single source of truth for colors is <see cref="Pksm"/>
/// (PKForge.Chrome); this maps those SKColors to MAUI Colors so views never hardcode values.
/// Chrome tokens follow the current <see cref="ColorTheme"/>; signals (legality, shiny, the
/// summary page accents, the gift world) keep their values in every theme.
/// </summary>
public static class UiTokens
{
    private static Color As(SKColor c) => Color.FromRgb(c.Red, c.Green, c.Blue);

    // One Color instance per token and theme: views compare a control's color against a token
    // to read its state, which only holds while the token keeps returning the same instance.
    private static readonly Dictionary<string, Color> Cache = [];
    private static int _cacheVersion = -1;

    private static Color Themed(Color value, [System.Runtime.CompilerServices.CallerMemberName] string token = "")
    {
        lock (Cache)
        {
            if (_cacheVersion != ColorTheme.Version)
            {
                Cache.Clear();
                _cacheVersion = ColorTheme.Version;
            }
            if (Cache.TryGetValue(token, out var cached)) return cached;
            Cache[token] = value;
            return value;
        }
    }

    // ---- Surfaces ----
    public static Color Paper => Themed(As(Pksm.Paper));              // white content cards on worlds
    public static Color ShellEdge => Themed(As(Pksm.PaperEdge));        // soft grey border
    public static Color ShellPress => Themed(As(Pksm.PaperShade));
    public static Color Housing => Themed(As(Pksm.Housing));           // the grey grid page backdrop
    public static Color Navy0 => Themed(As(Pksm.Paper));
    public static Color Navy1 => Themed(As(Pksm.Ink));
    public static Color Blueprint => Themed(As(Pksm.SelectBorder));

    // ---- Ink ----
    public static Color Ink0 => Themed(As(Pksm.Ink));
    public static Color Ink1 => Themed(As(Pksm.InkSoft));
    public static Color InkSoft => Themed(As(Pksm.InkSoft));
    public static Color SelectFill => Themed(As(Pksm.SelectFill));

    // ---- Chrome accents ----
    public static Color Maroon => Themed(As(Pksm.HeaderBlue));       // logo-navy header strips
    public static Color MaroonDeep => Themed(As(Pksm.ButtonBlueDeep));
    public static Color MenuBlueDeep => Themed(As(Pksm.StorageMenuBlueDeep));
    public static Color Cyan => Themed(As(Pksm.ButtonBlue));
    public static readonly Color GiftRed = As(Pksm.GiftRed);
    public static Color BagCyanEdge => Themed(As(Pksm.BagCyanEdge));

    // ---- Signal (functional, reserved) ----
    // Deeper shades on a light theme (Pksm): themed like the chrome tokens.
    public static Color Green => Themed(As(Pksm.Legal));
    public static Color Warn => Themed(As(Pksm.ShinyGold));
    public static Color Bad => Themed(As(Pksm.Illegal));
    public static Color DefaultAccent => Themed(Cyan);

    public static Color Bright => Themed(As(ColorTheme.Current.Bright));   // pure white chrome: titles, highlights
    public static Color OnAccent => Themed(As(Pksm.AccentInk));                 // ink on the accent (key discs)
    public static Color OnVoid => Themed(As(Pksm.OnDark(Pksm.Ink)));            // ink on the void (pager keys, count plates)
    public static Color OnVoidBright => Themed(As(Pksm.OnDark(ColorTheme.Current.Bright))); // the title bar's caption
    public static Color Scrim => Themed(As(Pksm.LogoVoid).WithAlpha(0xCC / 255f));
    public static SKColor SkShinyGold => Pksm.ShinyGold;
    public static SKColor SkDefaultAccent => Pksm.SelectBorder;

    // ---- Sizes and colours of the summary, one source for every screen ----

    // Type scale (dp). Nothing readable goes under TextSmall; no tracking, no forced caps.
    public const double TextSmall = 12.5;   // captions, detail lines, secondary facts
    public const double TextBody = 13.5;    // body copy, row values, buttons
    public const double TextLabel = 14;     // row labels, hint labels
    public const double TextTitle = 15;     // header strips, menu rows

    // Shape.
    public const double PanelRadius = 6;    // device panels
    public const double PanelEdge = 2;      // the cobalt bezel
    public const double ControlEdge = 1.5;  // menu-button edge
    public static Color PanelShadow => Themed(As(Pksm.LogoVoid));                            // hard pixel drop
    public static Color DropShadow => Themed(As(ColorTheme.Current.Shadow));                 // a light theme's pale drop
    /// <summary>The 1 dp drop under a label in <paramref name="ink"/>: the void, or pale under a light theme's dark ink.</summary>
    public static Color TextShadow(Color ink) => As(Pksm.TextShadow(new SKColor((byte)(ink.Red * 255), (byte)(ink.Green * 255), (byte)(ink.Blue * 255)), Pksm.LogoVoid));
    public static Color Outline => Themed(As(Pksm.ButtonBlueDeep));                          // void outline
    public static Color Divider => Themed(As(Pksm.PaperEdge).WithAlpha(0x70 / 255f));
}

/// <summary>The 18 Pokémon type colors (PKHeX type IDs 0–17), adaptive-theme source.</summary>
public static class TypePalette
{
    private static readonly string[] Colors =
    [
        "#A8A77A", "#C22E28", "#A98FF3", "#A33EA1", "#E2BF65", "#B6A136",
        "#A6B91A", "#735797", "#B7B7CE", "#EE8130", "#6390F0", "#7AC74C",
        "#F7D02C", "#F95587", "#96D9D6", "#6F35FC", "#705746", "#D685AD",
    ];

    public static Color ForType(int typeId) =>
        (uint)typeId < (uint)Colors.Length ? Color.FromArgb(Colors[typeId]) : UiTokens.DefaultAccent;
}

/// <summary>Owns the adaptive accent derived from the selected Pokémon's type(s).</summary>
public partial class ThemeService : ObservableObject
{
    [ObservableProperty] private Color _accent = UiTokens.DefaultAccent;
    [ObservableProperty] private SKColor _skAccent = UiTokens.SkDefaultAccent;

    public void ApplyTypes(IReadOnlyList<int>? types)
    {
        var baseColor = types is { Count: > 0 } ? TypePalette.ForType(types[0]) : UiTokens.DefaultAccent;
        var adjusted = WithSaturation(baseColor, 0.85f);
        Accent = adjusted;
        SkAccent = new SKColor(
            (byte)(adjusted.Red * 255), (byte)(adjusted.Green * 255), (byte)(adjusted.Blue * 255));
    }

    /// <summary>Scales HSL saturation so theme color never competes with legality status colors.</summary>
    private static Color WithSaturation(Color color, float factor)
    {
        var r = color.Red; var g = color.Green; var b = color.Blue;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2f;
        if (Math.Abs(max - min) < 1e-6f) return color;
        var saturation = lightness < 0.5f
            ? (max - min) / (max + min)
            : (max - min) / (2f - max - min);
        saturation = Math.Clamp(saturation * factor, 0f, 1f);

        var hue = GetHue(r, g, b, max, min);
        var q = lightness < 0.5f
            ? lightness * (1f + saturation)
            : lightness + saturation - lightness * saturation;
        var p = 2f * lightness - q;
        return Color.FromRgb(
            HueToRgb(p, q, hue + 1f / 3f),
            HueToRgb(p, q, hue),
            HueToRgb(p, q, hue - 1f / 3f));
    }

    private static float GetHue(float r, float g, float b, float max, float min)
    {
        var delta = max - min;
        float hue;
        if (Math.Abs(max - r) < 1e-6f) hue = (g - b) / delta % 6f;
        else if (Math.Abs(max - g) < 1e-6f) hue = (b - r) / delta + 2f;
        else hue = (r - g) / delta + 4f;
        hue /= 6f;
        return hue < 0f ? hue + 1f : hue;
    }

    private static float HueToRgb(float p, float q, float t)
    {
        if (t < 0f) t += 1f;
        if (t > 1f) t -= 1f;
        if (t < 1f / 6f) return p + (q - p) * 6f * t;
        if (t < 1f / 2f) return q;
        if (t < 2f / 3f) return p + (q - p) * (2f / 3f - t) * 6f;
        return p;
    }
}
