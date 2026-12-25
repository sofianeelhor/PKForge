using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// The Pokémon editor panel: the name tab with level, shiny
/// star and gender, the cyan species tab with the EXP line, the slanted section chips between
/// fading rails, and the faint Pokémon watermark. Sizes are design pixels (1920×1080,
/// where the panel is 740 wide) scaled by a unit.
/// </summary>
public static class EditorPaint
{
    private static ColorTheme T => ColorTheme.Current;

    public static SKColor Label => T.Label;
    public static SKColor Cyan => T.Rim;
    public static SKColor ChipInk => T.ChipInk;
    public static SKColor ChipTop => T.ChipTop;
    public static SKColor ChipBottom => T.ChipBottom;
    public static SKColor Band => T.Band;

    private static SKPaint Fill(SKColor c) => new() { Color = c, IsAntialias = true };
    private static SKPaint Stroke(SKColor c, float w) => new() { Color = c, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = w };

    /// <summary>The two alternating row bands: dark and light, over the well and its watermark.</summary>
    public static SKColor RowBand(bool dark) => Band.WithAlpha(dark ? (byte)150 : (byte)60);

    /// <summary>
    /// A section divider: the title in a slanted chip, with a rail fading out to a diamond on
    /// each side.
    /// </summary>
    public static void PaintSection(SKCanvas c, SKRect r, string title, SKTypeface typeface, float unit)
    {
        using var font = new SKFont(typeface, 30f * unit);
        var chipWidth = font.MeasureFallback(title) + 64f * unit;
        var left = r.Left + 16f * unit;
        var right = r.Right - 16f * unit;
        var cx = (left + right) / 2;
        var cy = r.MidY;
        var chipLeft = cx - chipWidth / 2;
        var chipRight = cx + chipWidth / 2;

        // Rails: brightest at the chip, fading toward the diamonds at the ends.
        Rail(c, left + 10f * unit, chipLeft - 8f * unit, cy, unit, towardEnd: true);
        Rail(c, chipRight + 8f * unit, right - 10f * unit, cy, unit, towardEnd: false);
        using (var diamond = Fill(Cyan))
        {
            foreach (var x in new[] { left + 10f * unit, right - 10f * unit })
            {
                using var path = new SKPath();
                var s = 7f * unit;
                path.MoveTo(x, cy - s);
                path.LineTo(x + s, cy);
                path.LineTo(x, cy + s);
                path.LineTo(x - s, cy);
                path.Close();
                c.DrawPathPx(path, diamond);
            }
        }

        var slant = 15f * unit;
        var chip = new SKRect(chipLeft, cy - 25f * unit, chipRight, cy + 25f * unit);
        using var shape = new SKPath();
        shape.MoveTo(chip.Left + slant, chip.Top);
        shape.LineTo(chip.Right, chip.Top);
        shape.LineTo(chip.Right - slant, chip.Bottom);
        shape.LineTo(chip.Left, chip.Bottom);
        shape.Close();
        using (var gradient = new SKPaint
        {
            IsAntialias = true,
            Shader = PixelArt.LinearGradient(new SKPoint(0, chip.Top), new SKPoint(0, chip.Bottom),
                [ChipTop, ChipBottom], SKShaderTileMode.Clamp),
        })
            c.DrawPathPx(shape, gradient);
        using (var outline = Stroke(Cyan, 3f * unit)) c.DrawPathPx(shape, outline);
        Centered(c, title, cx, cy, font, ChipInk);
    }

    private static void Rail(SKCanvas c, float from, float to, float cy, float unit, bool towardEnd)
    {
        if (to <= from) return;
        // Bright at the chip end, faint at the diamond end.
        SKColor[] strong = towardEnd ? [Cyan.WithAlpha(20), Cyan.WithAlpha(220)] : [Cyan.WithAlpha(220), Cyan.WithAlpha(20)];
        SKColor[] soft = towardEnd ? [Cyan.WithAlpha(10), Cyan.WithAlpha(130)] : [Cyan.WithAlpha(130), Cyan.WithAlpha(10)];
        using var top = new SKPaint { Shader = PixelArt.LinearGradient(new SKPoint(from, 0), new SKPoint(to, 0), strong, SKShaderTileMode.Clamp) };
        using var bottom = new SKPaint { Shader = PixelArt.LinearGradient(new SKPoint(from, 0), new SKPoint(to, 0), soft, SKShaderTileMode.Clamp) };
        c.DrawRectPx(new SKRect(from, cy - 1f * unit, to, cy), top);
        c.DrawRectPx(new SKRect(from, cy, to, cy + 1f * unit), bottom);
    }

    private static void Centered(SKCanvas c, string text, float cx, float cy, SKFont font, SKColor color)
    {
        using var paint = Fill(color);
        var m = font.Metrics;
        c.DrawTextFallback(text, cx, cy - (m.Ascent + m.Descent) / 2, SKTextAlign.Center, font, paint);
    }
}
