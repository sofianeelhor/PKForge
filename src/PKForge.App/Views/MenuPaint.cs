using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The pieces the menus share, after the Black and White Pokédex. A list row
/// stands on a plate: two tones, a slanted far end, a dark cap for its picture, and for the
/// cursor a white frame and the ▶ arrow (the two tones are one soft ramp in the Smooth look).
/// Beside the list sits a card: its fill and dark rim, a
/// quiet grid wall behind what it shows, a name plate over its top-left edge, the battle base,
/// and the banded cells for facts. Everything goes through the pixel grid, so it follows the
/// Pixel / Smooth setting.
/// </summary>
internal static class MenuPaint
{
    /// <summary>How far the cursor's plate slides out; plates leave that much room on their right.</summary>
    public const float Slide = 12;

    public const float Slant = 18, CapWidth = 150;

    private static ColorTheme T => ColorTheme.Current;

    /// <summary>The games' dark outline, for plates.</summary>
    public static SKColor Outline => PksmPaint.Mix(T.Shadow, SKColors.Black, 0.3f);

    /// <summary>A card's dark outline.</summary>
    public static SKColor CardEdge => PksmPaint.Mix(T.Shadow, T.CardFill, 0.25f);

    /// <summary>The cursor's frame and arrow: white on dark themes, the theme's ink on light ones.</summary>
    public static SKColor CursorInk => T.Light ? T.Rim : SKColors.White;

    public static SKColor Gold => Pksm.Signal(new(0xFF, 0xCE, 0x46), new(0xC8, 0x8A, 0x10));

    public static SKPath Quad(SKPoint a, SKPoint b, SKPoint c2, SKPoint d)
    {
        var path = new SKPath();
        path.MoveTo(a);
        path.LineTo(b);
        path.LineTo(c2);
        path.LineTo(d);
        path.Close();
        return path;
    }

    /// <summary>Where a plate's content goes. <see cref="TextRight"/> is the last x before the slant.</summary>
    public readonly record struct PlateBox(float Left, float Right, float Top, float Bottom, float Cap = CapWidth)
    {
        public float MidY => (Top + Bottom) / 2;
        public float CapMidX => Left + Cap / 2 - 3;
        public float TextLeft => Left + (Cap > 0 ? Cap + 30 : 30);
        public float TextRight => Right - Slant - 26;
    }

    /// <summary>
    /// The games' two tones, the lighter on top: flat halves on the pixel grid (<paramref name="upper"/>
    /// is the top half), one soft ramp in the Smooth look.
    /// </summary>
    public static void TwoTone(SKCanvas c, SKPath shape, SKPath upper, float top, float bottom, SKColor light, SKColor dark)
    {
        if (!PixelArt.On)
        {
            using var ramp = Ramp(top, bottom, light, dark);
            c.DrawPathPx(shape, ramp);
            return;
        }
        using (var fill = new SKPaint { Color = dark, IsAntialias = true }) c.DrawPathPx(shape, fill);
        using (var fill = new SKPaint { Color = light, IsAntialias = true }) c.DrawPathPx(upper, fill);
    }

    /// <summary><see cref="TwoTone(SKCanvas, SKPath, SKPath, float, float, SKColor, SKColor)"/> for a rectangle.</summary>
    public static void TwoTone(SKCanvas c, SKRect shape, SKRect upper, SKColor light, SKColor dark)
    {
        if (!PixelArt.On)
        {
            using var ramp = Ramp(shape.Top, shape.Bottom, light, dark);
            c.DrawRectPx(shape, ramp);
            return;
        }
        using (var fill = new SKPaint { Color = dark }) c.DrawRectPx(shape, fill);
        using (var fill = new SKPaint { Color = light }) c.DrawRectPx(upper, fill);
    }

    private static SKPaint Ramp(float top, float bottom, SKColor light, SKColor dark) => new()
    {
        Shader = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, bottom), [light, dark], null, SKShaderTileMode.Clamp),
        IsAntialias = true,
    };

    /// <summary>
    /// A row's plate in a 100-high design row: two tones with the lighter one on top, the dark
    /// cap on its left (<paramref name="cap"/> wide, none at 0), a dark outline. The cursor's plate
    /// slides out, lights up, and gets the frame and the ▶ arrow. A muted plate (something left
    /// out) sinks into the well.
    /// </summary>
    public static PlateBox Plate(SKCanvas c, SKRect r, bool selected, bool muted = false, float cap = CapWidth)
    {
        var off = selected ? Slide : 0;
        var x0 = r.Left + 10 + off;
        var x1 = r.Right - 30 + off;
        var top = r.Top + 4;
        var bottom = r.Bottom - 6;
        var cy = (top + bottom) / 2;

        var light = selected ? PksmPaint.Mix(T.TabActiveTop, SKColors.White, 0.08f) : PksmPaint.Mix(T.CardRow, SKColors.White, 0.07f);
        var dark = selected ? T.TabActiveBottom : T.CardRow;
        if (muted && !selected)
        {
            light = PksmPaint.Mix(light, T.Well, 0.5f);
            dark = PksmPaint.Mix(dark, T.Well, 0.5f);
        }
        using var plate = Quad(new(x0, top), new(x1, top), new(x1 - Slant, bottom), new(x0, bottom));

        if (selected)
        {
            using var frame = new SKPaint { Color = CursorInk, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 9 };
            c.DrawPathPx(plate, frame);
        }

        using (var half = Quad(new(x0, top), new(x1, top), new(x1 - Slant / 2, cy), new(x0, cy)))
            TwoTone(c, plate, half, top, bottom, light, dark);
        using (var shine = new SKPaint { Color = PksmPaint.Mix(light, SKColors.White, muted && !selected ? 0.12f : 0.3f) })
            c.DrawRectPx(new SKRect(x0 + 3, top + 3, x1 - 4, top + 6), shine);

        // The dark cap that holds the picture, as the Pokédex's icon cell.
        if (cap > 0)
        {
            using var cell = Quad(new(x0, top), new(x0 + cap, top), new(x0 + cap - Slant, bottom), new(x0, bottom));
            using var fill = new SKPaint { Color = PksmPaint.Mix(T.Well, T.Shadow, 0.45f), IsAntialias = true };
            c.DrawPathPx(cell, fill);
        }
        using (var edge = new SKPaint { Color = Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 })
        {
            if (cap > 0) c.DrawLinePx(x0 + cap, top, x0 + cap - Slant, bottom, edge);
            c.DrawPathPx(plate, edge);
        }

        if (selected)
        {
            var ax = r.Left - 10;
            using var arrow = Quad(new(ax, cy - 18), new(ax + 18, cy), new(ax + 18, cy), new(ax, cy + 18));
            using (var fill = new SKPaint { Color = CursorInk, IsAntialias = true }) c.DrawPathPx(arrow, fill);
            using var edge = new SKPaint { Color = Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            c.DrawPathPx(arrow, edge);
        }
        return new PlateBox(x0, x1, top, bottom, cap);
    }

    /// <summary>A game's icon in a plate's dark cap, its corners rounded; paler on a plate that sinks.</summary>
    public static void CapArt(SKCanvas c, SKBitmap art, SKPoint center, bool muted)
    {
        var box = SKRect.Create(center.X - 39, center.Y - 39, 78, 78);
        c.Save();
        c.ClipRoundRectPx(new SKRoundRect(box, 10, 10), antialias: true);
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha(muted ? (byte)0x70 : (byte)0xFF) };
        c.DrawImage(SpriteImages.Of(art), box, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        c.Restore();
    }

    /// <summary>A line of text with the games' dark drop shadow on dark themes, so it reads on the cursor's light plate.</summary>
    public static float Shadowed(SKCanvas c, string text, float x, float baseline, float size, SKColor color, SKTextAlign align = SKTextAlign.Left)
    {
        if (!T.Light) SummaryInk.Draw(c, text, x + 3, baseline + 3, size, Outline, align: align);
        return SummaryInk.Draw(c, text, x, baseline, size, color, align: align);
    }

    // ── The card ───────────────────────────────────────────────────────────

    public static void CardFill(SKCanvas c, SKRect card, float foot = 0)
    {
        using var fill = new SKPaint { Color = T.CardFill, IsAntialias = true };
        c.DrawRoundRectPx(card, 22, 22, fill);
        if (foot <= 0) return;
        // The legend's band, set off from the card by colour alone.
        c.Save();
        using (var clip = new SKPath())
        {
            clip.AddRoundRect(card, 22, 22);
            c.ClipPath(clip, antialias: true);
        }
        using (var band = new SKPaint { Color = FootFill(T.CardFill) })
            c.DrawRectPx(new SKRect(card.Left, card.Bottom - foot, card.Right, card.Bottom), band);
        c.Restore();
    }

    /// <summary>How tall the legend's band is at the foot of a card: clear of the last row above it.</summary>
    public const float FootBand = 74;

    /// <summary>A footer's fill: the card's own colour, a touch lighter (darker would merge with the dark rim).</summary>
    public static SKColor FootFill(SKColor under) => PksmPaint.Mix(under, T.Rim, T.Light ? 0.08f : 0.10f);

    public static void CardRim(SKCanvas c, SKRect card)
    {
        using var rim = new SKPaint { Color = CardEdge, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
        c.DrawRoundRectPx(SKRect.Inflate(card, -2, -2), 22, 22, rim);
    }

    /// <summary>The name plate's slanted banner over a card's top-left edge (the caller writes on it).</summary>
    public static void NamePlate(SKCanvas c, SKRect plate)
    {
        using var path = Quad(new(plate.Left + 20, plate.Top), new(plate.Right, plate.Top), new(plate.Right - 20, plate.Bottom), new(plate.Left, plate.Bottom));
        using (var shader = PixelArt.LinearGradient(new SKPoint(0, plate.Top), new SKPoint(0, plate.Bottom), [T.BannerTop, T.BannerBottom], SKShaderTileMode.Clamp))
        using (var fill = new SKPaint { Shader = shader, IsAntialias = true })
            c.DrawPathPx(path, fill);
        using var edge = new SKPaint { Color = Pksm.Ink, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
        c.DrawPathPx(path, edge);
    }

    /// <summary>
    /// A battle base, as in the DS battles: a pale pad with a shadow in its middle. <paramref name="half"/>
    /// is half its width (128 under a big Pokémon); <paramref name="feet"/> is where the feet stand.
    /// </summary>
    public static void BattleBase(SKCanvas c, float midX, float feet, float half = 128)
    {
        var k = half / 128f;
        using (var rim = new SKPaint { Color = PksmPaint.Mix(T.CardFill, T.Rim, 0.45f), IsAntialias = true })
            c.DrawOvalPx(new SKRect(midX - 128 * k, feet - 26 * k, midX + 128 * k, feet + 30 * k), rim);
        using (var pad = new SKPaint { Color = PksmPaint.Mix(T.CardFill, T.Rim, 0.28f), IsAntialias = true })
            c.DrawOvalPx(new SKRect(midX - 116 * k, feet - 18 * k, midX + 116 * k, feet + 22 * k), pad);
        using var shadow = new SKPaint { Color = T.Shadow.WithAlpha(140), IsAntialias = true };
        c.DrawOvalPx(new SKRect(midX - 56 * k, feet - 10 * k, midX + 52 * k, feet + 14 * k), shadow);
    }

    /// <summary>A fact cell's band: rows alternate between two quiet tones.</summary>
    public static void Cell(SKCanvas c, SKRect cell, int band)
    {
        using var fill = new SKPaint { Color = band % 2 == 0 ? T.CardRow : PksmPaint.Mix(T.CardFill, T.Shadow, 0.2f) };
        c.DrawRectPx(cell, fill);
    }
}
