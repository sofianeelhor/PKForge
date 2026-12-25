using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The living dex in the Black and White Pokédex's language. A row per species on the menus'
/// plates: its icon in the dark cap, its number, name and types, and a star when a shiny is
/// owned; a missing one is a silhouette on a sunken plate. Above the list, the generation bar, with
/// a gold star on each finished one. Beside it, the showcase: the normal one and the shiny one side
/// by side on battle bases, each with where it lives. Drawn through the pixel grid, so it follows
/// the Pixel / Smooth setting.
/// </summary>
internal static class LivingDexPaint
{
    public sealed record GenTab(string Label, bool Active, bool Complete);

    private static ColorTheme T => ColorTheme.Current;

    private static SKColor Outline => MenuPaint.Outline;

    // ── The list ───────────────────────────────────────────────────────────

    // ── The generation bar ─────────────────────────────────────────────────

    /// <summary>The tabs side by side, slanted, the shown one lit; returns each tab's area in canvas pixels.</summary>
    /// <param name="alignEnd">Each tab as wide as its words, the row against the bar's right end.</param>
    public static SKRect[] PaintGenBar(SKCanvas c, SKSize size, IReadOnlyList<GenTab> tabs, bool alignEnd = false)
    {
        c.Clear(SKColors.Transparent);
        if (tabs.Count == 0 || size.Height <= 0) return [];
        var unit = size.Height / 60f;
        var width = size.Width / unit;
        const float slant = 14, top = 14, bottom = 58, gap = 4;
        // Words get the room they need; the numerals share the rest.
        var wide = tabs.Select(t => alignEnd || t.Label.Length > 4 ? SummaryInk.Width(t.Label, 28) + 44 : 0f).ToArray();
        var narrow = tabs.Count(t => !alignEnd && t.Label.Length <= 4);
        var share = (width - slant - wide.Sum() - gap * (tabs.Count - 1)) / Math.Max(1, narrow);
        var hits = new SKRect[tabs.Count];
        c.Save();
        c.Scale(unit);
        var x = alignEnd ? Math.Max(0, width - slant - wide.Sum() - gap * (tabs.Count - 1)) : 0f;
        for (var i = 0; i < tabs.Count; i++)
        {
            var tab = tabs[i];
            var w = wide[i] > 0 ? wide[i] : share;
            var t = tab.Active ? top - 4 : top;
            using var shape = MenuPaint.Quad(new(x + slant, t), new(x + w + slant, t), new(x + w, bottom), new(x, bottom));
            var light = tab.Active ? PksmPaint.Mix(T.TabActiveTop, SKColors.White, 0.08f) : T.TabTop;
            var dark = tab.Active ? T.TabActiveBottom : T.TabBottom;
            var mid = (t + bottom) / 2;
            using (var half = MenuPaint.Quad(new(x + slant, t), new(x + w + slant, t), new(x + w + slant / 2, mid), new(x + slant / 2, mid)))
                MenuPaint.TwoTone(c, shape, half, t, bottom, light, dark);
            using (var edge = new SKPaint { Color = tab.Active ? MenuPaint.CursorInk : Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 })
                c.DrawPathPx(shape, edge);
            var ink = tab.Active ? Pksm.Ink : Pksm.InkSoft;
            var text = SummaryInk.Fit(tab.Label, 28, w - 12);
            if (tab.Active) MenuPaint.Shadowed(c, text, x + slant / 2 + w / 2, SummaryInk.Center((t + bottom) / 2, 28), 28, ink, SKTextAlign.Center);
            else SummaryInk.Draw(c, text, x + slant / 2 + w / 2, SummaryInk.Center((t + bottom) / 2, 28), 28, ink, align: SKTextAlign.Center);
            if (tab.Complete) SearchListPaint.PaintStar(c, new SKPoint(x + w + slant - 12, t - 1), 11, MenuPaint.Gold);
            hits[i] = new SKRect(x * unit, 0, (x + w + slant) * unit, size.Height);
            x += w + gap;
        }
        c.Restore();
        return hits;
    }

    // ── The showcase ───────────────────────────────────────────────────────
}
