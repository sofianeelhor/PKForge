using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The Poképark's resident card and dialogue box, as at camp: the park stays in sight and the card
/// is a low bar along the bottom. The PMD portrait stands out of it like a photo with its mood on
/// its edge; the name, the personality and the hearts sit on the top edge with the pages' tabs on
/// the right; the needs and the four things to do fill the bar. Bonds and About make it taller.
/// The dialogue box is the games' message window. Design pixels, 1920 wide.
/// </summary>
internal static class ParkPanelPaint
{
    public const float CareHeight = 190, BondsHeight = 380, DialogueHeight = 220, PhotoSize = 268, Gap = 16;

    public const int DialogueLines = 3;
    private const float TextSize = 36, Lead = 48, ActionWidth = 150, ActionGap = 8;

    private static ColorTheme T => ColorTheme.Current;
    internal static readonly SKColor Paper = new(0xf8, 0xf8, 0xf4);

    /// <summary>The portrait's frame, standing on the bar's bottom and rising out of it.</summary>
    public static SKRect Photo(SKRect r) => SKRect.Create(r.Left + 10, r.Bottom - Gap - PhotoSize, PhotoSize, PhotoSize);

    // ── The card ───────────────────────────────────────────────────────────

    // The PMD portrait as a photo: a dark outline, a light mount, its own painted background inside.
    private static void PhotoFrame(SKCanvas c, SKRect photo, SKImage? portrait)
    {
        using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(photo, edge);
        using (var mount = new SKPaint { Color = Paper }) c.DrawRectPx(SKRect.Inflate(photo, -4, -4), mount);
        using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(photo, -10, -10), edge);
        var inner = SKRect.Inflate(photo, -13, -13);
        using (var well = new SKPaint { Color = T.Well }) c.DrawRectPx(inner, well);
        if (portrait is null) return;
        // The largest whole-number scale that fits, so PMD's pixels stay square.
        var scale = MathF.Max(1, MathF.Floor(MathF.Min(inner.Width / portrait.Width, inner.Height / portrait.Height)));
        float w = portrait.Width * scale, h = portrait.Height * scale;
        c.DrawImage(portrait, SKRect.Create(MathF.Round(inner.MidX - w / 2), MathF.Round(inner.MidY - h / 2), w, h),
            new SKSamplingOptions(SKFilterMode.Nearest));
    }

    private static SKRect NamePlate(SKCanvas c, float left, float mid, string name, bool shiny)
    {
        const float size = 40;
        var plate = SKRect.Create(left, mid - 32, SummaryInk.Width(name, size) + 90 + (shiny ? 44 : 0), 64);
        MenuPaint.NamePlate(c, plate);
        MenuPaint.Shadowed(c, name, plate.Left + 34, SummaryInk.Center(plate.MidY, size), size, Pksm.Ink);
        if (shiny) SearchListPaint.PaintStar(c, new SKPoint(plate.Right - 52, plate.MidY), 15, MenuPaint.Gold);
        return plate;
    }

    private const float AboutText = 28, AboutLead = 32, AboutValue = 254;

    // ── The lower screen ───────────────────────────────────────────────────

    /// <summary>The lower screen's design width; it is drawn at this scale.</summary>
    public const float LowerWidth = 1240;

    // ── The dialogue box ───────────────────────────────────────────────────

    private static float TextLeft(SKRect r, bool portrait) => portrait ? Photo(r).Right + 40 : r.Left + 56;

    private static float TextRight(SKRect r) => r.Right - 100;

    /// <summary>
    /// <paramref name="text"/> in the pages the box shows, a box-full each, its lines joined by
    /// line breaks so a page reveals letter by letter without its words jumping between lines.
    /// </summary>
    public static IReadOnlyList<string> DialoguePages(SKRect r, string text, bool portrait)
    {
        var lines = SummaryInk.Wrap(text, TextSize, TextRight(r) - TextLeft(r, portrait));
        var pages = lines.Chunk(DialogueLines).Select(page => string.Join('\n', page)).ToArray();
        return pages.Length == 0 ? [""] : pages;
    }

    /// <summary>The games' message window: the speaker's portrait standing out of it, their name on its
    /// edge, the page so far, and the blinking ▼ when another page follows.</summary>
    public static void PaintDialogue(SKCanvas c, SKRect r, string speaker, string shown, SKImage? portrait, bool more, long time)
    {
        using (var fill = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(r, fill);
        using (var fill = new SKPaint { Color = T.BannerBottom }) c.DrawRectPx(SKRect.Inflate(r, -4, -4), fill);
        using (var fill = new SKPaint { Color = T.BannerTop }) c.DrawRectPx(new SKRect(r.Left + 4, r.Top + 4, r.Right - 4, r.Top + 10), fill);
        using (var fill = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(r, -16, -16), fill);
        using (var fill = new SKPaint { Color = PksmPaint.Mix(T.CardFill, SKColors.White, 0.04f) }) c.DrawRectPx(SKRect.Inflate(r, -19, -19), fill);

        var hasPortrait = portrait is not null;
        if (hasPortrait) PhotoFrame(c, Photo(r), portrait);
        if (speaker.Length > 0) NamePlate(c, hasPortrait ? Photo(r).Right + 12 : r.Left + 30, r.Top, speaker, false);

        var x = TextLeft(r, hasPortrait);
        var lines = shown.Split('\n');
        // As many lines as the box holds: three in the park's, four in an event's taller one.
        for (var i = 0; i < lines.Length && r.Top + 98 + i * Lead <= r.Bottom - 19; i++)
            MenuPaint.Shadowed(c, lines[i], x, SummaryInk.Center(r.Top + 78 + i * Lead, TextSize), TextSize, Pksm.Ink);

        if (!more || time / 400 % 2 != 0) return;
        float ax = r.Right - 64, ay = r.Bottom - 46;
        using var arrow = MenuPaint.Quad(new(ax - 16, ay - 10), new(ax + 16, ay - 10), new(ax, ay + 8), new(ax, ay + 8));
        using (var fill = new SKPaint { Color = MenuPaint.CursorInk, IsAntialias = true }) c.DrawPathPx(arrow, fill);
        using var outline = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
        c.DrawPathPx(arrow, outline);
    }

    // ── Pixel icons, 16 wide: K outline, the other letters colours ──────────
}
