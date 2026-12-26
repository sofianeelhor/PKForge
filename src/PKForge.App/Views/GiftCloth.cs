using System.Collections.Concurrent;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>How what is drawn lies: on the leaning ribbon, or straight on the screen.</summary>
internal enum GiftPlane { Flat, Lean }

/// <summary>
/// The sheet Mystery Gift and the Hall of Fame are drawn on: 640 by 360 units on a 16:9 screen (413 wide on the lower one).
/// Leaning things are laid flat in (x, v) and slope together, one down every eight across. In the pixel
/// look a unit is one art pixel, painted small then enlarged; in the smooth one it is drawn at full size.
/// The artist's keys, the flags and the games' icons have finer pixels, so they go on last, at full size.
/// </summary>
internal sealed partial class GiftCloth
{
    public const float Slope = 0.125f;
    private static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest, SKMipmapMode.None);
    private static readonly SKSamplingOptions Fine = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private readonly SKPaint _ink = new();
    private readonly SKPath _path = new();
    private readonly List<Action<SKCanvas>> _over = [];
    private SKSurface? _small;
    private SKCanvas _canvas = null!, _screen = null!;
    // An interface with nothing to show this frame costs nothing: its picture is neither cleared nor laid over.
    private bool _painted, _left = true;
    private SKCanvas _c { get { _painted = true; return _canvas; } }
    private SKMatrix _base = SKMatrix.Identity, _full = SKMatrix.Identity;
    private GiftPlane _plane;
    private float _dx, _dy, _alpha = 1, _veil = 1;
    private (float Width, float Height, float Design, float Given) _sheet;

    public float W { get; private set; }
    public float H { get; private set; }
    /// <summary>Units a wide screen adds to the design's width: the crossing keeps its distance from the right.</summary>
    public float Extra { get; private set; }
    /// <summary>Half of what a tall screen adds: the ribbon stays in the middle.</summary>
    public float Down { get; private set; }
    /// <summary>Canvas units to one of these.</summary>
    public float Unit { get; private set; } = 1;
    public bool Pixel { get; private set; }

    /// <summary>What can be tapped, in canvas units; the last one drawn is on top.</summary>
    public List<(SKRect Area, Action Tap)> Hits { get; } = [];

    /// <param name="over">Laid over something already drawn, which shows wherever nothing is painted.</param>
    /// <param name="given">How much of the design's own width is already what a wide screen adds.</param>
    public void Begin(SKCanvas screen, float width, float height, float design = 640, bool over = false, float given = 0)
    {
        Hits.Clear();
        _over.Clear();
        _sheet = (width, height, design, given);
        (_veil, Moved) = (1, SKPoint.Empty);
        Pixel = PixelArt.On;
        Unit = MathF.Min(width / design, height / 360f);
        (W, H) = (width / Unit, height / Unit);
        (Extra, Down) = (W - design + given, MathF.Round((H - 360) / 2));
        _screen = screen;
        if (!over) ScreenEdge.Outline(2 * Unit);
        _full = SKMatrix.Concat(screen.TotalMatrix, SKMatrix.CreateScale(Unit, Unit));
        if (Pixel)
        {
            var (w, h) = ((int)MathF.Ceiling(W - 0.01f), (int)MathF.Ceiling(H - 0.01f));
            if (_small is null || _small.Canvas.DeviceClipBounds.Size != new SKSizeI(w, h))
            {
                _small?.Dispose();
                _small = SKSurface.Create(new SKImageInfo(w, h, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
                _left = true;
            }
            _canvas = _small.Canvas;
            if (_left || !over) _canvas.Clear(over ? SKColors.Transparent : SKColors.Black);
            _painted = !over;
            _base = SKMatrix.Identity;
        }
        else
        {
            _canvas = screen;
            _canvas.Save();
            _base = _full;
        }
        On(GiftPlane.Flat);
    }

    public void End()
    {
        if (Pixel)
        {
            _left = _painted;
            if (_painted)
            {
                using var image = _small!.Snapshot();
                _screen.Save();
                _screen.SetMatrix(_full);
                _screen.DrawImage(image, SKRect.Create(image.Width, image.Height), Nearest);
                _screen.Restore();
            }
        }
        else _canvas.Restore();
        foreach (var draw in _over)
        {
            _screen.Save();
            draw(_screen);
            _screen.Restore();
        }
    }

    /// <summary>Lays a page out without showing it: a tap that ended a passage is answered before the page's own first picture.</summary>
    public void Lay(Action<GiftCloth> page)
    {
        if (_sheet.Width < 1 || _sheet.Height < 1) return;
        using var nowhere = new SKNoDrawCanvas((int)_sheet.Width, (int)_sheet.Height);
        Begin(nowhere, _sheet.Width, _sheet.Height, _sheet.Design, given: _sheet.Given);
        page(this);
        End();
    }

    /// <summary>Everything lying flat is moved by this, what can be tapped too, until it is set back.</summary>
    public SKPoint Moved { get; set; }

    /// <summary>What follows lies this way, slid left by <paramref name="dx"/> and seen through <paramref name="alpha"/>.</summary>
    public void On(GiftPlane plane, float dx = 0, float alpha = 1, float dy = 0)
    {
        if (Pixel && plane == GiftPlane.Flat) dx = MathF.Round(dx);
        (_plane, _dx, _dy, _alpha) = (plane, dx, dy, alpha);
        _canvas.SetMatrix(SKMatrix.Concat(_base, Plane()));
    }

    private SKMatrix Plane() => _plane == GiftPlane.Flat
        ? SKMatrix.CreateTranslation(Moved.X - _dx, Moved.Y + _dy)
        : new SKMatrix(1, 0, -_dx, -Slope, 1, Extra * Slope + Down, 0, 0, 1);

    /// <summary>The height on the screen of a point of the ribbon.</summary>
    public float Y(float x, float v) => v - (x - Extra) * Slope + Down;

    public void Hit(SKRect units, Action tap) => Hits.Add((new SKRect((units.Left + Moved.X) * Unit, (units.Top + Moved.Y) * Unit, (units.Right + Moved.X) * Unit, (units.Bottom + Moved.Y) * Unit), tap));

    // ── Shapes ─────────────────────────────────────────────────────────────

    private SKPaint Ink(SKColor c)
    {
        _ink.Reset();
        _ink.IsAntialias = !Pixel;
        _ink.Color = _alpha >= 1 ? c : c.WithAlpha((byte)(c.Alpha * Math.Max(0, _alpha)));
        return _ink;
    }

    public void Rect(float x0, float y0, float x1, float y1, SKColor c)
    {
        if (Pixel) (x0, y0, x1, y1) = (MathF.Round(x0), MathF.Round(y0), MathF.Round(x1), MathF.Round(y1));
        if (x1 > x0 && y1 > y0) _c.DrawRect(new SKRect(x0, y0, x1, y1), Ink(c));
    }

    public void Poly(SKColor c, params ReadOnlySpan<SKPoint> points)
    {
        _path.Rewind();
        _path.AddPoly(points.ToArray());
        _c.DrawPath(_path, Ink(c));
    }

    /// <summary>Many small rectangles of one colour at once: a running stitch.</summary>
    public void Stitches(SKColor c, Action<SKPath> add)
    {
        _path.Rewind();
        add(_path);
        _c.DrawPath(_path, Ink(c));
    }

    public void Clip(SKRect r, Action paint)
    {
        _c.Save();
        _c.ClipRect(r);
        paint();
        _c.Restore();
        _c.SetMatrix(SKMatrix.Concat(_base, Plane()));
    }

    /// <summary>A shape filled with a shader, on the sheet's own units.</summary>
    public void Shaded(SKPath path, SKShader shader)
    {
        var ink = Ink(SKColors.White);
        ink.Shader = shader;
        _c.DrawPath(path, ink);
        ink.Shader = null;
    }

    public void Path(SKPath path, SKColor c) => _c.DrawPath(path, Ink(c));

    public void Disc(float x, float y, float r, SKColor c) => _c.DrawCircle(x, y, r, Ink(c));

    /// <summary>Everything painted in it is seen as one thing through <paramref name="alpha"/>.</summary>
    public void Layer(float alpha, Action paint)
    {
        if (alpha <= 0) return;
        if (alpha >= 1) { paint(); return; }
        var before = _veil;
        _veil *= alpha;
        using (var ink = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) }) _c.SaveLayer(ink);
        paint();
        _c.Restore();
        _veil = before;
    }

    // ── Text ───────────────────────────────────────────────────────────────

    /// <summary>
    /// What is made once from the pixel face. The park draws its two screens on threads of their own while the
    /// other pages draw on the app's, so nothing here is ever disposed: a line let go of may still be on its way
    /// to a screen, and goes once nobody holds it.
    /// </summary>
    private sealed class Letters
    {
        public readonly SKTypeface Face;
        public readonly float Cap;
        private readonly ConcurrentDictionary<float, SKFont> _fonts = new();
        public readonly ConcurrentDictionary<(string, float), (SKImage Image, float Down)> Masks = new();

        public Letters(SKTypeface face)
        {
            Face = face;
            using var probe = new SKFont(face, 120);
            probe.MeasureText("HE", out var bounds);
            Cap = bounds.Height / 120;
        }

        /// <summary>The pixel face, <paramref name="p"/> × 4 units tall: 3 is the usual text, 6 a name.</summary>
        public SKFont Of(float p) => _fonts.TryGetValue(p, out var font) ? font
            : _fonts.GetOrAdd(p, new SKFont(Face, p * 4) { Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.None });
    }

    private static volatile Letters? _letters;

    private static Letters Pixels
    {
        get
        {
            // The first paints can come before the face is read.
            var (letters, face) = (_letters, PixelFont.Face);
            return letters is not null && ReferenceEquals(letters.Face, face) ? letters : _letters = new Letters(face);
        }
    }

    /// <summary>The pixel face is read: what was drawn before that is worth drawing again.</summary>
    public static bool Ready => _letters is not null;

    private static readonly ConcurrentDictionary<(string, float), SKFont> Fallbacks = new();
    // The system's search for a face is slow, and text is measured and drawn at every frame.
    private static readonly ConcurrentDictionary<char, SKTypeface> Faces = new();

    /// <summary>The pixel face has no Hangul, Han or kana: such text gets a system face, never empty boxes.</summary>
    private static SKFont For(Letters letters, string text, float p)
    {
        var font = letters.Of(p);
        if (text.Length == 0 || font.ContainsGlyphs(text)) return font;
        var missing = text.FirstOrDefault(ch => !char.IsWhiteSpace(ch) && font.GetGlyph(ch) == 0);
        var face = missing == default ? SKTypeface.Default : Faces.GetOrAdd(missing, static ch => SKFontManager.Default.MatchCharacter(ch) ?? SKTypeface.Default);
        var key = (face.FamilyName, p);
        return Fallbacks.TryGetValue(key, out var fallback) ? fallback : Fallbacks.GetOrAdd(key, new SKFont(face, p * 3.4f) { Edging = SKFontEdging.Antialias });
    }

    public static float Wide(string text, float p = 3) => For(Pixels, text, p).MeasureText(text);

    public static string Cut(string text, float room, float p = 3)
    {
        if (Wide(text, p) <= room) return text;
        while (text.Length > 1 && Wide(text + "…", p) > room) text = text[..^1];
        return text.TrimEnd() + "…";
    }

    /// <summary>One line in two, broken at a space; the second is cut if it must.</summary>
    public static (string First, string Second) Two(string text, float room)
    {
        if (Wide(text) <= room) return (text, "");
        var first = "";
        foreach (var word in text.Split(' '))
        {
            var longer = first.Length == 0 ? word : first + " " + word;
            if (Wide(longer) > room) break;
            first = longer;
        }
        return first.Length == 0 ? (Cut(text, room), "") : (first, Cut(text[first.Length..].TrimStart(), room));
    }

    /// <summary>Text whose capitals are centred on <paramref name="y"/>; returns where it ends.</summary>
    public float Text(float x, float y, string text, SKColor c, float p = 3, SKTextAlign align = SKTextAlign.Left, SKColor? shade = null)
    {
        if (text.Length == 0) return x;
        var letters = Pixels;
        var font = For(letters, text, p);
        var wide = font.MeasureText(text);
        x -= align == SKTextAlign.Right ? wide : align == SKTextAlign.Center ? wide / 2 : 0;
        var own = ReferenceEquals(font, letters.Of(p));
        var foot = y + (own ? letters.Cap * p * 4 / 2 : p * 1.3f);
        if (Pixel && own)
        {
            var (mask, down) = Mask(letters, text, p, wide);
            (x, foot) = (MathF.Round(x), MathF.Round(foot));
            if (shade is { } s) _c.DrawImage(mask, x + p / 3, foot - down + p / 3, Nearest, Ink(s));
            _c.DrawImage(mask, x, foot - down, Nearest, Ink(c));
            // Another thread can empty the masks meanwhile: this one stays until it is drawn.
            GC.KeepAlive(mask);
        }
        else if (Pixel)
        {
            // Too fine for the small sheet: it goes on at full size.
            var (matrix, ink) = (SKMatrix.Concat(_full, Plane()), c.WithAlpha((byte)(c.Alpha * Math.Clamp(_alpha * _veil, 0, 1))));
            _over.Add(canvas =>
            {
                canvas.SetMatrix(matrix);
                using var paint = new SKPaint { Color = ink, IsAntialias = true };
                canvas.DrawText(text, x, foot, SKTextAlign.Left, font, paint);
            });
        }
        else
        {
            if (shade is { } s) _c.DrawText(text, x + p / 3, foot + p / 3, SKTextAlign.Left, font, Ink(s));
            _c.DrawText(text, x, foot, SKTextAlign.Left, font, Ink(c));
        }
        return x + wide;
    }

    /// <summary>A line of text as whole pixels, to be coloured and leaned like everything else.</summary>
    private static (SKImage Image, float Down) Mask(Letters letters, string text, float p, float wide)
    {
        if (letters.Masks.TryGetValue((text, p), out var known)) return known;
        if (letters.Masks.Count > 900) letters.Masks.Clear();
        var size = p * 4;
        using var surface = SKSurface.Create(new SKImageInfo((int)MathF.Ceiling(wide) + 3, (int)MathF.Ceiling(size * 1.6f), SKColorType.Alpha8, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        using var crisp = new SKFont(letters.Face, size) { Edging = SKFontEdging.Alias, Hinting = SKFontHinting.None };
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = false };
        var down = MathF.Round(size * 1.15f);
        surface.Canvas.DrawText(text, 0, down, SKTextAlign.Left, crisp, white);
        return letters.Masks.GetOrAdd((text, p), (surface.Snapshot(), down));
    }

    // ── Pictures ───────────────────────────────────────────────────────────

    /// <summary>
    /// A picture, <paramref name="k"/> units to one of its pixels. Upright, <paramref name="x"/> and
    /// <paramref name="y"/> are on the screen; on the ribbon it leans with what is beside it.
    /// </summary>
    public void Picture(SKImage image, SKRect from, float x, float y, float k, bool feet = false, float alpha = 1, SKColor? tint = null, float dark = 0, SKColor? shadow = null)
    {
        var (w, h) = (from.Width * k, from.Height * k);
        var (left, top) = (x - w / 2, feet ? y - h : y - h / 2);
        if (Pixel) (left, top) = (MathF.Round(left), MathF.Round(top));
        var ink = Ink(SKColors.White.WithAlpha((byte)(255 * Math.Clamp(alpha, 0, 1))));
        ink.IsAntialias = false;
        // A mask takes the paint's colour itself; a picture is covered by it.
        if (tint is { } t && image.ColorType == SKColorType.Alpha8) (ink = Ink(t.WithAlpha((byte)(t.Alpha * Math.Clamp(alpha, 0, 1))))).IsAntialias = false;
        else if (tint is { } over) ink.ColorFilter = SKColorFilter.CreateBlendMode(over, SKBlendMode.SrcIn);
        else if (dark > 0) ink.ColorFilter = SKColorFilter.CreateBlendMode((shadow ?? GiftInk.Dark).WithAlpha((byte)(255 * Math.Clamp(dark, 0, 1))), SKBlendMode.SrcATop);
        _c.DrawImage(image, from, SKRect.Create(left, top, w, h), Nearest, ink);
        ink.ColorFilter?.Dispose();
        ink.ColorFilter = null;
    }

    /// <summary>
    /// A picture standing upright on <paramref name="feet"/>. A size between two of the sheet's pixels is laid on
    /// last, in whole pixels of the screen.
    /// </summary>
    public void Stand(SKImage image, SKRect from, float x, float feet, float k, float alpha = 1, float dark = 0, SKColor? shadow = null)
    {
        if (!Pixel || k == MathF.Round(k)) { Picture(image, from, x, feet, k, feet: true, alpha: alpha, dark: dark, shadow: shadow); return; }
        var matrix = SKMatrix.Concat(_full, Plane());
        var (w, h) = (from.Width * k, from.Height * k);
        var at = SKRect.Create(MathF.Round((x - w / 2) * Unit) / Unit, MathF.Round((feet - h) * Unit) / Unit, w, h);
        var a = (byte)(255 * Math.Clamp(alpha * _alpha * _veil, 0, 1));
        var over = (shadow ?? GiftInk.Dark).WithAlpha((byte)(255 * Math.Clamp(dark, 0, 1)));
        _over.Add(canvas =>
        {
            canvas.SetMatrix(matrix);
            using var filter = dark > 0 ? SKColorFilter.CreateBlendMode(over, SKBlendMode.SrcATop) : null;
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha(a), ColorFilter = filter };
            canvas.DrawImage(image, from, at, Nearest, paint);
        });
    }

    /// <summary>A whole sheet drawn beforehand, <paramref name="wide"/> units across, from its top left corner.</summary>
    public void Sheet(SKImage image, float x, float y, float wide)
    {
        var ink = Ink(SKColors.White);
        if (Pixel) y = MathF.Round(y);
        _c.DrawImage(image, SKRect.Create(x, y, wide, wide * image.Height / image.Width), Nearest, ink);
    }

    /// <summary>A picture with finer pixels than the sheet's, laid on last at full size; <paramref name="wide"/> units across.</summary>
    public void Detailed(SKImage image, float x, float y, float wide, float alpha = 1, bool smooth = false)
    {
        var matrix = SKMatrix.Concat(_full, Plane());
        var at = SKRect.Create(x - wide / 2, y - wide * image.Height / image.Width / 2, wide, wide * image.Height / image.Width);
        var a = (byte)(255 * Math.Clamp(alpha * _alpha * _veil, 0, 1));
        _over.Add(canvas =>
        {
            canvas.SetMatrix(matrix);
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha(a), IsAntialias = smooth };
            canvas.DrawImage(image, at, smooth ? Fine : Nearest, paint);
        });
    }

    /// <summary>One of the artist's keys, 20 units square.</summary>
    public void Key(string glyph, float x, float y, SKColor? tint = null, float alpha = 1)
    {
        var matrix = SKMatrix.Concat(_full, Plane());
        var ink = (tint ?? GiftInk.Pink).WithAlpha((byte)(255 * Math.Clamp(alpha * _alpha * _veil, 0, 1)));
        _over.Add(canvas =>
        {
            canvas.SetMatrix(matrix);
            Kit.PaintKey(canvas, glyph, SKRect.Create(x - 10, y - 10, 20, 20), ink);
        });
    }

    private static readonly ConcurrentDictionary<string, SKImage?> Icons = new(StringComparer.Ordinal);

    /// <summary>One of the artist's icons at its own size, as a mask to colour; null when there is none.</summary>
    public static SKImage? IconOf(string name)
    {
        if (Icons.TryGetValue(name, out var known)) return known;
        SKImage? image = null;
        try
        {
            using var stream = FileSystem.OpenAppPackageFileAsync($"ui/pksm/{name}.png").GetAwaiter().GetResult();
            using var bitmap = SKBitmap.Decode(stream);
            if (bitmap is not null)
            {
                // The files are enlarged six times; their own pixels are what is drawn.
                var by = bitmap.Width == 96 ? 6 : 1;
                using var own = new SKBitmap(new SKImageInfo(bitmap.Width / by, bitmap.Height / by, SKColorType.Alpha8, SKAlphaType.Premul));
                var bytes = own.GetPixelSpan();
                for (var y = 0; y < own.Height; y++)
                    for (var x = 0; x < own.Width; x++)
                        bytes[y * own.RowBytes + x] = bitmap.GetPixel(x * by + by / 2, y * by + by / 2).Alpha;
                image = SKImage.FromBitmap(own);
            }
        }
        catch (Exception error) when (error is IOException or FileNotFoundException) { }
        return Icons.GetOrAdd(name, image);
    }

    public void Icon(string name, float x, float y, SKColor c)
    {
        if (IconOf(name) is { } icon) Picture(icon, SKRect.Create(icon.Width, icon.Height), x, y, 1, tint: c);
    }
}

/// <summary>Mystery Gift's own colours, whatever the app's theme.</summary>
internal static class GiftInk
{
    public static readonly SKColor White = SKColors.White, Ink = new(52, 16, 58), Soft = new(214, 176, 224), Gold = new(255, 206, 96),
        Pink = new(240, 104, 164), Hot = new(226, 60, 132), Dark = new(24, 8, 34), Cloth = new(250, 246, 252), Seam = new(214, 170, 214),
        Pale = new(255, 226, 250), Level = new(126, 74, 132), Dim = new(150, 112, 164);

    public static readonly SKColor[] Dyes = [new(112, 44, 108), new(78, 52, 134), new(134, 42, 84), new(44, 82, 124), new(120, 62, 60)];

    /// <summary>Plum, indigo, teal, wine: the ground's top, its foot and the light on it.</summary>
    public static readonly (SKColor Top, SKColor Foot, SKColor Light)[] Grounds =
    [
        (new(34, 12, 44), new(104, 40, 100), new(236, 120, 200)), (new(16, 14, 52), new(58, 46, 128), new(150, 140, 255)),
        (new(8, 26, 44), new(20, 84, 104), new(110, 220, 226)), (new(44, 10, 26), new(124, 34, 62), new(255, 130, 140)),
    ];

    // In the games' own order of types.
    private static readonly SKColor[] Types =
    [
        new(146, 140, 122), new(178, 60, 50), new(124, 130, 232), new(150, 66, 158), new(196, 154, 80), new(164, 142, 66), new(146, 166, 40),
        new(104, 82, 164), new(130, 146, 178), new(226, 96, 48), new(66, 124, 228), new(84, 168, 66), new(226, 176, 34), new(232, 78, 132),
        new(96, 190, 200), new(98, 76, 226), new(98, 78, 70), new(226, 130, 176),
    ];

    public static SKColor Type(int type) => (uint)type < (uint)Types.Length ? Types[type] : Types[0];

    public static SKColor Mix(SKColor a, SKColor b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return new((byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));
    }

    public static float Ease(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>How far along <paramref name="t"/> is between two moments, gently.</summary>
    public static float Span(float t, float from, float to) => Ease((t - from) / (to - from));
}
