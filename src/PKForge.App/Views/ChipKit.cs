using System.Runtime.CompilerServices;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The Bank's colours, taken from the colour theme: a dark panel, plates one step above it, the
/// page and its grid, and one bright plate for whatever is chosen.
/// </summary>
internal sealed record ChipTone(
    SKColor Panel, SKColor Plate, SKColor Page, SKColor Mid, SKColor Lit, SKColor Soft, SKColor Grid, SKColor Ink,
    SKColor WindowLow, SKColor WindowHigh, SKColor Out, SKColor Keys, SKColor On, SKColor OnLight, SKColor OnDark, SKColor OnInk, bool Light)
{
    private static ChipTone? _made;
    private static int _version = -1;

    /// <summary>The tone of the theme in use.</summary>
    public static ChipTone Current
    {
        get
        {
            if (_made is null || _version != ColorTheme.Version) (_made, _version) = (Of(ColorTheme.Current), ColorTheme.Version);
            return _made;
        }
    }

    /// <summary>What stands behind the Pokémon before its type's beams.</summary>
    public SKColor Window => PksmPaint.Mix(WindowLow, WindowHigh, 0.45f);

    private static ChipTone Of(ColorTheme t)
    {
        if (ReferenceEquals(t, ColorThemes.Default))
            return new(new(8, 18, 44), new(18, 42, 86), new(24, 32, 64), new(44, 84, 152), new(94, 148, 206), new(146, 172, 214), new(44, 75, 137),
                new(240, 246, 255), new(20, 40, 84), new(30, 56, 110), new(8, 18, 44), new(108, 182, 255),
                new(232, 242, 255), SKColors.White, new(150, 182, 228), new(12, 26, 62), false);
        var ink = t.Light ? t.Ink : t.Bright;
        var panel = t.DexCard;
        var plate = t.Light ? t.Deep : PksmPaint.Mix(t.DexCard, t.TabTop, 0.7f);
        var lit = t.Light ? t.WellEdge : t.FrameEdge;
        var on = Contrast(t.Cyan, plate) >= 2.6f ? t.Cyan : ink;
        var onInk = Contrast(SKColors.White, on) >= 4f ? SKColors.White : PksmPaint.Mix(SKColors.Black, on, 0.06f);
        return new(panel, plate, t.Deck, PksmPaint.Mix(plate, lit, t.Light ? 0.15f : 0.5f), lit, Readable(t.InkSoft, plate, ink), t.Grid, ink,
            t.WallpaperMid, t.WallpaperLight, t.Light ? t.Ink : PksmPaint.Mix(t.Shadow, SKColors.Black, 0.3f), Contrast(t.Cyan, panel) >= 2.2f ? t.Cyan : ink,
            on, t.Light ? t.Ink : PksmPaint.Mix(on, SKColors.White, 0.85f), PksmPaint.Mix(on, SKColors.Black, 0.34f), onInk, t.Light);
    }

    /// <summary>A theme's soft ink, brought toward its bright one until it reads on the plates.</summary>
    private static SKColor Readable(SKColor soft, SKColor on, SKColor bright)
    {
        for (var q = 0f; q < 1f; q += 0.15f)
        {
            var c = PksmPaint.Mix(soft, bright, q);
            if (Contrast(c, on) >= 3.6f) return c;
        }
        return bright;
    }

    internal static float Contrast(SKColor a, SKColor b)
    {
        static float Lum(SKColor c)
        {
            static float F(byte v) { var s = v / 255f; return s <= 0.03928f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f); }
            return 0.2126f * F(c.Red) + 0.7152f * F(c.Green) + 0.0722f * F(c.Blue);
        }
        var (x, y) = (Lum(a), Lum(b));
        return (MathF.Max(x, y) + 0.05f) / (MathF.Min(x, y) + 0.05f);
    }
}

/// <summary>A place that answers a tap, in art units: a slab that leans like everything else (its edges given at its top).</summary>
internal readonly record struct ChipHit(string Kind, int Index, float Left, float Right, float Top, float Bottom)
{
    public bool Contains(float x, float y, float slack = 0) =>
        y >= Top - slack && y < Bottom + slack && x + (y - Top) / 3f >= Left - slack && x + (y - Top) / 3f < Right + slack;
}

/// <summary>
/// The page as the Bank draws it: an art grid 360 high (three screen pixels to one at 1080p), as
/// wide as the screen, where every edge leans one across for three down.
/// </summary>
internal sealed class ChipPage
{
    public const float Top = 64, Bottom = 282, BoxWidth = 254;

    /// <summary>Screen pixels per art unit.</summary>
    public float Unit { get; }
    public float Width { get; }
    /// <summary>Art units above and below the 360 the layout uses, on a taller screen.</summary>
    public float Spare { get; }
    /// <summary>Art units a wide screen adds to the 640 of a 16:9 one.</summary>
    public float Extra => Width - 640;
    private readonly float _x0;

    public ChipPage(SKImageInfo info)
    {
        Unit = MathF.Min(info.Height / 360f, info.Width / 640f);
        Width = info.Width / Unit;
        Spare = (info.Height / Unit - 360) / 2;
        _x0 = 26 + MathF.Round(Extra * 0.35f);
    }

    private ChipPage(float unit, float width, float height) => (Unit, Width, Spare) = (unit, width / unit, (height / unit - 360) / 2);

    /// <summary>The lower screen's page: 413 of these units across at least.</summary>
    public static ChipPage Lower(SKImageInfo info) => new(MathF.Min(info.Width / 413f, info.Height / 360f), info.Width, info.Height);

    private ChipPage(float unit, float width) => (Unit, Width) = (unit, width / unit);

    /// <summary>A page made for the fingers: 800 units across at least and 360 high at least, from the screen's top.</summary>
    public static ChipPage Touch(SKImageInfo info) => new(MathF.Min(info.Width / 800f, info.Height / 360f), info.Width);

    /// <summary>The box's left and right edges at a height.</summary>
    public float L(float y) => _x0 + (Bottom - y) / 3;
    public float R(float y) => L(y) + BoxWidth;
    public SKPoint Cell(int slot)
    {
        var y = Top + 1 + 42 * (slot / 6);
        return new(L(y + 20) + 7 + 40 * (slot % 6), y);
    }

    /// <summary>The slot under a point, or -1.</summary>
    public int SlotAt(SKPoint art)
    {
        if (art.Y < Top - 4 || art.Y >= Bottom) return -1;
        var row = Math.Clamp((int)((art.Y - Top - 1) / 42), 0, 4);
        var x = art.X - (L(art.Y) + 7);
        if (x < -7 || x >= BoxWidth) return -1;
        return row * 6 + Math.Clamp((int)(x / 40), 0, 5);
    }

    /// <summary>The Pokémon's file: its left edge; and the window it stands in.</summary>
    public float File(float y) => R(y) + 14;
    public float Window(float y) => R(y) + 22;

    public SKPoint ToArt(SKPoint device) => new(device.X / Unit, device.Y / Unit - Spare);

    /// <summary>Sets the canvas to art units.</summary>
    public void Enter(SKCanvas c)
    {
        c.Scale(Unit);
        c.Translate(0, Spare);
    }
}

/// <summary>Draws on the page's art grid. In the Pixel look every edge steps on it; in the Smooth look edges are clean slants.</summary>
internal sealed class ChipArt(SKCanvas canvas, ChipPage page)
{
    public SKCanvas Canvas { get; } = canvas;
    public ChipPage Page { get; } = page;
    public ChipTone T { get; } = ChipTone.Current;
    public List<ChipHit> Hits { get; } = [];

    private static readonly SKPaint Fill = new() { IsAntialias = false };
    private static readonly SKPaint Smooth = new() { IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 1, StrokeJoin = SKStrokeJoin.Miter };

    /// <summary>
    /// A filled polygon, its edges included, its points on the art grid. Each of its rows must be
    /// a single run, which every shape of the page is.
    /// </summary>
    public void Poly(SKColor color, params ReadOnlySpan<SKPoint> points)
    {
        if (!PixelArt.On)
        {
            using var path = new SKPath();
            path.MoveTo(points[0].X + 0.5f, points[0].Y + 0.5f);
            for (var i = 1; i < points.Length; i++) path.LineTo(points[i].X + 0.5f, points[i].Y + 0.5f);
            path.Close();
            Smooth.Color = color;
            Canvas.DrawPath(path, Smooth);
            return;
        }
        Span<SKPoint> p = stackalloc SKPoint[points.Length];
        float top = float.MaxValue, bottom = float.MinValue;
        for (var i = 0; i < p.Length; i++)
        {
            p[i] = new(Round(points[i].X), Round(points[i].Y));
            top = MathF.Min(top, p[i].Y);
            bottom = MathF.Max(bottom, p[i].Y);
        }
        Fill.Color = color;
        float runTop = top, runLeft = 0, runRight = -1;
        for (var y = top; y <= bottom; y++)
        {
            float left = float.MaxValue, right = float.MinValue;
            for (var i = 0; i < p.Length; i++)
            {
                var (a, b) = (p[i], p[(i + 1) % p.Length]);
                if (y < MathF.Min(a.Y, b.Y) || y > MathF.Max(a.Y, b.Y)) continue;
                if (a.Y == b.Y) { left = MathF.Min(left, MathF.Min(a.X, b.X)); right = MathF.Max(right, MathF.Max(a.X, b.X)); continue; }
                var x = Round(a.X + (b.X - a.X) * (y - a.Y) / (b.Y - a.Y));
                left = MathF.Min(left, x);
                right = MathF.Max(right, x);
            }
            if (y == top) (runLeft, runRight) = (left, right);
            else if (left != runLeft || right != runRight)
            {
                Canvas.DrawRect(new SKRect(runLeft, runTop, runRight + 1, y), Fill);
                (runTop, runLeft, runRight) = (y, left, right);
            }
        }
        if (runRight >= runLeft) Canvas.DrawRect(new SKRect(runLeft, runTop, runRight + 1, bottom + 1), Fill);
    }

    internal static float Round(float v) => MathF.Floor(v + 0.5f);

    public void Rect(float x0, float y0, float x1, float y1, SKColor color)
    {
        Fill.Color = color;
        Canvas.DrawRect(new SKRect(Round(x0), Round(y0), Round(x1), Round(y1)), Fill);
    }

    /// <summary>A leaning slab: its edges at the top row, down to (not including) <paramref name="y1"/>.</summary>
    public void Slab(float x0, float x1, float y0, float y1, SKColor color)
    {
        if (y1 <= y0 || x1 <= x0) return;
        var k = (y1 - 1 - y0) / 3;
        Poly(color, new(x0, y0), new(x1 - 1, y0), new(x1 - 1 - k, y1 - 1), new(x0 - k, y1 - 1));
    }

    /// <summary>A slab whose lower right corner is cut, as the page's plates are.</summary>
    public void Cut(float x0, float x1, float y0, float y1, float cut, SKColor color)
    {
        float K(float y) => (y0 - y) / 3;
        Poly(color, new(x0, y0), new(x1 - 1, y0), new(x1 - 1 + K(y1 - 1 - cut), y1 - 1 - cut), new(x1 - 1 - cut + K(y1 - 1), y1 - 1), new(x0 + K(y1 - 1), y1 - 1));
    }

    /// <summary>A plate that can be chosen: lit along its top; the chosen one bright, with a foot.</summary>
    public void Plate(float x0, float x1, float y0, float y1, bool on, bool near = false)
    {
        Slab(x0, x1, y0, y1, on ? T.On : T.Plate);
        Slab(x0, x1, y0, y0 + 1, on ? T.OnLight : near ? T.Lit : T.Mid);
        if (on) Slab(x0 - (y1 - 4 - y0) / 3, x1 - (y1 - 4 - y0) / 3, y1 - 4, y1, T.OnDark);
    }

    // ── Words ──

    /// <summary>Words centred on <paramref name="y"/>; 12 is the page's size, 24 and 36 its large ones.</summary>
    public void Text(string text, float x, float y, SKColor? color = null, float size = 12, SKTextAlign align = SKTextAlign.Left, SKColor? shade = null)
    {
        (x, y) = (Round(x), Round(y) + size / 2);
        // Placed by hand: a centred run must start on a whole art pixel to stay crisp.
        if (align != SKTextAlign.Left)
        {
            var w = SummaryInk.Width(text, size);
            x = Round(align == SKTextAlign.Center ? x - w / 2 : x - w);
        }
        if (shade is { } s) SummaryInk.Draw(Canvas, text, x + size / 12, y + size / 12, size, s);
        SummaryInk.Draw(Canvas, text, x, y, size, color ?? T.Ink);
    }

    public static float Measure(string text, float size = 12) => SummaryInk.Width(text, size);

    public static string Fit(string text, float width, float size = 12) => SummaryInk.Fit(text, size, width);

    // ── Pictures ──

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SKImage?> Icons = new(StringComparer.Ordinal);

    /// <summary>One of the artist's icons at whole art pixels, in one colour, its top left at (x, y).</summary>
    public void Icon(string name, float x, float y, SKColor color, float side = 16)
    {
        if (IconImage(name) is not { } image) return;
        using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn) };
        Canvas.DrawImage(image, SKRect.Create(Round(x), Round(y), side, side * image.Height / image.Width), Nearest, tint);
    }

    internal static SKImage? IconImage(string name)
    {
        if (Icons.TryGetValue(name, out var known)) return known;
        SKImage? image = null;
        try
        {
            using var bitmap = SKBitmap.Decode(PksmIcons.GetPng(name, PksmIcons.White));
            image = bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or FileNotFoundException or ArgumentException) { }
        return Icons.GetOrAdd(name, image);
    }

    internal static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest, SKMipmapMode.None);
    internal static readonly SKSamplingOptions Soft = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    /// <summary>A pad key: the artist's, 20 art pixels wide, centred on (x, y).</summary>
    public void Key(string glyph, float x, float y, SKColor? color = null) =>
        Kit.PaintKey(Canvas, glyph, SKRect.Create(Round(x) - 10, Round(y) - 10, 20, 20), color ?? T.Keys);

    /// <summary>The right stick's press: the blank disc with its letters.</summary>
    public void StickKey(float x, float y, SKColor disc, SKColor ink, string letters = "R3")
    {
        (x, y) = (Round(x), Round(y));
        Kit.PaintKey(Canvas, "+", SKRect.Create(x - 10, y - 10, 20, 20), disc);
        Rect(x - 6, y - 6, x + 6, y + 6, disc);
        Text(letters, x, y, ink, align: SKTextAlign.Center);
    }

    /// <summary>
    /// A picture <paramref name="step"/> screen pixels to one of its own (at 1080p), its feet or
    /// its middle at a point given in art units.
    /// </summary>
    public void Picture(SKImage image, SKRectI source, float cx, float y, float step, bool standing, SKPaint? shade = null)
    {
        var k = step / 3f;
        var (w, h) = (source.Width * k, source.Height * k);
        // On whole screen pixels, or its own pixels come out uneven.
        var u = Page.Unit;
        var left = MathF.Round((cx - w / 2) * u) / u;
        var top = MathF.Round((standing ? y - h : y - h / 2) * u) / u;
        var whole = MathF.Abs(step * u / 3f - MathF.Round(step * u / 3f)) < 0.01f;
        Canvas.DrawImage(image, SKRect.Create(source.Left, source.Top, source.Width, source.Height), SKRect.Create(left, top, w, h),
            whole ? Nearest : step * u / 3f < 1 ? Soft : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), shade);
    }

    private static readonly ConditionalWeakTable<SKBitmap, StrongBox<SKRectI>> Drawn = new();

    /// <summary>The part of a sprite that is drawn: its margins would put it off its feet.</summary>
    public static SKRectI Bounds(SKBitmap art) =>
        Drawn.GetValue(art, static a => new StrongBox<SKRectI>(StoragePaint.OpaqueBounds(a, new SKRectI(0, 0, a.Width, a.Height), 8))).Value is { IsEmpty: false } r
            ? r : new SKRectI(0, 0, art.Width, art.Height);

    // ── The page ──

    /// <summary>The page's grid, to every edge of the screen.</summary>
    public void Ground()
    {
        var (top, bottom) = (-MathF.Ceiling(Page.Spare / 10) * 10, 360 + Page.Spare);
        ScreenEdge.Grid(Page.Unit, 0, 10, T.Page, T.Grid);
        Rect(0, top, Page.Width + 1, bottom + 1, T.Page);
        for (var x = 0f; x < Page.Width; x += 10) Rect(x, top, x + 1, bottom + 1, T.Grid);
        for (var y = top; y < bottom; y += 10) Rect(0, y, Page.Width + 1, y + 1, T.Grid);
    }

    /// <summary>The bar at the foot of the page: battery, a word at the left, the keys at the right. A tap on a key presses it.</summary>
    public void Legend(IReadOnlyList<(string Key, string Text)> keys, string? left, double battery, bool low)
    {
        var y = 332 + Page.Spare;
        Rect(0, y, Page.Width + 1, y + 30, T.Panel);
        Rect(0, y, Page.Width + 1, y + 1, T.Mid);
        var x = Page.Width - 12;
        for (var i = keys.Count - 1; i >= 0; i--)
        {
            var w = Measure(keys[i].Text);
            var right = x;
            x -= w;
            Text(keys[i].Text, x, y + 15);
            x -= 14;
            var middle = x;
            if (keys[i].Key == "R3") StickKey(x, y + 14, T.Keys, T.Panel);
            else if (keys[i].Key is "◀▶" or "▲▼")
            {
                Key(keys[i].Key[1..], x, y + 14);
                middle -= 10;
                x -= 20;
                Key(keys[i].Key[..1], x, y + 14);
            }
            else Key(keys[i].Key, x, y + 14);
            Hits.Add(new ChipHit("key:" + keys[i].Key, 0, x - 12, right + 6, y, y + 28));
            // A key that goes two ways: its first half goes back.
            if (keys[i].Key is "LR" or "◀▶" or "▲▼") Hits.Add(new ChipHit("key:" + keys[i].Key, -1, x - 12, middle, y, y + 28));
            x -= 20;
        }
        // The battery: a case of one pixel, its charge inside.
        var (bx, by) = (12f, y + 9);
        Rect(bx + 1, by, bx + 16, by + 1, T.Soft);
        Rect(bx + 1, by + 8, bx + 16, by + 9, T.Soft);
        Rect(bx, by + 1, bx + 1, by + 8, T.Soft);
        Rect(bx + 16, by + 1, bx + 17, by + 8, T.Soft);
        Rect(bx + 18, by + 3, bx + 19, by + 6, T.Soft);
        Rect(bx + 2, by + 2, bx + 2 + MathF.Max(1, Round(13 * (float)battery)), by + 7, low ? new SKColor(0xF0, 0x68, 0x68) : new SKColor(0x5A, 0xD8, 0x8C));
        if (left is not null) Text(Fit(left, MathF.Max(40, x - 46)), 40, y + 15);
    }

    /// <summary>Four thin corners that lean: where the player is. Edges are given at mid-height.</summary>
    public void Corners(float left, float right, float top, float bottom, float arm = 10)
    {
        (left, right, top, bottom) = (Round(left), Round(right), Round(top), Round(bottom));
        var mid = (top + bottom) / 2;
        void Bar(float x0, float x1, float y0, float y1, SKColor color) =>
            Poly(color, new(x0 + (mid - y0) / 3, y0), new(x1 + (mid - y0) / 3, y0), new(x1 + (mid - y1) / 3, y1), new(x0 + (mid - y1) / 3, y1));
        for (var pass = 0; pass < 2; pass++)
        {
            var e = pass == 0 ? 1 : 0;
            var color = pass == 0 ? Edge : SKColors.White;
            foreach (var (sx, x) in ((int, float)[])[(1, left), (-1, right)])
                foreach (var (sy, y) in ((int, float)[])[(1, top), (-1, bottom)])
                {
                    var (x0, x1) = (MathF.Min(x, x + sx * arm), MathF.Max(x, x + sx * arm));
                    var (y0, y1) = (MathF.Min(y, y + sy), MathF.Max(y, y + sy));
                    Bar(x0 - e, x1 + e, y0 - e, y1 + e, color);
                    (x0, x1) = (MathF.Min(x, x + sx), MathF.Max(x, x + sx));
                    (y0, y1) = (MathF.Min(y, y + sy * arm), MathF.Max(y, y + sy * arm));
                    Bar(x0 - e, x1 + e, y0 - e, y1 + e, color);
                }
        }
    }

    /// <summary>The dark that keeps the white corners and outlines readable on any wallpaper.</summary>
    internal static readonly SKColor Edge = new(8, 14, 34);

    /// <summary>A type's plate as the page draws it: leaning, its name in white.</summary>
    public void TypePlate(int type, float x, float y, float width = 54)
    {
        var color = InfoKit.TypeColor(type).ToSKColor();
        Slab(x, x + width + 1, y, y + 16, T.Out);
        Slab(x + 2, x + width - 1, y + 1, y + 15, color);
        Slab(x + 2, x + width - 1, y + 1, y + 2, PksmPaint.Mix(color, SKColors.White, 0.45f));
        Text(TypeName(type), x + width / 2 - 3, y + 8, SKColors.White, align: SKTextAlign.Center, shade: PksmPaint.Mix(color, SKColors.Black, 0.55f));
    }

    public static string TypeName(int type) => PKForge.Domain.TypeFacts.Name(type).ToUpperInvariant();
}

/// <summary>A part of the page kept as a picture until what it shows changes.</summary>
internal sealed class ChipLayer
{
    private SKImage? _image;
    private object? _key;
    private (SKImageInfo Info, SKRectI Area, int Theme, bool Pixels) _made;

    public IReadOnlyList<ChipHit> Hits { get; private set; } = [];

    /// <summary>What it paints covers its whole area: it is laid down as a copy, nothing shows through.</summary>
    public bool Opaque { get; init; }

    /// <summary>Forces the next draw to paint again (a sprite arrived).</summary>
    public void Drop() => _key = null;

    // The page's grid, when this layer painted it: a phone's edge goes on with it.
    private (float Unit, float From, float Step, SKColor Page, SKColor Line)? _grid;

    /// <param name="area">The part of the canvas this layer covers, in screen pixels.</param>
    /// <param name="ink">How the finished picture is laid down: faded, while it comes in.</param>
    public void Draw(SKCanvas canvas, SKImageInfo info, ChipPage page, SKRectI area, object key, Action<ChipArt> paint, SKPaint? ink = null)
    {
        var made = (info, area, ColorTheme.Version, PixelArt.On);
        if (_image is null || !Equals(_key, key) || _made != made)
        {
            using var surface = SKSurface.Create(new SKImageInfo(area.Width, area.Height, info.ColorType, Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul));
            if (surface is null) return;
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.Translate(-area.Left, -area.Top);
            page.Enter(surface.Canvas);
            var art = new ChipArt(surface.Canvas, page);
            var under = ScreenEdge.Ground;
            ScreenEdge.Ground = null;
            paint(art);
            _grid = ScreenEdge.Ground;
            ScreenEdge.Ground = under;
            _image?.Dispose();
            _image = surface.Snapshot();
            (_key, _made, Hits) = (key, made, art.Hits);
        }
        if (_grid is not null) ScreenEdge.Ground = _grid;
        canvas.DrawImage(_image, area.Left, area.Top, ink);
    }

    /// <summary>Lets its picture go; the next draw paints it again.</summary>
    public void Free()
    {
        _image?.Dispose();
        (_image, _key) = (null, null);
    }

    /// <summary>What was painted last, as it was.</summary>
    public void Again(SKCanvas canvas)
    {
        if (_image is null) return;
        if (_grid is not null) ScreenEdge.Ground = _grid;
        canvas.DrawImage(_image, _made.Area.Left, _made.Area.Top);
    }
}
