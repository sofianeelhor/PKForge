using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// The pixel look of the Gen 4/5 menus: shapes land on a grid of whole art pixels
/// (<see cref="Grid"/> device pixels each), with stepped corners, outlines one art pixel thick,
/// slants and curves in stair steps, and the pixel face drawn without smoothing. The painters
/// call the <c>…Px</c> forms of Skia's shape calls; with the look off, under a rotated or skewed
/// matrix, or with a blur or filter on the paint, those are exactly Skia's own calls.
/// </summary>
public static class PixelArt
{
    private static int _grid = 3;

    /// <summary>True when the painters draw on the pixel grid.</summary>
    public static bool On { get; set; }

    /// <summary>Device pixels per art pixel: 3 on a 1080-pixel-tall screen.</summary>
    public static int Grid
    {
        get => _grid;
        set => _grid = Math.Max(1, value);
    }

    /// <summary>The grid for a screen whose short side is this many device pixels: 3 at 1080, never under 2.</summary>
    public static int GridFor(double shortSide) =>
        double.IsFinite(shortSide) && shortSide > 0 ? Math.Max(2, (int)Math.Round(3 * shortSide / 1080.0)) : 3;

    // ---------- Helpers for painters that stack shapes ----------

    /// <summary>
    /// An inset of <paramref name="local"/> canvas units, in the pixel look a whole number of art
    /// pixels (at least one): a frame drawn 1.5 units inside another stays one art pixel inside it
    /// instead of landing on the same grid line or two lines in.
    /// </summary>
    public static float Inset(SKCanvas c, float local)
    {
        if (!Active(c, null, out var m) || local <= 0) return local;
        var scale = (m.ScaleX + m.ScaleY) / 2f;
        return Math.Max(1, Cells(local * scale)) * _grid / scale;
    }

    /// <summary>The rectangle moved onto the art-pixel grid (unchanged with the look off).</summary>
    public static SKRect Snap(SKCanvas c, SKRect r)
    {
        if (!Active(c, null, out var m) || !m.TryInvert(out var back)) return r;
        var g = GridRect(m.MapRect(r));
        return back.MapRect(new SKRect(g.Left * _grid, g.Top * _grid, g.Right * _grid, g.Bottom * _grid));
    }

    // ---------- Shapes ----------

    public static void DrawRoundRectPx(this SKCanvas c, SKRect rect, float rx, float ry, SKPaint paint)
    {
        if (!Active(c, paint, out var m) || paint.PathEffect is not null)
        {
            c.DrawRoundRect(rect, rx, ry, paint);
            return;
        }
        var radius = MathF.Min(rx * m.ScaleX, ry * m.ScaleY);
        RoundRect(c, m, rect, radius, radius, radius, radius, paint);
    }

    public static void DrawRectPx(this SKCanvas c, SKRect rect, SKPaint paint)
    {
        if (!Active(c, paint, out var m) || paint.PathEffect is not null)
        {
            c.DrawRect(rect, paint);
            return;
        }
        RoundRect(c, m, rect, 0, 0, 0, 0, paint);
    }

    public static void DrawRoundRectPx(this SKCanvas c, SKRoundRect rr, SKPaint paint)
    {
        if (!Active(c, paint, out var m) || paint.PathEffect is not null)
        {
            c.DrawRoundRect(rr, paint);
            return;
        }
        float Corner(SKRoundRectCorner k)
        {
            var radius = rr.GetRadii(k);
            return MathF.Min(radius.X * m.ScaleX, radius.Y * m.ScaleY);
        }
        RoundRect(c, m, rr.Rect, Corner(SKRoundRectCorner.UpperLeft), Corner(SKRoundRectCorner.UpperRight),
            Corner(SKRoundRectCorner.LowerRight), Corner(SKRoundRectCorner.LowerLeft), paint);
    }

    public static void ClipRoundRectPx(this SKCanvas c, SKRoundRect rr, SKClipOperation operation = SKClipOperation.Intersect, bool antialias = false)
    {
        if (!Active(c, null, out var m))
        {
            c.ClipRoundRect(rr, operation, antialias);
            return;
        }
        float Corner(SKRoundRectCorner k)
        {
            var radius = rr.GetRadii(k);
            return MathF.Min(radius.X * m.ScaleX, radius.Y * m.ScaleY);
        }
        using var region = RoundRegion(GridRect(m.MapRect(rr.Rect)), Cells(Corner(SKRoundRectCorner.UpperLeft)),
            Cells(Corner(SKRoundRectCorner.UpperRight)), Cells(Corner(SKRoundRectCorner.LowerRight)), Cells(Corner(SKRoundRectCorner.LowerLeft)));
        c.ClipRegion(region, operation);
    }

    /// <summary>Clips to a shape: its edge steps on the grid as a shape drawn there does.</summary>
    public static void ClipPathPx(this SKCanvas c, SKPath path)
    {
        if (!Active(c, null, out var m))
        {
            c.ClipPath(path, SKClipOperation.Intersect, true);
            return;
        }
        using var region = FillRegion(path, m);
        c.ClipRegion(region);
    }

    public static void DrawOvalPx(this SKCanvas c, SKRect rect, SKPaint paint)
    {
        if (!Active(c, paint, out var m) || paint.PathEffect is not null)
        {
            c.DrawOval(rect, paint);
            return;
        }
        var device = m.MapRect(rect);
        SKRegion region;
        if (paint.Style == SKPaintStyle.Fill) region = OvalRegion(GridRect(device));
        else
        {
            var width = paint.StrokeWidth * (m.ScaleX + m.ScaleY) / 2f;
            var thick = Math.Max(1, Cells(width));
            var outer = GridRect(SKRect.Inflate(device, width / 2f, width / 2f));
            region = OvalRegion(outer);
            var inner = new SKRectI(outer.Left + thick, outer.Top + thick, outer.Right - thick, outer.Bottom - thick);
            if (paint.Style == SKPaintStyle.Stroke && inner.Width > 0 && inner.Height > 0)
            {
                using var hole = OvalRegion(inner);
                region.Op(hole, SKRegionOperation.Difference);
            }
        }
        using (region) Fill(c, region, paint);
    }

    public static void DrawOvalPx(this SKCanvas c, float cx, float cy, float rx, float ry, SKPaint paint) =>
        c.DrawOvalPx(new SKRect(cx - rx, cy - ry, cx + rx, cy + ry), paint);

    public static void DrawCirclePx(this SKCanvas c, float cx, float cy, float radius, SKPaint paint) =>
        c.DrawOvalPx(new SKRect(cx - radius, cy - radius, cx + radius, cy + radius), paint);

    public static void DrawCirclePx(this SKCanvas c, SKPoint center, float radius, SKPaint paint) =>
        c.DrawCirclePx(center.X, center.Y, radius, paint);

    public static void DrawLinePx(this SKCanvas c, float x0, float y0, float x1, float y1, SKPaint paint)
    {
        if (!Active(c, paint, out var m))
        {
            c.DrawLine(x0, y0, x1, y1, paint);
            return;
        }
        // A butt-capped line ends at its end point: the cell past it is not covered.
        var length = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        var pull = length > 0 ? 0.01f / length : 0f;
        var end = new SKPoint(x1 - (x1 - x0) * pull, y1 - (y1 - y0) * pull);
        if (paint.PathEffect is null && Thick(paint, m) == 1)
        {
            // Straight across or down, its cells are one rectangle: a page's grid has a hundred of these.
            var (from, to) = (CellAt(new SKPoint(x0, y0), m), CellAt(end, m));
            if (from.X == to.X || from.Y == to.Y)
            {
                using var cells = new SKRegion(Device(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), Math.Max(from.X, to.X) + 1, Math.Max(from.Y, to.Y) + 1));
                Fill(c, cells, paint);
                return;
            }
        }
        using var path = new SKPath();
        path.MoveTo(x0, y0);
        path.LineTo(end);
        using var region = StrokeRegion(path, paint, m);
        if (region is null) c.DrawLine(x0, y0, x1, y1, paint);
        else Fill(c, region, paint);
    }

    public static void DrawLinePx(this SKCanvas c, SKPoint p0, SKPoint p1, SKPaint paint) =>
        c.DrawLinePx(p0.X, p0.Y, p1.X, p1.Y, paint);

    public static void DrawPathPx(this SKCanvas c, SKPath path, SKPaint paint)
    {
        if (!Active(c, paint, out var m))
        {
            c.DrawPath(path, paint);
            return;
        }
        SKRegion? region = paint.Style switch
        {
            SKPaintStyle.Fill => paint.PathEffect is null ? FillRegion(path, m) : null,
            SKPaintStyle.Stroke => StrokeRegion(path, paint, m),
            _ => StrokeRegion(path, paint, m),
        };
        if (region is null)
        {
            c.DrawPath(path, paint);
            return;
        }
        if (paint.Style == SKPaintStyle.StrokeAndFill)
        {
            using var inside = FillRegion(path, m);
            region.Op(inside, SKRegionOperation.Union);
        }
        using (region) Fill(c, region, paint);
    }

    /// <summary>
    /// The outline of a rectangle with stepped corners, traced clockwise from the top-left: each
    /// corner row is a step across then a step down, <paramref name="cell"/> units per art pixel,
    /// radii in art pixels. For drawing surfaces outside Skia (the MAUI borders and buttons).
    /// </summary>
    public static List<SKPoint> StepOutline(float x, float y, float w, float h, int tl, int tr, int br, int bl, float cell)
    {
        var points = new List<SKPoint>();
        if (w <= 0 || h <= 0 || cell <= 0) return points;
        var most = (int)(MathF.Min(w, h) / 2f / cell);
        tl = Math.Clamp(tl, 0, most);
        tr = Math.Clamp(tr, 0, most);
        br = Math.Clamp(br, 0, most);
        bl = Math.Clamp(bl, 0, most);
        float right = x + w, bottom = y + h;
        var cx = x + Step(tl, 0) * cell;
        var cy = y;
        points.Add(new SKPoint(cx, cy));
        void Across(float to) { cx = to; points.Add(new SKPoint(cx, cy)); }
        void Down(float to) { cy = to; points.Add(new SKPoint(cx, cy)); }
        for (var k = 0; k < tr; k++)
        {
            Across(right - Step(tr, k) * cell);
            Down(y + (k + 1) * cell);
        }
        Across(right);
        for (var k = br - 1; k >= 0; k--)
        {
            Down(bottom - (k + 1) * cell);
            Across(right - Step(br, k) * cell);
        }
        Down(bottom);
        for (var k = 0; k < bl; k++)
        {
            Across(x + Step(bl, k) * cell);
            Down(bottom - (k + 1) * cell);
        }
        Across(x);
        for (var k = tl - 1; k >= 0; k--)
        {
            Down(y + (k + 1) * cell);
            Across(x + Step(tl, k) * cell);
        }
        Down(y);
        return points;
    }

    // ---------- Gradients ----------

    /// <summary>
    /// <see cref="SKShader.CreateLinearGradient(SKPoint, SKPoint, SKColor[], float[], SKShaderTileMode)"/>;
    /// in the pixel look, flat bands in its colours instead of a smooth ramp.
    /// </summary>
    public static SKShader LinearGradient(SKPoint start, SKPoint end, SKColor[] colors, float[]? positions, SKShaderTileMode mode, int? steps = null)
    {
        if (!On) return SKShader.CreateLinearGradient(start, end, colors, positions, mode);
        var (bands, stops) = Bands(colors, positions, steps);
        return SKShader.CreateLinearGradient(start, end, bands, stops, mode);
    }

    public static SKShader LinearGradient(SKPoint start, SKPoint end, SKColor[] colors, SKShaderTileMode mode, int? steps = null) =>
        LinearGradient(start, end, colors, null, mode, steps);

    /// <summary>
    /// A ramp cut into flat bands: two for a faint one (a light half and a dark half, like the
    /// DS buttons), up to eight for a long one, each the ramp's colour at its middle; a backdrop
    /// that spans a whole screen asks for its own count of <paramref name="steps"/>.
    /// </summary>
    private static (SKColor[] Colors, float[] Positions) Bands(SKColor[] colors, float[]? positions, int? steps = null)
    {
        var n = colors.Length;
        if (n < 2) return (colors, positions ?? [0f]);
        var stops = positions is { Length: > 1 } && positions.Length == n ? positions : Enumerable.Range(0, n).Select(i => i / (float)(n - 1)).ToArray();
        var span = 0;
        for (var i = 0; i + 1 < n; i++) span += Distance(colors[i], colors[i + 1]);
        var count = steps is > 0 ? steps.Value : Math.Clamp((int)MathF.Round(span / 24f), 2, 8);
        var bands = new SKColor[count * 2];
        var edges = new float[count * 2];
        for (var j = 0; j < count; j++)
        {
            bands[2 * j] = bands[2 * j + 1] = At((j + 0.5f) / count);
            edges[2 * j] = j / (float)count;
            edges[2 * j + 1] = (j + 1) / (float)count;
        }
        return (bands, edges);

        SKColor At(float t)
        {
            if (t <= stops[0]) return colors[0];
            for (var i = 0; i + 1 < n; i++)
            {
                if (t > stops[i + 1]) continue;
                var width = stops[i + 1] - stops[i];
                var f = width > 0 ? (t - stops[i]) / width : 1f;
                var a = colors[i];
                var b = colors[i + 1];
                return new SKColor(
                    (byte)(a.Red + (b.Red - a.Red) * f), (byte)(a.Green + (b.Green - a.Green) * f),
                    (byte)(a.Blue + (b.Blue - a.Blue) * f), (byte)(a.Alpha + (b.Alpha - a.Alpha) * f));
            }
            return colors[n - 1];
        }
    }

    private static int Distance(SKColor a, SKColor b) =>
        Math.Max(Math.Max(Math.Abs(a.Red - b.Red), Math.Abs(a.Green - b.Green)), Math.Max(Math.Abs(a.Blue - b.Blue), Math.Abs(a.Alpha - b.Alpha)));

    // ---------- Text ----------

    private static readonly Dictionary<IntPtr, bool> PixelFaces = [];
    private static readonly Dictionary<(IntPtr Face, float Size, bool Bold), SKFont> CrispFonts = [];

    /// <summary>
    /// The pixel face drawn without smoothing, its baseline on a whole device pixel, so each of
    /// its pixels lands crisp. False when the look is off or the face is not a pixel face.
    /// </summary>
    internal static bool TryDrawCrispText(SKCanvas c, string text, float x, float y, SKTextAlign align, SKFont font, SKPaint paint)
    {
        if (!Active(c, paint, out var m) || !IsPixelFace(font.Typeface)) return false;
        SKFont crisp;
        lock (PixelFaces)
        {
            var key = (font.Typeface.Handle, font.Size, font.Embolden);
            if (!CrispFonts.TryGetValue(key, out crisp!))
            {
                crisp = new SKFont(font.Typeface, font.Size)
                {
                    Edging = SKFontEdging.Alias,
                    Subpixel = false,
                    Hinting = SKFontHinting.Full,
                    Embolden = font.Embolden,
                };
                CrispFonts[key] = crisp;
            }
        }
        var device = m.MapPoint(x, y);
        if (m.TryInvert(out var back))
        {
            var snapped = back.MapPoint(MathF.Round(device.X), MathF.Round(device.Y));
            x = snapped.X;
            y = snapped.Y;
        }
        c.DrawText(text, x, y, align, crisp, paint);
        return true;
    }

    private static bool IsPixelFace(SKTypeface? face)
    {
        if (face is null) return false;
        lock (PixelFaces)
        {
            if (!PixelFaces.TryGetValue(face.Handle, out var pixel))
            {
                pixel = face.FamilyName?.Contains("NDS", StringComparison.OrdinalIgnoreCase) == true;
                PixelFaces[face.Handle] = pixel;
            }
            return pixel;
        }
    }

    // ---------- Grid machinery ----------

    private static bool Active(SKCanvas c, SKPaint? paint, out SKMatrix m)
    {
        m = default;
        if (!On || _grid < 2) return false;
        if (paint is not null && (paint.MaskFilter is not null || paint.ImageFilter is not null)) return false;
        m = c.TotalMatrix;
        return m.SkewX == 0 && m.SkewY == 0 && m.Persp0 == 0 && m.Persp1 == 0 && m.ScaleX > 0 && m.ScaleY > 0;
    }

    /// <summary>Device pixels to whole art pixels, halves away from zero.</summary>
    private static int Cells(float device) => (int)MathF.Round(device / _grid, MidpointRounding.AwayFromZero);

    /// <summary>A device rectangle on the grid; anything with area keeps at least one art pixel each way.</summary>
    private static SKRectI GridRect(SKRect device)
    {
        var l = Cells(device.Left);
        var t = Cells(device.Top);
        var r = Cells(device.Right);
        var b = Cells(device.Bottom);
        if (r <= l && device.Width > 0) r = l + 1;
        if (b <= t && device.Height > 0) b = t + 1;
        return new SKRectI(l, t, r, b);
    }

    private static SKRectI Device(int l, int t, int r, int b) => new(l * _grid, t * _grid, r * _grid, b * _grid);

    private static void Fill(SKCanvas c, SKRegion device, SKPaint paint)
    {
        if (device.IsEmpty) return;
        c.Save();
        c.ClipRegion(device);
        c.DrawPaint(paint);
        c.Restore();
    }

    private static void RoundRect(SKCanvas c, SKMatrix m, SKRect rect, float tl, float tr, float br, float bl, SKPaint paint)
    {
        var device = m.MapRect(rect);
        if (paint.Style == SKPaintStyle.Fill)
        {
            using var body = RoundRegion(GridRect(device), Cells(tl), Cells(tr), Cells(br), Cells(bl));
            Fill(c, body, paint);
            return;
        }
        var width = paint.StrokeWidth * (m.ScaleX + m.ScaleY) / 2f;
        var half = width / 2f;
        var thick = Math.Max(1, Cells(width));
        var outer = GridRect(SKRect.Inflate(device, half, half));
        int Outer(float radius) => radius > 0 ? Cells(radius + half) : 0;
        using var ring = RoundRegion(outer, Outer(tl), Outer(tr), Outer(br), Outer(bl));
        var inner = new SKRectI(outer.Left + thick, outer.Top + thick, outer.Right - thick, outer.Bottom - thick);
        if (paint.Style == SKPaintStyle.Stroke && inner.Width > 0 && inner.Height > 0)
        {
            using var hole = RoundRegion(inner, Math.Max(0, Outer(tl) - thick), Math.Max(0, Outer(tr) - thick),
                Math.Max(0, Outer(br) - thick), Math.Max(0, Outer(bl) - thick));
            ring.Op(hole, SKRegionOperation.Difference);
        }
        Fill(c, ring, paint);
    }

    /// <summary>
    /// A rectangle of art pixels with stepped corners of the given radii (in art pixels), as a
    /// device region. Each corner row is cut where a circle through the pixel centres would cut it.
    /// </summary>
    private static SKRegion RoundRegion(SKRectI g, int tl, int tr, int br, int bl)
    {
        var region = new SKRegion();
        int w = g.Width, h = g.Height;
        if (w <= 0 || h <= 0) return region;
        var most = Math.Min(w, h) / 2;
        tl = Math.Clamp(tl, 0, most);
        tr = Math.Clamp(tr, 0, most);
        br = Math.Clamp(br, 0, most);
        bl = Math.Clamp(bl, 0, most);
        var top = Math.Max(tl, tr);
        var bottom = Math.Max(bl, br);
        if (h - top - bottom > 0) region.SetRect(Device(g.Left, g.Top + top, g.Right, g.Bottom - bottom));
        for (var k = 0; k < top; k++)
            Row(region, g.Left + Step(tl, k), g.Right - Step(tr, k), g.Top + k);
        for (var k = 0; k < bottom; k++)
            Row(region, g.Left + Step(bl, k), g.Right - Step(br, k), g.Bottom - 1 - k);
        return region;
    }

    /// <summary>How many art pixels row <paramref name="k"/> of a corner of radius <paramref name="radius"/> gives up.</summary>
    public static int Step(int radius, int k)
    {
        if (k >= radius) return 0;
        var reach = radius - 0.5;
        var dy = radius - k - 0.5;
        var dx = Math.Sqrt(Math.Max(0, reach * reach - dy * dy));
        return Math.Max(0, (int)Math.Ceiling(radius - 0.5 - dx - 1e-6));
    }

    private static void Row(SKRegion region, int left, int right, int y)
    {
        if (right > left) region.Op(Device(left, y, right, y + 1), SKRegionOperation.Union);
    }

    private static SKRegion OvalRegion(SKRectI g)
    {
        if (g.Width <= 2 || g.Height <= 2)
        {
            var square = new SKRegion();
            if (g.Width > 0 && g.Height > 0) square.SetRect(Device(g.Left, g.Top, g.Right, g.Bottom));
            return square;
        }
        using var path = new SKPath();
        path.AddOval(new SKRect(g.Left, g.Top, g.Right, g.Bottom));
        using var clip = new SKRegion(g);
        using var cells = new SKRegion();
        cells.SetPath(path, clip);
        return Upscale(cells);
    }

    /// <summary>A filled path on the grid: an art pixel is in when its centre is inside.</summary>
    private static SKRegion FillRegion(SKPath path, SKMatrix m)
    {
        using var grid = new SKPath(path);
        grid.Transform(m.PostConcat(SKMatrix.CreateScale(1f / _grid, 1f / _grid)));
        var b = grid.Bounds;
        if (!(b.Width >= 0) || !(b.Height >= 0) || !float.IsFinite(b.Left) || !float.IsFinite(b.Right)) return new SKRegion();
        var bounds = new SKRectI((int)MathF.Floor(b.Left) - 1, (int)MathF.Floor(b.Top) - 1, (int)MathF.Ceiling(b.Right) + 1, (int)MathF.Ceiling(b.Bottom) + 1);
        using var clip = new SKRegion(bounds);
        using var cells = new SKRegion();
        cells.SetPath(grid, clip);
        if (cells.IsEmpty && (b.Width > 0 || b.Height > 0))
        {
            // Smaller than an art pixel: the pixel it sits on, so it does not vanish.
            var x = (int)MathF.Floor(b.MidX);
            var y = (int)MathF.Floor(b.MidY);
            cells.SetRect(new SKRectI(x, y, x + 1, y + 1));
        }
        return Upscale(cells);
    }

    /// <summary>
    /// A stroked path on the grid: one art pixel thick as a stepped line through the cells the
    /// path crosses; thicker (or dashed) as the outline of the stroke, filled on the grid.
    /// </summary>
    private static SKRegion? StrokeRegion(SKPath path, SKPaint paint, SKMatrix m)
    {
        var scale = (m.ScaleX + m.ScaleY) / 2f;
        var thick = Thick(paint, m);
        if (thick == 1 && paint.PathEffect is null) return LineRegion(path, m);
        using var stroker = paint.Clone();
        stroker.Style = SKPaintStyle.Stroke;
        stroker.StrokeWidth = thick * _grid / scale;
        using var outline = new SKPath();
        if (!stroker.GetFillPath(path, outline)) return null;
        return FillRegion(outline, m);
    }

    /// <summary>A stroke's thickness in art pixels, at least one.</summary>
    private static int Thick(SKPaint paint, SKMatrix m) => Math.Max(1, Cells(paint.StrokeWidth * ((m.ScaleX + m.ScaleY) / 2f)));

    /// <summary>The art pixel a point falls in.</summary>
    private static (int X, int Y) CellAt(SKPoint p, SKMatrix m)
    {
        var d = m.MapPoint(p);
        return ((int)MathF.Floor(d.X / _grid), (int)MathF.Floor(d.Y / _grid));
    }

    private static SKRegion LineRegion(SKPath path, SKMatrix m)
    {
        var cells = new List<(int X, int Y)>();
        (int X, int Y) Cell(SKPoint p) => CellAt(p, m);
        void Segment(SKPoint a, SKPoint b) => Bresenham(Cell(a), Cell(b), cells);
        void Curve(Func<float, SKPoint> at, SKPoint from, SKPoint to)
        {
            var span = (m.MapPoint(to) - m.MapPoint(from)).Length / _grid;
            var steps = Math.Clamp((int)MathF.Ceiling(span * 2) + 4, 4, 256);
            var previous = from;
            for (var i = 1; i <= steps; i++)
            {
                var next = at(i / (float)steps);
                Segment(previous, next);
                previous = next;
            }
        }

        using var it = path.CreateRawIterator();
        var pts = new SKPoint[4];
        SKPoint start = default, last = default;
        SKPathVerb verb;
        while ((verb = it.Next(pts)) != SKPathVerb.Done)
        {
            switch (verb)
            {
                case SKPathVerb.Move:
                    start = last = pts[0];
                    cells.Add(Cell(pts[0]));
                    break;
                case SKPathVerb.Line:
                    Segment(pts[0], pts[1]);
                    last = pts[1];
                    break;
                case SKPathVerb.Quad:
                {
                    var (p0, p1, p2) = (pts[0], pts[1], pts[2]);
                    Curve(t => Lerp(Lerp(p0, p1, t), Lerp(p1, p2, t), t), p0, p2);
                    last = p2;
                    break;
                }
                case SKPathVerb.Conic:
                {
                    var (p0, p1, p2) = (pts[0], pts[1], pts[2]);
                    var w = it.ConicWeight();
                    Curve(t =>
                    {
                        var u = 1 - t;
                        var a = u * u;
                        var b = 2 * w * u * t;
                        var d = t * t;
                        var den = a + b + d;
                        return new SKPoint((a * p0.X + b * p1.X + d * p2.X) / den, (a * p0.Y + b * p1.Y + d * p2.Y) / den);
                    }, p0, p2);
                    last = p2;
                    break;
                }
                case SKPathVerb.Cubic:
                {
                    var (p0, p1, p2, p3) = (pts[0], pts[1], pts[2], pts[3]);
                    Curve(t =>
                    {
                        var a = Lerp(Lerp(p0, p1, t), Lerp(p1, p2, t), t);
                        var b = Lerp(Lerp(p1, p2, t), Lerp(p2, p3, t), t);
                        return Lerp(a, b, t);
                    }, p0, p3);
                    last = p3;
                    break;
                }
                case SKPathVerb.Close:
                    Segment(last, start);
                    last = start;
                    break;
            }
        }

        if (cells.Count == 0) return new SKRegion();
        using var runs = new SKPath();
        cells.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        var runStart = cells[0];
        var runEnd = cells[0].X;
        for (var i = 1; i <= cells.Count; i++)
        {
            if (i < cells.Count && cells[i].Y == runStart.Y && cells[i].X <= runEnd + 1)
            {
                runEnd = Math.Max(runEnd, cells[i].X);
                continue;
            }
            runs.AddRect(Device(runStart.X, runStart.Y, runEnd + 1, runStart.Y + 1));
            if (i < cells.Count)
            {
                runStart = cells[i];
                runEnd = cells[i].X;
            }
        }
        return new SKRegion(runs);
    }

    private static SKPoint Lerp(SKPoint a, SKPoint b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    private static void Bresenham((int X, int Y) a, (int X, int Y) b, List<(int X, int Y)> cells)
    {
        int x = a.X, y = a.Y;
        int dx = Math.Abs(b.X - a.X), dy = -Math.Abs(b.Y - a.Y);
        int sx = a.X < b.X ? 1 : -1, sy = a.Y < b.Y ? 1 : -1;
        var err = dx + dy;
        for (var guard = 0; guard < 100_000; guard++)
        {
            cells.Add((x, y));
            if (x == b.X && y == b.Y) break;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x += sx; }
            if (e2 <= dx) { err += dx; y += sy; }
        }
    }

    private static SKRegion Upscale(SKRegion cells)
    {
        // All its rectangles at once: joining them one by one costs more with every one already in.
        using var parts = new SKPath();
        using var it = cells.CreateRectIterator();
        while (it.Next(out var r)) parts.AddRect(Device(r.Left, r.Top, r.Right, r.Bottom));
        return new SKRegion(parts);
    }
}
