using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// The drawn chrome of the Gen-5 era: navy strips, logo-blue buttons, the cobalt +
/// cyan selection, red corner brackets and the red triangle cursor. Content cards
/// are white on the colored worlds. Everything composes from <see cref="Pksm"/> tokens.
/// </summary>
public static class PksmPaint
{
    // ---------- Shared brushes ----------

    private static SKPaint Paint(SKColor c) => new() { Color = c, IsAntialias = true, Style = SKPaintStyle.Fill };
    private static SKPaint Stroke(SKColor c, float w) => new() { Color = c, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = w };

    /// <summary>The logo's background: navy field, cobalt grid.</summary>
    public static void LogoGrid(SKCanvas c, SKRect r, float cell = 32, float lineWidth = 3)
    {
        c.DrawRectPx(r, Paint(Pksm.Housing));
        using var line = new SKPaint
        {
            Color = Pksm.HousingLine.WithAlpha(0xD0),
            IsAntialias = false,
            StrokeWidth = lineWidth,
        };
        var offsetX = r.Left % cell;
        var offsetY = r.Top % cell;
        for (var x = r.Left - offsetX; x <= r.Right; x += cell)
            c.DrawLinePx(MathF.Round(x), r.Top, MathF.Round(x), r.Bottom, line);
        for (var y = r.Top - offsetY; y <= r.Bottom; y += cell)
            c.DrawLinePx(r.Left, MathF.Round(y), r.Right, MathF.Round(y), line);
    }

    /// <summary>
    /// A theme's pixel scene in place of the grid (<see cref="ColorTheme.Backdrop"/>), fitted to the
    /// page area it is given (the body, under the title bar and status strip): scaled without
    /// smoothing by whole steps to cover it, centred both ways, so the scene shows as the artist
    /// composed it and any crop is shared between opposite edges. When the step under the cover
    /// scale already fills all but a sliver (<see cref="BackdropScale"/>), that step is used and the
    /// sliver shows <paramref name="sky"/>, the art's ground, rather than cropping the subject.
    /// </summary>
    public static void Backdrop(SKCanvas c, SKRect r, SKImage art, SKColor sky)
    {
        using (var fill = Paint(sky)) c.DrawRectPx(r, fill);
        var scale = BackdropScale(r.Width, r.Height, art.Width, art.Height);
        var w = art.Width * scale;
        var h = art.Height * scale;
        var left = MathF.Round(r.MidX - w / 2f);
        var dest = SKRect.Create(left, MathF.Round(r.MidY - h / 2f), w, h);
        c.Save();
        c.ClipRect(r);
        c.DrawImage(art, dest, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        c.Restore();
    }

    /// <summary>
    /// The whole-step scale of a backdrop of <paramref name="artWidth"/>×<paramref name="artHeight"/>
    /// on a page of <paramref name="width"/>×<paramref name="height"/>: the smallest step that covers
    /// it, unless the step under it leaves at most 4% of either side uncovered (then that one, the
    /// sliver filled with sky). Never under 1.
    /// </summary>
    public static int BackdropScale(float width, float height, int artWidth, int artHeight)
    {
        var cover = Math.Max(width / artWidth, height / artHeight);
        var under = Math.Max(1, (int)MathF.Floor(cover));
        return artWidth * under >= width * 0.96f && artHeight * under >= height * 0.96f
            ? under
            : Math.Max(1, (int)MathF.Ceiling(cover));
    }

    // ---------- Colour math (shared by every drawn surface) ----------

    public static SKColor Mix(SKColor a, SKColor b, float t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t),
        (byte)(a.Green + (b.Green - a.Green) * t),
        (byte)(a.Blue + (b.Blue - a.Blue) * t),
        (byte)(a.Alpha + (b.Alpha - a.Alpha) * t));

    public static SKColor Lighter(SKColor c, float t) => Mix(c, SKColors.White, t);
    public static SKColor Darker(SKColor c, float t) => Mix(c, SKColors.Black, t);

    private static void Vertical(SKCanvas c, SKRect r, float radius, SKColor top, SKColor bottom)
    {
        if (PixelArt.On)
        {
            // The pixel look has no gradient: the light half and the dark half as two flat bands.
            c.Save();
            c.ClipRoundRectPx(new SKRoundRect(r, Math.Max(0, radius)));
            var middle = PixelArt.Snap(c, new SKRect(r.Left, r.Top, r.Right, r.MidY)).Bottom;
            using (var upper = Paint(top)) c.DrawRectPx(new SKRect(r.Left - 1, r.Top - 1, r.Right + 1, middle), upper);
            using (var lower = Paint(bottom)) c.DrawRectPx(new SKRect(r.Left - 1, middle, r.Right + 1, r.Bottom + 1), lower);
            c.Restore();
            return;
        }
        using var shader = PixelArt.LinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom), [top, bottom], SKShaderTileMode.Clamp);
        using var p = new SKPaint { Shader = shader, IsAntialias = true };
        c.DrawRoundRectPx(r, radius, radius, p);
    }

    // ---------- Windows & panels ----------

    /// <summary>
    /// The device panel: navy body, a faint light along the
    /// top edge, the 2 dp cobalt bezel and a hard 3 dp pixel drop shadow. No glow.
    /// </summary>
    public static void Panel(SKCanvas c, SKRect r, SKColor? fill = null, float radius = 6)
    {
        var body = fill ?? Pksm.Paper;
        r = PixelArt.Snap(c, r);
        var drop = PixelArt.Inset(c, 3);
        using (var shadow = Paint(ColorTheme.Current.Light ? ColorTheme.Current.Shadow : Pksm.LogoVoid.WithAlpha(0x88)))
            c.DrawRoundRectPx(new SKRect(r.Left + drop, r.Top + drop, r.Right + drop, r.Bottom + drop), radius, radius, shadow);
        using (var p = Paint(body)) c.DrawRoundRectPx(r, radius, radius, p);
        var two = PixelArt.Inset(c, 2);
        var light = new SKRect(r.Left + two, r.Top + two, r.Right - two, r.Top + Math.Min(26, r.Height / 3));
        Vertical(c, light, Math.Max(1, radius - 2), Lighter(body, 0.05f), body);
        using var edge = Stroke(Pksm.PaperEdge, 2);
        c.DrawRoundRectPx(SKRect.Inflate(r, -1, -1), radius, radius, edge);
    }

    /// <summary>
    /// The resting menu button (the summary's idle tab): void outline, navy body with a
    /// whisper of gradient, a 1.5 dp cobalt edge. Quiet - the label carries it.
    /// </summary>
    public static void BlackButton(SKCanvas c, SKRect r, float radius = 4)
    {
        r = PixelArt.Snap(c, r);
        using (var outline = Paint(Pksm.ButtonBlueDeep)) c.DrawRoundRectPx(r, radius, radius, outline);
        var one = PixelArt.Inset(c, 1);
        var inner = SKRect.Inflate(r, -one, -one);
        Vertical(c, inner, radius - 1, Lighter(Pksm.LogoDeck, 0.04f), Darker(Pksm.LogoDeck, 0.05f));
        using var edge = Stroke(Pksm.LogoGrid, 1.5f);
        c.DrawRoundRectPx(SKRect.Inflate(inner, -0.75f, -0.75f), radius - 1, radius - 1, edge);
    }

    /// <summary>
    /// The selected / active button (the summary's active tab): the accent body (cobalt by
    /// default) with a soft top light and the thin pale focus rim. Never a cyan halo.
    /// </summary>
    public static void SelectedButton(SKCanvas c, SKRect r, float radius = 4, SKColor? accent = null)
    {
        var body = accent ?? Pksm.HeaderBlue;
        r = PixelArt.Snap(c, r);
        using (var outline = Paint(Pksm.ButtonBlueDeep)) c.DrawRoundRectPx(r, radius, radius, outline);
        var rim = PixelArt.Inset(c, 1.5f);
        var inner = SKRect.Inflate(r, -rim, -rim);
        Vertical(c, inner, radius - 1, Lighter(body, 0.18f), Darker(body, 0.08f));
        using var focus = Stroke(Pksm.Ink.WithAlpha(0x70), 1.2f);
        c.DrawRoundRectPx(SKRect.Inflate(inner, -0.6f, -0.6f), radius - 1, radius - 1, focus);
    }

    /// <summary>Header strip: accent body (cobalt by default), soft top light, dark outline, white caption.</summary>
    public static void HeaderStrip(SKCanvas c, SKRect r, string label, SKFont font, SKColor? accent = null)
    {
        var body = accent ?? Pksm.HeaderBlue;
        r = PixelArt.Snap(c, r);
        using (var outline = Paint(Pksm.ButtonBlueDeep)) c.DrawRoundRectPx(r, 4, 4, outline);
        var rim = PixelArt.Inset(c, 1.5f);
        var inner = SKRect.Inflate(r, -rim, -rim);
        Vertical(c, inner, 3, Lighter(body, 0.16f), Darker(body, 0.1f));
        using (var light = Paint(ColorTheme.Current.Bright.WithAlpha(0x16)))
            c.DrawRoundRectPx(SKRect.Inflate(new SKRect(inner.Left, inner.Top, inner.Right, inner.MidY), -PixelArt.Inset(c, 1), -PixelArt.Inset(c, 1)), 2, 2, light);
        var baseline = r.MidY + font.Size * 0.35f;
        using (var sh = new SKPaint { Color = Pksm.TextShadow(ColorTheme.Current.Bright, Pksm.LogoVoid.WithAlpha(0x90)) })
            c.DrawTextFallback(label, r.Left + 10 + 1, baseline + 1, SKTextAlign.Left, font, sh);
        using var ink = new SKPaint { Color = ColorTheme.Current.Bright };
        c.DrawTextFallback(label, r.Left + 10, baseline, SKTextAlign.Left, font, ink);
    }

    // ---------- Buttons ----------

    // ---------- Storage world ----------

    /// <summary>Box wallpaper: dark world tint + a quieter echo of the logo grid.</summary>
    public static void Wallpaper(SKCanvas c, SKRect r, SKColor baseColor)
    {
        c.DrawRectPx(r, Paint(baseColor));
        var grid = Pksm.WallpaperShade(baseColor).WithAlpha(0x60);
        using var p = new SKPaint { Color = grid, IsAntialias = false, StrokeWidth = 2 };
        for (var x = r.Left + 18; x < r.Right; x += 30) c.DrawLinePx(x, r.Top, x, r.Bottom, p);
        for (var y = r.Top + 18; y < r.Bottom; y += 30) c.DrawLinePx(r.Left, y, r.Right, y, p);
    }

    /// <summary>Red corner brackets: THE selection on grids and dex cells (Kalos style).</summary>
    public static void Crosshair(SKCanvas c, SKRect r, float arm = 16, float thick = 4, SKColor? color = null)
    {
        var p = Paint(color ?? Pksm.CursorRed);
        c.DrawRectPx(new SKRect(r.Left, r.Top, r.Left + arm, r.Top + thick), p);
        c.DrawRectPx(new SKRect(r.Left, r.Top, r.Left + thick, r.Top + arm), p);
        c.DrawRectPx(new SKRect(r.Right - arm, r.Top, r.Right, r.Top + thick), p);
        c.DrawRectPx(new SKRect(r.Right - thick, r.Top, r.Right, r.Top + arm), p);
        c.DrawRectPx(new SKRect(r.Left, r.Bottom - thick, r.Left + arm, r.Bottom), p);
        c.DrawRectPx(new SKRect(r.Left, r.Bottom - arm, r.Left + thick, r.Bottom), p);
        c.DrawRectPx(new SKRect(r.Right - arm, r.Bottom - thick, r.Right, r.Bottom), p);
        c.DrawRectPx(new SKRect(r.Right - thick, r.Bottom - arm, r.Right, r.Bottom), p);
    }

    /// <summary>
    /// Box banner: a header strip with the name centred and two small menu-button caps
    /// carrying the chevrons (dimmed when there is nowhere to go).
    /// </summary>
    public static void BoxNameBar(SKCanvas c, SKRect r, string label, SKFont font, bool canPrev, bool canNext)
    {
        r = PixelArt.Snap(c, r);
        using (var outline = Paint(Pksm.ButtonBlueDeep)) c.DrawRoundRectPx(r, 4, 4, outline);
        var rim = PixelArt.Inset(c, 1.5f);
        var inner = SKRect.Inflate(r, -rim, -rim);
        Vertical(c, inner, 3, Lighter(Pksm.HeaderBlue, 0.16f), Darker(Pksm.HeaderBlue, 0.1f));
        using (var light = Paint(ColorTheme.Current.Bright.WithAlpha(0x16)))
            c.DrawRoundRectPx(SKRect.Inflate(new SKRect(inner.Left, inner.Top, inner.Right, inner.MidY), -PixelArt.Inset(c, 1), -PixelArt.Inset(c, 1)), 2, 2, light);
        var baseline = inner.MidY + font.Size * 0.35f;
        using (var sh = new SKPaint { Color = Pksm.TextShadow(ColorTheme.Current.Bright, Pksm.LogoVoid.WithAlpha(0x90)) })
            c.DrawTextFallback(label, inner.MidX + 1, baseline + 1, SKTextAlign.Center, font, sh);
        using (var ink = new SKPaint { Color = ColorTheme.Current.Bright })
            c.DrawTextFallback(label, inner.MidX, baseline, SKTextAlign.Center, font, ink);

        var capWidth = inner.Height * 1.15f;
        void Cap(SKRect cap, bool left, bool enabled)
        {
            BlackButton(c, cap, 3);
            using var path = new SKPath();
            var cx = cap.MidX;
            var arm = Math.Min(4.5f, cap.Height * 0.2f);
            if (left) { path.MoveTo(cx + arm * 0.6f, cap.MidY - arm); path.LineTo(cx - arm * 0.6f, cap.MidY); path.LineTo(cx + arm * 0.6f, cap.MidY + arm); }
            else { path.MoveTo(cx - arm * 0.6f, cap.MidY - arm); path.LineTo(cx + arm * 0.6f, cap.MidY); path.LineTo(cx - arm * 0.6f, cap.MidY + arm); }
            using var chevron = new SKPaint
            {
                Color = enabled ? Pksm.Ink : Pksm.Ink.WithAlpha(0x40), IsAntialias = true,
                Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
            };
            c.DrawPathPx(path, chevron);
        }
        var gap = PixelArt.Inset(c, 2);
        Cap(new SKRect(inner.Left + gap, inner.Top + gap, inner.Left + gap + capWidth, inner.Bottom - gap), true, canPrev);
        Cap(new SKRect(inner.Right - gap - capWidth, inner.Top + gap, inner.Right - gap, inner.Bottom - gap), false, canNext);
    }

    /// <summary>Selection on a slot: red corner brackets, the one grid selection.</summary>
    public static void Selection(SKCanvas c, SKRect r, SKColor? color = null)
    {
        var arm = Math.Min(14, Math.Min(r.Width, r.Height) * 0.4f);
        Crosshair(c, SKRect.Inflate(r, 2, 2), arm, 4, color);
    }

    // ---------- Gift sparkle ----------

    // ---------- Text ----------

    /// <summary>Text with the classic 2px offset game shadow. y is the baseline.</summary>
    public static void ShadowText(SKCanvas c, string text, float x, float y, SKFont font, SKColor color, SKColor shadow, SKTextAlign align = SKTextAlign.Left)
    {
        using (var sp = new SKPaint { Color = Pksm.TextShadow(color, shadow) })
            c.DrawTextFallback(text, x + 2, y + 2, align, font, sp);
        using (var fp = new SKPaint { Color = color })
            c.DrawTextFallback(text, x, y, align, font, fp);
    }

    /// <summary>Vertical-center variant: centers on the given y.</summary>
    public static void CenterText(SKCanvas c, string text, float x, float yCenter, SKFont font, SKColor color, SKColor shadow, SKTextAlign align = SKTextAlign.Left)
        => ShadowText(c, text, x, yCenter + font.Size * 0.35f, font, color, shadow, align);

    // ---------- Storage slots ----------

    /// <summary>An empty box slot: only a faint waiting ball on the wallpaper (the games
    /// draw no cell frames - the sprite itself is the slot).</summary>
    public static void Slot(SKCanvas c, SKRect r, SKColor wallpaper, bool empty)
    {
        if (!empty) return;
        var shade = Pksm.WallpaperShade(wallpaper);
        var ball = new SKRect(r.MidX - r.Width * 0.16f, r.MidY - r.Width * 0.16f, r.MidX + r.Width * 0.16f, r.MidY + r.Width * 0.16f);
        var p = Stroke(shade.WithAlpha(0x66), 2);
        c.DrawOvalPx(ball, p);
        c.DrawLinePx(ball.MidX, ball.Top, ball.MidX, ball.Bottom, p);
        c.DrawOvalPx(new SKRect(ball.MidX - 3, ball.MidY - 3, ball.MidX + 3, ball.MidY + 3), p);
    }

    /// <summary>
    /// Where each prompt of <see cref="HintBar"/> sits (key disc and label, full bar height),
    /// laid out exactly as it is drawn, so a canvas can make its hint bar tappable.
    /// </summary>
    public static IReadOnlyList<SKRect> HintBarHitRects(SKRect bar, IReadOnlyList<(string Key, string Label)> prompts, SKFont font)
    {
        var total = 0f;
        foreach (var (key, label) in prompts)
            total += Math.Max(font.Size * 1.3f, font.MeasureFallback(key) + font.Size * 0.9f) + 8 + font.MeasureFallback(label) + font.Size * 1.4f;
        var x = bar.MidX - (total - font.Size * 1.4f) / 2;
        var rects = new List<SKRect>(prompts.Count);
        foreach (var (key, label) in prompts)
        {
            var kw = Math.Max(font.Size * 1.3f, font.MeasureFallback(key) + font.Size * 0.9f);
            var width = kw + 8 + font.MeasureFallback(label);
            // Half the gap on each side belongs to the prompt: no dead strip between two targets.
            rects.Add(new SKRect(x - font.Size * 0.7f, bar.Top, x + width + font.Size * 0.7f, bar.Bottom));
            x += width + font.Size * 1.4f;
        }
        return rects;
    }

    /// <summary>Bottom hint rail: a device panel carrying cyan key discs and pale labels.</summary>
    public static void HintBar(SKCanvas c, SKRect bar, IReadOnlyList<(string Key, string Label)> prompts, SKFont font)
    {
        Panel(c, SKRect.Inflate(bar, -3, -3));
        var total = 0f;
        foreach (var (key, label) in prompts)
            total += Math.Max(font.Size * 1.3f, font.MeasureFallback(key) + font.Size * 0.9f) + 8 + font.MeasureFallback(label) + font.Size * 1.4f;
        var x = bar.MidX - (total - font.Size * 1.4f) / 2;
        using var disc = Paint(Pksm.LogoCyan);
        foreach (var (key, label) in prompts)
        {
            var kw = Math.Max(font.Size * 1.3f, font.MeasureFallback(key) + font.Size * 0.9f);
            var pill = new SKRect(x, bar.MidY - font.Size * 0.62f, x + kw, bar.MidY + font.Size * 0.62f);
            c.DrawRoundRectPx(pill, pill.Height / 2, pill.Height / 2, disc);
            CenterText(c, key, pill.MidX - 1, bar.MidY, font, Pksm.AccentInk, SKColors.Transparent, SKTextAlign.Center);
            CenterText(c, label, pill.Right + 8 - 2, bar.MidY, font, Pksm.Ink, SKColors.Transparent);
            x += kw + 8 + font.MeasureFallback(label) + font.Size * 1.4f;
        }
    }
}
