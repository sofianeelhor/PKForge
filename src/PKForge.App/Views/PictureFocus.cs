using System.Runtime.CompilerServices;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>Where the drawing of a wide picture the player chose is: many are a plain colour with a Pokémon at one end.</summary>
internal static class PictureFocus
{
    private const int Tall = 40;
    private static readonly ConditionalWeakTable<SKImage, object> Known = [];

    /// <summary>The middle, 0 to 1 across the picture, of the piece with the most drawn in it.</summary>
    /// <param name="wide">How wide the piece is, in heights of the picture.</param>
    public static float Of(SKImage hero, float wide)
    {
        if (Known.TryGetValue(hero, out var known)) return (float)known;
        var focus = Find(hero, wide);
        Known.AddOrUpdate(hero, focus);
        return focus;
    }

    private static float Find(SKImage hero, float wide)
    {
        var info = new SKImageInfo(Math.Max(1, Tall * hero.Width / hero.Height), Tall, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var small = new SKBitmap(info);
        using (var canvas = new SKCanvas(small)) canvas.DrawImage(hero, SKRect.Create(info.Width, info.Height), ChipArt.Soft);
        var pixels = small.Pixels;
        float Light(int x, int y) { var c = pixels[y * info.Width + x]; return c.Red * 0.3f + c.Green * 0.59f + c.Blue * 0.11f; }
        var drawn = new float[info.Width + 1];
        for (var x = 0; x < info.Width; x++)
        {
            var column = 0f;
            for (var y = 1; y < Tall; y++)
                column += MathF.Abs(Light(x, y) - Light(x, y - 1)) + (x == 0 ? 0 : MathF.Abs(Light(x, y) - Light(x - 1, y)));
            drawn[x + 1] = drawn[x] + column;
        }
        var piece = Math.Min(info.Width, (int)(Tall * wide));
        var best = (info.Width - piece) / 2;
        // Its own middle unless another place really has more in it.
        for (var from = 0; from + piece <= info.Width; from++)
            if (drawn[from + piece] - drawn[from] > (drawn[best + piece] - drawn[best]) * 1.05f) best = from;
        return (best + piece / 2f) / info.Width;
    }
}
