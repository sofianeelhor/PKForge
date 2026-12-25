using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>Big outlined words, and a Pokémon standing on its feet, for the cards that show one.</summary>
internal static class LevelCard
{
    /// <summary>Text with a dark edge all round, like the games' big numbers.</summary>
    internal static void Outlined(SKCanvas c, string text, float x, float baseline, float size, SKColor fill, bool center = false)
    {
        if (center) x -= SummaryInk.Width(text, size) / 2;
        var o = MathF.Max(3, MathF.Round(size / 15));
        foreach (var (dx, dy) in new[] { (-o, 0f), (o, 0f), (0f, -o), (0f, o), (-o, -o), (o, -o), (-o, o), (o, o) })
            SummaryInk.Draw(c, text, x + dx, baseline + dy, size, MenuPaint.Outline);
        // On a light theme the dark edge needs a white fill, like the games' big numbers.
        SummaryInk.Draw(c, text, x, baseline, size, ColorTheme.Current.Light ? SKColors.White : fill);
    }

    private static SKImage? _feetOf;
    private static float _feet;

    /// <summary>The Pokémon standing on the base by its feet, so a tail or wings do not pull it off centre.</summary>
    internal static void Sprite(SKCanvas c, SKImage art, float midX, float feet, float most = 480, float tallest = 380)
    {
        var k = SpriteScale(art.Width, art.Height, most, tallest);
        var (w, h) = (art.Width * k, art.Height * k);
        if (!ReferenceEquals(_feetOf, art)) { _feet = FeetX(art); _feetOf = art; }
        c.DrawImage(art, SKRect.Create(midX - _feet * k, feet + 6 - h, w, h), SpriteSampling(k));
    }

    /// <summary>
    /// A battle sprite at up to four times, whole pixels; a small box icon, should no battle
    /// sprite be there, a little more. A 3D game's large model, too big for the room, shrinks to fit.
    /// </summary>
    internal static float SpriteScale(float width, float height, float most, float tallest)
    {
        var fit = MathF.Min(most / width, tallest / height);
        return fit < 1 ? fit : Math.Clamp(MathF.Floor(fit), 1, height >= 64 ? 4 : 6);
    }

    /// <summary>Pixel art stays sharp; a shrunk model is smoothed.</summary>
    internal static SKSamplingOptions SpriteSampling(float scale) =>
        scale < 1 ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear) : new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);

    /// <summary>The middle of the lowest opaque rows: where the Pokémon stands.</summary>
    private static float FeetX(SKImage art)
    {
        // A raster image comes back as itself: only a copy may be disposed here, never the sprite.
        var raster = art.ToRasterImage();
        try
        {
            using var pixels = raster.PeekPixels();
            return pixels is null ? art.Width / 2f : FeetX(pixels, art.Width, art.Height);
        }
        finally
        {
            if (!ReferenceEquals(raster, art)) raster.Dispose();
        }
    }

    private static float FeetX(SKPixmap pixels, int width, int height)
    {
        int bottom = -1;
        for (var y = height - 1; y >= 0 && bottom < 0; y--)
            for (var x = 0; x < width; x++)
                if (pixels.GetPixelColor(x, y).Alpha > 0) { bottom = y; break; }
        if (bottom < 0) return width / 2f;
        int min = width, max = -1;
        for (var y = Math.Max(0, bottom - Math.Max(2, height / 8)); y <= bottom; y++)
            for (var x = 0; x < width; x++)
                if (pixels.GetPixelColor(x, y).Alpha > 0) { min = Math.Min(min, x); max = Math.Max(max, x); }
        return max < 0 ? width / 2f : (min + max + 1) / 2f;
    }
}
