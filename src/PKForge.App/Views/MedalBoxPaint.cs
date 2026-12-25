using System.Globalization;
using PKForge.Chrome;
using PKForge.Domain.Achievements;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The achievements as a medal box: the categories on slanted plates on the left, the category's
/// medals in a honeycomb in the middle (an earned one struck in its tier's metal with its item on
/// it, a locked one the place it will take with a thin ring of its tier and how far along it is),
/// and on the right a holographic sheet, as in the Pokémon editor, about the medal under the
/// cursor. The plates and the box are pixel art, drawn small and shown three times larger.
/// </summary>
internal static partial class MedalBoxPaint
{
    /// <summary>The canvas width the layout is drawn for.</summary>
    private const float DesignWidth = 1892f;
    private const int Px = 3;                       // design pixels per art pixel
    private const int ArtW = 392, ArtH = 283;
    private const int BoxX0 = 105, BoxX1 = 391, BoxY1 = 282;
    private const int CellW = 68, CellH = 60;
    private const float SheetX0 = 1204, SheetX1 = 1882, SheetH = ArtH * Px;

    private static ColorTheme T => ColorTheme.Current;

    // The four metals, dark to light.
    private static readonly SKColor[][] Tones =
    [
        [new(60, 26, 10), new(124, 62, 24), new(176, 98, 44), new(220, 146, 84), new(250, 204, 156)],
        [new(52, 60, 82), new(110, 122, 148), new(160, 172, 196), new(208, 216, 232), new(250, 252, 255)],
        [new(92, 52, 4), new(170, 108, 14), new(226, 168, 34), new(252, 216, 90), new(255, 246, 180)],
        [new(20, 64, 92), new(52, 128, 166), new(110, 190, 220), new(176, 232, 246), new(236, 254, 255)],
    ];

    private static readonly Dictionary<(int Tier, int Size, bool Earned), SKBitmap> Coins = [];
    private static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest, SKMipmapMode.None);

    /// <summary>A colour of the default scheme, turned to the current scheme's hue.</summary>
    private static SKColor H(byte r, byte g, byte b, byte a = 0xFF)
    {
        T.Rim.ToHsv(out var mine, out _, out _);
        ColorThemes.Default.Rim.ToHsv(out var theirs, out _, out _);
        new SKColor(r, g, b).ToHsv(out var h, out var s, out var v);
        // On a light scheme the deep tones are paler and less vivid, so the box sits on the page instead of cutting it.
        if (T.Light && s > 8) { s *= Soft; v += (100 - v) * Lift; }
        return SKColor.FromHsv((h + mine - theirs + 360) % 360, s, v).WithAlpha(a);
    }

    // How much a light scheme tones the colours down: the sheet keeps more of its colour than the box, its text is white.
    [ThreadStatic] private static float _soft, _lift;
    private static float Soft => _soft == 0 ? 0.6f : _soft;
    private static float Lift => _soft == 0 ? 0.24f : _lift;

    private static SKColor Mix(SKColor a, SKColor b, float t) => PksmPaint.Mix(a, b, t);

    private static SKRect R(float x0, float y0, float x1, float y1) => new(x0, y0, x1 + 1, y1 + 1);

    // ── The medals ──

    /// <summary>A pixel medal: a dark edge, a rim lit from the top left, a struck face and a glint; or the place of one.</summary>
    private static SKBitmap Coin(int tier, int d, bool earned)
    {
        lock (Coins)
        {
            if (Coins.TryGetValue((tier, d, earned), out var known)) return known;
            var t = Tones[tier];
            var bitmap = new SKBitmap(new SKImageInfo(d, d, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            var h = d / 2f;
            var k = Math.Max(4, d / 8);
            for (var y = 0; y < d; y++)
                for (var x = 0; x < d; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    bool In(float cx, float cy, float rx, float ry) => (fx - cx) * (fx - cx) / (rx * rx) + (fy - cy) * (fy - cy) / (ry * ry) <= 1f;
                    if (!In(h, h, h, h)) { bitmap.SetPixel(x, y, SKColors.Transparent); continue; }
                    if (!earned)
                    {
                        bitmap.SetPixel(x, y, In(h, h, h - 1, h - 1) ? new SKColor(8, 14, 34) : t[1]);
                        continue;
                    }
                    var color = t[0];
                    if (In(h, h, h - 1, h - 1))
                    {
                        color = t[2];
                        if (!In(h + 2, h + 2, h - 1, h - 1)) color = t[4];
                        if (!In(h - 2.5f, h - 2.5f, (d - 1) / 2f, (d - 1) / 2f)) color = t[1];
                    }
                    if (In(h, h, h - k, h - k)) color = t[1];
                    if (In(h, h, h - k - 1, h - k - 1))
                        color = In((d - 4) / 2f, (d - 8) / 2f, (d - 2 * k) / 2f, (d - 2 * k - 2) / 2f) ? t[3] : t[2];
                    if ((x == k + 4 || x == k + 5) && y == k + 3 || x == k + 3 && y == k + 4) color = t[4];
                    var sum = x + y;
                    if (sum >= (int)(d * 0.62f) && sum <= (int)(d * 0.70f) || sum >= (int)(d * 0.76f) && sum <= (int)(d * 0.78f))
                        color = new SKColor((byte)((color.Red + t[4].Red * 2) / 3), (byte)((color.Green + t[4].Green * 2) / 3), (byte)((color.Blue + t[4].Blue * 2) / 3));
                    bitmap.SetPixel(x, y, color);
                }
            return Coins[(tier, d, earned)] = bitmap;
        }
    }

    /// <summary>A medal on the art canvas, its item on it; a locked one shows the item as a dark shape.</summary>
    private static void Medal(SKCanvas a, int cx, int cy, AchievementTile tile, int d, int zoom = 1)
    {
        var tier = (int)tile.Progress.Definition.Tier;
        var earned = tile.Progress.Unlocked;
        if (earned)
        {
            using var shade = new SKPaint { Color = new SKColor(4, 8, 22), IsAntialias = false };
            a.DrawOval(SKRect.Create(cx - d / 2 + 1, cy - d / 2 + 2, d, d), shade);
        }
        a.DrawBitmap(Coin(tier, d, earned), cx - d / 2, cy - d / 2);
        if (tile.Hidden || tile.Icon is not { } icon) return;
        int w = icon.Width * zoom, h = icon.Height * zoom;
        var at = SKRect.Create(cx - w / 2, cy - h / 2, w, h);
        using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(earned ? Tones[tier][0] : H(36, 56, 100), SKBlendMode.SrcIn) };
        if (!earned) { a.DrawImage(icon, at, Nearest, tint); return; }
        at.Offset(1, 1);
        a.DrawImage(icon, at, Nearest, tint);
        at.Offset(-1, -1);
        a.DrawImage(icon, at, Nearest);
    }

    /// <summary>Art shown larger, every pixel kept square.</summary>
    private static void Blit(SKCanvas c, SKBitmap art, SKRect at)
    {
        using var image = SKImage.FromBitmap(art);
        c.DrawImage(image, at, Nearest);
    }

    private static SKPath Hex(int cx, int cy, int w, int h)
    {
        var path = new SKPath();
        path.MoveTo(cx - w / 2 + 0.5f, cy + 0.5f);
        path.LineTo(cx - w / 4 + 0.5f, cy - h / 2 + 0.5f);
        path.LineTo(cx + w / 4 + 0.5f, cy - h / 2 + 0.5f);
        path.LineTo(cx + w / 2 + 0.5f, cy + 0.5f);
        path.LineTo(cx + w / 4 + 0.5f, cy + h / 2 + 0.5f);
        path.LineTo(cx - w / 4 + 0.5f, cy + h / 2 + 0.5f);
        path.Close();
        return path;
    }

    private static void Fill(SKCanvas a, SKRect r, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        a.DrawRect(r, paint);
    }

    private static void Fill(SKCanvas a, SKPath path, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false, Style = SKPaintStyle.Fill };
        a.DrawPath(path, paint);
        using var edge = new SKPaint { Color = color, IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
        a.DrawPath(path, edge);
    }

    /// <summary>The app's slanted plate in four flat bands.</summary>
    private static void Plate(SKCanvas a, int x0, int y0, int x1, int y1, SKColor[] tones, int slant)
    {
        var h = y1 - y0;
        for (var i = 0; i < h; i++)
        {
            var t = i / (float)h;
            var color = t < 0.12f ? tones[0] : t < 0.5f ? tones[1] : t < 0.85f ? tones[2] : tones[3];
            var off = (int)(slant * (1 - t));
            Fill(a, R(x0, y0 + i, x1 - (slant - off), y0 + i), color);
        }
    }

    private static (int X, int Y) Cell(int index)
    {
        int column = index % AchievementsPaint.Columns, row = index / AchievementsPaint.Columns;
        return (BoxX0 + 8 + CellW / 2 + column * 51, 4 + CellH / 2 + row * (CellH + 1) + (column % 2 == 1 ? CellH / 2 + 1 : 0));
    }

    // ── The screen ──

    public static AchievementsHits Paint(SKCanvas c, SKImageInfo info, AchievementsScene scene, SKTypeface face)
    {
        var (previous, next, bottom) = AchievementsPaint.PaintHeader(c, info, scene, face);
        var top = bottom + 8f * info.Width / DesignWidth;
        var unit = Math.Min(info.Width / DesignWidth, (info.Height - top) / (ArtH * Px));
        var ox = MathF.Round((info.Width - DesignWidth * unit) / 2f);
        c.Save();
        c.Translate(ox, top);
        c.Scale(unit);

        var tabs = new List<SKRect>();
        var tiles = new List<(int, SKRect)>();
        var texts = new List<(float X, float Y, string Text, float Size, SKColor Color, SKTextAlign Align)>();

        using (var art = new SKBitmap(new SKImageInfo(ArtW, ArtH, SKColorType.Rgba8888, SKAlphaType.Premul)))
        {
            using (var a = new SKCanvas(art))
            {
                a.Clear(SKColors.Transparent);
                Categories(a, scene, tabs, texts);
                Box(a, scene, tiles, texts);
            }
            Blit(c, art, SKRect.Create(0, 0, ArtW * Px, ArtH * Px));
        }
        var shadow = H(6, 12, 30);
        foreach (var (x, y, text, size, color, align) in texts)
        {
            var baseline = SummaryInk.Center(y, size);
            SummaryInk.Draw(c, text, x + 3, baseline + 3, size, shadow, align: align);
            SummaryInk.Draw(c, text, x, baseline, size, color, align: align);
        }

        var sheet = new SKRect(SheetX0, 0, SheetX1, SheetH);
        var focused = scene.Tiles.Count > 0 ? scene.Tiles[Math.Clamp(scene.Cursor, 0, scene.Tiles.Count - 1)] : null;
        Sheet(c, sheet, focused, scene.DetailFocused);
        c.Restore();

        SKRect Out(SKRect r) => new(ox + r.Left * unit, top + r.Top * unit, ox + r.Right * unit, top + r.Bottom * unit);
        SKRect Art(SKRect r) => Out(new SKRect(r.Left * Px, r.Top * Px, r.Right * Px, r.Bottom * Px));
        return new AchievementsHits(previous, next, [.. tabs.Select(Art)], [.. tiles.Select(t => (t.Item1, Art(t.Item2)))],
            Art(new SKRect(BoxX0, 0, BoxX1, BoxY1)), Out(sheet));
    }

    private static void Categories(SKCanvas a, AchievementsScene scene, List<SKRect> hits,
        List<(float, float, string, float, SKColor, SKTextAlign)> texts)
    {
        SKColor[] lit = [H(170, 196, 236), H(122, 149, 197), H(78, 116, 177), H(56, 100, 167)];
        SKColor[] dark = [H(60, 84, 140), H(40, 58, 110), H(30, 44, 88), H(22, 32, 68)];
        for (var i = 0; i < AchievementsPaint.Categories.Count; i++)
        {
            var category = AchievementsPaint.Categories[i];
            var mine = scene.All.Where(p => p.Definition.Category == category).ToList();
            var earned = mine.Count(p => p.Unlocked);
            var on = i == scene.Category;
            var y0 = i * 35;
            Plate(a, 3, y0, on ? 95 : 91, y0 + 32, on ? lit : dark, 6);
            hits.Add(new SKRect(3, y0, 97, y0 + 34));
            if (i < scene.TabIcons.Count && scene.TabIcons[i] is { } icon)
                a.DrawImage(icon, SKRect.Create(17 - icon.Width / 2, y0 + 16 - icon.Height / 2, icon.Width, icon.Height), Nearest);
            texts.Add((33 * Px, (y0 + 11) * Px, AchievementsPaint.Name(category), 24, on ? SKColors.White : H(196, 212, 242), SKTextAlign.Left));
            texts.Add((33 * Px, (y0 + 23) * Px, $"{earned}/{mine.Count}", 24, on ? new SKColor(255, 226, 140) : H(120, 146, 198), SKTextAlign.Left));
            // How much of the category is done, as a line along the plate's foot.
            Fill(a, R(3, y0 + 30, 87, y0 + 31), H(8, 14, 34));
            if (earned > 0) Fill(a, R(3, y0 + 30, 3 + 84 * earned / Math.Max(1, mine.Count), y0 + 31), on ? new SKColor(255, 214, 110) : H(90, 150, 220));
        }
    }

    private static void Box(SKCanvas a, AchievementsScene scene, List<(int, SKRect)> hits,
        List<(float, float, string, float, SKColor, SKTextAlign)> texts)
    {
        Fill(a, R(BoxX0, 0, BoxX1, BoxY1), new SKColor(4, 5, 14));
        Fill(a, R(BoxX0 + 1, 1, BoxX1 - 1, BoxY1 - 1), H(45, 92, 162));
        Fill(a, R(BoxX0 + 2, 2, BoxX1 - 2, BoxY1 - 2), H(10, 18, 42));
        var line = H(13, 24, 54);
        for (var y = 3; y < BoxY1 - 2; y += 2) Fill(a, R(BoxX0 + 2, y, BoxX1 - 2, y), line);
        // Bands of light across the box.
        a.Save();
        a.ClipRect(R(BoxX0 + 3, 3, BoxX1 - 3, BoxY1 - 3));
        using (var band = new SKPaint { Color = new SKColor(5, 10, 22), BlendMode = SKBlendMode.Plus, IsAntialias = false })
            for (var k = -BoxY1; k < BoxX1 + BoxY1; k += 96)
            {
                using var wide = Quad(new(k + 22, 0), new(k, 0), new(k - BoxY1, BoxY1), new(k - BoxY1 + 22, BoxY1));
                using var thin = Quad(new(k + 40, 0), new(k + 34, 0), new(k + 34 - BoxY1, BoxY1), new(k + 40 - BoxY1, BoxY1));
                a.DrawPath(wide, band);
                a.DrawPath(thin, band);
            }

        var cursor = scene.Tiles.Count == 0 ? -1 : Math.Clamp(scene.Cursor, 0, scene.Tiles.Count - 1);
        for (var i = 0; i < scene.Tiles.Count; i++)
        {
            var (cx, cy) = Cell(i);
            using var shade = Hex(cx, cy + 2, CellW, CellH);
            Fill(a, shade, new SKColor(3, 6, 18));
        }
        for (var i = 0; i < scene.Tiles.Count; i++)
        {
            var (cx, cy) = Cell(i);
            var tile = scene.Tiles[i];
            var metal = Tones[(int)tile.Progress.Definition.Tier];
            using var edge = Hex(cx, cy, CellW, CellH);
            using var low = Hex(cx + 1, cy + 1, CellW - 2, CellH - 2);
            using var inner = Hex(cx, cy, CellW - 6, CellH - 6);
            using var sheen = Hex(cx, cy - CellH / 4, CellW - 30, 4);
            Fill(a, edge, H(70, 110, 180));
            Fill(a, low, H(22, 38, 80));
            // Under an earned medal the cell takes a little of its metal.
            var floor = tile.Progress.Unlocked ? Mix(H(20, 36, 78), metal[2], 0.22f) : H(11, 20, 46);
            Fill(a, inner, floor);
            if (tile.Progress.Unlocked)
            {
                using var pool = new SKPaint { Color = Mix(floor, metal[3], 0.18f), IsAntialias = false };
                a.DrawOval(R(cx - 22, cy - 14, cx + 22, cy + 20), pool);
            }
            Fill(a, sheen, Mix(floor, SKColors.White, 0.12f));
            hits.Add((i, new SKRect(cx - CellW / 2 + 8, cy - CellH / 2, cx + CellW / 2 - 8, cy + CellH / 2)));
        }
        for (var i = 0; i < scene.Tiles.Count; i++)
        {
            var (cx, cy) = Cell(i);
            var tile = scene.Tiles[i];
            var on = i == cursor;
            if (on)
            {
                // The cursor: three rings of light round the cell, the medal larger on a lit floor.
                foreach (var (grow, color) in new[] { (10, H(40, 90, 150)), (6, H(70, 150, 210)), (2, H(150, 230, 255)) })
                {
                    using var ring = Hex(cx, cy, CellW + grow, CellH + grow);
                    Fill(a, ring, color);
                }
                using var floor = Hex(cx, cy, CellW - 6, CellH - 6);
                Fill(a, floor, H(52, 110, 190));
                using var pool = new SKPaint { Color = H(90, 160, 230), IsAntialias = false };
                a.DrawOval(R(cx - 26, cy - 20, cx + 26, cy + 24), pool);
            }
            Medal(a, cx, cy - (on ? 2 : 0), tile, on ? 52 : 44);
            if (tile.Progress.Unlocked) continue;
            if (tile.Hidden)
            {
                texts.Add((cx * Px, (cy - (on ? 2 : 0)) * Px, "?", 36, H(70, 100, 160), SKTextAlign.Center));
                continue;
            }
            Fill(a, R(cx - 14, cy + 17, cx + 14, cy + 18), H(6, 12, 30));
            var share = (float)Math.Clamp(tile.Progress.Fraction, 0, 1);
            if (share > 0) Fill(a, R(cx - 14, cy + 17, cx - 14 + (int)(28 * share), cy + 18), H(100, 200, 255));
        }
        a.Restore();
    }

    private static SKPath Quad(SKPoint p0, SKPoint p1, SKPoint p2, SKPoint p3)
    {
        var path = new SKPath();
        path.MoveTo(p0); path.LineTo(p1); path.LineTo(p2); path.LineTo(p3); path.Close();
        return path;
    }

    // ── The sheet ──

    private static float Ink(SKCanvas c, string text, float x, float mid, float size, SKColor color, SKTextAlign align = SKTextAlign.Left)
    {
        var baseline = SummaryInk.Center(mid, size);
        SummaryInk.Draw(c, text, x + 3, baseline + 3, size, H(2, 30, 80), align: align);
        return SummaryInk.Draw(c, text, x, baseline, size, color, align: align);
    }

    /// <summary>The holographic sheet about one medal: lit in the middle, scanlines over it, the item's ghost on it.</summary>
    private static void Sheet(SKCanvas c, SKRect r, AchievementTile? tile, bool focused)
    {
        (_soft, _lift) = (0.72f, 0.06f);
        try { SheetBody(c, r, tile, focused); }
        finally { (_soft, _lift) = (0, 0); }
    }

    private static void SheetBody(SKCanvas c, SKRect r, AchievementTile? tile, bool focused)
    {
        var lit = H(170, 235, 255);
        c.Save();
        c.ClipRect(r);
        var centre = new SKPoint(r.MidX, r.Top + r.Height * 0.42f);
        SKColor core = H(26, 140, 232), rim = H(4, 44, 120);
        using (var glow = SKShader.CreateRadialGradient(centre, r.Width * 0.72f,
                   [core, Mix(core, rim, 0.25f), Mix(core, rim, 0.56f), rim], [0f, 0.5f, 0.75f, 1f], SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { Shader = glow })
            c.DrawRect(r, paint);
        using (var line = new SKPaint { Color = H(150, 220, 255, 26), IsAntialias = false })
            for (var y = r.Top; y < r.Bottom; y += 6) c.DrawRectPx(new SKRect(r.Left, y, r.Right, y + 2), line);
        using (var streak = Quad(new(r.Left + r.Width * 0.55f, r.Top), new(r.Left + r.Width * 0.8f, r.Top), new(r.Left + r.Width * 0.35f, r.Bottom), new(r.Left + r.Width * 0.1f, r.Bottom)))
        using (var paint = new SKPaint { Color = H(140, 215, 255, 16), IsAntialias = !PixelArt.On })
            c.DrawPath(streak, paint);
        if (tile is { Hidden: false, Icon: { } ghost })
        {
            using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(H(150, 225, 255, 34), SKBlendMode.SrcIn) };
            c.DrawImage(ghost, SKRect.Create(r.Right - ghost.Width * 16 + 60, r.Top + 150, ghost.Width * 16, ghost.Height * 16), Nearest, tint);
        }
        c.Restore();
        using (var edge = new SKPaint { Color = focused ? SKColors.White : lit, IsAntialias = false })
        {
            c.DrawRectPx(new SKRect(r.Left, r.Top, r.Right, r.Top + 4), edge);
            edge.Color = focused ? SKColors.White : H(120, 205, 250);
            c.DrawRectPx(new SKRect(r.Left, r.Bottom - 4, r.Right, r.Bottom), edge);
        }
        if (tile is null) return;

        var progress = tile.Progress;
        var definition = progress.Definition;
        var tier = (int)definition.Tier;
        var metal = Tones[tier];
        float x0 = r.Left, y0 = r.Top;
        var mx = MathF.Round(r.MidX);
        var my = y0 + 286;

        // The medal in a soft light, nothing under it.
        using (var soft = new SKPaint { Color = H(120, 215, 255, 90), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 40) })
            c.DrawOval(new SKRect(mx - 170, my - 170, mx + 170, my + 170), soft);
        const int d = 92;
        using (var big = new SKBitmap(new SKImageInfo(d + 4, d + 4, SKColorType.Rgba8888, SKAlphaType.Premul)))
        {
            using (var a = new SKCanvas(big))
            {
                a.Clear(SKColors.Transparent);
                Medal(a, 2 + d / 2, 2 + d / 2 - 1, tile, d, 2);
            }
            Blit(c, big, SKRect.Create(mx - (d + 4) * Px / 2f, my - (d + 4) * Px / 2f, (d + 4) * Px, (d + 4) * Px));
        }
        if (tile.Hidden) Ink(c, "?", mx, my, 120, H(70, 100, 160), SKTextAlign.Center);

        // Its tier on a dark pointed tag, its name beside it.
        var name = AchievementBadge.TierName(definition.Tier).ToUpperInvariant();
        var tag = SummaryInk.Width(name, 30) + 56;
        using (var shape = new SKPath())
        {
            shape.MoveTo(x0 + 24, y0 + 30); shape.LineTo(x0 + 24 + tag - 18, y0 + 30); shape.LineTo(x0 + 24 + tag, y0 + 56);
            shape.LineTo(x0 + 24 + tag - 18, y0 + 82); shape.LineTo(x0 + 24, y0 + 82); shape.Close();
            using var fill = new SKPaint { Color = H(6, 20, 52), IsAntialias = !PixelArt.On };
            c.DrawPathPx(shape, fill);
        }
        using (var bar = new SKPaint { Color = metal[3], IsAntialias = false })
            c.DrawRectPx(new SKRect(x0 + 24, y0 + 30, x0 + 34, y0 + 82), bar);
        Ink(c, name, x0 + 46, y0 + 57, 30, metal[4]);
        var title = tile.Hidden ? "???" : definition.Title;
        var room = r.Right - 20 - (x0 + 24 + tag + 18);
        var size = 42f;
        while (size > 30 && SummaryInk.Width(title, size) > room) size -= 6;
        Ink(c, SummaryInk.Fit(title, size, room), x0 + 24 + tag + 18, y0 + 57, size, SKColors.White);

        // The facts, from the foot up; what to do above them.
        var rows = new List<(string Label, string Value, int Kind)>();
        if (!tile.Hidden) rows.Add(("Progress", $"{AchievementsPaint.Number(Math.Min(progress.Value, progress.Target))} / {AchievementsPaint.Number(progress.Target)}", 1));
        if (progress.UnlockedAt is { } at) rows.Add(("Earned", at.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture) + (progress.Hardcore ? "  Hardcore" : ""), 0));
        if (tile.Reward is { } reward) rows.Add((progress.Unlocked ? "Unlocked" : "Unlocks", tile.Hidden ? "???" : reward.Name, 2));
        var rowsTop = r.Bottom - 12 - rows.Count * 68;
        var lines = SummaryInk.Wrap(tile.Hidden ? "Secret achievement." : definition.Description, 32, r.Width - 70);
        var most = Math.Max(1, (int)((rowsTop - (y0 + 530)) / 42));
        if (lines.Count > most) lines = lines.GetRange(0, most);
        var textTop = MathF.Max(y0 + 568 - (lines.Count - 1) * 21, y0 + 548);
        using (var accent = new SKPaint { Color = lit, IsAntialias = false })
            c.DrawRectPx(new SKRect(x0 + 24, textTop - 26, x0 + 29, textTop + (lines.Count - 1) * 42 + 26), accent);
        for (var i = 0; i < lines.Count; i++) Ink(c, lines[i], x0 + 44, textTop + i * 42, 32, SKColors.White);

        var rowY = rowsTop;
        foreach (var (label, value, kind) in rows)
        {
            if (kind == 1)
            {
                using var strip = new SKPaint { Color = H(90, 190, 255, 120), IsAntialias = false };
                c.DrawRectPx(new SKRect(x0 + 16, rowY, r.Right - 16, rowY + 60), strip);
                strip.Color = H(200, 240, 255, 200);
                c.DrawRectPx(new SKRect(x0 + 16, rowY, r.Right - 16, rowY + 2), strip);
            }
            Ink(c, label, x0 + 30, rowY + 31, 28, H(170, 220, 255));
            switch (kind)
            {
                case 1:
                    var yellow = new SKColor(255, 226, 110);
                    var share = progress.Unlocked ? 1f : (float)Math.Clamp(progress.Fraction, 0, 1);
                    using (var gauge = new SKPaint { Color = H(4, 30, 80), IsAntialias = false })
                    {
                        c.DrawRectPx(new SKRect(x0 + 220, rowY + 27, x0 + 460, rowY + 36), gauge);
                        gauge.Color = progress.Unlocked ? yellow : H(170, 235, 255);
                        if (share > 0) c.DrawRectPx(new SKRect(x0 + 220, rowY + 27, x0 + 220 + MathF.Max(3, 240 * share), rowY + 36), gauge);
                    }
                    Ink(c, value, r.Right - 34, rowY + 31, 34, progress.Unlocked ? new SKColor(255, 232, 130) : SKColors.White, SKTextAlign.Right);
                    break;
                case 2:
                    var left = x0 + 220;
                    if (!tile.Hidden && tile.Scheme is { } scheme)
                    {
                        // The colour scheme it gives, as three chips of its colours.
                        var chips = new[] { scheme.Deck, scheme.Blue, scheme.Cyan };
                        using var chip = new SKPaint { IsAntialias = false };
                        for (var k = 0; k < chips.Length; k++)
                        {
                            chip.Color = chips[k];
                            c.DrawRectPx(new SKRect(left + k * 22, rowY + 16, left + 21 + k * 22, rowY + 47), chip);
                        }
                        left += 80;
                    }
                    Ink(c, SummaryInk.Fit(value, 34, r.Right - 30 - left), left, rowY + 31, 34, SKColors.White);
                    break;
                default:
                    Ink(c, value, x0 + 220, rowY + 31, 34, SKColors.White);
                    break;
            }
            using (var rule = new SKPaint { Color = H(150, 220, 255, 70), IsAntialias = false })
                c.DrawRectPx(new SKRect(x0 + 16, rowY + 62, r.Right - 16, rowY + 64), rule);
            rowY += 68;
        }
    }

    // ── The second screen: every category at a glance ──

    /// <summary>The whole collection on the second screen: the medals earned per tier, then each category and how far along it is.</summary>
    public static void PaintOverview(SKCanvas c, SKImageInfo info, IReadOnlyList<AchievementProgress> all, IReadOnlyList<SKImage?> icons, int current)
    {
        const float width = 1200f;
        var unit = info.Width / width;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);
        var oy = MathF.Max(0, (height - 900) / 2);

        // Tiers: a medal of each metal and how many of it are earned.
        var band = new SKRect(40, oy + 20, width - 40, oy + 230);
        Sheet(c, band, null, false);
        Ink(c, $"{all.Count(p => p.Unlocked)}/{all.Count}", band.Left + 40, band.MidY - 22, 84, SKColors.White);
        Ink(c, "medals", band.Left + 44, band.MidY + 50, 32, H(170, 220, 255));
        var tiers = Enum.GetValues<AchievementTier>();
        var slot = (band.Width - 360) / tiers.Length;
        for (var i = 0; i < tiers.Length; i++)
        {
            var mine = all.Where(p => p.Definition.Tier == tiers[i]).ToList();
            var cx = band.Left + 360 + slot * (i + 0.5f);
            Blit(c, Coin(i, 34, true), SKRect.Create(cx - 51, band.Top + 26, 102, 102));
            Ink(c, $"{mine.Count(p => p.Unlocked)}/{mine.Count}", cx, band.Bottom - 40, 40, Tones[i][4], SKTextAlign.Center);
        }

        // Categories, two by two.
        SKColor[] lit = [H(170, 196, 236), H(122, 149, 197), H(78, 116, 177), H(56, 100, 167)];
        SKColor[] dark = [H(60, 84, 140), H(40, 58, 110), H(30, 44, 88), H(22, 32, 68)];
        var categories = AchievementsPaint.Categories;
        for (var i = 0; i < categories.Count; i++)
        {
            var mine = all.Where(p => p.Definition.Category == categories[i]).ToList();
            var earned = mine.Count(p => p.Unlocked);
            var on = i == current;
            var x = 40 + (i % 2) * 570f;
            var y = oy + 270 + (i / 2) * 156f;
            using (var art = new SKBitmap(new SKImageInfo(184, 46, SKColorType.Rgba8888, SKAlphaType.Premul)))
            {
                using (var a = new SKCanvas(art))
                {
                    a.Clear(SKColors.Transparent);
                    Plate(a, 0, 0, 183, 44, on ? lit : dark, 8);
                    if (i < icons.Count && icons[i] is { } icon)
                        a.DrawImage(icon, SKRect.Create(24 - icon.Width / 2, 21 - icon.Height / 2, icon.Width, icon.Height), Nearest);
                    Fill(a, R(0, 41, 172, 43), H(8, 14, 34));
                    if (earned > 0) Fill(a, R(0, 41, 172 * earned / Math.Max(1, mine.Count), 43), on ? new SKColor(255, 214, 110) : H(90, 150, 220));
                }
                Blit(c, art, SKRect.Create(x, y, 184 * Px, 46 * Px));
            }
            Ink(c, AchievementsPaint.Name(categories[i]), x + 150, y + 44, 40, on ? SKColors.White : H(196, 212, 242));
            Ink(c, $"{earned}/{mine.Count}", x + 150, y + 92, 36, on ? new SKColor(255, 226, 140) : H(120, 146, 198));
        }
        c.Restore();
    }
}
