using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// Choosing a partner, played once it is chosen: the evolution scene's stage opens, a Poké Ball
/// drops onto the base and bounces, it opens, the Pokémon comes out of the light in its own
/// colours and hops twice for joy under a beating heart, which bursts into small ones as the line
/// says who the partner is. Drawn in art pixels, stepped at 30 frames a second, never tweened, on
/// the theme's stage.
/// </summary>
public static class PartnerScenePaint
{
    /// <summary>The whole scene: 3.2 s, the last second on the Pokémon and its line.</summary>
    public const int Length = 96;

    private const int DropAt = 4;
    private const int OpenAt = 23;
    private const int ColourAt = 32;
    private const int HopAt = 36;
    private const int HeartAt = 38;
    private const int BurstAt = 62;
    private const int LettersPerFrame = 3;

    // The ball's height over the base as it falls, bounces twice and lies still.
    private static readonly int[] Fall = [104, 92, 74, 50, 22, 0, 12, 20, 24, 20, 12, 0, 5, 7, 5, 0];
    private static readonly int[] Hop = [2, 5, 8, 9, 8, 5, 2, 0, 0];

    private static readonly SKColor Red = new(0xE2, 0x4B, 0x4B);
    private static readonly SKColor RedShade = new(0xA9, 0x2F, 0x3D);
    private static readonly SKColor Shell = new(0xF4, 0xF6, 0xFA);
    private static readonly SKColor ShellShade = new(0xB9, 0xC2, 0xD4);
    private static readonly SKColor Outline = new(0x1B, 0x1E, 0x2B);
    private static readonly SKColor Heart = new(0xF4, 0x5D, 0x86);
    private static readonly SKColor HeartLight = new(0xFF, 0xC2, 0xD2);
    private static readonly SKColor HeartShade = new(0xB8, 0x34, 0x62);

    private static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest, SKMipmapMode.None);

    // o outline, h heart, l light, s shade.
    private static readonly string[] Big =
    [
        "..ooo...ooo..",
        ".ohhho.ohhho.",
        "ohllhhohhhhho",
        "ohllhhhhhhhso",
        "ohhhhhhhhhhso",
        "ohhhhhhhhhhso",
        ".ohhhhhhhhso.",
        "..ohhhhhhso..",
        "...ohhhhso...",
        "....ohhso....",
        ".....oso.....",
        "......o......",
    ];

    private static readonly string[] Middle =
    [
        "..oo...oo..",
        ".ohho.ohho.",
        "ohllhohhhso",
        "ohlhhhhhhso",
        "ohhhhhhhhso",
        ".ohhhhhhso.",
        "..ohhhhso..",
        "...ohhso...",
        "....oso....",
        ".....o.....",
    ];

    private static readonly string[] Small =
    [
        ".hh.hh.",
        "hlhhhhs",
        "hhhhhhs",
        ".hhhhs.",
        "..hhs..",
        "...s...",
    ];

    private static readonly string[] Tiny =
    [
        "h.h",
        "hhh",
        ".h.",
    ];

    /// <summary>Draws frame <paramref name="tick"/> on an art canvas (see <see cref="EvolutionScenePaint.ScaleFor"/>); returns where the line goes once it shows.</summary>
    public static EvolutionCaption? Draw(SKCanvas c, int width, int height, EvolutionMon mon, int letters, int tick, SKPaint dot)
    {
        if (tick < 0) return null;
        var p = EvolutionScenePaint.Palette.Current();
        var (band, plate) = EvolutionScenePaint.Layout(width, height);
        EvolutionScenePaint.Band(c, width, height, band, p, tick, null, dot);
        if (tick < 3) return null;
        var x = width / 2;
        var feet = band.Top + 114;
        var foot = feet + 2;
        EvolutionScenePaint.Base(c, x, feet, 46, 9, p, dot, tick is >= OpenAt and < OpenAt + 4 ? p.Pale : null);

        if (tick < OpenAt)
        {
            var at = tick - DropAt;
            if (at < 0) return null;
            var high = at < Fall.Length ? Fall[at] : 0;
            // It leans one way then the other before it opens.
            var lean = at - Fall.Length is 0 ? -1 : at - Fall.Length is 1 ? 1 : 0;
            c.Save();
            c.ClipRect(new SKRect(band.Left, band.Top + 1, band.Right, band.Bottom - 1));
            Ball(c, x + lean, foot - high, 0, dot);
            c.Restore();
            if (high == 0 && at is >= 5 and < 13) Dust(c, x, foot, at is >= 11 ? at - 11 : at - 5, p, dot);
            return null;
        }

        var open = tick - OpenAt;
        if (tick < ColourAt)
        {
            // Open, light pouring up out of it, the Pokémon taking shape in the light.
            if (open < 3) Ball(c, x, foot, 3 + open * 2, dot);
            for (var i = 0; i < 22; i++)
            {
                var age = open - i % 5;
                if (age < 0) continue;
                dot.Color = age < 2 ? SKColors.White : age < 4 ? p.Pale : p.Cyan;
                var size = age < 4 ? 3 : 2;
                var spread = (int)(EvolutionScenePaint.Hash(i * 7 + 5) % 64) - 32;
                c.DrawRect(x + spread * Math.Min(open + 2, 6) / 6, foot - 8 - age * 8 - (int)(EvolutionScenePaint.Hash(i + 3) % 10), size, size, dot);
            }
            if (open >= 3) Mon(c, open < 5 ? mon.Flash : mon.Fade[Math.Clamp(8 - open, 1, 4)], mon, x, foot);
            return null;
        }

        var hop = tick - HopAt;
        var up = hop >= 0 && hop < Hop.Length * 2 ? Hop[hop % Hop.Length] : 0;
        var squash = hop >= 0 && hop < Hop.Length * 2 && hop % Hop.Length == 7;
        Mon(c, mon.Colour, mon, x, foot - up, squash ? 1.06f : 1f, squash ? 0.94f : 1f);
        if (hop >= 0 && hop < Hop.Length * 2 && hop % Hop.Length >= 7) Dust(c, x, foot, hop % Hop.Length - 7, p, dot);

        // Out of the light: shards.
        var r = tick - ColourAt;
        for (var i = 0; i < 12 && r <= 9; i++)
        {
            var angle = (i * 30 + 15) * (MathF.PI / 180f);
            var distance = 22f + r * 6f;
            dot.Color = r < 4 ? SKColors.White : r < 7 ? p.Pale : p.Cyan;
            var size = r < 5 ? 2 : 1;
            var y = MathF.Round(foot - mon.Height / 2f + MathF.Sin(angle) * distance * 0.7f);
            if (y > band.Top && y < band.Bottom - 3) c.DrawRect(MathF.Round(x + MathF.Cos(angle) * distance), y, size, size, dot);
        }

        // The heart over its head, beating, then in pieces. A tall one's is beside its head, inside the band.
        var above = foot - mon.Height - 12;
        var tall = above - 8 < band.Top + 4;
        var hx = tall ? x + mon.Width / 2 + 10 : x;
        if (hx + 8 > width) hx = width - 8;
        var hy = Math.Max(band.Top + 12, above);
        var beat = tick - HeartAt;
        if (beat >= 0 && tick < BurstAt)
        {
            var art = beat < 2 ? Small : beat < 4 ? Middle : beat % 10 is 4 or 5 or 6 or 9 ? Big : Middle;
            Sprite(c, art, hx, hy - Math.Min(beat, 3), dot);
        }
        for (var i = 0; i < 7 && tick >= BurstAt; i++)
        {
            var age = tick - BurstAt - i % 3;
            if (age < 0 || age > 26) continue;
            // Out in a ring, then up, swaying a pixel or two: each in its own whole steps.
            var angle = (i * 51 + 200) * (MathF.PI / 180f);
            var distance = Math.Min(age, 7) * 5;
            var sway = (age / 4 + i) % 4 is 1 ? 1 : (age / 4 + i) % 4 is 3 ? -1 : 0;
            var px = hx + (int)MathF.Round(MathF.Cos(angle) * distance) + sway;
            var py = hy + (int)MathF.Round(MathF.Sin(angle) * distance * 0.6f) - Math.Max(0, age - 6);
            if (py < band.Top + 5 || px < 4 || px > width - 4) continue;
            Sprite(c, age < 18 && i % 2 == 0 ? Small : Tiny, px, py, dot);
        }
        for (var i = 0; i < 3; i++)
        {
            var sx = x - mon.Width / 2 + (int)(EvolutionScenePaint.Hash(i * 3 + 7) % (uint)Math.Max(1, mon.Width));
            var sy = foot - mon.Height + (int)(EvolutionScenePaint.Hash(i * 13 + 2) % (uint)Math.Max(1, mon.Height));
            EvolutionScenePaint.Sparkle(c, sx, sy, tick - BurstAt - i * 4, p, dot);
        }

        if (tick < HeartAt) return null;
        EvolutionScenePaint.Plate(c, plate, p, dot);
        return new EvolutionCaption(plate, Math.Clamp((tick - HeartAt) * LettersPerFrame, 0, letters));
    }

    private static void Mon(SKCanvas c, SKImage image, EvolutionMon mon, int x, int foot, float scaleX = 1f, float scaleY = 1f)
    {
        var w = Math.Max(1, (int)MathF.Round(mon.Width * scaleX));
        var h = Math.Max(1, (int)MathF.Round(mon.Height * scaleY));
        c.DrawImage(image, SKRect.Create(0, 0, mon.Width, mon.Height), SKRect.Create(x - w / 2, foot - h, w, h), Nearest, null);
    }

    /// <summary>The Poké Ball, 21 pixels across, standing on <paramref name="foot"/>; <paramref name="gap"/> lifts its top half off.</summary>
    private static void Ball(SKCanvas c, int x, int foot, int gap, SKPaint dot)
    {
        const int radius = 10;
        var middle = foot - radius - 1;
        if (gap > 0)
        {
            dot.Color = SKColors.White;
            c.DrawRect(x - 8, middle - gap, 17, gap + 1, dot);
        }
        for (var row = -radius; row <= radius; row++)
        {
            var half = (int)MathF.Round(MathF.Sqrt((radius + 0.5f) * (radius + 0.5f) - row * row));
            var y = middle + row - (row < 0 ? gap : 0);
            dot.Color = Outline;
            c.DrawRect(x - half, y, half * 2 + 1, 1, dot);
            if (Math.Abs(row) is radius or 0 || half < 2) continue;
            dot.Color = row < 0 ? Red : Shell;
            c.DrawRect(x - half + 1, y, half * 2 - 1, 1, dot);
            // Lit from the top left, shaded down its right side.
            var shade = Math.Max(1, (row + radius) / 4);
            dot.Color = row < 0 ? RedShade : ShellShade;
            c.DrawRect(x + half - shade, y, shade, 1, dot);
        }
        dot.Color = SKColors.White;
        c.DrawRect(x - 6, middle - 7 - gap, 3, 2, dot);
        c.DrawRect(x - 7, middle - 5 - gap, 2, 2, dot);
        if (gap > 0) return;
        dot.Color = Outline;
        c.DrawRect(x - 3, middle - 2, 7, 5, dot);
        c.DrawRect(x - 2, middle - 3, 5, 7, dot);
        dot.Color = Shell;
        c.DrawRect(x - 1, middle - 2, 3, 5, dot);
        c.DrawRect(x - 2, middle - 1, 5, 3, dot);
    }

    /// <summary>Two puffs off the base where something lands.</summary>
    private static void Dust(SKCanvas c, int x, int foot, int age, EvolutionScenePaint.Palette p, SKPaint dot)
    {
        if (age is < 0 or > 3) return;
        dot.Color = age < 2 ? p.Pale : p.Cyan;
        var size = age < 2 ? 3 : 2;
        foreach (var side in new[] { -1, 1 })
        {
            c.DrawRect(x + side * (14 + age * 4) - 1, foot - 3 - age, size, size, dot);
            c.DrawRect(x + side * (19 + age * 4) - 1, foot - 1 - age / 2, size - 1, size - 1, dot);
        }
    }

    private static void Sprite(SKCanvas c, string[] art, int x, int y, SKPaint dot)
    {
        var left = x - art[0].Length / 2;
        var top = y - art.Length / 2;
        for (var row = 0; row < art.Length; row++)
        for (var column = 0; column < art[row].Length; column++)
        {
            if (art[row][column] is '.') continue;
            dot.Color = art[row][column] switch { 'o' => Outline, 'l' => HeartLight, 's' => HeartShade, _ => Heart };
            c.DrawRect(left + column, top + row, 1, 1, dot);
        }
    }
}
