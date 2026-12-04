using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// The cry button: a flat pill in the name banner's frame colour, the pixel speaker (px_cry)
/// and "Cry" in ink, an ink rim so it reads as something to press. While a cry plays it turns
/// the theme's rim cyan and the speaker shows its second wave (px_cry_waves). No gradient, no
/// glow: two flat states, like the level chip it sits beside.
/// </summary>
public static class CryChipPaint
{
    public const string Label = "Cry";

    /// <summary>The chip's rectangle from its top-left corner, for a given height and label font.</summary>
    public static SKRect Layout(float left, float top, float height, SKFont font)
    {
        var icon = MathF.Round(height * 0.72f);
        var width = height * 0.34f + icon + height * 0.2f + font.MeasureText(Label) + height * 0.42f;
        return new SKRect(left, top, left + MathF.Round(width), top + height);
    }

    /// <summary>
    /// Paints the chip. <paramref name="speaker"/> is the white px_cry or px_cry_waves icon (tinted
    /// here), null while it loads. <paramref name="playing"/> is the short frame shown while a cry plays.
    /// </summary>
    public static void Draw(SKCanvas c, SKRect chip, SKImage? speaker, SKFont font, bool playing)
    {
        var theme = ColorTheme.Current;
        var radius = chip.Height / 2;
        var rim = MathF.Max(2, MathF.Round(chip.Height / 15));
        using (var fill = new SKPaint { Color = playing ? theme.Rim : theme.NameFrame, IsAntialias = true })
            c.DrawRoundRect(chip, radius, radius, fill);
        using (var edge = new SKPaint { Color = playing ? Pksm.Ink : theme.Rim, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = rim })
            c.DrawRoundRect(SKRect.Inflate(chip, -rim / 2, -rim / 2), radius - rim / 2, radius - rim / 2, edge);

        // The frame's dark on cyan while it plays, the banner's pale ink on the dark frame at rest.
        var ink = playing ? theme.NameFrame : Pksm.Ink;
        var icon = MathF.Round(chip.Height * 0.72f);
        var iconLeft = MathF.Round(chip.Left + chip.Height * 0.34f);
        var iconTop = MathF.Round(chip.MidY - icon / 2);
        if (speaker is not null)
        {
            using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(ink, SKBlendMode.SrcIn) };
            c.DrawImage(speaker, new SKRect(iconLeft, iconTop, iconLeft + icon, iconTop + icon),
                new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), tint);
        }
        using var text = new SKPaint { Color = ink, IsAntialias = true };
        var baseline = chip.MidY + font.Size * 0.36f;
        c.DrawText(Label, iconLeft + icon + chip.Height * 0.2f, baseline, SKTextAlign.Left, font, text);
    }
}
