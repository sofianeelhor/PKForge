using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The small Pokémon that ride on the wheels, at whole steps of their own pixels. A shiny one is the
/// same drawing in its shiny colours, where the boxes put another drawing at that size.
/// </summary>
internal static class WheelMons
{
    // Made once for the app's lifetime (a few hundred at most). UI thread only.
    private static readonly Dictionary<string, SKImage?> Shiny = new(StringComparer.Ordinal);

    /// <summary>A Pokémon's box icon, the middle of what is drawn on a point; false while it loads.</summary>
    public static bool Rider(this ChipArt a, ISpriteService sprites, SpriteLook look, SKPoint at, float step, Action loaded)
    {
        if (!sprites.TryGetShowdownIcon(look, loaded, out var sheet, out var cell)) return false;
        if (sheet is not null)
        {
            var drawn = BoxGridRenderer.FootprintOf(sheet, cell);
            if (look.Shiny)
            {
                if (!TryShiny(sprites, look, sheet, drawn, loaded, out var own)) return false;
                if (own is not null)
                {
                    a.Picture(own, new SKRectI(0, 0, own.Width, own.Height), at.X, at.Y, step, standing: false);
                    return true;
                }
            }
            a.Picture(SpriteImages.Of(sheet), drawn, at.X, at.Y, step, standing: false);
            return true;
        }
        // No icon of its own (a hack's Pokémon, some forms): its box sprite, no larger than an icon.
        if (sprites.GetSprite(look) is not { } sprite)
        {
            sprites.Warm(look, loaded);
            return false;
        }
        var bounds = ChipArt.Bounds(sprite);
        var body = new DialBody(SpriteImages.Of(sprite), bounds);
        a.Picture(body.Image, bounds, at.X, at.Y, body.Step(32 * step / 3, 30 * step / 3, step), standing: false);
        return true;
    }

    /// <summary>The icon in the colours its shiny sprite has where its usual one has these; null when there is none to take them from.</summary>
    private static bool TryShiny(ISpriteService sprites, SpriteLook look, SKBitmap sheet, SKRectI drawn, Action loaded, out SKImage? own)
    {
        if (Shiny.TryGetValue(look.CacheKey, out own)) return true;
        if (!sprites.TryGetShinySprite(look, loaded, out var lit)) return false;
        if (lit is null) { Shiny[look.CacheKey] = null; return true; }
        var usual = look with { Shiny = false };
        if (sprites.GetSprite(usual) is not { } plain) { sprites.Warm(usual, loaded); return false; }
        if (sprites.GetSprite(look) is not { } shining) { sprites.Warm(look, loaded); return false; }
        Shiny[look.CacheKey] = own = Recolour(sheet, drawn, plain, shining);
        return true;
    }

    private static SKImage? Recolour(SKBitmap sheet, SKRectI drawn, SKBitmap plain, SKBitmap shining)
    {
        // The two sprites are one drawing in two sets of colours, or they say nothing about each other.
        if (plain.Width != shining.Width || plain.Height != shining.Height) return null;
        var turns = new Dictionary<uint, SKColor>();
        var (before, after) = (plain.Pixels, shining.Pixels);
        var (shared, apart) = (0, 0);
        for (var i = 0; i < before.Length; i++)
        {
            var (here, there) = (before[i].Alpha >= 128, after[i].Alpha >= 128);
            if (here != there) apart++;
            if (!here || !there) continue;
            shared++;
            turns[(uint)before[i].WithAlpha(255)] = after[i].WithAlpha(255);
        }
        if (shared == 0 || apart * 20 > shared) return null;
        var known = turns.Select(turn => (From: (SKColor)turn.Key, To: turn.Value)).ToArray();
        var made = new Dictionary<uint, SKColor>();
        using var bitmap = new SKBitmap(drawn.Width, drawn.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var pixels = new SKColor[drawn.Width * drawn.Height];
        for (var y = 0; y < drawn.Height; y++)
            for (var x = 0; x < drawn.Width; x++)
            {
                var c = sheet.GetPixel(drawn.Left + x, drawn.Top + y);
                if (c.Alpha < 128) continue;
                var key = (uint)c.WithAlpha(255);
                if (!made.TryGetValue(key, out var turned))
                {
                    var (from, to) = known.MinBy(turn => Distance(turn.From, c));
                    // What stays the same in the two sprites stays as the icon has it.
                    made[key] = turned = from == to ? c.WithAlpha(255) : to;
                }
                pixels[y * drawn.Width + x] = turned;
            }
        bitmap.Pixels = pixels;
        return SKImage.FromBitmap(bitmap);
    }

    /// <summary>How far two colours are: their hue counts more than how light they are.</summary>
    private static float Distance(SKColor a, SKColor b)
    {
        float grayA = (a.Red + a.Green + a.Blue) / 3f, grayB = (b.Red + b.Green + b.Blue) / 3f;
        static float Square(float v) => v * v;
        return Square(a.Red - b.Red) + Square(a.Green - b.Green) + Square(a.Blue - b.Blue)
            + 6 * (Square(a.Red - grayA - b.Red + grayB) + Square(a.Green - grayA - b.Green + grayB) + Square(a.Blue - grayA - b.Blue + grayB));
    }

    private static readonly string[] Spark = ["...#...", "...#...", "#######", ".#####.", "..###..", ".##.##.", ".#...#."];

    /// <summary>The shiny's star on a slice, dark all round so it reads on any Pokémon.</summary>
    public static void Glint(this ChipArt a, SKPoint at)
    {
        var (x, y) = (ChipArt.Round(at.X) - 3, ChipArt.Round(at.Y) - 3);
        foreach (var (dx, dy) in ((int, int)[])[(1, 0), (-1, 0), (0, 1), (0, -1)]) a.Glyph(Spark, x + dx, y + dy, ChipArt.Edge);
        a.Glyph(Spark, x, y, Chrome.Pksm.ShinyGold);
    }
}
