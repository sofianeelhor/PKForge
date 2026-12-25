using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The park interface's colours: the app's blues in the default theme, the theme's own in the others.</summary>
/// <param name="Deep">The shade under a blade.</param>
/// <param name="Body">A blade at rest.</param>
/// <param name="Text">What is written on a blade at rest.</param>
/// <param name="Lit">A blade under the hand.</param>
/// <param name="Ink">What is written on a lit blade.</param>
/// <param name="Halo">The line round text standing on a gauge.</param>
internal sealed record ParkTone(SKColor Deep, SKColor Body, SKColor Well, SKColor Line, SKColor Soft, SKColor Hi, SKColor Mid, SKColor Low,
    SKColor Text, SKColor Lit, SKColor Ink, SKColor Halo)
{
    /// <summary>Written straight on the park, whatever the theme.</summary>
    public static readonly SKColor Air = SKColors.White, AirShade = new(14, 24, 64), AirSoft = new(200, 220, 250);
    public static readonly SKColor Red = new(226, 76, 76), Heart = new(224, 79, 106), Gold = new(255, 214, 110);

    private static ParkTone? _made;
    private static int _version = -1;

    public static ParkTone Current
    {
        get
        {
            if (_made is null || _version != ColorTheme.Version) (_made, _version) = (Of(ColorTheme.Current), ColorTheme.Version);
            return _made;
        }
    }

    private static ParkTone Of(ColorTheme t)
    {
        if (ReferenceEquals(t, ColorThemes.Default))
            return new(new(7, 11, 32), new(13, 20, 54), new(22, 34, 82), new(70, 106, 186), new(160, 188, 236), new(134, 168, 232), new(62, 106, 194), new(40, 74, 152),
                SKColors.White, SKColors.White, new(14, 24, 64), new(14, 24, 64));
        var accent = t.Light ? t.Rim : t.Cyan;
        if (t.Light)
            return new(PksmPaint.Mix(t.Shadow, SKColors.Black, 0.3f), t.PanelFill, PksmPaint.Mix(t.PanelFill, t.Ink, 0.12f), PksmPaint.Mix(t.PanelFill, accent, 0.6f),
                Readable(t.Label, t.PanelFill, t.Ink), PksmPaint.Mix(accent, SKColors.White, 0.6f), PksmPaint.Mix(accent, SKColors.White, 0.4f), Readable(accent, t.PanelFill, t.Ink),
                t.Ink, t.Ink, t.PanelFill, SKColors.White);
        var dark = PksmPaint.Mix(t.PanelFill, SKColors.Black, 0.5f);
        return new(PksmPaint.Mix(t.PanelFill, SKColors.Black, 0.72f), PksmPaint.Mix(t.PanelFill, SKColors.Black, 0.25f), t.PanelFill, PksmPaint.Mix(t.PanelFill, t.FrameEdge, 0.6f),
            Readable(t.Label, t.PanelFill, t.Ink), PksmPaint.Mix(accent, SKColors.White, 0.35f), PksmPaint.Mix(accent, t.PanelFill, 0.45f), PksmPaint.Mix(accent, t.PanelFill, 0.62f),
            t.Ink, SKColors.White, dark, dark);
    }

    private static SKColor Readable(SKColor ink, SKColor on, SKColor strong)
    {
        for (var q = 0f; q < 1f; q += 0.15f)
        {
            var c = PksmPaint.Mix(ink, strong, q);
            if (ChipTone.Contrast(c, on) >= 4) return c;
        }
        return strong;
    }
}

/// <summary>A small picture written as rows of letters, one colour each.</summary>
internal sealed class ParkGlyph
{
    private readonly SKImage _image;
    private readonly SKImage _mask;

    public ParkGlyph(string rows, params ReadOnlySpan<(char Key, SKColor Colour)> colours)
    {
        var lines = rows.Split('/');
        using var picture = new SKBitmap(new SKImageInfo(lines[0].Length, lines.Length, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var mask = new SKBitmap(new SKImageInfo(lines[0].Length, lines.Length, SKColorType.Alpha8, SKAlphaType.Premul));
        picture.Erase(SKColors.Transparent);
        mask.Erase(SKColors.Transparent);
        for (var y = 0; y < lines.Length; y++)
            for (var x = 0; x < lines[0].Length; x++)
                foreach (var (key, colour) in colours)
                    if (key == lines[y][x])
                    {
                        picture.SetPixel(x, y, colour);
                        mask.GetPixelSpan()[y * mask.RowBytes + x] = 255;
                    }
        (_image, _mask) = (SKImage.FromBitmap(picture), SKImage.FromBitmap(mask));
    }

    public void Paint(GiftCloth g, float x, float y, float k, float alpha, SKColor? flat) =>
        g.Picture(flat is null ? _image : _mask, SKRect.Create(_image.Width, _image.Height), x, y, k, alpha: alpha, tint: flat);

    private static readonly SKColor K = new(43, 45, 66), N = new(48, 36, 42), White = SKColors.White;

    // The park's own little pictures: the four needs, the games and the berries.
    public static readonly ParkGlyph Food = new("...ss../..ss.../.kkkkk./kflfffk/kfffffk/kfffffk/.kkkkk.", ('k', N), ('f', new(58, 124, 224)), ('l', new(160, 200, 255)), ('s', new(76, 176, 80)));
    public static readonly ParkGlyph Energy = new("..kkkk./.kflk../kffk.../kffffk./..kffk./.kffk../.kkk...", ('k', N), ('f', new(248, 200, 48)), ('l', new(255, 240, 160)));
    public static readonly ParkGlyph Fun = new(".kkkkk./kffsllk/kffsllk/ksssssk/kllsffk/kllsffk/.kkkkk.", ('k', N), ('f', new(224, 64, 64)), ('l', new(58, 124, 224)), ('s', new(242, 242, 242)));
    public static readonly ParkGlyph Friends = new(".kk.kk./kflkffk/kfffffk/kfffffk/.kfffk./..kfk../...k...", ('k', N), ('f', new(240, 144, 176)), ('l', new(255, 200, 216)));
    public static readonly ParkGlyph Heart = new(".##.##./#######/#######/.#####./..###../...#...", ('#', ParkTone.Heart));
    public static readonly ParkGlyph Spark = new("...#.../..###../#######/..###../.##.##./##...##", ('#', ParkTone.Gold));
    public static readonly ParkGlyph Ball = new(".#####./#rrwbb#/#rrwbb#/#wwwww#/#ggwyy#/#ggwyy#/.#####.", ('#', K), ('r', new(232, 72, 64)), ('w', new(250, 250, 250)), ('b', new(70, 130, 230)), ('g', new(90, 200, 120)), ('y', new(255, 214, 60)));
    public static readonly ParkGlyph Hide = new("..ggg../.ggggg./ggggggg/gwkgwkg/ggggggg/.ggggg./..#.#..", ('g', new(78, 154, 60)), ('w', White), ('k', K), ('#', new(122, 85, 48)));
    public static readonly ParkGlyph Race = new("#rrrr../#rrrrr./#rrrr../#....../#....../#....../#......", ('#', new(122, 85, 48)), ('r', new(232, 90, 79)));
    public static readonly ParkGlyph Dig = new("..#ss#./..#ss#./...##../...##../..####./.#mmmm#/..#mm#.", ('#', K), ('s', new(200, 204, 216)), ('m', new(154, 158, 174)));
    public static readonly ParkGlyph Brush = new(".#####./#ppppp#/#b.b.b#/.#####./...#.../...#.../...#...", ('#', K), ('p', new(216, 138, 200)), ('b', new(250, 246, 234)));
    public static readonly ParkGlyph Spar = new(".####../#rrrr#./#rrrrr#/#rrrrr#/.#####./..#w#../..###..", ('#', K), ('r', new(232, 90, 79)), ('w', new(250, 246, 234)));
    public static readonly ParkGlyph Note = new("...##../...#.#./...#..#/...#.../.###.../.###...", ('#', new(61, 111, 201)));
    public static readonly ParkGlyph Huh = new("..###../.#...#./....#../...#.../......./...#...", ('#', new(61, 111, 201)));
    public static readonly ParkGlyph Paw = new(".#...#./.#...#./#..#..#/#.###.#/.#####./.#####./..#.#..", ('#', White));

    /// <summary>The five berries, in the order of <see cref="ParkTaste.Berries"/>: Cheri, Aspear, Pecha, Chesto, Rawst.</summary>
    public static readonly ParkGlyph[] Berries = [Berry(new(232, 74, 74)), Berry(new(240, 208, 64)), Berry(new(244, 154, 184)), Berry(new(138, 92, 200)), Berry(new(76, 184, 140))];

    private static ParkGlyph Berry(SKColor c) => new("...##../..#..../.#####./#,,,,,#/#,',,,#/#,,,,,#/.#####.", ('#', K), (',', c), ('\'', GiftInk.Mix(c, White, 0.6f)));

    public static ParkGlyph Of(ParkNeed need) => need switch
    {
        ParkNeed.Hunger => Food, ParkNeed.Energy => Energy, ParkNeed.Fun => Fun, _ => Friends,
    };
}

/// <summary>What a blade carries besides its place.</summary>
/// <param name="On">0 at rest, 1 under the hand.</param>
/// <param name="Fill">How full its gauge is; none when it is only a plate.</param>
/// <param name="Left">The gauge fills from the right.</param>
/// <param name="Gain">What a gesture would add, shown pulsing past the gauge.</param>
/// <param name="Chip">A lit edge this wide.</param>
/// <param name="Tone">Another colour than the usual one at rest.</param>
/// <param name="Plain">Without the line along its top.</param>
internal readonly record struct ParkBlade(float On = 0, float? Fill = null, bool Left = false, ParkNeed? Pattern = null, float Gain = 0, int Cuts = 0, float Chip = 0, float Alpha = 0.94f, float Slope = ParkPen.Lean, bool Bare = false, SKColor? Tone = null, bool Plain = false);

/// <summary>
/// The park interface's pen, over <see cref="GiftCloth"/>: everything is a blade, a plate leaning at one slope, and
/// everything that moves is a spring. Units are the cloth's: 640 by 360 on a 16:9 screen.
/// </summary>
internal sealed class ParkPen
{
    /// <summary>The one slope of the whole park interface.</summary>
    public const float Lean = 0.32f, Half = 0.16f;

    public GiftCloth Cloth { get; } = new();
    public ParkTone T => ParkTone.Current;
    public float W => Cloth.W;
    public float H => Cloth.H;
    public float MidX => Cloth.W / 2;
    public float MidY => Cloth.H / 2;
    /// <summary>Milliseconds, the same clock as the park's drawing.</summary>
    public long Now { get; private set; }
    /// <summary>Everything drawn is seen through this until it is set back.</summary>
    public float A { get; set; } = 1;
    /// <summary>A spring is still moving.</summary>
    public bool Moving { get; private set; }

    public void Begin(SKCanvas canvas, float width, float height, long now, float design = 640, bool over = true)
    {
        Step(now);
        A = 1;
        Cloth.Begin(canvas, width, height, design, over);
    }

    public void End() => Cloth.End();

    // ── Motion ─────────────────────────────────────────────────────────────

    private sealed class Spring { public float V, D, To, Stiff, Damp; }
    private readonly Dictionary<string, Spring> _springs = new(StringComparer.Ordinal);

    /// <summary>A value that goes to <paramref name="to"/> on a spring, called every frame it is needed.</summary>
    public float Go(string key, float to, float stiff = 420, float damp = 27, float from = 0)
    {
        if (!_springs.TryGetValue(key, out var s)) _springs[key] = s = new Spring { V = from };
        (s.To, s.Stiff, s.Damp) = (to, stiff, damp);
        if (MotionSetting.Level == MotionLevel.Off) (s.V, s.D) = (to, 0);
        return s.V;
    }

    /// <summary>Puts a value there at once.</summary>
    public void Set(string key, float value) => _springs[key] = new Spring { V = value, To = value, Stiff = 420, Damp = 27 };

    /// <summary>Forgets the values whose name starts so: they come in from the start again.</summary>
    public void Forget(string prefix)
    {
        foreach (var key in _springs.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray()) _springs.Remove(key);
    }

    private void Step(long now)
    {
        var dt = Math.Clamp(now - Now, 0, 50);
        Now = now;
        Moving = false;
        foreach (var s in _springs.Values)
        {
            for (var n = 0; n < 4; n++)
            {
                var h = dt / 4000f;
                s.D += ((s.To - s.V) * s.Stiff - s.D * s.Damp) * h;
                s.V += s.D * h;
            }
            if (MathF.Abs(s.To - s.V) < 0.001f && MathF.Abs(s.D) < 0.01f) (s.V, s.D) = (s.To, 0);
            else Moving = true;
        }
    }

    public static float Ease(float t) => GiftInk.Ease(t);
    /// <summary>Fast, then gentle.</summary>
    public static float Out(float t) => 1 - MathF.Pow(1 - Math.Clamp(t, 0, 1), 3);
    public static float Mix(float a, float b, float t) => a + (b - a) * t;
    public float Wave(float period) => MathF.Sin(Now % 1_000_000 / period);
    /// <summary>On and off, <paramref name="ms"/> each.</summary>
    public bool Blink(int ms) => Now / ms % 2 == 0;

    // ── Shapes ─────────────────────────────────────────────────────────────

    private SKColor See(SKColor c, float a = 1) => c.WithAlpha((byte)(c.Alpha * Math.Clamp(a * A, 0, 1)));

    /// <summary>A rectangle by its corner and size.</summary>
    public void Rect(float x, float y, float w, float h, SKColor c, float a = 1) => Cloth.Rect(x, y, x + w, y + h, See(c, a));

    public void Poly(SKColor c, float a, params ReadOnlySpan<SKPoint> points) => Cloth.Poly(See(c, a), points);

    /// <summary>A leaning plate, its top edge pushed right.</summary>
    public void Plate(float x, float y, float w, float h, SKColor c, float a = 1, float s = Lean) =>
        Cloth.Poly(See(c, a), new(x + h * s, y), new(x + w + h * s, y), new(x + w, y + h), new(x, y + h));

    /// <summary>A plate and its shade.</summary>
    public void Card(float x, float y, float w, float h, SKColor c, float a = 1, float s = Lean)
    {
        Plate(x + 1, y + 3, w, h, T.Deep, 0.5f, s);
        Plate(x, y, w, h, c, a, s);
    }

    private static readonly Dictionary<ParkNeed, (int X, int Y)[]> Weave = new()
    {
        [ParkNeed.Hunger] = [(1, 0), (2, 0), (0, 1), (3, 1), (0, 2), (3, 2), (1, 3), (2, 3)],
        [ParkNeed.Energy] = [(3, 0), (2, 1), (1, 2), (2, 3), (1, 4), (0, 5)],
        [ParkNeed.Fun] = [(0, 0), (1, 0), (0, 1), (1, 1), (2, 2), (3, 2), (2, 3), (3, 3)],
        [ParkNeed.Social] = [(0, 0), (2, 0), (0, 1), (1, 1), (2, 1), (1, 2)],
    };

    /// <summary>The piece everything is made of: a button and a gauge at once.</summary>
    public void Blade(float x, float y, float w, float h, ParkBlade o = default)
    {
        if (w < 2) return;
        // A blade asked for without a word about it is the usual one.
        if (o.Alpha == 0) o = o with { Alpha = 0.94f, Slope = o.Slope == 0 ? Lean : o.Slope };
        var (s, on, k) = (o.Slope, Math.Clamp(o.On, 0, 1), MathF.Floor(h / 2));
        var (top, bottom) = (GiftInk.Mix(T.Hi, T.Lit, on), GiftInk.Mix(T.Mid, T.Lit, on));
        if (!o.Bare) Plate(x + 1, y + 3, w, h, T.Deep, 0.5f, s);
        Plate(x, y, w, h, GiftInk.Mix(o.Tone ?? T.Body, T.Lit, on), o.Alpha, s);
        if (o.Fill is { } full)
        {
            var f = Math.Clamp(full, 0, 1);
            var fw = w * f;
            var fx = o.Left ? x + w - fw : x;
            if (on < 1)
            {
                Poly(top, 1, new(fx + h * s, y), new(fx + fw + h * s, y), new(fx + fw + (h - k) * s, y + k), new(fx + (h - k) * s, y + k));
                Poly(bottom, 1, new(fx + (h - k) * s, y + k), new(fx + fw + (h - k) * s, y + k), new(fx + fw, y + h), new(fx, y + h));
                if (o.Pattern is { } need && on < 0.5f)
                    Cloth.Stitches(See(T.Text, 0.16f * (1 - on)), path =>
                    {
                        for (var j = 3; j < h - 6; j += 9)
                            for (var i = 6 + j / 9 % 2 * 6; i < fw - 8; i += 12)
                                foreach (var (a, b) in Weave[need])
                                    path.AddRect(SKRect.Create(MathF.Round(fx + i + a + (h - j) * s), MathF.Round(y + j + b), 1, 1));
                    });
            }
            else Plate(fx, y + h - 4, fw, 4, T.Hi, 1, s);
            if (f is > 0.02f and < 0.985f)
            {
                var e = o.Left ? fx : fx + fw;
                if (on > 0.5f) Plate(e - 1, y + h - 7, 2, 7, T.Mid, 1, s);
                else Plate(e - 1, y, 2, h, T.Lit, 1, s);
            }
            if (o.Gain > 0)
            {
                var more = Math.Min(Math.Clamp(o.Gain, 0, 1) * w, w - fw);
                Plate(o.Left ? fx - more : fx + fw, y, more, h, T.Lit, 0.38f + 0.22f * Wave(130), s);
            }
        }
        for (var i = 1; i < o.Cuts; i++) Plate(x + w * i / o.Cuts - 1, y, 2, h, on > 0.5f ? T.Hi : T.Deep, 1, s);
        if (o.Chip > 0 && on < 1) Plate(x, y, o.Chip, h, T.Hi, 1 - on, s);
        if (!o.Plain) Rect(x + h * s, y, w, 1, on > 0.5f ? T.Lit : T.Line, 0.9f);
    }

    /// <summary>What is written on a blade that lit.</summary>
    public SKColor On(float on) => on > 0.5f ? T.Ink : T.Text;

    // ── Text and pictures ──────────────────────────────────────────────────

    public static float Wide(string text, float p = 1) => GiftCloth.Wide(text, p * 3);
    public static string Cut(string text, float room, float p = 1) => GiftCloth.Cut(text, room, p * 3);

    /// <summary>Text centred on a height; p 1 is the usual size. Returns where it ends.</summary>
    public float Text(float x, float y, string text, SKColor c, float p = 1, SKTextAlign align = SKTextAlign.Left, SKColor? shade = null, bool outline = false, float a = 1)
    {
        if (outline && shade is { } line)
            foreach (var (dx, dy) in Round) Cloth.Text(x + dx, y + dy, text, See(line, a), p * 3, align);
        return Cloth.Text(x, y, text, See(c, a), p * 3, align, outline || shade is null ? null : See(shade.Value, a));
    }

    private static readonly (int, int)[] Round = [(-1, 0), (1, 0), (0, -1), (0, 1), (1, 1)];

    /// <summary>Written straight on the park: white, and an outline so it reads on snow and on water.</summary>
    public float Air(float x, float y, string text, float p = 1, SKTextAlign align = SKTextAlign.Left, float a = 1, SKColor? c = null) =>
        Text(x, y, text, c ?? ParkTone.Air, p, align, ParkTone.AirShade, p < 2, a);

    public static List<string> Wrap(string text, float room, float p = 1)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Wide(longer, p) > room) { lines.Add(line); line = word; }
            else line = longer;
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }

    public void Glyph(ParkGlyph glyph, float x, float y, float k = 2, float a = 1, SKColor? flat = null) => glyph.Paint(Cloth, x, y, k, a * A, flat is { } f ? f : null);

    /// <summary>One of the artist's icons at its own size, or a whole number of times larger.</summary>
    public void Icon(string name, float x, float y, SKColor c, int k = 1, float a = 1)
    {
        if (GiftCloth.IconOf(name) is { } icon) Cloth.Picture(icon, SKRect.Create(icon.Width, icon.Height), x, y, k, alpha: a * A, tint: c);
    }

    public void Key(string glyph, float x, float y, SKColor? c = null, float a = 1) => Cloth.Key(glyph, x, y, c ?? T.Soft, a * A);

    public void Picture(SKImage image, SKRect from, float x, float y, float k = 1, bool feet = false, float a = 1, SKColor? tint = null, float dark = 0) =>
        Cloth.Picture(image, from, x, y, k, feet, a * A, tint, dark, T.Deep);

    public void Hit(float x, float y, float w, float h, Action tap) => Cloth.Hit(SKRect.Create(x, y, w, h), tap);

    // ── Pieces used everywhere ─────────────────────────────────────────────

    public void Hearts(float x, float y, int count, float k = 2)
    {
        for (var i = 0; i < 5; i++) Glyph(ParkGlyph.Heart, x + i * 8 * k + 3.5f * k, y, k, 1, i < count ? null : GiftInk.Mix(T.Line, T.Soft, 0.2f));
    }

    /// <summary>The four corners of what is being looked at.</summary>
    public void Corners(SKRect r, float size, SKColor c, float a = 1, float thick = 2)
    {
        foreach (var (x, y, dx, dy) in new[] { (r.Left, r.Top, 1, 1), (r.Right, r.Top, -1, 1), (r.Left, r.Bottom, 1, -1), (r.Right, r.Bottom, -1, -1) })
        {
            Rect(dx > 0 ? x : x - size, dy > 0 ? y : y - thick, size, thick, c, a);
            Rect(dx > 0 ? x : x - thick, dy > 0 ? y : y - size, thick, size, c, a);
        }
    }

    /// <summary>A page's name, large, straight on the park.</summary>
    public void Headline(string text, string? under, float k = 1, float y = 26)
    {
        Air(16 + Margin - (1 - k) * 80, y, text, 2);
        if (under is not null) Air(14 + Margin - (1 - k) * 80, y + 19, under);
    }

    /// <summary>Room kept left of a title, for a way back drawn there.</summary>
    public float Margin { get; set; }

    /// <summary>What the keys do, always in the same corner and only what works now.</summary>
    /// <param name="shown">1 there, 0 slid under the edge.</param>
    public void Keys(IReadOnlyList<ParkKey> keys, float shown)
    {
        if (shown < 0.02f || keys.Count == 0) return;
        var wide = 12f;
        foreach (var key in keys) wide += key.Glyphs.Length * 20 + Wide(key.Text) + 15;
        var (y, x) = (H - 26 + (1 - shown) * 24, W - wide);
        Poly(T.Body, 0.92f, new(x - 2, y), new(W, y), new(W, H), new(x - 2 - 26 * Lean, H));
        Rect(x - 2, y, wide + 4, 1, T.Line, 0.9f);
        var at = x + 6;
        foreach (var key in keys)
        {
            var from = at;
            foreach (var glyph in key.Glyphs) { Key(glyph, at + 10, y + 13); at += 20; }
            at = Text(at + 4, y + 13, key.Text, T.Text) + 11;
            if (key.Tap is { } tap) Hit(from, y, at - from, 26, tap);
        }
    }
}

/// <summary>A key and its word in the corner.</summary>
internal sealed record ParkKey(string[] Glyphs, string Text, Action? Tap = null);
