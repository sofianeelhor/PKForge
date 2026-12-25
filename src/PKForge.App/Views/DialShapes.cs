using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A wheel anywhere on a page, or off it: places and slices around its middle. Degrees go clockwise from the right.</summary>
internal readonly record struct DialWheel(float X, float Y)
{
    public SKPoint At(float radius, float degrees)
    {
        var a = degrees * MathF.PI / 180;
        return new(X + radius * MathF.Cos(a), Y + radius * MathF.Sin(a));
    }

    /// <summary>A slice between two circles and two angles, its four corners rounded.</summary>
    public DialPoint[] Slice(float inner, float outer, float from, float to, float corner = 3)
    {
        var n = Math.Clamp((int)MathF.Ceiling(MathF.Abs(to - from) / 3), 6, 60);
        var points = new DialPoint[(n + 1) * 2];
        for (var i = 0; i <= n; i++)
        {
            var round = i == 0 || i == n ? corner : 0;
            var p = At(outer, from + (to - from) * i / n);
            points[i] = new(p.X, p.Y, round);
            p = At(inner, to + (from - to) * i / n);
            points[n + 1 + i] = new(p.X, p.Y, round);
        }
        return points;
    }

    /// <summary>A piece of a circle, open at both ends.</summary>
    public SKPath Arc(float radius, float from, float to)
    {
        var path = new SKPath();
        path.AddArc(SKRect.Create(X - radius, Y - radius, radius * 2, radius * 2), from, to - from);
        return path;
    }

    /// <summary>How far a point is from the middle, and at which angle (-180 to 180).</summary>
    public (float Radius, float Degrees) Of(SKPoint at)
    {
        var (dx, dy) = (at.X - X, at.Y - Y);
        return (MathF.Sqrt(dx * dx + dy * dy), MathF.Atan2(dy, dx) * 180 / MathF.PI);
    }

    /// <summary>The angle of the circle where it passes at x, above its middle.</summary>
    public float Above(float radius, float x) => -MathF.Acos(Math.Clamp((x - X) / radius, -1, 1)) * 180 / MathF.PI;
}

/// <summary>A Pokémon's picture and the part of it that is drawn.</summary>
internal sealed record DialBody(SKImage Image, SKRectI Drawn)
{
    /// <summary>A modern game's model rather than a sprite: it is fitted, never enlarged by whole pixels.</summary>
    public bool Large => Math.Max(Drawn.Width, Drawn.Height) > 130;

    /// <summary>
    /// Screen pixels (at 1080p) to one of its own so that it fits a room given in art units: whole
    /// ones for a sprite, up to <paramref name="most"/>.
    /// </summary>
    public float Step(float width, float height, float most = 12)
    {
        var fit = MathF.Min(width * 3 / Math.Max(1, Drawn.Width), height * 3 / Math.Max(1, Drawn.Height));
        return Large ? MathF.Min(fit, most * 0.5f) : fit < 1 ? fit : MathF.Min(most, MathF.Floor(fit));
    }
}

/// <summary>What the wheels and posters are drawn with, on top of the save page's plates.</summary>
internal static class DialShapes
{
    /// <summary>How far a banner's foot stands to the right of its top, for its height.</summary>
    public const float BannerLean = 0.28f;

    public static DialPlate Dark => new(DialTone.Current.Dark, DialTone.Current.Dark, DialTone.Current.Line, 1);
    public static DialPlate Good => Signal(new(10, 92, 74), new(6, 58, 60), new(40, 214, 104));
    public static DialPlate Bad => Signal(new(124, 34, 58), new(82, 20, 48), new(255, 104, 112));

    private static DialPlate Signal(SKColor top, SKColor bottom, SKColor line) => !DialTone.Current.Light ? new(top, bottom, line, 1)
        : new(PksmPaint.Mix(line, SKColors.White, 0.62f), PksmPaint.Mix(line, SKColors.White, 0.42f), PksmPaint.Mix(line, SKColors.Black, 0.25f), 1);

    /// <summary>The ink of what is good or lost, on a panel or on its own plate.</summary>
    public static SKColor GoodInk => DialTone.Current.Light ? new(0x0A, 0x6A, 0x3C) : new(150, 250, 190);
    public static SKColor BadInk => DialTone.Current.Light ? new(0xA8, 0x1C, 0x34) : new(255, 168, 172);

    /// <summary>The six stats' own colours, HP first and Speed last, as everywhere in the app.</summary>
    public static readonly SKColor[] StatInks = [new(120, 220, 120), new(244, 96, 86), new(246, 172, 74), new(104, 146, 250), new(96, 214, 206), new(240, 124, 196)];

    /// <summary>Paints with the origin at a point and x along an angle.</summary>
    public static void Around(this ChipArt a, SKPoint at, float degrees, Action paint)
    {
        a.Canvas.Save();
        a.Canvas.Translate(at.X, at.Y);
        a.Canvas.RotateDegrees(degrees);
        paint();
        a.Canvas.Restore();
    }

    /// <summary>Words along an angle, their middle height on the point; straight ones stay on the art grid.</summary>
    public static void SayAt(this ChipArt a, string text, SKPoint at, float degrees, SKColor ink, SKTextAlign align = SKTextAlign.Left, float size = 12, SKColor? shade = null)
    {
        if (MathF.Abs(degrees) < 0.05f) a.Say(text, at.X, at.Y, ink, align, size, shade);
        else a.Around(at, degrees, () => a.Say(text, 0, 0, ink, align, size, shade));
    }

    /// <summary>One of the artist's icons along an angle, its middle on the point.</summary>
    public static void IconAt(this ChipArt a, string name, SKPoint at, float degrees, SKColor ink, float side = 16)
    {
        if (MathF.Abs(degrees) < 0.05f) { a.Icon(name, at.X - side / 2, at.Y - side / 2, ink, side); return; }
        if (ChipArt.IconImage(name) is { } image) a.Around(at, degrees, () => a.Trace(image, 0, 0, side, ink));
    }

    /// <summary>A picture along an angle, its middle on the point, <paramref name="width"/> art units wide.</summary>
    public static void PictureAt(this ChipArt a, SKImage image, SKPoint at, float degrees, float width, SKPaint? shade = null)
    {
        var height = width * image.Height / image.Width;
        var whole = SKRect.Create(0, 0, image.Width, image.Height);
        if (MathF.Abs(degrees) < 0.05f)
        {
            a.Canvas.DrawImage(image, whole, SKRect.Create(ChipArt.Round(at.X - width / 2), ChipArt.Round(at.Y - height / 2), width, height), ChipArt.Soft, shade);
            return;
        }
        a.Around(at, degrees, () => a.Canvas.DrawImage(image, whole, SKRect.Create(-width / 2, -height / 2, width, height), ChipArt.Soft, shade));
    }

    /// <summary>Paints inside a shape only.</summary>
    public static void Inside(this ChipArt a, ReadOnlySpan<DialPoint> shape, Action paint)
    {
        using var path = DialArt.Path(shape);
        a.Inside(path, paint);
    }

    public static void Inside(this ChipArt a, SKPath shape, Action paint)
    {
        a.Canvas.Save();
        a.Canvas.ClipPathPx(shape);
        paint();
        a.Canvas.Restore();
    }

    /// <summary>A Pokémon at a whole step of its pixels; <paramref name="turned"/> looks the other way.</summary>
    /// <param name="at">Its feet's middle, or its own when it does not stand.</param>
    public static void Body(this ChipArt a, DialBody body, SKPoint at, float step, bool turned = false, bool standing = true)
    {
        if (!turned) { a.Picture(body.Image, body.Drawn, at.X, at.Y, step, standing); return; }
        a.Canvas.Save();
        a.Canvas.Scale(-1, 1);
        a.Picture(body.Image, body.Drawn, -at.X, at.Y, step, standing);
        a.Canvas.Restore();
    }

    /// <summary>A small filled bar.</summary>
    public static void Gauge(this ChipArt a, float left, float right, float y, float full, SKColor ink, float height = 4)
    {
        a.Rect(left, y, right, y + height, DialTone.Current.Dark);
        if (full > 0) a.Rect(left, y, left + MathF.Max(1, (right - left) * MathF.Min(1, full)), y + height, ink);
    }

    /// <summary>The largest of the page's sizes a text fits a width in: whole pixels of the face, never under <paramref name="least"/>.</summary>
    public static float SizeFor(string text, float room, float most, float least = 12)
    {
        for (var size = most; size > least; size -= 4)
            if (ChipArt.Measure(text, size) <= room) return size;
        return least;
    }

    /// <summary>
    /// A name on its plate, which leans as the box's own does. Returns the plate's shape; its first
    /// two points are its ends at the top.
    /// </summary>
    /// <param name="x">Its left end at the top, or its right one when it is aligned right.</param>
    /// <param name="room">What the words may take.</param>
    public static DialPoint[] Banner(this ChipArt a, string text, float x, float top, float bottom, DialPlate look, float size = 24, SKTextAlign align = SKTextAlign.Left,
        float room = 200, bool star = false)
    {
        var t = DialTone.Current;
        var slant = (bottom - top) * BannerLean;
        // Never so large that the letters or their shade touch the plate's own line.
        size = SizeFor(text, room, MathF.Min(size, MathF.Floor((bottom - top) * 0.45f) * 2));
        text = ChipArt.Fit(text, room, size);
        var words = ChipArt.Measure(text, size);
        var width = words + 24 + (star ? 14 : 0);
        var left = align == SKTextAlign.Right ? x - width - slant : align == SKTextAlign.Center ? x - (width + slant) / 2 : x;
        var shape = DialArt.Lean(left, left + width, top, bottom, slant, 4);
        a.Plate(shape, look, shadow: true);
        // Letters stand low in their size: the larger they are, the higher they go to be in the middle.
        var y = (top + bottom) / 2 - MathF.Floor(size / 14);
        var at = left + 12 + slant / 2;
        a.Say(text, at, y, t.Ink, size: size);
        if (star) a.Glyph(DialArt.Star, at + words + 6, y - 4, Pksm.ShinyGold);
        return shape;
    }

    /// <summary>
    /// The pages as one joined strip of plates, the open one iced and a little taller, with L and R
    /// at its ends. Tells where each plate is.
    /// </summary>
    public static void Strip(this ChipArt a, IReadOnlyList<string> tabs, int selected, float centre, Action<int, DialPoint[]>? placed = null, float top = 3, float bottom = 24, float pad = 16, bool keys = true)
    {
        var t = DialTone.Current;
        var widths = new float[tabs.Count];
        for (var i = 0; i < tabs.Count; i++) widths[i] = ChipArt.Round(ChipArt.Measure(tabs[i])) + pad;
        var x = ChipArt.Round(centre - widths.Sum() / 2 - 3);
        var first = x;
        var places = new float[tabs.Count];
        for (var i = 0; i < tabs.Count; i++) (places[i], x) = (x, x + widths[i]);
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < tabs.Count; i++)
            {
                var on = i == selected;
                if (on != (pass == 1)) continue;
                var (y0, y1) = on ? (top - 2, bottom + 2) : (top, bottom);
                var shape = DialArt.Lean(places[i], places[i] + widths[i], y0, y1, (y1 - y0) * BannerLean, 2.5f);
                a.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
                a.Say(tabs[i], places[i] + widths[i] / 2 + 3, (top + bottom) / 2, on ? t.Ink : t.ColdInk, SKTextAlign.Center);
                placed?.Invoke(i, shape);
            }
        if (!keys) return;
        a.Key("L", first - 13, (top + bottom) / 2, t.Key);
        a.Key("R", x + 20, (top + bottom) / 2, t.Key);
    }

    // ── Motion ──

    /// <summary>Slow, quick, slow.</summary>
    public static float Ease(float t) => GiftInk.Ease(t);

    /// <summary>Quick at first, then settling.</summary>
    public static float Settle(float t) { t = 1 - Math.Clamp(t, 0, 1); return 1 - t * t * t; }

    /// <summary>A little past its place, then back to it.</summary>
    public static float Spring(float t)
    {
        t = Math.Clamp(t, 0, 1) - 1;
        return 1 + 2.7f * t * t * t + 1.7f * t * t;
    }

    public static float Between(float from, float to, float t) => from + (to - from) * t;
}
