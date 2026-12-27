using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The park's statue in the metal of its rank: the tablet's own pixels, each given another colour and none moved.</summary>
public sealed class PokeparkStatue
{
    /// <summary>The part of the map it stands in, and the line its foot is on.</summary>
    public static readonly SKRectI Area = new(474, 838, 536, 914);
    public const float Foot = 901.5f;
    private static readonly SKPoint[] Tablet = [new(28.5f, 6.5f), new(48.5f, 16), new(34.5f, 47), new(14, 36.5f)];
    private static readonly SKColor[] Stone = [new(213, 211, 177), new(178, 176, 137), new(148, 123, 74), new(140, 132, 90)];
    private static readonly SKColor[] Ground = [new(148, 123, 74), new(101, 84, 51)];

    // Its face, its dark lines, and the light across it.
    private static readonly (SKColor Face, SKColor Dark, SKColor Shine)[] Metals =
    [
        default,
        (new(196, 124, 62), new(74, 40, 26), new(240, 186, 122)),
        (new(172, 184, 204), new(62, 70, 96), new(240, 246, 255)),
        (new(232, 178, 58), new(112, 64, 20), new(255, 240, 164)),
        (new(150, 214, 218), new(36, 78, 102), new(240, 255, 255)),
        (new(176, 132, 236), new(62, 38, 122), new(240, 220, 255)),
    ];

    private readonly SKImage?[] _patches = new SKImage?[Metals.Length];
    private readonly SKImage[] _statues = new SKImage[Metals.Length];

    /// <param name="map">The map's own pixels in <see cref="Area"/>, by daylight.</param>
    public PokeparkStatue(SKBitmap map)
    {
        var info = new SKImageInfo(Area.Width, Area.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        for (var rank = 0; rank < Metals.Length; rank++)
        {
            using var patch = new SKBitmap(info);
            using var statue = new SKBitmap(info);
            patch.Erase(SKColors.Transparent);
            statue.Erase(SKColors.Transparent);
            for (var y = 0; y < Area.Height; y++)
                for (var x = 0; x < Area.Width; x++)
                {
                    var c = map.GetPixel(x, y);
                    var tablet = OnTablet(x, y);
                    if (rank > 0 && tablet && !Stone.Contains(c))
                    {
                        var (face, dark, shine) = Metals[rank];
                        c = c.Red + c.Green + c.Blue < 180 ? dark : (x + y * 0.9f - 34 + 380) % 38 < 5 ? shine : face;
                        patch.SetPixel(x, y, c);
                    }
                    var plinth = x is >= 8 and <= 51 && y is >= 23 and <= 63 && !(x is 8 or 51 && y is 23 or 63);
                    if ((plinth || tablet) && !Ground.Contains(c)) statue.SetPixel(x, y, c);
                }
            if (rank > 0) _patches[rank] = SKImage.FromBitmap(patch);
            _statues[rank] = SKImage.FromBitmap(statue);
        }
    }

    private static bool OnTablet(int x, int y)
    {
        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (Tablet[i], Tablet[(i + 1) % 4]);
            if ((b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X) < -12) return false;
        }
        return true;
    }

    /// <summary>The statue alone, off its ground.</summary>
    public SKImage Alone(ParkRank rank) => _statues[(int)rank];
    /// <summary>What <see cref="Alone"/> covers of its picture.</summary>
    public static readonly SKRectI Covers = new(8, 6, 52, 64);

    /// <summary>Over the map, in its pixels.</summary>
    public void Draw(SKCanvas c, SKPaint p, ParkRank rank)
    {
        if (_patches[(int)rank] is { } patch) c.DrawImage(patch, Area.Left, Area.Top, SKSamplingOptions.Default, p);
    }

    /// <summary>One metal giving way to the next along the tablet's slope, a bright line at the front.</summary>
    public void Draw(SKCanvas c, SKPaint p, ParkRank from, ParkRank to, float part)
    {
        if (part <= 0) { Draw(c, p, from); return; }
        if (part >= 1) { Draw(c, p, to); return; }
        var x = Area.Left - 30 + part * 132;
        using var side = new SKPath();
        void Side(float a, float b, ParkRank rank, SKPaint paint)
        {
            side.Reset();
            side.AddPoly([new(a, Area.Top), new(b, Area.Top), new(b - 40, Area.Bottom), new(a - 40, Area.Bottom)]);
            c.Save();
            c.ClipPath(side);
            Draw(c, paint, rank);
            c.Restore();
        }
        Side(x, x + 300, from, p);
        Side(x - 300, x, to, p);
        using var white = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn) };
        Side(x - 3, x, to, white);
    }
}
