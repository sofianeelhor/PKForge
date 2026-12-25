using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// The passport's paper and inks, taken from the current theme's roles: a pale paper of the
/// theme's accent hue (pale on the dark themes too, a book on the desk), its rules and spine a
/// few steps deeper, and every ink deepened until it reads at 4.5:1 or better on the paper.
/// The LCD theme keeps its own four shades.
/// </summary>
public sealed record PassportInk(
    SKColor Paper, SKColor PaperShade, SKColor Rule, SKColor Ink, SKColor SoftInk, SKColor Locked,
    SKColor Cover, SKColor CoverEdge, SKColor Hardcore, IReadOnlyList<SKColor> TierInk, IReadOnlyList<SKColor> TierFill,
    IReadOnlyList<SKColor> TierPillInk)
{
    private sealed record Cached(int Version, PassportInk Ink);

    private static Cached? _cached;

    /// <summary>The inks of the current theme (rebuilt when the theme changes).</summary>
    public static PassportInk Current
    {
        get
        {
            var version = ColorTheme.Version;
            if (_cached is { } known && known.Version == version) return known.Ink;
            var ink = Derive(ColorTheme.Current);
            _cached = new Cached(version, ink);
            return ink;
        }
    }

    // The tiers' inks as designed, and the pale metal of their pills.
    private static readonly SKColor[] BaseTierInk = [new(120, 58, 30), new(70, 84, 110), new(130, 84, 10), new(40, 120, 140)];
    private static readonly SKColor[] BaseTierFill = [new(196, 110, 60), new(160, 172, 192), new(214, 160, 30), new(110, 200, 220)];

    public static PassportInk Derive(ColorTheme t)
    {
        if (t.Id == "lcd")
        {
            // The handheld's ladder: the lightest cell is the paper, the darkest the ink.
            var lightest = t.Well; var light = t.Deck; var dark = new SKColor(0x30, 0x62, 0x30); var darkest = t.Void;
            SKColor[] inks = [darkest, darkest, darkest, darkest];
            return new PassportInk(lightest, light, light, darkest, t.InkSoft, dark, light, darkest, darkest, inks,
                [light, light, light, light], inks);
        }
        var hue = t.Blue;
        var paper = Mix(hue, SKColors.White, 0.88f);
        var shade = Mix(hue, SKColors.White, 0.74f);
        var rule = Mix(hue, SKColors.White, 0.60f);
        var ink = Legible(Mix(hue, new SKColor(8, 10, 20), 0.72f), paper, 7.0);
        var soft = Legible(Mix(hue, new SKColor(8, 10, 20), 0.42f), paper, 4.5);
        // A place not yet stamped stays pale but never fades out (a grey hue mixes very light).
        var locked = Legible(Mix(hue, SKColors.White, 0.46f), paper, 2.0);
        var tierInk = BaseTierInk.Select(c => Legible(c, paper, 4.5)).ToArray();
        var pillInk = BaseTierFill.Select((fill, i) => Legible(BaseTierInk[i], fill, 4.5)).ToArray();
        var cover = t.Light ? Mix(hue, SKColors.Black, 0.25f) : t.Grid;
        return new PassportInk(paper, shade, rule, ink, soft, locked, cover, t.Void,
            Legible(new SKColor(0xC8, 0x28, 0x28), paper, 4.5), tierInk, BaseTierFill, pillInk);
    }

    public static SKColor Mix(SKColor a, SKColor b, float toB) => new(
        (byte)Math.Round(a.Red + (b.Red - a.Red) * toB),
        (byte)Math.Round(a.Green + (b.Green - a.Green) * toB),
        (byte)Math.Round(a.Blue + (b.Blue - a.Blue) * toB));

    /// <summary><paramref name="color"/>, deepened in small steps until it reads at <paramref name="ratio"/> on <paramref name="ground"/>.</summary>
    public static SKColor Legible(SKColor color, SKColor ground, double ratio)
    {
        for (var i = 0; i < 40 && Contrast(color, ground) < ratio; i++) color = Mix(color, SKColors.Black, 0.08f);
        return color;
    }

    public static double Contrast(SKColor a, SKColor b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(SKColor c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.Red) + 0.7152 * Channel(c.Green) + 0.0722 * Channel(c.Blue);
    }
}
