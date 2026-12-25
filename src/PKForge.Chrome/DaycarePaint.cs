using SkiaSharp;
using static PKForge.Chrome.PaintKit;

namespace PKForge.Chrome;

/// <summary>One Day Care slot: who is in it (or nobody), large.</summary>
/// <param name="Tint">Its first type's colour, the colour of its half of the screen; none while empty.</param>
public sealed record DaycareSceneSlot(int Index, bool Occupied, string Name, string Species, int Level, string? Experience, SKImage? Sprite, SKColor? Tint = null);

/// <summary>Everything the Day Care screen shows at one moment.</summary>
public sealed record DaycareScene(
    string Facility,
    bool CanPrevious,
    bool CanNext,
    bool EggReady,
    IReadOnlyList<DaycareSceneSlot> Slots,
    int Cursor,
    bool CanEdit,
    string Status,
    // The egg's current frame (the artist's 12x14 sprite); drawn as a silhouette when no egg is waiting.
    SKImage? Egg = null);

/// <summary>Where each touch target landed on the last paint, in canvas pixels.</summary>
public sealed record DaycareHits(SKRect Previous, SKRect Next, IReadOnlyList<SKRect> Slots, IReadOnlyList<SKRect> Withdraw);

/// <summary>
/// The Day Care as one painted screen: the facility in the box banner (its chevrons turn to the
/// other facility when the game has two), then the screen cut on a diagonal, one half per
/// deposited Pokémon in its type's colour: the Pokémon large over its level in giant figures,
/// its name and level on the black band along the foot, its EXP under it. The egg sits on the
/// seam in a diamond, gold once one is waiting. The half under the cursor is lit, the other dimmed.
/// </summary>
public static class DaycarePaint
{
    public static float DesignWidth => UiScale.DesignWidth;

    private const float HeaderHeight = 88f;
    private static readonly SKColor Ink = new(8, 10, 24);
    private static readonly SKColor Gold = new(255, 226, 130);
    private static SKSamplingOptions Nearest => new(SKFilterMode.Nearest, SKMipmapMode.None);

    public static DaycareHits Paint(SKCanvas c, SKImageInfo info, DaycareScene scene, SKTypeface face)
    {
        var unit = info.Width / DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);

        var header = new SKRect(240f, 0, DesignWidth - 240f, HeaderHeight);
        using (var font = new SKFont(face, 40f)) StoragePaint.BoxHeader(c, header, scene.Facility.ToUpperInvariant(), font, scene.CanPrevious, scene.CanNext, 1f);

        var card = new SKRect(0, HeaderHeight + 16f, DesignWidth, height - 4f);
        var slots = Split(c, card, scene, face, lower: false);

        c.Restore();
        SKRect Px(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return new DaycareHits(
            Px(new SKRect(header.Left, 0, header.Left + 150, HeaderHeight)),
            Px(new SKRect(header.Right - 150, 0, header.Right, HeaderHeight)),
            [.. slots.Select(Px)],
            // A second tap on a half withdraws it; there is no separate button.
            [.. slots.Select(_ => SKRect.Empty)]);
    }

    /// <summary>The second screen: the egg, large, on the same split. <paramref name="r"/> is in a 900 wide design.</summary>
    public static void PaintLower(SKCanvas c, SKRect r, DaycareScene scene, SKTypeface face) =>
        Split(c, new SKRect(r.Left + 20f, r.Top + 20f, r.Right - 20f, r.Bottom - 20f), scene, face, lower: true);

    private static SKColor Base(SKColor? tint) => tint is { } t ? PksmPaint.Mix(t, new SKColor(10, 24, 96), 0.5f) : new SKColor(22, 34, 74);

    private static List<SKRect> Split(SKCanvas c, SKRect card, DaycareScene scene, SKTypeface face, bool lower)
    {
        float w = card.Width, h = card.Height;
        var count = Math.Min(2, scene.Slots.Count);
        // The seam leans like the banner's ends: from 60% of the top edge to 43% of the foot.
        float topX = card.Left + w * (count < 2 ? 1.2f : 0.602f), botX = card.Left + w * (count < 2 ? 1.2f : 0.43f);
        float Seam(float y) => topX + (botX - topX) * (y - card.Top) / h;
        var bandTop = card.Bottom - 180f;
        var hits = new List<SKRect>();

        using var big = new SKFont(face, lower ? 48f : 72f);
        using var mid = new SKFont(face, 40f);
        using var small = new SKFont(face, 32f);
        using var giant = new SKFont(face, 288f);

        c.Save();
        c.ClipRect(card);
        for (var i = 0; i < Math.Max(1, count); i++)
        {
            var slot = i < count ? scene.Slots[i] : null;
            var left = i == 0;
            using var half = new SKPath();
            if (left) { half.MoveTo(card.Left, card.Top); half.LineTo(topX, card.Top); half.LineTo(botX, card.Bottom); half.LineTo(card.Left, card.Bottom); }
            else { half.MoveTo(topX, card.Top); half.LineTo(card.Right, card.Top); half.LineTo(card.Right, card.Bottom); half.LineTo(botX, card.Bottom); }
            half.Close();
            hits.Add(left ? new SKRect(card.Left, card.Top, (topX + botX) / 2f, card.Bottom) : new SKRect((topX + botX) / 2f, card.Top, card.Right, card.Bottom));
            c.Save();
            c.ClipPath(half, antialias: !PixelArt.On);

            var tint = slot is { Occupied: true } ? slot.Tint : null;
            var fill = Base(tint);
            var lite = PksmPaint.Mix(fill, SKColors.White, 0.16f);
            using (var paint = new SKPaint { Color = fill }) c.DrawRect(card, paint);
            // Square halftone: thick toward the outer top corner, gone toward the seam.
            using (var dot = new SKPaint { Color = lite, IsAntialias = false })
                for (var gy = 0f; gy < h; gy += 21f)
                    for (var gx = 0f; gx < w; gx += 21f)
                    {
                        var far = left ? gx : w - gx;
                        var r = MathF.Floor((1f - MathF.Min(1f, (far + gy * 0.9f) / 900f)) * 9f);
                        if (r > 0) c.DrawRect(new SKRect(card.Left + gx + 10f - r, card.Top + gy + 10f - r, card.Left + gx + 10f + r, card.Top + gy + 10f + r), dot);
                    }

            if (!lower && slot is { Occupied: true })
            {
                // Its level in giant figures, a shade of the half; itself over them.
                var ghost = PksmPaint.Mix(fill, SKColors.White, 0.12f);
                var figures = slot.Level.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (left) Text(c, figures, card.Left + 190f, card.Top + 190f, giant, ghost, w);
                else Right(c, figures, card.Right - 190f, card.Top + 190f, giant, ghost);
                if (slot.Sprite is { } sprite)
                {
                    var zoom = Zoom(scene, w * 0.36f, bandTop - card.Top - 70f);
                    var cx = MathF.Round(left ? card.Left + w * 0.23f : card.Right - w * 0.215f);
                    // The left one turns to face the egg.
                    c.Save();
                    if (left) c.Scale(-1f, 1f, cx, 0f);
                    c.DrawImage(sprite, SKRect.Create(MathF.Round(cx - sprite.Width * zoom / 2f), bandTop - 20f - sprite.Height * zoom, sprite.Width * zoom, sprite.Height * zoom), Nearest);
                    c.Restore();
                }
            }

            if (!lower)
            {
                // The black band along the foot: name, level in gold; the EXP under it.
                using (var band = new SKPaint { Color = Ink }) c.DrawRect(new SKRect(card.Left, bandTop, card.Right, bandTop + 108f), band);
                var seamX = Seam(bandTop + 54f);
                float x0 = left ? card.Left + 60f : seamX + 110f, x1 = left ? seamX - 110f : card.Right - 60f;
                if (count < 2) x1 = card.Right - 60f;
                if (slot is { Occupied: true })
                {
                    var level = $"Lv. {slot.Level}";
                    var room = x1 - x0 - big.MeasureFallback(level) - 40f;
                    Text(c, Fitted(slot.Name, big, room), x0, bandTop + 54f, big, SKColors.White, room);
                    Right(c, level, x1, bandTop + 54f, big, Gold);
                    var detail = slot.Name == slot.Species ? slot.Experience ?? "" : slot.Experience is { } exp ? $"{slot.Species} · {exp}" : slot.Species;
                    Text(c, detail, x0, bandTop + 144f, small, SKColors.White, x1 - x0);
                }
                else if (slot is not null)
                {
                    Text(c, "Empty", x0, bandTop + 54f, big, PksmPaint.Mix(fill, SKColors.White, 0.45f), x1 - x0);
                    Text(c, "Leave a Pokémon here in the game.", x0, bandTop + 144f, small, PksmPaint.Mix(fill, SKColors.White, 0.45f), x1 - x0);
                }
                // The slot's number on a black tab in the outer top corner.
                if (slot is not null)
                {
                    using var tab = new SKPath();
                    if (left) { tab.MoveTo(card.Left, card.Top); tab.LineTo(card.Left + 150f, card.Top); tab.LineTo(card.Left + 116f, card.Top + 64f); tab.LineTo(card.Left, card.Top + 64f); }
                    else { tab.MoveTo(card.Right, card.Top); tab.LineTo(card.Right - 150f, card.Top); tab.LineTo(card.Right - 116f, card.Top + 64f); tab.LineTo(card.Right, card.Top + 64f); }
                    tab.Close();
                    using (var paint = new SKPaint { Color = Ink, IsAntialias = !PixelArt.On }) c.DrawPath(tab, paint);
                    Centered(c, (slot.Index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), left ? card.Left + 56f : card.Right - 56f, card.Top + 32f, mid, SKColors.White);
                }
                // The half the cursor is not on steps back.
                if (count > 1 && i != scene.Cursor)
                    using (var dim = new SKPaint { Color = new SKColor(14, 14, 30, 120) }) c.DrawRect(card, dim);
            }
            c.Restore();
        }

        if (count > 1)
        {
            using var seam = new SKPaint { Color = Ink, StrokeWidth = 18f, IsAntialias = !PixelArt.On };
            c.DrawLine(topX, card.Top, botX, card.Bottom, seam);
            seam.Color = new SKColor(244, 248, 255); seam.StrokeWidth = 3f;
            c.DrawLine(topX - 11f, card.Top, botX - 11f, card.Bottom, seam);
        }

        // The egg on the seam, in a diamond: gold-edged once one is waiting.
        var ey = card.Top + (lower ? h * 0.4f : 300f);
        var ex = count > 1 ? Seam(ey) : card.MidX;
        var reach = lower ? 190f : 132f;
        var edge = scene.EggReady ? Gold : new SKColor(96, 134, 206);
        foreach (var (r, color) in new[] { (reach, Ink), (reach - 10f, edge), (reach - 18f, Ink), (reach - 22f, new SKColor(14, 20, 46)) })
        {
            using var diamond = new SKPath();
            diamond.MoveTo(ex, ey - r); diamond.LineTo(ex + r, ey); diamond.LineTo(ex, ey + r); diamond.LineTo(ex - r, ey); diamond.Close();
            using var paint = new SKPaint { Color = color, IsAntialias = !PixelArt.On };
            c.DrawPath(diamond, paint);
        }
        if (scene.Egg is { } egg)
        {
            var zoom = lower ? 12f : 7f;
            var at = SKRect.Create(MathF.Round(ex - egg.Width * zoom / 2f), MathF.Round(ey - egg.Height * zoom / 2f), egg.Width * zoom, egg.Height * zoom);
            if (scene.EggReady) c.DrawImage(egg, at, Nearest);
            else
            {
                using var ghost = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(40, 60, 120), SKBlendMode.SrcIn) };
                c.DrawImage(egg, at, Nearest, ghost);
            }
        }
        var words = scene.EggReady ? "Egg ready" : "No egg yet";
        var labelY = ey + reach + 46f;
        var labelX = count > 1 ? Seam(labelY) : card.MidX;
        Label(c, words, labelX, labelY, mid, scene.EggReady ? Gold : new SKColor(160, 190, 236));
        if (lower && scene.EggReady) Label(c, "Collect it in the game", count > 1 ? Seam(labelY + 76f) : card.MidX, labelY + 76f, small, SKColors.White);
        if (!lower && scene.Status.Length > 0) Label(c, Fitted(scene.Status, small, w * 0.5f), count > 1 ? Seam(labelY + 72f) : card.MidX, labelY + 72f, small, SKColors.White);

        // Scanlines over it all, then the thin double line.
        using (var line = new SKPaint { Color = new SKColor(255, 255, 255, 14), IsAntialias = false })
            for (var y = card.Top; y < card.Bottom; y += 6f) c.DrawRect(new SKRect(card.Left, y, card.Right, y + 2f), line);
        c.Restore();
        using (var frame = new SKPaint { Color = Ink, Style = SKPaintStyle.Stroke, StrokeWidth = 6f, IsAntialias = false })
        {
            c.DrawRect(SKRect.Inflate(card, -3f, -3f), frame);
            frame.Color = new SKColor(150, 190, 240); frame.StrokeWidth = 3f;
            c.DrawRect(SKRect.Inflate(card, -4.5f, -4.5f), frame);
        }
        return hits;
    }

    /// <summary>Words on a short black slanted band, centred on <paramref name="x"/>.</summary>
    private static void Label(SKCanvas c, string words, float x, float y, SKFont font, SKColor color)
    {
        var width = font.MeasureFallback(words) + 60f;
        using var band = new SKPath();
        band.MoveTo(x - width / 2f + 14f, y - 30f); band.LineTo(x + width / 2f + 14f, y - 30f);
        band.LineTo(x + width / 2f - 14f, y + 30f); band.LineTo(x - width / 2f - 14f, y + 30f); band.Close();
        using (var paint = new SKPaint { Color = Ink, IsAntialias = !PixelArt.On }) c.DrawPath(band, paint);
        Centered(c, words, x, y, font, color);
    }

    /// <summary>One zoom for both, in whole pixels: the largest that fits the widest and the tallest, ×7 at most.</summary>
    private static float Zoom(DaycareScene scene, float width, float height)
    {
        var zoom = 7f;
        foreach (var slot in scene.Slots.Take(2))
            if (slot.Sprite is { } s) zoom = MathF.Min(zoom, MathF.Max(1f, MathF.Floor(MathF.Min(width / s.Width, height / s.Height))));
        return zoom;
    }
}
