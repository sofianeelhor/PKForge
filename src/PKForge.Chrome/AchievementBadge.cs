using PKForge.Domain.Achievements;
using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>How a badge shows: earned in its colours, locked as a silhouette, or a secret's "?".</summary>
public enum BadgeLook { Earned, Locked, Secret }

/// <summary>
/// An achievement's badge, as pixel art: the item sprite on a pale field inside an octagonal
/// frame of the tier's metal (bronze, silver, gold, platinum), shaded in flat steps, lit from the
/// top left. Drawn at whole-step scale like <see cref="BadgeArt"/>; while locked it is the same
/// flat silhouette in the theme's colour as a gym badge not yet won, and a secret not yet found
/// is the frame around a "?".
/// </summary>
public static class AchievementBadge
{
    /// <summary>The badge's side, in art pixels.</summary>
    public const int Size = 52;

    private const int Chamfer = 12;
    private const int Rim = 3;
    private static readonly SKColor Outline = new(0x20, 0x20, 0x28);

    // Each tier's metal: shine, light, mid, dark, and the pale field the sprite sits on.
    private static readonly SKColor[][] Metals =
    [
        [new(0xF6, 0xC8, 0x98), new(0xD8, 0x8E, 0x52), new(0xB0, 0x68, 0x34), new(0x74, 0x40, 0x1C), new(0xF6, 0xE4, 0xD2)],
        [new(0xFF, 0xFF, 0xFF), new(0xD6, 0xDE, 0xE8), new(0xA4, 0xB0, 0xC0), new(0x66, 0x72, 0x84), new(0xEE, 0xF2, 0xF6)],
        [new(0xFF, 0xF4, 0xB0), new(0xF4, 0xCC, 0x4C), new(0xD0, 0x9C, 0x24), new(0x8A, 0x60, 0x10), new(0xFF, 0xF4, 0xD0)],
        [new(0xFF, 0xFF, 0xFF), new(0xC4, 0xEC, 0xF6), new(0x86, 0xC6, 0xDC), new(0x46, 0x7C, 0x9A), new(0xEA, 0xF8, 0xFC)],
    ];

    // The secret's "?", 14x19.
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

    private static readonly Dictionary<(SKImage?, AchievementTier, BadgeLook), SKImage> Cache = [];

    /// <summary>The tier's metal, as on the frame.</summary>
    public static SKColor Metal(AchievementTier tier) => Metals[(int)tier][2];

    /// <summary>The metal's lit step, for words on a dark fill.</summary>
    public static SKColor Light(AchievementTier tier) => Metals[(int)tier][1];

    /// <summary>The tier's colour as an accent on the theme's own fills (a notice's lamp, a full bar).</summary>
    public static SKColor Accent(AchievementTier tier) => Pksm.Signal(Metals[(int)tier][1], Metals[(int)tier][3]);

    /// <summary>Ink on a plate of the tier's metal.</summary>
    public static SKColor InkOnMetal => Outline;

    public static string TierName(AchievementTier tier) => tier.ToString();

    /// <summary>
    /// Draws the badge centred in <paramref name="room"/>, as large as whole steps allow.
    /// <paramref name="sprite"/> is the item sprite trimmed to its pixels; null draws the frame alone.
    /// </summary>
    public static void Draw(SKCanvas c, SKRect room, SKImage? sprite, AchievementTier tier, BadgeLook look, SKColor silhouette)
    {
        var scale = MathF.Max(0.01f, c.TotalMatrix.ScaleX);
        var step = MathF.Max(1f, MathF.Floor(MathF.Min(room.Width, room.Height) * scale / Size)) / scale;
        var left = MathF.Round((room.MidX - Size / 2f * step) * scale) / scale;
        var top = MathF.Round((room.MidY - Size / 2f * step) * scale) / scale;
        var dest = SKRect.Create(left, top, Size * step, Size * step);
        var image = Image(look == BadgeLook.Secret ? null : sprite, tier, look);
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        if (look == BadgeLook.Earned) { c.DrawImage(image, dest, sampling); return; }
        using var paint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(silhouette, SKBlendMode.SrcIn) };
        c.DrawImage(image, dest, sampling, paint);
    }

    private static SKImage Image(SKImage? sprite, AchievementTier tier, BadgeLook look)
    {
        var key = (sprite, look == BadgeLook.Earned ? tier : AchievementTier.Bronze, look);
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var metal = Metals[(int)tier];
        using var bitmap = new SKBitmap(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                if (Pixel(x, y, metal, look == BadgeLook.Earned) is { } color) bitmap.SetPixel(x, y, color);
        using (var canvas = new SKCanvas(bitmap))
        {
            if (look == BadgeLook.Secret)
            {
                using var ink = new SKPaint { Color = Outline };
                var qx = (Size - Question[0].Length) / 2;
                var qy = (Size - Question.Length) / 2;
                for (var row = 0; row < Question.Length; row++)
                    for (var col = 0; col < Question[row].Length; col++)
                        if (Question[row][col] == '#') canvas.DrawRect(SKRect.Create(qx + col, qy + row, 1, 1), ink);
            }
            else if (sprite is not null)
                canvas.DrawImage(sprite, SKRect.Create((Size - sprite.Width) / 2, (Size - sprite.Height) / 2, sprite.Width, sprite.Height),
                    new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        }
        var image = SKImage.FromBitmap(bitmap);
        Cache[key] = image;
        return image;
    }

    /// <summary>
    /// One pixel of the frame: the outline, three steps of metal lit from the top left, an inset
    /// line, then the field (left clear when <paramref name="field"/> is false, for a silhouette).
    /// </summary>
    private static SKColor? Pixel(int x, int y, SKColor[] metal, bool field)
    {
        var n = Size - 1;
        // Distance to each edge of the octagon; the diagonals step one pixel per row.
        Span<int> edges = [y, x, n - y, n - x, x + y - Chamfer, n - x + y - Chamfer, x + n - y - Chamfer, 2 * n - x - y - Chamfer];
        var depth = int.MaxValue;
        var side = 0;
        for (var i = 0; i < edges.Length; i++)
            if (edges[i] < depth) { depth = edges[i]; side = i; }
        if (depth < 0) return null;
        // Sides: 0 top, 1 left, 2 bottom, 3 right, 4 top-left, 5 top-right, 6 bottom-left, 7 bottom-right.
        var lit = side is 0 or 1 or 4;
        var shaded = side is 2 or 3 or 7;
        if (depth == 0) return Outline;
        if (depth <= Rim)
        {
            if (side == 4 && depth == 1) return metal[0]; // the shine along the top-left cut
            return lit ? metal[1] : shaded ? metal[3] : metal[2];
        }
        // A silhouette keeps the inset and the field clear: the sprite stands apart from the frame.
        if (!field) return null;
        if (depth == Rim + 1) return lit ? metal[3] : shaded ? metal[1] : metal[2]; // the inset, lit the other way
        return metal[4];
    }
}
