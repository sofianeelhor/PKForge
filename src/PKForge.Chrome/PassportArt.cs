using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using PKForge.Domain.Achievements;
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

    /// <summary>Whichever of the theme's darkest and white reads better on <paramref name="fill"/>.</summary>
    public static SKColor On(SKColor fill, ColorTheme t) =>
        Contrast(t.Void, fill) >= Contrast(SKColors.White, fill) ? t.Void : SKColors.White;
}

/// <summary>
/// The passport's ink stamps, baked once per achievement, look and theme into small bitmaps at
/// a fixed cell grid (two cells per art pixel), already turned to their tilt by a nearest-pixel
/// rotation in cell space: drawn later with nearest sampling at whole device pixels per cell,
/// so a tilted stamp stays as crisp as an upright one. Thread-safe: <see cref="Warm"/> runs off
/// the UI thread so the screen opens on baked stamps.
/// </summary>
public static class PassportArt
{
    /// <summary>Cells per art pixel in a baked stamp.</summary>
    public const int CellsPerPixel = 2;

    /// <summary>A small stamp's side, in art pixels; the note's large stamp is twice it.</summary>
    public const int StampSize = 36;

    private const int N = StampSize * CellsPerPixel;

    private static readonly ConcurrentDictionary<(string Id, bool Big, BadgeLook Look, int Theme, SKImage? Sprite), SKImage> Cache = new();
    private static readonly ConcurrentDictionary<int, SKImage> HardcoreStamps = new();

    /// <summary>A stable hash of an id (the tilt and the shape must not change between runs).</summary>
    private static uint Hash(string id)
    {
        var h = 2166136261u;
        foreach (var ch in id) { h ^= ch; h *= 16777619u; }
        return h;
    }

    /// <summary>The stamp's tilt, −12° to +10°, fixed per id.</summary>
    public static int Tilt(string id) => (int)(Hash(id) % 23) - 12;

    /// <summary>0 ring, 1 frame, 2 octagon, fixed per id.</summary>
    public static int Shape(string id) => (int)(Hash(id) / 23 % 3);

    /// <summary>The baked stamp of <paramref name="tile"/>: small for the visa page, big for the note.</summary>
    public static SKImage Stamp(AchievementTile tile, bool big)
    {
        var look = tile.Look;
        var key = (tile.Progress.Definition.Id, big, look, ColorTheme.Version, look == BadgeLook.Secret ? null : tile.Icon);
        return Cache.GetOrAdd(key, k => Bake(tile.Progress.Definition, k.Sprite, look, big, PassportInk.Current));
    }

    /// <summary>Bakes every stamp of <paramref name="tiles"/> (small and big) for the current theme.</summary>
    public static void Warm(IEnumerable<AchievementTile> tiles)
    {
        foreach (var tile in tiles)
        {
            Stamp(tile, false);
            Stamp(tile, true);
        }
        Hardcore();
    }

    /// <summary>Drops stamps baked for older themes.</summary>
    public static void Trim()
    {
        var version = ColorTheme.Version;
        foreach (var key in Cache.Keys)
            if (key.Theme != version && Cache.TryRemove(key, out var stale)) stale.Dispose();
    }

    /// <summary>
    /// Draws a baked stamp centred on (<paramref name="cx"/>, <paramref name="cy"/>) in device
    /// pixels, each cell <paramref name="cell"/> whole device pixels, nearest sampled.
    /// </summary>
    public static void Draw(SKCanvas c, SKImage image, float cx, float cy, int cell)
    {
        var w = image.Width * cell;
        var h = image.Height * cell;
        var left = MathF.Round(cx - w / 2f);
        var top = MathF.Round(cy - h / 2f);
        c.DrawImage(image, SKRect.Create(left, top, w, h), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
    }

    // ── Baking ──

    private static SKImage Bake(AchievementDefinition definition, SKImage? sprite, BadgeLook look, bool big, PassportInk ink)
    {
        using var flat = new SKBitmap(new SKImageInfo(N, N, SKColorType.Rgba8888, SKAlphaType.Premul));
        flat.Erase(SKColors.Transparent);
        var seed = Hash(definition.Id);
        if (look == BadgeLook.Earned) InkStamp(flat, Shape(definition.Id), ink.TierInk[(int)definition.Tier], seed);
        else Dotted(flat, ink.Locked);
        using (var canvas = new SKCanvas(flat))
        {
            if (look == BadgeLook.Secret) Pattern(canvas, Question, N / 2, N / 2 - 1, 1, ink.Locked);
            else if (sprite is not null)
            {
                // The item, one sprite pixel per cell; a silhouette while locked.
                var fit = Math.Min(1f, Math.Min(26f / sprite.Width, 22f / sprite.Height));
                var w = Math.Max(1, (int)(sprite.Width * fit));
                var h = Math.Max(1, (int)(sprite.Height * fit));
                var cy = look == BadgeLook.Earned ? N / 2 - 6 : N / 2;
                var dest = SKRect.Create(N / 2 - w / 2, cy - h / 2, w, h);
                using var paint = look == BadgeLook.Earned ? null
                    : new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(ink.Locked, SKBlendMode.SrcIn) };
                canvas.DrawImage(sprite, dest, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), paint);
            }
        }
        var source = big ? Upscale(flat, 2) : flat.Copy();
        try
        {
            // Only an inked stamp is tilted: a dotted place waits upright.
            var turned = look == BadgeLook.Earned ? Rotate(source, Tilt(definition.Id)) : source.Copy();
            using (turned) return SKImage.FromBitmap(turned);
        }
        finally { source.Dispose(); }
    }

    /// <summary>The ink: an outer ring two art pixels wide, an inner ring, and a band, worn in a few places.</summary>
    private static void InkStamp(SKBitmap bitmap, int shape, SKColor color, uint seed)
    {
        var pixels = Pixels(bitmap);
        var packed = Pack(color);
        const float c = N / 2f - 0.5f;
        const float outer = 16f * CellsPerPixel, inner = 12f * CellsPerPixel;
        for (var y = 0; y < N; y++)
            for (var x = 0; x < N; x++)
            {
                var dx = MathF.Abs(x - c);
                var dy = MathF.Abs(y - c);
                var d = shape switch
                {
                    0 => MathF.Sqrt(dx * dx + dy * dy),
                    1 => MathF.Max(dx, dy * 15f / 13f),
                    _ => MathF.Max(MathF.Max(dx, dy), (dx + dy) * 0.7071f),
                };
                var ring = d <= outer && d > outer - 2 * CellsPerPixel;
                var ringIn = d <= inner && d > inner - CellsPerPixel;
                var band = d < inner - CellsPerPixel && y >= 22 * CellsPerPixel - 6 && y < 26 * CellsPerPixel - 6;
                if (!ring && !ringIn && !band) continue;
                // Wear: a few art pixels where the ink did not take.
                var cell = (uint)(x / CellsPerPixel * 131 + y / CellsPerPixel * 977) ^ seed;
                cell *= 2654435761u;
                if (cell >> 28 == 0) continue;
                pixels[y * N + x] = packed;
            }
    }

    /// <summary>A dotted ring of two-pixel dots: a place for a stamp not yet given.</summary>
    private static void Dotted(SKBitmap bitmap, SKColor color)
    {
        const float c = N / 2f;
        const float radius = 15f * CellsPerPixel;
        var pixels = Pixels(bitmap);
        var packed = Pack(color);
        for (var i = 0; i < 18; i++)
        {
            var a = i * MathF.PI * 2 / 18;
            var x = (int)MathF.Round(c + radius * MathF.Cos(a)) / CellsPerPixel * CellsPerPixel;
            var y = (int)MathF.Round(c + radius * MathF.Sin(a)) / CellsPerPixel * CellsPerPixel;
            for (var oy = -2; oy < 2; oy++)
                for (var ox = -2; ox < 2; ox++)
                    if (x + ox is >= 0 and < N && y + oy is >= 0 and < N) pixels[(y + oy) * N + x + ox] = packed;
        }
    }

    private static void Pattern(SKCanvas canvas, string[] rows, int cx, int cy, int scale, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        var left = cx - rows[0].Length * scale / 2;
        var top = cy - rows.Length * scale / 2;
        for (var y = 0; y < rows.Length; y++)
            for (var x = 0; x < rows[y].Length; x++)
                if (rows[y][x] == '#') canvas.DrawRect(SKRect.Create(left + x * scale, top + y * scale, scale, scale), paint);
    }

    private static SKBitmap Upscale(SKBitmap source, int factor)
    {
        var result = new SKBitmap(new SKImageInfo(source.Width * factor, source.Height * factor, SKColorType.Rgba8888, SKAlphaType.Premul));
        var from = Pixels(source);
        var to = Pixels(result);
        int sw = source.Width, rw = result.Width;
        for (var y = 0; y < result.Height; y++)
            for (var x = 0; x < rw; x++)
                to[y * rw + x] = from[y / factor * sw + x / factor];
        return result;
    }

    /// <summary>
    /// <paramref name="source"/> turned by <paramref name="degrees"/>, each new cell taking the
    /// nearest source cell: no blending, the pixels stay hard.
    /// </summary>
    public static SKBitmap Rotate(SKBitmap source, float degrees)
    {
        var a = degrees * MathF.PI / 180f;
        var cos = MathF.Cos(a);
        var sin = MathF.Sin(a);
        var size = (int)MathF.Ceiling(source.Width * (MathF.Abs(cos) + MathF.Abs(sin))) + 2;
        size += (size - source.Width) % 2; // keep the centre on the same parity
        var result = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        result.Erase(SKColors.Transparent);
        var from = Pixels(source);
        var to = Pixels(result);
        var sw = source.Width;
        var sc = source.Width / 2f;
        var dc = size / 2f;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var px = x + 0.5f - dc;
                var py = y + 0.5f - dc;
                var sx = (int)MathF.Floor(px * cos + py * sin + sc);
                var sy = (int)MathF.Floor(-px * sin + py * cos + sc);
                if (sx < 0 || sy < 0 || sx >= source.Width || sy >= source.Height) continue;
                to[y * size + x] = from[sy * sw + sx];
            }
        return result;
    }

    /// <summary>The bitmap's pixels as packed RGBA (rows tight: every bitmap here is 4 bytes a pixel, no padding).</summary>
    private static Span<uint> Pixels(SKBitmap bitmap) => MemoryMarshal.Cast<byte, uint>(bitmap.GetPixelSpan());

    private static uint Pack(SKColor c) => (uint)(c.Red | c.Green << 8 | c.Blue << 16 | c.Alpha << 24);

    /// <summary>The Hardcore stamp, "HC" in a double frame, in the passport's red, tilted.</summary>
    public static SKImage Hardcore() => HardcoreStamps.GetOrAdd(ColorTheme.Version, _ =>
    {
        var red = PassportInk.Current.Hardcore;
        const int w = 30 * CellsPerPixel, h = 18 * CellsPerPixel;
        using var flat = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        flat.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(flat))
        using (var paint = new SKPaint { Color = red, IsAntialias = false })
        {
            const int px = CellsPerPixel;
            void Frame(int inset, int thick)
            {
                canvas.DrawRect(SKRect.Create(inset * px, inset * px, w - 2 * inset * px, thick * px), paint);
                canvas.DrawRect(SKRect.Create(inset * px, h - (inset + thick) * px, w - 2 * inset * px, thick * px), paint);
                canvas.DrawRect(SKRect.Create(inset * px, inset * px, thick * px, h - 2 * inset * px), paint);
                canvas.DrawRect(SKRect.Create(w - (inset + thick) * px, inset * px, thick * px, h - 2 * inset * px), paint);
            }
            Frame(0, 2);
            Frame(3, 1);
            Pattern(canvas, Letters, w / 2, h / 2, px, red);
        }
        using var turned = Rotate(flat, 8);
        return SKImage.FromBitmap(turned);
    });

    // "HC", 5x7 letters.
    private static readonly string[] Letters =
    [
        "#...#..####",
        "#...#.#....",
        "#...#.#....",
        "#####.#....",
        "#...#.#....",
        "#...#.#....",
        "#...#..####",
    ];

    // The secret's "?", 14x19 cells.
    private static readonly string[] Question =
    [
        "....######....",
        "..##########..",
        ".####....####.",
        ".###......###.",
        ".###......###.",
        "..........###.",
        ".........####.",
        "........####..",
        ".......####...",
        "......####....",
        ".....####.....",
        ".....###......",
        ".....###......",
        ".....###......",
        "..............",
        "..............",
        ".....###......",
        ".....###......",
        ".....###......",
    ];
}
