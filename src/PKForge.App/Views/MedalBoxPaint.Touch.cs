using System.Globalization;
using PKForge.Chrome;
using PKForge.Domain.Achievements;
using SkiaSharp;

namespace PKForge.App.Views;

// The medal box for the fingers. Three things share one zigzag: the categories' points fill the comb's left
// notches, and the sheet takes the comb's right side as its own.
internal static partial class MedalBoxPaint
{
    private const float CombX = 215, CombW = 86, CombH = 76, StepX = 65, StepY = 77;

    /// <summary>Where the comb's first row stands: a taller screen puts it lower, nearer the thumbs.</summary>
    private static float CombY(TouchArt a) => 45 + MathF.Round((a.P.Height - 360) / 2);

    private static SKPoint CombCell(TouchArt a, int row, int column) => new(CombX + column * StepX, CombY(a) + row * StepY + (column % 2 == 1 ? 39 : 0));

    private static SKPoint[] Comb(SKPoint at, float grow)
    {
        var (w, h) = (CombW / 2 + grow, CombH / 2 + grow);
        return [new(at.X - w, at.Y), new(at.X - w / 2, at.Y - h), new(at.X + w / 2, at.Y - h), new(at.X + w, at.Y), new(at.X + w / 2, at.Y + h), new(at.X - w / 2, at.Y + h)];
    }

    /// <summary>One side of the comb from the page's top to its foot, moved across by <paramref name="off"/>.</summary>
    private static List<SKPoint> Side(TouchArt a, bool right, float off)
    {
        var points = new List<SKPoint>();
        const float half = StepY / 2;
        for (var i = (int)MathF.Floor(-CombY(a) / half) - 1; CombY(a) + (i - 1) * half < a.P.Height; i++)
        {
            var point = i % 2 == 0;
            var x = right ? CombX + 4 * StepX + CombW / 2 - (point ? 0 : CombW / 4) : CombX - CombW / 2 + (point ? 0 : CombW / 4);
            points.Add(new(x + off, CombY(a) + i * half));
        }
        return points;
    }

    private static SKPath Closed(IEnumerable<SKPoint> points)
    {
        var path = new SKPath();
        path.AddPoly([.. points]);
        return path;
    }

    private static void Flood(TouchArt a, SKPath path, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = !PixelArt.On };
        a.A.Canvas.DrawPath(path, paint);
    }

    /// <summary>The comb with every medal in it, and the categories. What is picked comes over it.</summary>
    public static void TouchBox(TouchArt a, AchievementsScene scene, Action<int> turn, Action<int> pick)
    {
        var (c, h) = (a.A.Canvas, a.P.Height);
        a.Ground();
        var (left, right) = (Side(a, false, -5), Side(a, true, 5));
        using (var rim = Closed([.. Side(a, false, -8), .. Enumerable.Reverse(right)])) Flood(a, rim, H(45, 92, 162));
        using (var box = Closed([.. left, .. Enumerable.Reverse(right)]))
        {
            Flood(a, box, H(10, 18, 42));
            c.Save();
            c.ClipPath(box, antialias: !PixelArt.On);
            for (var y = 0; y < h; y += 2) a.A.Rect(CombX - CombW, y, CombX + 4 * StepX + CombW, y + 1, H(13, 24, 54));
            // The cells nothing is in go on to the page's edges.
            for (var row = -(int)(CombY(a) / StepY) - 1; CombY(a) + (row - 1) * StepY < h; row++)
                for (var column = 0; column < AchievementsPaint.Columns; column++)
                {
                    if (row >= 0 && row * AchievementsPaint.Columns + column < scene.Tiles.Count) continue;
                    var at = CombCell(a, row, column);
                    a.A.Poly(H(30, 52, 98), Comb(at, 0));
                    a.A.Poly(H(12, 22, 50), Comb(at, -1));
                }
            for (var i = 0; i < scene.Tiles.Count; i++)
            {
                var (tile, index) = (scene.Tiles[i], i);
                var at = CombCell(a, i / AchievementsPaint.Columns, i % AchievementsPaint.Columns);
                a.A.Poly(H(70, 110, 180), Comb(at, 0));
                a.A.Poly(H(22, 38, 80), Comb(at, -2));
                a.A.Poly(tile.Progress.Unlocked ? Mix(H(20, 36, 78), Tones[(int)tile.Progress.Definition.Tier][2], 0.22f) : H(11, 20, 46), Comb(at, -4));
                Struck(a, at, tile, 52, 1);
                a.Hit([.. Comb(at, 0).Select(p => new DialPoint(p.X, p.Y))], () => pick(index));
            }
            c.Restore();
        }

        var t = DialTone.Current;
        a.A.Text("Achievements", 61, 8, t.ColdInk, shade: t.Shade);
        a.A.Text($"{scene.All.Count(p => p.Unlocked)}/{scene.All.Count}", 60, 30, t.Rim, 24, shade: t.Shade);
        for (var i = 0; i < AchievementsPaint.Categories.Count; i++)
        {
            var (category, index, on) = (AchievementsPaint.Categories[i], i, i == scene.Category);
            var y0 = CombY(a) + i / 2 * StepY + 2;
            var (y1, m) = (y0 + StepY - 3, y0 + (StepY - 3) / 2);
            const float k = CombW / 4;
            DialPoint[] shape = i % 2 == 0
                ? [new(-3, y0, 1), new(66, y0, 1), new(66 + k, m, 1), new(66, y1, 1), new(-3, y1, 1)]
                : [new(70, y0, 1), new(161, y0, 1), new(161 + k, m, 1), new(161, y1, 1), new(70, y1, 1), new(70 + k, m, 1)];
            a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold);
            var x = i % 2 == 0 ? 38 : 131;
            if (i < scene.TabIcons.Count && scene.TabIcons[i] is { } icon) Whole(a, icon, new(x, y0 + 23), 1);
            var mine = scene.All.Where(p => p.Definition.Category == category).ToList();
            a.A.Text(AchievementsPaint.Name(category), x, y0 + 50, on ? t.Ink : t.ColdInk, align: SKTextAlign.Center, shade: on ? SaveDial.Under : t.Shade);
            a.A.Text($"{mine.Count(p => p.Unlocked)}/{mine.Count}", x, y0 + 64, on ? t.Ink : TouchArt.Soft, align: SKTextAlign.Center, shade: on ? SaveDial.Under : t.Shade);
            a.Hit(shape, on ? null : () => turn(index));
        }
    }

    /// <summary>The picked one's cell, and the sheet about it.</summary>
    public static void TouchMedal(TouchArt a, AchievementsScene scene)
    {
        var tile = scene.Tiles.Count == 0 ? null : scene.Tiles[Math.Clamp(scene.Cursor, 0, scene.Tiles.Count - 1)];
        if (tile is not null)
        {
            var at = CombCell(a, scene.Cursor / AchievementsPaint.Columns, scene.Cursor % AchievementsPaint.Columns);
            a.A.Plate([.. Comb(at, 2).Select(p => new DialPoint(p.X, p.Y))], DialPlate.Gloss with { Width = 3 });
            Struck(a, at, tile, 58, 1);
        }
        (_soft, _lift) = (0.72f, 0.06f);
        try { TouchSheet(a, scene, tile); }
        finally { (_soft, _lift) = (0, 0); }
    }

    private static void TouchSheet(TouchArt a, AchievementsScene scene, AchievementTile? tile)
    {
        var (c, w, h) = (a.A.Canvas, a.P.Width, a.P.Height);
        using (var sheet = Closed([.. Side(a, true, 6), new(w + 4, h + 40), new(w + 4, -40)]))
        {
            c.Save();
            c.ClipPath(sheet, antialias: !PixelArt.On);
            SKColor top = H(20, 104, 196), foot = H(6, 42, 112);
            const int bands = 12;
            for (var i = 0; i < bands; i++) a.A.Rect(CombX + 4 * StepX, h * i / bands, w + 2, h * (i + 1) / bands, Mix(top, foot, i / (bands - 1f)));
            foreach (var (lo, hi) in new[] { (600f, 660f), (676f, 688f) })
                a.A.Poly(H(140, 215, 255, 26), new(lo + h / 6, 0), new(hi + h / 6, 0), new(hi - h / 6, h), new(lo - h / 6, h));
            c.Restore();
        }
        using (var line = Closed([.. Side(a, true, 6), .. Enumerable.Reverse(Side(a, true, 9))])) Flood(a, line, H(150, 222, 250));

        const float x = 540;
        var (end, shade) = (w - 14, H(2, 30, 80));
        void Say(string text, float left, float y, SKColor color, float size = 12, SKTextAlign align = SKTextAlign.Left) => a.A.Text(text, left, y, color, size, align, shade);

        // How many of each metal.
        var tiers = Enum.GetValues<AchievementTier>();
        for (var i = 0; i < tiers.Length; i++)
        {
            var (left, mine) = (x + i * (end - x + 14) / tiers.Length, scene.All.Where(p => p.Definition.Tier == tiers[i]).ToList());
            a.A.Rect(left, 14, left + 13, 27, Tones[i][1]);
            a.A.Rect(left + 1, 15, left + 12, 26, Tones[i][2]);
            a.A.Rect(left + 3, 18, left + 10, 20, Tones[i][4]);
            Say($"{mine.Count(p => p.Unlocked)}/{mine.Count}", left + 18, 21, SKColors.White);
        }
        if (tile is null) return;

        var progress = tile.Progress;
        var definition = progress.Definition;
        var metal = Tones[(int)definition.Tier];
        var (title, size) = TouchArt.Sized(tile.Hidden ? "???" : definition.Title, end - x);
        Say(title, x, 60, SKColors.White, size);
        var name = AchievementBadge.TierName(definition.Tier).ToUpperInvariant();
        var tag = ChipArt.Measure(name) + 20;
        a.A.Poly(H(6, 20, 52), new(x, 80), new(x + tag, 80), new(x + tag + 9, 89), new(x + tag, 98), new(x, 98));
        a.A.Rect(x, 80, x + 4, 98, metal[3]);
        Say(name, x + 11, 90, metal[4]);

        // The facts, from the foot up; what to do above them, the medal in what is left.
        var rows = new List<(string Label, string Value, int Kind)>();
        if (!tile.Hidden) rows.Add(("Progress", $"{AchievementsPaint.Number(Math.Min(progress.Value, progress.Target))} / {AchievementsPaint.Number(progress.Target)}", 1));
        if (progress.UnlockedAt is { } at) rows.Add(("Earned", at.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture) + (progress.Hardcore ? "  Hardcore" : ""), 0));
        if (tile.Reward is { } reward) rows.Add((progress.Unlocked ? "Unlocked" : "Unlocks", tile.Hidden ? "???" : reward.Name, 2));
        var from = h - 8 - 3 * 28;
        var lines = TouchArt.Words(tile.Hidden ? "Secret achievement." : definition.Description, end - x - 9, 4);
        var first = from - 25 - (lines.Count - 1) * 16;
        a.A.Rect(x, first - 9, x + 2, from - 16, H(170, 235, 255));
        for (var i = 0; i < lines.Count; i++) Say(lines[i], x + 9, first + i * 16, SKColors.White);

        var middle = new SKPoint(MathF.Round((x + end) / 2) + 9, MathF.Round((98 + first - 9) / 2));
        var side = MathF.Min(92, first - 9 - 98 - 8);
        Struck(a, middle, tile, side, 2);

        for (var i = 0; i < rows.Count; i++)
        {
            var (label, value, kind) = rows[i];
            var y = from + i * 28;
            var m = y + 13;
            a.A.Rect(x - 8, y, w + 1, y + 25, kind == 1 ? Mix(H(12, 70, 150), H(60, 150, 230), 0.32f) : Mix(H(8, 54, 128), H(60, 150, 230), 0.1f));
            Say(label, x, m + 1, H(170, 220, 255));
            var left = x + 74;
            switch (kind)
            {
                case 1:
                    Say(value, end, m + 1, SKColors.White, align: SKTextAlign.Right);
                    var bar = MathF.Min(left + 102, end - ChipArt.Measure(value) - 12);
                    var share = progress.Unlocked ? 1f : (float)Math.Clamp(progress.Fraction, 0, 1);
                    a.A.Rect(left, m - 2, bar, m + 2, H(4, 30, 80));
                    if (share > 0) a.A.Rect(left, m - 2, left + MathF.Max(1, (bar - left) * share), m + 2, SKColors.White);
                    break;
                case 2:
                    if (!tile.Hidden && tile.Scheme is { } scheme)
                    {
                        SKColor[] chips = [scheme.Deck, scheme.Blue, scheme.Cyan];
                        for (var k = 0; k < chips.Length; k++) a.A.Rect(left + k * 7, m - 5, left + 7 + k * 7, m + 6, chips[k]);
                        left += 27;
                    }
                    Say(ChipArt.Fit(value, end - left), left, m + 1, SKColors.White);
                    break;
                default:
                    Say(value, left, m + 1, SKColors.White);
                    break;
            }
        }
    }

    /// <summary>A drawing round a point, each of its pixels a whole number of the screen's.</summary>
    private static void Whole(TouchArt a, SKImage image, SKPoint at, int zoom)
    {
        var u = a.P.Unit;
        var k = MathF.Max(1, MathF.Round(zoom * u)) / u;
        var (w, h) = (image.Width * k, image.Height * k);
        a.A.Canvas.DrawImage(image, SKRect.Create(MathF.Round((at.X - w / 2) * u) / u, MathF.Round((at.Y - h / 2) * u) / u, w, h), Nearest);
    }

    /// <summary>A medal, or the place of one and how far along it is.</summary>
    /// <param name="side">Across, in the page's units.</param>
    private static void Struck(TouchArt a, SKPoint at, AchievementTile tile, float side, int zoom)
    {
        var u = a.P.Unit;
        var k = MathF.Max(1, MathF.Round(u));
        var d = (int)(side * u / k) / 2 * 2;
        using var art = new SKBitmap(new SKImageInfo(d + 4, d + 4, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(art))
        {
            c.Clear(SKColors.Transparent);
            Medal(c, 2 + d / 2, 2 + d / 2, tile, d, zoom);
        }
        using var image = SKImage.FromBitmap(art);
        Whole(a, image, at, 1);
        if (tile.Progress.Unlocked) return;
        if (tile.Hidden)
        {
            a.A.Text("?", at.X, at.Y, H(70, 100, 160), zoom > 1 ? 36 : 24, SKTextAlign.Center, SKColors.Transparent);
            return;
        }
        if (zoom > 1) return; // its own row says it
        a.A.Rect(at.X - 16, at.Y + 19, at.X + 16, at.Y + 21, H(6, 12, 30));
        var share = (float)Math.Clamp(tile.Progress.Fraction, 0, 1);
        if (share > 0) a.A.Rect(at.X - 16, at.Y + 19, at.X - 16 + MathF.Max(1, MathF.Round(32 * share)), at.Y + 21, H(100, 200, 255));
    }
}
