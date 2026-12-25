using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// A page cut by one leaning line: what it is cut in at the left, what each part holds at the right, every edge
/// parallel to the cut. Places across are told as at the page's foot, heights as on a page 360 high: a taller
/// screen spreads them.
/// </summary>
internal readonly struct LeanSheet(TouchArt art)
{
    public TouchArt Art => art;
    public ChipArt A => art.A;
    private static DialTone T => DialTone.Current;

    public float Width => art.P.Width;
    private float Spread => art.P.Height / 360;
    /// <summary>A height on the screen.</summary>
    public float V(float y) => y * Spread;
    /// <summary>A place across at a height.</summary>
    public static float Q(float x, float y) => x + (360 - y) / 3;
    /// <summary>Where the screen ends at a height, told as at the foot.</summary>
    public float End(float y) => Width - (360 - y) / 3;
    /// <summary>Past the screen's right edge at every height.</summary>
    public float Out => Width + 30;

    /// <summary>What an action that stays dark is painted on, and the ground of the page's right side.</summary>
    public static SKColor Deep => T.Light ? PksmPaint.Mix(T.Page, T.Panel, 0.5f) : PksmPaint.Mix(T.Dark, T.Page, 0.26f);
    /// <summary>A setting's own row: its values stand on it.</summary>
    public static DialPlate Bed => new(PksmPaint.Mix(T.Panel, T.ColdTop, 0.45f), PksmPaint.Mix(T.Panel, T.ColdBottom, 0.25f), T.Line, 1);
    public static SKColor Cut => T.Light ? T.Rim : T.GlossTop;

    public DialPoint[] Para(float x0, float x1, float y0, float y1)
    {
        var most = Width + 5;
        return [new(Q(x0, y0), V(y0), 1), new(MathF.Min(Q(x1, y0), most), V(y0), 1), new(MathF.Min(Q(x1, y1), most), V(y1), 1), new(Q(x0, y1), V(y1), 1)];
    }

    /// <summary>A leaning part in one colour, no line around it.</summary>
    public void Flat(float x0, float x1, float y0, float y1, SKColor color)
    {
        var most = Width + 5;
        A.Poly(color, new(Q(x0, y0), V(y0)), new(MathF.Min(Q(x1, y0), most), V(y0)), new(MathF.Min(Q(x1, y1), most), V(y1)), new(Q(x0, y1), V(y1)));
    }

    /// <summary>Between which places a plate stands in sight at a height.</summary>
    public (float Left, float Right) Seen(float x0, float x1, float y) => (Q(x0, y), MathF.Min(Q(x1, y), Width - 2));

    // ── The page ───────────────────────────────────────────────────────────

    /// <summary>The right side's ground, from the cut on.</summary>
    public void Ground(float foot, SKColor shade)
    {
        A.Plate([new(Q(foot, -6), V(-6)), new(Width + 6, V(-6)), new(Width + 6, V(366)), new(Q(foot, 366), V(366))], DialPlate.Flat(shade));
        A.Plate([new(Q(foot - 3, -6), V(-6)), new(Q(foot, -6), V(-6)), new(Q(foot, 366), V(366)), new(Q(foot - 3, 366), V(366))], DialPlate.Flat(Cut));
    }

    /// <summary>What the page is cut in: plates from the screen's edge to the cut, the open one over it.</summary>
    /// <param name="foot">Where the cut is at the foot.</param>
    public void Parts(float foot, IReadOnlyList<(string Icon, string Name)> parts, int open, Action<int> turn, float size = 24)
    {
        var pitch = MathF.Min(51.5f, 309f / parts.Count);
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < parts.Count; i++)
            {
                var lit = i == open;
                if (lit != (pass == 1)) continue;
                var (y0, y1, to) = (MathF.Round(48 + i * pitch), MathF.Round(48 + i * pitch + pitch - 3.5f), i);
                var end = foot - 11 + (lit ? 17 : 0);
                DialPoint[] shape = [new(-4, V(y0), 1), new(Q(end, y0), V(y0), 1), new(Q(end, y1), V(y1), 1), new(-4, V(y1), 1)];
                A.Plate(shape, lit ? DialPlate.Gloss : DialPlate.Cold, shadow: lit);
                Well(-4, 40, y0, y1, 360 - y1, lit);
                var m = (y0 + y1) / 2;
                var ink = lit ? T.Ink : T.ColdInk;
                Emblem(parts[i].Icon, 23, m, ink);
                var (word, large) = TouchArt.Sized(parts[i].Name, Q(end, m) - 72, size);
                A.Text(word, 66, V(m) + 1, ink, large, shade: lit ? SaveDial.Under : T.Shade);
                art.Hit(shape, lit ? null : () => turn(to));
            }
    }

    /// <summary>One of a column's plates, its icon on a dark end.</summary>
    public void Shelf(float x0, float x1, float y0, float y1, string icon, string name, bool lit, Action? act, float well = 48)
    {
        Plate(x0, x1, y0, y1, lit ? TouchLook.Lit : TouchLook.Cold, act);
        var (m, z) = ((y0 + y1) / 2, lit ? 1.5f : 1);
        A.Plate([new(Q(x0, y0) + z, V(y0) + z), new(Q(x0 + well, y0), V(y0) + z), new(Q(x0 + well, y1), V(y1) - z), new(Q(x0, y1) + z, V(y1) - z)], DialPlate.Flat(T.Light ? T.Dark : new SKColor(6, 22, 56).WithAlpha(0xD0)));
        var ink = lit ? T.Ink : T.ColdInk;
        Emblem(icon, Q(x0, m) + well / 2, m, T.Light ? T.ColdInk : ink);
        var (left, right) = Seen(x0, x1, m);
        var rows = TouchArt.Words(name, right - left - well - 18, 2);
        for (var i = 0; i < rows.Count; i++) A.Text(rows[i], left + well + 12, V(m) + 1 + (i - (rows.Count - 1) / 2f) * 14, ink, shade: lit ? SaveDial.Under : T.Shade);
    }

    /// <summary>The dark end of a plate, where its icon stands.</summary>
    /// <param name="off">How far the lean is taken back: from the screen's edge a plate's end stands straight up from its foot.</param>
    private void Well(float x0, float x1, float y0, float y1, float off, bool lit)
    {
        var z = lit ? 1.5f : 1;
        float X(float x, float y) => x + (360 - off - y) / 3;
        A.Plate([new(x0, V(y0) + z), new(X(x1, y0), V(y0) + z), new(X(x1, y1), V(y1) - z), new(x0, V(y1) - z)], DialPlate.Flat(T.Light ? T.Dark : new SKColor(6, 22, 56).WithAlpha(0xD0)));
    }

    // ── Plates ─────────────────────────────────────────────────────────────

    /// <summary>A plate across a part of the page, touched anywhere on it.</summary>
    public DialPoint[] Plate(float x0, float x1, float y0, float y1, TouchLook look, Action? act, DialPlate? paint = null)
    {
        var shape = Para(x0, x1, y0, y1);
        A.Plate(shape, paint ?? TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
        if (act is not null && look is not (TouchLook.Off or TouchLook.Read)) art.Hit(shape, act);
        return shape;
    }

    public static SKColor Shade(TouchLook look) => look == TouchLook.Lit ? SaveDial.Under : T.Shade;

    /// <summary>A plate with its icon at the left, its word, and a small line under it.</summary>
    /// <param name="large">Its icon and its word at twice the size.</param>
    /// <param name="aside">Said at its right end.</param>
    public void Act(float x0, float x1, float y0, float y1, string? icon, string word, Action? act, string small = "", TouchLook look = TouchLook.Cold, bool large = false, string aside = "", float iconScale = 0, bool? on = null)
    {
        if (act is null && look == TouchLook.Cold) look = TouchLook.Off;
        Plate(x0, x1, y0, y1, look, act);
        var (m, ink) = ((y0 + y1) / 2, TouchArt.InkOf(look));
        var (left, right) = Seen(x0, x1, m);
        right -= 8;
        var scale = iconScale > 0 ? iconScale : large ? 2 : 1;
        var x = left + 12;
        if (icon is not null)
        {
            Emblem(icon, x + (scale > 1 ? 16 : 9), m, ink, scale * 16);
            x += scale > 1 ? 40 : 26;
        }
        if (on is { } lit)
        {
            art.Chip(right, V(m), lit);
            right -= 50;
        }
        if (aside.Length > 0)
        {
            var (told, size) = TouchArt.Sized(aside, (right - x) * 0.45f);
            A.Text(told, right, V(m) + 1, ink, size, SKTextAlign.Right, Shade(look));
            right -= ChipArt.Measure(told, size) + 12;
        }
        if (small.Length == 0)
        {
            var (said, size) = TouchArt.Sized(word, right - x, large ? 24 : 12);
            var rows = size > 12 ? [said] : TouchArt.Words(word, right - x, 2);
            for (var i = 0; i < rows.Count; i++) A.Text(rows[i], x, V(m) + 1 + (i - (rows.Count - 1) / 2f) * 14, ink, size, shade: Shade(look));
            return;
        }
        var under = TouchArt.Words(small, right - x, V(y1 - y0) >= 58 ? 2 : 1);
        var (name, tall) = TouchArt.Sized(word, right - x, large ? 24 : 12);
        var top = V(m) - (tall > 12 ? 8 : 7) - (under.Count - 1) * 7;
        A.Text(name, x, top, ink, tall, shade: Shade(look));
        for (var i = 0; i < under.Count; i++) A.Text(under[i], x, top + (tall > 12 ? 22 : 16) + i * 14, look == TouchLook.Off ? T.Faint : TouchArt.Soft, shade: Shade(look));
    }

    /// <summary>A setting's row: its name at the left; its values are painted on it.</summary>
    public void Row(float x0, float y0, float y1, string name, string? icon, string small = "")
    {
        Plate(x0, Out, y0, y1, TouchLook.Read, null, Bed);
        var m = (y0 + y1) / 2;
        var x = Q(x0, m);
        if (icon is not null) { Emblem(icon, x + 24, m, T.ColdInk, 16); x += 44; } else x += 12;
        if (small.Length > 0)
        {
            A.Text(name, x, V(m) - 7, T.Rim, shade: T.Shade);
            A.Text(ChipArt.Fit(small, 108), x, V(m) + 9, TouchArt.Soft, shade: T.Shade);
        }
        else
        {
            var lines = TouchArt.Words(name, 98, 2);
            for (var i = 0; i < lines.Count; i++) A.Text(lines[i], x, V(m) + 1 + (i - (lines.Count - 1) / 2f) * 15, T.Rim, shade: T.Shade);
        }
    }

    /// <summary>Every value side by side, each as wide as its word asks: one touch takes one.</summary>
    /// <param name="to">Their right end at the foot; past the screen, the last one runs off it.</param>
    public void Values(float from, float to, float y0, float y1, IReadOnlyList<string> names, int chosen, Action<int> pick, float size = 12)
    {
        var m = (y0 + y1) / 2;
        var end = MathF.Min(to, End(m) - 2);
        var asks = names.Select(n => ChipArt.Measure(n, size) + 12).ToList();
        var free = (end - from - 3 * (names.Count - 1) - asks.Sum()) / names.Count;
        var x = from;
        for (var i = 0; i < names.Count; i++)
        {
            var (value, wide) = (i, asks[i] + free);
            var last = i == names.Count - 1 && to >= Width;
            var look = i == chosen ? TouchLook.Lit : TouchLook.Cold;
            Plate(x, last ? Out : x + wide, y0, y1, look, i == chosen ? null : () => pick(value));
            var (left, right) = Seen(x, last ? Out : x + wide, m);
            var (word, tall) = TouchArt.Sized(names[i], right - left - 6, size);
            A.Text(word, (left + right) / 2, V(m) + 1, TouchArt.InkOf(look), tall, SKTextAlign.Center, Shade(look));
            x += wide + 3;
        }
    }

    /// <summary>Ten rising steps; the finger slides over them, or touches one.</summary>
    public void Steps(float x0, float x1, float y0, float y1, int value, bool rest = false)
    {
        var pitch = (x1 - x0) / 10;
        for (var i = 0; i < 10; i++)
        {
            var x = x0 + i * pitch;
            var foot = y1 - 4;
            var top = foot - 8 - (y1 - y0 - 14) * (i + 1) / 10;
            var (lit, last) = (i < value / 10, i == value / 10 - 1);
            var look = rest ? DialPlate.Rest : last ? DialPlate.Flat(T.Light ? T.Rim : SKColors.White) : lit ? DialPlate.Gloss with { Line = null, Width = 0 } : new(T.Panel, T.Panel, T.Line, 1);
            A.Plate(Para(x, x + pitch - 4, top, foot), look);
        }
    }

    // ── Icons ──────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, SKImage?> Own = new(StringComparer.Ordinal);

    /// <summary>An icon in the middle of a place: the page's own drawings in one colour, an emulator's in its colours when it has any.</summary>
    public void Emblem(string name, float x, float y, SKColor ink, float side = 32)
    {
        if (name.Contains('_')) { SaveDial.Icon(A, name, x, V(y), ink, side / 16); return; }
        if (!PksmIcons.IsNative(name))
        {
            SaveDial.Icon(A, Path.GetFileNameWithoutExtension(PksmIcons.Asset(name)), x, V(y), ink, side > 36 ? 2 : side / 16);
            return;
        }
        if (!Own.TryGetValue(name, out var image))
        {
            try
            {
                using var bitmap = SKBitmap.Decode(PksmIcons.GetPng(name, PksmIcons.Native));
                using var whole = bitmap is null ? null : SKImage.FromBitmap(bitmap);
                var bounds = bitmap is null ? default : StoragePaint.OpaqueBounds(bitmap, new SKRectI(0, 0, bitmap.Width, bitmap.Height));
                image = whole is null ? null : Kit.SubsetOf(whole, bounds.IsEmpty ? new SKRectI(0, 0, whole.Width, whole.Height) : bounds);
            }
            catch (Exception error) when (error is IOException or ArgumentException) { image = null; }
            Own[name] = image;
        }
        if (image is null) return;
        // By whole steps of its own pixels when it is small, smoothed when it is a large drawing.
        var u = A.Page.Unit;
        var k = side * u / Math.Max(image.Width, image.Height);
        if (k >= 1) k = MathF.Floor(k);
        var (w, h) = (image.Width * k / u, image.Height * k / u);
        A.Canvas.DrawImage(image, SKRect.Create(MathF.Round((x - w / 2) * u) / u, MathF.Round((V(y) - h / 2) * u) / u, w, h), k >= 1 ? ChipArt.Nearest : ChipArt.Soft);
    }
}

/// <summary>A row of ten steps under the finger: it follows, and an interrupted finger puts back what was.</summary>
internal sealed class StepsGrip(Func<int> value, Action<int> set) : ITouchGrip
{
    private int _was;

    public void Set(int step) => set(step);

    /// <summary>Where the first step begins and the last one ends, on the screen, at a height.</summary>
    public Func<float, (float Left, float Right)> Room { get; set; } = static _ => (0, 1);

    public int At(SKPoint at)
    {
        var (left, right) = Room(at.Y);
        return Math.Clamp((int)MathF.Ceiling((at.X - left) / (right - left) * 10), 0, 10) * 10;
    }

    public bool Down(SKPoint at)
    {
        _was = value();
        return false;
    }

    public bool Take(SKPoint from, SKPoint to) => MathF.Abs(to.X - from.X) >= MathF.Abs(to.Y - from.Y);

    public void Move(SKPoint to)
    {
        if (At(to) is var step && step != value()) set(step);
    }

    public void Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (cut && value() != _was) set(_was);
    }
}
