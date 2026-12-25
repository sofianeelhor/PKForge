using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The type plate, drawn the same everywhere: a darker rim, the type
/// colour inside, the name in outlined capitals. Also draws the move category plates.
/// </summary>
internal static class TypePlates
{
    private static readonly SKColor Outline = new(0x28, 0x22, 0x34);

    /// <summary>A type's plate; nothing for an unknown type.</summary>
    public static void Paint(SKCanvas c, SKRect r, int type)
    {
        if (!TypeFacts.IsValid(type) && type != TypeFacts.Stellar) return;
        var color = InfoKit.TypeColor(type).ToSKColor();
        Paint(c, r, SummaryChrome.Lighter(color, 0.12f), SummaryChrome.Darker(color, 0.35f), TypeFacts.Name(type).ToUpperInvariant());
    }

    /// <summary>A plate in any colours (the move categories share one blue).</summary>
    public static void Paint(SKCanvas c, SKRect r, SKColor light, SKColor dark, string label)
    {
        var size = r.Height * 0.63f;
        var radius = Math.Max(1, r.Height * 0.06f);
        using (var rim = new SKPaint { Color = dark, IsAntialias = true }) c.DrawRoundRectPx(r, radius, radius, rim);
        var inset = r.Height * 0.1f;
        using (var fill = new SKPaint { Color = light, IsAntialias = true }) c.DrawRoundRectPx(SKRect.Inflate(r, -inset, -inset), radius * 0.7f, radius * 0.7f, fill);
        var text = SummaryInk.Fit(label, size, r.Width - inset * 2.4f);
        var baseline = SummaryInk.Center(r.MidY, size);
        // Centred on the letters themselves: the pixel font's spacing after the last letter would push
        // the word left (most visible on a short one, FIRE).
        var ink = SummaryInk.Bounds(text, size);
        var x = ink.IsEmpty ? r.MidX - SummaryInk.Width(text, size) / 2 : r.MidX - ink.MidX;
        var outline = size * 0.08f;
        foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, 1), (-1, 1), (1, -1) })
            SummaryInk.Draw(c, text, x + dx * outline, baseline + dy * outline, size, Outline);
        SummaryInk.Draw(c, text, x, baseline, size, Pksm.OnDark(Pksm.Ink));
    }
}
