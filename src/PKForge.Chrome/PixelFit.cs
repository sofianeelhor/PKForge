using System.Runtime.CompilerServices;
using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// The size a piece of pixel art is drawn at so that every art pixel covers the same whole number
/// of screen pixels. Some icons are stored enlarged (a 16 px drawing saved as 96 px): the steps
/// count from the drawing's own pixels, not the file's, or the icon comes out uneven.
/// </summary>
public static class PixelFit
{
    private static readonly ConditionalWeakTable<SKImage, StrongBox<int>> Grids = new();
    private static readonly int[] Steps = [8, 6, 4, 3, 2];

    /// <summary>How many file pixels make one pixel of the drawing (1 when the art is stored at its own size).</summary>
    public static int Grid(SKImage image) => Grids.GetValue(image, static i => new StrongBox<int>(Measure(i))).Value;

    private static int Measure(SKImage image)
    {
        if (image.Width > 256 || image.Height > 256) return 1;
        using var bitmap = SKBitmap.FromImage(image);
        if (bitmap is null) return 1;
        var pixels = bitmap.Pixels;
        var (w, h) = (bitmap.Width, bitmap.Height);
        foreach (var k in Steps)
        {
            if (w % k != 0 || h % k != 0 || w / k < 8 || h / k < 8) continue;
            var even = true;
            for (var y = 0; y < h && even; y++)
                for (var x = 0; x < w; x++)
                    if (pixels[y * w + x] != pixels[y / k * k * w + x / k * k]) { even = false; break; }
            if (even) return k;
        }
        return 1;
    }

    /// <summary>
    /// The art's drawn size inside <paramref name="width"/> × <paramref name="height"/>: proportions kept, a whole
    /// number of screen pixels per art pixel (or a whole division when it has to shrink). A step that would
    /// overflow the box by less than a quarter step is taken, so an icon is not left small in its box.
    /// </summary>
    public static SKSize Size(SKImage image, float width, float height, float maxStep = float.MaxValue)
    {
        var grid = Grid(image);
        var (artWidth, artHeight) = (image.Width / (float)grid, image.Height / (float)grid);
        var scale = MathF.Min(width / artWidth, height / artHeight);
        scale = scale >= 0.75f ? MathF.Max(1, MathF.Floor(MathF.Min(scale + 0.25f, maxStep))) : 1f / MathF.Ceiling(1f / scale - 0.002f);
        return new SKSize(artWidth * scale, artHeight * scale);
    }

    /// <summary>The art centred in <paramref name="box"/> at its <see cref="Size"/>, on whole pixels.</summary>
    public static SKRect Rect(SKImage image, SKRect box, float maxStep = float.MaxValue)
    {
        var size = Size(image, box.Width, box.Height, maxStep);
        return SKRect.Create(MathF.Round(box.MidX - size.Width / 2), MathF.Round(box.MidY - size.Height / 2), size.Width, size.Height);
    }

    /// <summary>Nearest when the art lands on whole steps, smooth only when a large picture has to shrink.</summary>
    public static SKSamplingOptions Sampling(SKImage image, SKRect drawn)
        => drawn.Width * Grid(image) >= image.Width - 0.01f || Grid(image) > 1
            ? new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None)
            : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
}
