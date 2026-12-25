using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// The shapes and ink the painted menus share (the bag, Save data): slanted plates and tabs,
/// the cursor chip, pixel text that fits, wraps and centres. Sizes are design pixels.
/// </summary>
internal static class PaintKit
{
    internal static ColorTheme T => ColorTheme.Current;


    /// <summary>The cursor: the section chip's slanted plate with its cyan rim.</summary>
    internal static void Chip(SKCanvas c, SKRect r, bool focused)
    {
        using var path = Parallelogram(r, 18f);
        Gradient(c, path, T.ChipTop, T.ChipBottom);
        Outline(c, path, focused ? T.Rim : T.Rim.WithAlpha(110), focused ? 4f : 3f);
    }

    internal static void Arrow(SKCanvas c, float cx, float cy, int direction, SKColor color)
    {
        using var path = new SKPath();
        const float s = 13f;
        path.MoveTo(cx - direction * s * 0.7f, cy - s);
        path.LineTo(cx + direction * s * 0.8f, cy);
        path.LineTo(cx - direction * s * 0.7f, cy + s);
        path.Close();
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        c.DrawPathPx(path, paint);
    }

    internal static SKRect Fit(SKImage image, SKRect box, float maxScale = float.MaxValue)
    {
        // Proportions kept, and whole steps either way (×2, ×3 or ÷2, ÷3): every source pixel
        // lands on the same number of screen pixels, so the pixel art stays even and crisp.
        // An icon stored enlarged (a 16 px drawing saved as 96 px) counts its steps from the drawing.
        if (PixelFit.Grid(image) > 1)
        {
            var size = PixelFit.Size(image, box.Width, box.Height, maxScale);
            return new SKRect(box.MidX - size.Width / 2, box.MidY - size.Height / 2, box.MidX + size.Width / 2, box.MidY + size.Height / 2);
        }
        var scale = Math.Min(box.Width / image.Width, box.Height / image.Height);
        // A box made of float sums can be a hair under its real size (79.9999 for 80): that hair
        // must not cost the art a whole step.
        const float hair = 0.002f;
        scale = scale >= 1f - hair ? MathF.Floor(MathF.Min(scale + hair, maxScale)) : 1f / MathF.Ceiling(1f / scale - hair);
        var w = image.Width * scale;
        var h = image.Height * scale;
        return new SKRect(box.MidX - w / 2, box.MidY - h / 2, box.MidX + w / 2, box.MidY + h / 2);
    }

    internal static SKPath Parallelogram(SKRect r, float slant)
    {
        var path = new SKPath();
        path.MoveTo(r.Left + slant, r.Top);
        path.LineTo(r.Right, r.Top);
        path.LineTo(r.Right - slant, r.Bottom);
        path.LineTo(r.Left, r.Bottom);
        path.Close();
        return path;
    }

    /// <summary>A tab: square on the left, its right edge slanting out toward the bottom.</summary>
    internal static SKPath Tab(SKRect r, float radius, float slant)
    {
        var path = new SKPath();
        path.MoveTo(r.Left + radius, r.Top);
        path.LineTo(r.Right - slant, r.Top);
        path.LineTo(r.Right, r.Bottom);
        path.LineTo(r.Left, r.Bottom);
        path.Close();
        return path;
    }

    internal static void Gradient(SKCanvas c, SKPath path, SKColor top, SKColor bottom)
    {
        var bounds = path.Bounds;
        using var shader = PixelArt.LinearGradient(new SKPoint(0, bounds.Top), new SKPoint(0, bounds.Bottom), [top, bottom], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader, IsAntialias = true };
        c.DrawPathPx(path, paint);
    }

    internal static void Outline(SKCanvas c, SKPath path, SKColor color, float width)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeJoin = SKStrokeJoin.Round };
        c.DrawPathPx(path, paint);
    }

    internal static float Baseline(float mid, SKFont font)
    {
        font.GetFontMetrics(out var m);
        return mid - (m.Ascent + m.Descent) / 2;
    }

    internal static string Fitted(string text, SKFont font, float max)
    {
        if (max <= 0 || font.MeasureFallback(text) <= max) return text;
        while (text.Length > 1 && font.MeasureFallback(text + "…") > max) text = text[..^1];
        return text.TrimEnd() + "…";
    }

    /// <summary>Breaks <paramref name="text"/> into lines no wider than <paramref name="max"/>.</summary>
    internal static IEnumerable<string> Wrap(string text, SKFont font, float max)
    {
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.MeasureFallback(next) > max)
            {
                yield return line;
                line = word;
            }
            else line = next;
        }
        if (line.Length > 0) yield return line;
    }

    internal static void Text(SKCanvas c, string text, float x, float mid, SKFont font, SKColor color, float max)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        c.DrawTextFallback(Fitted(text, font, max), x, Baseline(mid, font), SKTextAlign.Left, font, paint);
    }

    internal static void Right(SKCanvas c, string text, float x, float mid, SKFont font, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        c.DrawTextFallback(text, x, Baseline(mid, font), SKTextAlign.Right, font, paint);
    }

    internal static void Centered(SKCanvas c, string text, float x, float mid, SKFont font, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        c.DrawTextFallback(text, x, Baseline(mid, font), SKTextAlign.Center, font, paint);
    }
}
