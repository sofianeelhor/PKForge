using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The save page's colours: the artist's blues in the default theme, each theme's own in the others.</summary>
internal sealed record DialTone(
    SKColor Page, SKColor Grid, SKColor Line, SKColor Panel, SKColor Dark, SKColor Edge, SKColor PlaceTop,
    SKColor GlossTop, SKColor GlossBottom, SKColor ColdTop, SKColor ColdBottom,
    SKColor Ink, SKColor Rim, SKColor ColdInk, SKColor Label, SKColor Value, SKColor Faint,
    SKColor Foot, SKColor FootLine, SKColor Key, SKColor Shade, SKColor Best, bool Light)
{
    private static DialTone? _made;
    private static int _version = -1;

    public static DialTone Current
    {
        get
        {
            if (_made is null || _version != ColorTheme.Version) (_made, _version) = (Of(ColorTheme.Current), ColorTheme.Version);
            return _made;
        }
    }

    internal static DialTone Of(ColorTheme t)
    {
        if (ReferenceEquals(t, ColorThemes.Default))
            return new(new(25, 36, 70), new(28, 62, 120), new(29, 70, 134), new(4, 31, 70), new(2, 17, 43), new(22, 188, 230), new(9, 52, 112),
                new(148, 167, 206), new(31, 79, 148), new(26, 74, 142), new(21, 56, 108),
                SKColors.White, SKColors.White, new(206, 232, 250), new(74, 122, 194), new(214, 226, 250), new(92, 126, 186),
                new(17, 26, 54), new(29, 72, 135), new(34, 178, 220), new(6, 20, 50), new(110, 226, 250), false);
        var edge = t.Light ? t.Rim : t.Cyan;
        var value = Readable(t.Value, t.PanelFill, t.Ink, 6f);
        return new(t.Deck, PksmPaint.Mix(t.Deck, t.Grid, t.Light ? 0.75f : 0.55f), PksmPaint.Mix(t.PanelFill, t.FrameEdge, 0.6f), t.PanelFill, t.LabelColumn, edge,
            PksmPaint.Mix(t.PanelFill, t.TabTop, 0.75f), t.BannerTop, t.BannerBottom, t.TabTop, t.TabBottom,
            t.Ink, t.Light ? t.Ink : t.Bright, Readable(t.TabIcon, t.TabBottom, t.Ink, 4f), Readable(t.Label, t.PanelFill, t.Ink, 3.4f), value,
            PksmPaint.Mix(value, t.PanelFill, 0.45f), t.Light ? t.LabelColumn : t.CardFill, PksmPaint.Mix(t.PanelFill, t.FrameEdge, 0.6f),
            ChipTone.Current.Keys, t.Light ? SKColors.White.WithAlpha(0x90) : PksmPaint.Mix(t.Shadow, SKColors.Black, 0.2f), Readable(edge, t.PanelFill, t.Ink, 3.4f), t.Light);
    }

    /// <summary>An ink brought toward the theme's strongest until it reads on what it stands on.</summary>
    private static SKColor Readable(SKColor ink, SKColor on, SKColor strong, float least)
    {
        for (var q = 0f; q < 1f; q += 0.15f)
        {
            var c = PksmPaint.Mix(ink, strong, q);
            if (ChipTone.Contrast(c, on) >= least) return c;
        }
        return strong;
    }
}

/// <summary>A point of a shape and the radius its corner is rounded by.</summary>
internal readonly record struct DialPoint(float X, float Y, float Radius = 0);

/// <summary>How a plate is painted: its fill from top to bottom, and its line.</summary>
internal readonly record struct DialPlate(SKColor? Top, SKColor? Bottom, SKColor? Line, float Width)
{
    private static DialTone T => DialTone.Current;
    /// <summary>What is chosen: iced, ringed in white.</summary>
    public static DialPlate Gloss => new(T.GlossTop, T.GlossBottom, T.Rim, 1.5f);
    /// <summary>What can be chosen.</summary>
    public static DialPlate Cold => new(T.ColdTop, T.ColdBottom, T.Edge, 1);
    /// <summary>What only stands there.</summary>
    public static DialPlate Rest => new(T.Panel, T.Panel, T.Line, 1);
    public static DialPlate Flat(SKColor color) => new(color, color, null, 0);
}

/// <summary>
/// Where things are on the save page: a disc at the left whose rim every other edge of the page
/// follows. Art units, the page being 640 × 360 on a 16:9 screen; a wider screen gives its width to
/// the gaps and to the panel, a taller one to the ground above and below.
/// </summary>
internal sealed class Dial(ChipPage page)
{
    public const float CY = 166, Radius = 300, Hub = 212, Rim = 118, Step = 11, First = -33;
    public const float BarTop = 9, BarBottom = 37, BoxTop = 46, BoxBottom = 325;
    private const float CX = Rim - Radius;

    public ChipPage Page { get; } = page;
    public float Width => Page.Width;
    public float Top => -Page.Spare;
    /// <summary>Where the key bar begins.</summary>
    public float Foot => 331 + Page.Spare;
    public float BoxLeft { get; } = 124 + MathF.Round(MathF.Max(0, page.Extra) * 0.2f);
    public float BoxRight => BoxLeft + 290;
    public float PanelX { get; init; } = 420 + MathF.Round(MathF.Max(0, page.Extra) * 0.42f);

    /// <summary>Between which places a window's cells stand, and the wallpaper under them.</summary>
    public float CellsLeft { get; init; } = SaveDial.EditLeft;
    public float CellsRight { get => _cellsRight ?? PanelX + 18; init => _cellsRight = value; }
    private readonly float? _cellsRight;
    public float WallTop { get; init; } = BoxTop;
    public float WallBottom { get; init; } = BoxBottom;
    /// <summary>What a finger can touch is lighter than what only stands there.</summary>
    public bool Touch { get; init; }

    /// <summary>A place of the panel's right side, given as on a 640 wide page.</summary>
    public float R(float x) => Width - 640 + x;

    /// <summary>How far the rim stands left of its middle at a height.</summary>
    public static float E(float y)
    {
        var (cy, radius) = _bend ?? (CY, Radius);
        return MathF.Sqrt(MathF.Max(0, radius * radius - (y - cy) * (y - cy))) - radius;
    }

    [ThreadStatic] private static (float Cy, float Radius)? _bend;

    /// <summary>A picture made for the pad, painted inside a page that bends another way.</summary>
    public static Bending Unbent() => Bend(CY, Radius);

    /// <summary>Until it is disposed, what is painted bends around another wheel than the save page's: a page made for touch has its own.</summary>
    public static Bending Bend(float cy, float radius)
    {
        var was = _bend;
        _bend = (cy, radius);
        return new(was);
    }

    public readonly struct Bending((float, float)? was) : IDisposable
    {
        public void Dispose() => _bend = was;
    }

    /// <summary>The panel's left edge at a height.</summary>
    public float X(float y, float more = 0) => PanelX + E(y) + more;

    public static SKPoint At(float radius, float degrees)
    {
        var a = degrees * MathF.PI / 180;
        return new(CX + radius * MathF.Cos(a), CY + radius * MathF.Sin(a));
    }

    /// <summary>A piece of ring between two heights; its corners rounded where asked (top left, top right, bottom right, bottom left).</summary>
    public static DialPoint[] Arc(float left, float right, float top, float bottom, float tl = 0, float tr = 0, float br = 0, float bl = 0)
    {
        const int n = 14;
        var points = new DialPoint[(n + 1) * 2];
        for (var i = 0; i <= n; i++)
        {
            var y = top + (bottom - top) * i / n;
            points[i] = new(right + E(y), y, i == 0 ? tr : i == n ? br : 0);
            y = bottom - (bottom - top) * i / n;
            points[n + 1 + i] = new(left + E(y), y, i == 0 ? bl : i == n ? tl : 0);
        }
        return points;
    }

    /// <summary>One place of the disc, pulled out when it is the chosen one.</summary>
    public static DialPoint[] Wedge(float index, float outward = 0, float radius = 2.5f, float step = Step)
    {
        const int n = 8;
        const float pad = 0.32f;
        float from = First + step * index + pad, to = First + step * (index + 1) - pad;
        var points = new DialPoint[(n + 1) * 2];
        for (var i = 0; i <= n; i++)
        {
            var round = i is 0 or n ? radius : 0;
            var p = At(Radius + outward, from + (to - from) * i / n);
            points[i] = new(p.X, p.Y, round);
            p = At(Hub + 2.5f, to + (from - to) * i / n);
            points[n + 1 + i] = new(p.X, p.Y, round);
        }
        return points;
    }

    /// <summary>Which place of the disc is under a point, of the six or as many as it is cut in; or -1.</summary>
    public static int PlaceAt(SKPoint at, int count = 6)
    {
        var (dx, dy) = (at.X - CX, at.Y - CY);
        var r = MathF.Sqrt(dx * dx + dy * dy);
        if (r < Hub || r > Radius + 5) return -1;
        var i = (int)MathF.Floor((MathF.Atan2(dy, dx) * 180 / MathF.PI - First) / (6 * Step / count));
        return i >= 0 && i < count ? i : -1;
    }

    public static int ColumnsOf(int capacity) => capacity is 20 or 25 ? 5 : 6;

    /// <summary>The middle of the Pokémon in a slot.</summary>
    public SKPoint Slot(int slot, int capacity)
    {
        var columns = ColumnsOf(capacity);
        var rows = Math.Max(1, (capacity + columns - 1) / columns);
        var (row, column) = (slot / columns, slot % columns);
        if (columns == 6) return new(BoxLeft + 8 + 46 * (column + 0.5f) + E(66 + 57 * row) * 0.92f, 66 + 57 * row);
        var y = rows == 4 ? 80 + 72 * row : 66 + 57 * row;
        return new((BoxLeft + BoxRight) / 2 + (column - 2) * 54 + E(y), y);
    }

    /// <summary>The slot nearest a touch, or -1 outside the box.</summary>
    public int SlotAt(SKPoint at, int capacity)
    {
        if (at.Y < BoxTop - 8 || at.Y > BoxBottom || at.X < BoxLeft + E(at.Y) || at.X > BoxRight + E(at.Y)) return -1;
        var (best, near) = (-1, float.MaxValue);
        for (var i = 0; i < capacity; i++)
        {
            var d = SKPoint.DistanceSquared(at, Slot(i, capacity));
            if (d < near) (best, near) = (i, d);
        }
        return best;
    }
}

/// <summary>The save page's shapes, on top of the page's drawing kit.</summary>
internal static class DialArt
{
    public static SKPath Path(ReadOnlySpan<DialPoint> points)
    {
        var path = new SKPath();
        for (var i = 0; i < points.Length; i++)
        {
            var at = points[i];
            var here = new SKPoint(at.X, at.Y);
            if (at.Radius <= 0)
            {
                if (i == 0) path.MoveTo(here); else path.LineTo(here);
                continue;
            }
            var (a, b) = (points[(i + points.Length - 1) % points.Length], points[(i + 1) % points.Length]);
            var from = Toward(here, new(a.X, a.Y), at.Radius);
            var to = Toward(here, new(b.X, b.Y), at.Radius);
            if (i == 0) path.MoveTo(from); else path.LineTo(from);
            path.QuadTo(here, to);
        }
        path.Close();
        return path;

        static SKPoint Toward(SKPoint a, SKPoint b, float distance)
        {
            var length = SKPoint.Distance(a, b);
            var t = length <= 0 ? 0 : MathF.Min(0.5f, distance / length);
            return new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }
    }

    /// <summary>A plate: its hard shadow two units under it, its fill, its line.</summary>
    public static void Plate(this ChipArt a, ReadOnlySpan<DialPoint> points, DialPlate look, bool shadow = false, float alpha = 1)
    {
        using var path = Path(points);
        a.Plate(path, look, shadow, alpha);
    }

    public static void Plate(this ChipArt a, SKPath path, DialPlate look, bool shadow = false, float alpha = 1)
    {
        if (shadow)
        {
            using var under = new SKPath(path);
            under.Transform(SKMatrix.CreateTranslation(0, 2));
            using var dark = new SKPaint { Color = new SKColor(2, 8, 24, 120), IsAntialias = true };
            a.Canvas.DrawPathPx(under, dark);
        }
        if (look.Top is { } top)
        {
            var bounds = path.Bounds;
            var bottom = look.Bottom ?? top;
            using var paint = new SKPaint { IsAntialias = true, Color = top.WithAlpha((byte)(top.Alpha * alpha)) };
            if (bottom != top)
                paint.Shader = PixelArt.LinearGradient(new(0, bounds.Top), new(0, bounds.Bottom),
                    [top.WithAlpha((byte)(top.Alpha * alpha)), bottom.WithAlpha((byte)(bottom.Alpha * alpha))], null, SKShaderTileMode.Clamp);
            a.Canvas.DrawPathPx(path, paint);
            paint.Shader?.Dispose();
        }
        if (look.Line is { } line) a.Outline(path, line, look.Width);
    }

    public static void Outline(this ChipArt a, SKPath path, SKColor color, float width)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeJoin = SKStrokeJoin.Round };
        a.Canvas.DrawPathPx(path, paint);
    }

    /// <summary>A slanted plate: its left and right at the top, and how far its foot stands aside.</summary>
    public static DialPoint[] Lean(float left, float right, float top, float bottom, float slant, float radius = 3) =>
        [new(left, top, radius), new(right, top, radius), new(right + slant, bottom, radius), new(left + slant, bottom, radius)];

    /// <summary>A plate whose left end follows the panel's edge.</summary>
    public static DialPoint[] Bent(Dial at, float inset, float right, float top, float bottom, float radius = 3)
    {
        var mid = (top + bottom) / 2;
        return
        [
            new(at.X(bottom, inset), bottom, radius), new(at.X(mid, inset), mid), new(at.X(top, inset), top, radius),
            new(right, top, radius), new(right, bottom, radius),
        ];
    }

    /// <summary>Words with their hard shade.</summary>
    public static void Say(this ChipArt a, string text, float x, float y, SKColor ink, SKTextAlign align = SKTextAlign.Left, float size = 12, SKColor? shade = null) =>
        a.Text(text, x, y, ink, size, align, shade ?? DialTone.Current.Shade);

    /// <summary>
    /// Paints along a place of the disc: the origin is at a distance from the disc's middle, x goes
    /// outward and y across, so words and icons lie the way their place does.
    /// </summary>
    public static void Along(this ChipArt a, float radius, float degrees, Action paint)
    {
        var at = Dial.At(radius, degrees);
        a.Canvas.Save();
        a.Canvas.Translate(at.X, at.Y);
        a.Canvas.RotateDegrees(degrees);
        paint();
        a.Canvas.Restore();
    }

    private static readonly Dictionary<SKImage, SKPath> Traced = [];

    /// <summary>
    /// A drawing of 16 × 16 pixels as an outline of its squares, its middle on the origin: turned with
    /// <see cref="Along"/> its edges stay straight, where a turned picture would break into steps.
    /// </summary>
    public static void Trace(this ChipArt a, SKImage image, float x, float y, float side, SKColor ink)
    {
        if (!Traced.TryGetValue(image, out var path))
        {
            using var bitmap = SKBitmap.FromImage(image);
            using var region = new SKRegion();
            var cell = bitmap.Width / 16f;
            for (var r = 0; r < 16; r++)
                for (var c = 0; c < 16; c++)
                    if (bitmap.GetPixel((int)((c + 0.5f) * cell), Math.Min(bitmap.Height - 1, (int)((r + 0.5f) * cell))).Alpha > 128)
                        region.Op(new SKRectI(c - 8, r - 8, c - 7, r - 7), SKRegionOperation.Union);
            Traced[image] = path = region.GetBoundaryPath();
        }
        using var paint = new SKPaint { Color = ink, IsAntialias = true };
        a.Canvas.Save();
        a.Canvas.Translate(x, y);
        a.Canvas.Scale(side / 16);
        a.Canvas.DrawPath(path, paint);
        a.Canvas.Restore();
    }

    /// <summary>A line lit in its middle and gone at both ends.</summary>
    public static void Fade(this ChipArt a, float left, float right, float y)
    {
        var c = DialTone.Current.Light ? DialTone.Current.Line : new SKColor(44, 104, 190);
        if (!ReferenceEquals(ColorTheme.Current, ColorThemes.Default)) c = DialTone.Current.Line;
        using var shader = PixelArt.LinearGradient(new(left, 0), new(right, 0), [c.WithAlpha(0), c, c, c.WithAlpha(0)], [0, 0.3f, 0.7f, 1], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        a.Canvas.DrawRect(new SKRect(ChipArt.Round(left), ChipArt.Round(y), ChipArt.Round(right), ChipArt.Round(y) + 1), paint);
    }

    /// <summary>A small drawing, one art pixel to a sign.</summary>
    public static void Glyph(this ChipArt a, string[] rows, float x, float y, SKColor ink)
    {
        (x, y) = (ChipArt.Round(x), ChipArt.Round(y));
        for (var r = 0; r < rows.Length; r++)
            for (var i = 0; i < rows[r].Length; i++)
            {
                if (rows[r][i] != '#') continue;
                var from = i;
                while (i + 1 < rows[r].Length && rows[r][i + 1] == '#') i++;
                a.Rect(x + from, y + r, x + i + 1, y + r + 1, ink);
            }
    }

    public static readonly string[] Star = ["....#....", "...###...", "...###...", "#########", ".#######.", "..#####..", "..#####..", ".###.###.", ".#.....#."];
    public static readonly string[] Hollow = ["....#....", "...#.#...", "...#.#...", "####.####", ".#.....#.", "..#...#..", "..#.#.#..", ".##.#.##.", ".#.....#."];
    public static readonly string[] Up = ["..#..", ".###.", "#####"], Down = ["#####", ".###.", "..#.."];
    public static readonly string[] Tick = [".......#", "......##", "#....##.", "##..##..", ".####...", "..##...."];
    public static readonly string[] Mind = ["###", "###", "###", "###", ".#.", "...", "###", "###"];
    public static readonly string[] Cross = ["##...##.", ".##.##..", "..###...", "..###...", ".##.##..", "##...##."];

    public static void Stars(this ChipArt a, float x, float y, int lit)
    {
        for (var i = 0; i < 4; i++) a.Glyph(i < lit ? Star : Hollow, x + i * 11, y, i < lit ? Pksm.ShinyGold : DialTone.Current.Faint);
    }

    /// <summary>A type's tag, its name in it; returns where it ends.</summary>
    public static float TypeTag(this ChipArt a, int type, float x, float y, float height = 15)
    {
        var c = InfoKit.TypeColor(type).ToSkia();
        var name = ChipArt.TypeName(type);
        x = ChipArt.Round(x);
        var w = ChipArt.Round(ChipArt.Measure(name)) + 12;
        a.Rect(x, y, x + w, y + height, PksmPaint.Mix(c, SKColors.Black, 0.4f));
        a.Rect(x + 1, y + 1, x + w - 1, y + height - 1, c);
        a.Rect(x + 1, y + 1, x + w - 1, y + 2, PksmPaint.Mix(c, SKColors.White, 0.35f));
        a.Text(name, x + w / 2, y + MathF.Floor(height / 2), SKColors.White, align: SKTextAlign.Center, shade: PksmPaint.Mix(c, SKColors.Black, 0.55f));
        return x + w;
    }

    private static SKColor ToSkia(this Microsoft.Maui.Graphics.Color c) => SkiaSharp.Views.Maui.Extensions.ToSKColor(c);

    // Offset from the left edge, width, height, and which of its types.
    private static readonly (float X, float Width, float Height, int Type)[] HeadBeams =
        [(66, 8, .5f, 2), (80, 26, .85f, 2), (110, 7, .7f, 2), (120, 34, 1.1f, 2), (158, 9, .8f, 1), (170, 40, 1.25f, 1), (214, 8, .9f, 1), (226, 50, 1.3f, 1), (280, 30, 1, 1)];
    private static readonly (float X, float Width, float Height, int Type)[] MoveBeams =
        [(-20, 74, 2, 1), (58, 8, 1.7f, 1), (70, 26, 1.5f, 1), (100, 5, 1.2f, 1), (109, 12, 1.1f, 1), (126, 3, .9f, 1)];

    /// <summary>A type's colour at a strength: darkened, never greyed (paled in a light theme).</summary>
    internal static SKColor Strength(SKColor c, float q)
    {
        if (DialTone.Current.Light) return PksmPaint.Mix(c, SKColors.White, 0.62f - 0.5f * MathF.Min(1, q));
        var dark = c.Red > 220 && c.Green > 170 ? new SKColor(96, 44, 0) : SKColors.Black;
        return PksmPaint.Mix(c, dark, 0.72f - 0.66f * MathF.Min(1, q));
    }

    /// <summary>How far up a Pokémon's colours are when it says nothing.</summary>
    public const float AtRest = 0.36f;

    /// <summary>The Pokémon's colours behind it, bent like the disc; a cry throws them up.</summary>
    public static void HeadBeamsOf(this ChipArt a, Func<float, float> left, float top, float bottom, IReadOnlyList<SKColor> types, float volume, float rise = 1) =>
        Beams(a, left, top, bottom, HeadBeams, types, 0.72f, volume, MathF.Max(1, (a.Page.Width - left(0)) / 230), rise);

    public static void MoveBeamsOf(this ChipArt a, Func<float, float> left, float top, float bottom, SKColor type) =>
        Beams(a, left, top, bottom, MoveBeams, [type], 0.6f, 0, 1);

    /// <param name="beams">Each one's place from the left edge, its width, its height and which of the types it has.</param>
    /// <param name="most">How strong the colours are at the foot.</param>
    public static void Beams(this ChipArt a, Func<float, float> left, float top, float bottom, (float X, float Width, float Height, int Type)[] beams,
        IReadOnlyList<SKColor> types, float most, float volume, float spread, float rise = 1)
    {
        if (types.Count == 0) return;
        var ground = DialTone.Current.Page;
        var n = 0;
        foreach (var (bx, bw, bh, which) in beams)
        {
            var c = which == 1 ? types[0] : types[^1];
            var h = bh * rise * (1 + volume * (0.45f + 0.12f * (n++ % 3)));
            var (x, w) = (bx * spread - volume * 2, bw * spread + volume * 4);
            if (!PixelArt.On)
            {
                // From nothing to its full strength over two thirds of the height.
                float At(float t) => top + (bottom - top) * (t / 1.5f + 1 - h);
                using var paint = new SKPaint
                {
                    IsAntialias = true,
                    Shader = SKShader.CreateLinearGradient(new(0, At(0)), new(0, At(1)),
                        [Strength(c, 0.2f).WithAlpha(0), Strength(c, 0.2f + (most - 0.2f) * 0.385f), Strength(c, most)], [0, 0.385f, 1], SKShaderTileMode.Clamp),
                };
                using var beam = new SKPath();
                var from = MathF.Max(top, At(0));
                const int steps = 20;
                for (var i = 0; i <= steps; i++)
                {
                    var y = from + (bottom - from) * i / steps;
                    if (i == 0) beam.MoveTo(left(y) + x, y); else beam.LineTo(left(y) + x, y);
                }
                for (var i = steps; i >= 0; i--)
                {
                    var y = from + (bottom - from) * i / steps;
                    beam.LineTo(left(y) + x + w, y);
                }
                beam.Close();
                a.Canvas.DrawPath(beam, paint);
                paint.Shader.Dispose();
                continue;
            }
            SKColor[] levels = [ground, Strength(c, 0.22f), Strength(c, 0.22f + (most - 0.22f) * 0.5f), Strength(c, most)];
            for (var y = MathF.Floor(MathF.Max(top, a.Page.Spare > 0 ? top : 0) / 2) * 2; y < bottom; y += 2)
            {
                var t = ((y - top) / (bottom - top) - (1 - h)) * 3.2f;
                if (t <= 0) continue;
                var from = MathF.Floor((left(y) + x) / 2) * 2;
                var (start, color) = (from, ChipBeams.Weave((int)from / 2, (int)y / 2, t, levels));
                for (var cx = from + 2; cx <= from + w; cx += 2)
                {
                    var next = cx + 2 > from + w ? SKColors.Empty : ChipBeams.Weave((int)cx / 2, (int)y / 2, t, levels);
                    if (next == color) continue;
                    if (color != ground) a.Rect(start, y, cx, y + 2, color);
                    (start, color) = (cx, next);
                }
            }
        }
    }

    // ── The spinning arrow ─────────────────────────────────────────────────

    private static readonly float[] ArrowHalf = [6, 6, 6, 6, 5.4f, 4.8f, 4.2f, 3.7f, 3.2f, 2.7f, 2.2f, 1.7f, 1.2f, .8f, .4f];
    private static readonly float[] ArrowNotch = [4.4f, 2.8f, 1.2f];
    private static readonly Dictionary<(int Frame, bool Busy, int Theme), SKImage> Arrows = [];

    /// <summary>
    /// The cursor: an arrow of 17 × 19 pixels turning on its own axis, sixteen pictures a turn.
    /// Iced at rest; the page's bright colour while it marks or carries.
    /// </summary>
    public static SKImage Arrow(int frame, bool busy)
    {
        frame = ((frame % 16) + 16) % 16;
        var key = (frame, busy, ColorTheme.Version);
        if (Arrows.TryGetValue(key, out var known)) return known;
        if (Arrows.Count > 64) { foreach (var old in Arrows.Values) old.Dispose(); Arrows.Clear(); }
        var t = DialTone.Current;
        var (l1, l2, r1, r2) = ((SKColor)new(240, 248, 255), (SKColor)new(176, 208, 246), (SKColor)new(74, 130, 210), (SKColor)new(38, 84, 160));
        if (!ReferenceEquals(ColorTheme.Current, ColorThemes.Default))
        {
            var c = ColorTheme.Current.Light ? ColorTheme.Current.Blue : ColorTheme.Current.Cyan;
            (l1, l2, r1, r2) = (PksmPaint.Mix(c, SKColors.White, 0.9f), PksmPaint.Mix(c, SKColors.White, 0.6f), PksmPaint.Mix(c, SKColors.Black, 0.12f), PksmPaint.Mix(c, SKColors.Black, 0.42f));
        }
        if (busy) (l1, l2, r1, r2) = t.Edge is var e && ReferenceEquals(ColorTheme.Current, ColorThemes.Default)
            ? (new(226, 253, 255), new(120, 232, 250), new(24, 168, 212), new(14, 104, 160))
            : (PksmPaint.Mix(e, SKColors.White, 0.8f), PksmPaint.Mix(e, SKColors.White, 0.35f), e, PksmPaint.Mix(e, SKColors.Black, 0.4f));
        var cos = MathF.Cos(frame * MathF.PI / 8);
        var thin = MathF.Max(0.38f, MathF.Abs(cos));
        // Its back is in shade.
        if (cos < 0) (l1, l2, r1, r2) = (l2, r1, r2, PksmPaint.Mix(r2, SKColors.Black, 0.25f));
        using var bitmap = new SKBitmap(17, 19, SKColorType.Rgba8888, SKAlphaType.Premul);
        var px = new SKColor[17 * 19];
        for (var y = 0; y < ArrowHalf.Length; y++)
            for (var x = -7; x < 8; x++)
            {
                var h = ArrowHalf[y];
                var q = MathF.Abs(x) / thin;
                if (!(q <= h + 0.3f || (x == 0 && y > 2)) || (y < 3 && q < ArrowNotch[y])) continue;
                var lit = x < 0 || (x == 0 && frame is not (4 or 12));
                px[(y + 2) * 17 + 8 + x] = q < h - 1.4f ? lit ? l1 : r1 : lit ? l2 : r2;
            }
        // Seen from the side: a blade, lit down its left.
        if (thin < 0.39f && MathF.Abs(cos) < 0.3f)
            for (var y = 1; y < 15; y++)
                foreach (var (x, c) in new[] { (-1, l1), (0, l2), (1, r1) })
                    if (y < 11 || x == 0) px[(y + 2) * 17 + 8 + x] = c;
        var body = (SKColor[])px.Clone();
        for (var y = 0; y < 19; y++)
            for (var x = 0; x < 17; x++)
            {
                if (body[y * 17 + x].Alpha != 0) continue;
                bool Solid(int xx, int yy) => xx is >= 0 and < 17 && yy is >= 0 and < 19 && body[yy * 17 + xx].Alpha != 0;
                if (Solid(x + 1, y) || Solid(x - 1, y) || Solid(x, y + 1) || Solid(x, y - 1)) px[y * 17 + x] = new(12, 20, 52);
            }
        bitmap.Pixels = px;
        return Arrows[key] = SKImage.FromBitmap(bitmap);
    }
}

/// <summary>Pictures of games (banner, logo, icon), loaded once from the bundled art.</summary>
internal static class DialPictures
{
    private enum Kind { Hero, Logo, Icon }
    private static readonly Dictionary<(Kind Kind, string Game), SKImage?> Made = [];
    private static readonly Dictionary<(Kind, string), List<Action>> Loading = [];

    public static SKImage? Hero(string? game, Action ready) => Of(Kind.Hero, game, ready);
    public static SKImage? Logo(string? game, Action ready) => Of(Kind.Logo, game, ready);
    public static SKImage? Icon(string? game, Action ready) => Of(Kind.Icon, game, ready);

    private static SKImage? Of(Kind kind, string? game, Action ready)
    {
        if (string.IsNullOrEmpty(game)) return null;
        var key = (kind, game);
        if (Made.TryGetValue(key, out var known)) return known;
        // A page and its window may wait for the same one: each is told.
        if (Loading.TryGetValue(key, out var waiting))
        {
            if (!waiting.Contains(ready)) waiting.Add(ready);
            return null;
        }
        Loading[key] = [ready];
        _ = LoadAsync(key);
        return null;
    }

    private static async Task LoadAsync((Kind Kind, string Game) key)
    {
        SKImage? made = null;
        try
        {
            made = await Task.Run(async () =>
            {
                var path = await (key.Kind switch { Kind.Logo => GameArt.GetLogoAsync(key.Game), Kind.Icon => GameArt.GetIconAsync(key.Game), _ => GameArt.GetHeroAsync(key.Game) });
                if (path is null || SKBitmap.Decode(path) is not { } whole) return null;
                using (whole)
                {
                    if (key.Kind != Kind.Logo) return SKImage.FromBitmap(whole);
                    var drawn = StoragePaint.OpaqueBounds(whole, new SKRectI(0, 0, whole.Width, whole.Height), 8);
                    if (drawn.IsEmpty) return null;
                    // A copy of its own: a subset of the whole picture is that same picture, let go with it.
                    using var cut = new SKBitmap(drawn.Width, drawn.Height, whole.ColorType, whole.AlphaType);
                    using (var canvas = new SKCanvas(cut)) canvas.DrawBitmap(whole, drawn, new SKRect(0, 0, drawn.Width, drawn.Height));
                    return SKImage.FromBitmap(cut);
                }
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        Made[key] = made;
        if (!Loading.Remove(key, out var waiting) || made is null) return;
        foreach (var ready in waiting) ready();
    }
}
