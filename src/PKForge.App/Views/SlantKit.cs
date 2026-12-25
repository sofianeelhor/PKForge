using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// Where things are on the Bank's pages for two thumbs: its halls and the page's tools at the left, what the page is
/// about in the middle, what to do with it at the right. Every edge leans one across for three down; a taller screen
/// stands them up a little and gives its height to the middle, a wider one gives it its width.
/// </summary>
internal sealed class SlantPage(TouchPage page)
{
    public const float Top = 48;

    public TouchPage P => page;
    public float Width => page.Width;
    public float Height => page.Height;
    public float Foot { get; } = page.Height - 6;
    /// <summary>How far an edge goes across for one down.</summary>
    public float K { get; init; } = 118 / (page.Height - 6);
    public float Extra { get; } = MathF.Round(MathF.Max(0, page.Width - TouchPage.Wide));
    /// <summary>How wide a box is.</summary>
    public float Box { get; } = 266 + MathF.Round(MathF.Max(0, page.Width - TouchPage.Wide) * 0.5f);

    /// <summary>The middle's left edge at a height.</summary>
    public float L(float y, float k = 0) => 118 + (Foot - y) * K + k;

    /// <summary>Where the right side begins beside a box.</summary>
    public float E(float y, float k = 0) => L(y) + Box + 16 + k;

    /// <summary>A plate between two edges, each told by its place at a height.</summary>
    public static DialPoint[] Quad(Func<float, float> left, Func<float, float> right, float top, float bottom, float round = 2) =>
        [new(left(top), top, round), new(right(top), top, round), new(right(bottom), bottom, round), new(left(bottom), bottom, round)];

    /// <summary>A leaning plate by where its foot stands.</summary>
    public DialPoint[] Lean(float left, float right, float top, float bottom, float round = 2) =>
        Quad(y => left + (bottom - y) * K, y => right + (bottom - y) * K, top, bottom, round);
}

/// <summary>One of the page's tools, under the left thumb.</summary>
internal sealed record SlantTool(string Word, string Icon, Action? Act, TouchLook Look = TouchLook.Cold);

/// <summary>The pieces the Bank's pages share.</summary>
internal static class SlantArt
{
    private static DialTone T => DialTone.Current;

    /// <summary>The ground of the right side.</summary>
    public static SKColor Side => T.Light ? T.Panel : PksmPaint.Mix(T.Panel, T.ColdTop, 0.55f);
    public static SKColor Edge => TouchArt.Soft;
    /// <summary>A Pokémon's two grounds: behind it, and under what is said of it.</summary>
    public static SKColor High => T.Light ? T.Panel : PksmPaint.Mix(T.Page, T.ColdTop, 0.4f);
    public static SKColor Low => T.Light ? T.Dark : PksmPaint.Mix(T.Dark, T.Shade, 0.5f);

    /// <summary>The right side's ground, from its leaning edge to the screen's.</summary>
    public static void Ground(TouchArt a, Func<float, float> left, SKColor? color = null)
    {
        var (w, h) = (a.P.Width, a.P.Height);
        a.A.Plate(SlantPage.Quad(y => left(y) - 3, left, -2, h + 2, 0), DialPlate.Flat(Edge));
        a.A.Plate(SlantPage.Quad(left, _ => w + 2, -2, h + 2, 0), DialPlate.Flat(color ?? Side));
    }

    /// <summary>The Bank's halls, the one that is open iced.</summary>
    /// <param name="counts">How many each holds; empty for none.</param>
    /// <param name="go">Null: the others can't be gone to from here.</param>
    public static void Halls(TouchArt a, SlantPage h, string title, int on, IReadOnlyList<string> counts, Action<int>? go)
    {
        string[] names = ["Pokémon", "Items", "Living dex"];
        const float pitch = 46;
        a.Layer("halls", (title, on, string.Join('|', counts), go is null), b =>
        {
            var (word, size) = TouchArt.Sized(title, h.L(43) - 62 - 8);
            b.A.Text(word, 62, 20, T.Rim, size, shade: T.Shade);
            for (var i = 0; i < names.Length; i++)
            {
                var (y, tall) = (50 + i * pitch, pitch - 4);
                var lit = i == on;
                DialPoint[] shape = [new(-3, y), new(h.L(y) - 14, y, 2), new(h.L(y + tall) - 14, y + tall, 2), new(-3, y + tall)];
                var look = lit ? TouchLook.Lit : go is null ? TouchLook.Off : TouchLook.Cold;
                b.A.Plate(shape, TouchArt.PlateOf(look), shadow: lit);
                var m = y + tall / 2;
                b.A.Text(names[i], 12, m, TouchArt.InkOf(look), shade: lit ? SaveDial.Under : T.Shade);
                b.A.Text(counts[i], h.L(y + tall) - 28, m, lit ? T.Ink : T.Faint, align: SKTextAlign.Right, shade: lit ? SaveDial.Under : null);
                var to = i;
                if (!lit && go is not null) b.Hit(shape, () => go(to));
            }
        }, new(0, 0, h.L(0) + 4, 54 + 3 * pitch));
    }

    /// <summary>What the page itself does, up to six, under the left thumb; the last of an odd number is a wide one.</summary>
    public static void Tools(TouchArt a, SlantPage h, IReadOnlyList<SlantTool> tools)
    {
        var rows = (tools.Count + 1) / 2;
        // They stand upright, so each row further down is a little narrower.
        var (pitch, first) = rows > 2 ? (49f, h.Height - 4 - rows * 49) : (74f, h.Height - 6 - rows * 74);
        a.Layer("tools", string.Join('|', tools.Select(t => $"{t.Word}/{t.Icon}/{t.Look}")), b =>
        {
            for (var i = 0; i < tools.Count; i++)
            {
                var tool = tools[i];
                var (r, c) = (i / 2, i % 2);
                var (y, tall) = (first + r * pitch, pitch - 4);
                var wide = MathF.Floor((h.L(y + tall) - 9) / 2) - 1;
                wide = MathF.Min(56 + (h.Height - 360) * 0.03f, wide);
                var x = 4 + c * (wide + 3);
                if (i == tools.Count - 1 && c == 0) wide = wide * 2 + 3;
                DialPoint[] shape = [new(x, y, 2), new(x + wide, y, 2), new(x + wide, y + tall, 2), new(x, y + tall, 2)];
                b.A.Plate(shape, TouchArt.PlateOf(tool.Look), shadow: tool.Look == TouchLook.Lit);
                var (ink, shade) = (TouchArt.InkOf(tool.Look), tool.Look == TouchLook.Lit ? SaveDial.Under : T.Shade);
                var lines = TouchArt.Words(tool.Word, wide - 3, rows > 2 ? 1 : 2);
                var top = y + (rows > 2 ? 14 : lines.Count > 1 ? 19 : 24);
                SaveDial.Icon(b.A, tool.Icon, x + wide / 2, top, ink, 1);
                for (var j = 0; j < lines.Count; j++) b.A.Text(lines[j], x + wide / 2 + 1, top + (rows > 2 ? 18 : 23) + j * 14, ink, align: SKTextAlign.Center, shade: shade);
                if (tool.Act is { } act && tool.Look != TouchLook.Off) b.Hit(shape, act);
            }
        }, new(0, first - 4, 134 + (h.Height - 360) * 0.06f, h.Height));
    }

    /// <summary>A plate with a name and, at its right, what it stands at.</summary>
    public static void Field(TouchArt a, DialPoint[] shape, string label, string value, Action act, TouchLook look = TouchLook.Cold, float size = 24)
    {
        a.A.Plate(shape, TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
        var y = (shape[0].Y + shape[2].Y) / 2 + 1;
        var (l, r) = TouchArt.Across(shape, y);
        var shade = look == TouchLook.Lit ? SaveDial.Under : T.Shade;
        var x = l + 12;
        if (label.Length > 0)
        {
            a.A.Text(label, x, y, look == TouchLook.Lit ? T.Ink : TouchArt.Soft, shade: shade);
            x += MathF.Max(28, ChipArt.Measure(label)) + 10;
        }
        var (word, fit) = TouchArt.Sized(value, r - 8 - x, size);
        a.A.Text(word, x, y - 1, look == TouchLook.Lit ? T.Ink : T.Rim, fit, shade: shade);
        a.Hit(shape, act);
    }

    /// <summary>A number being written: what it says so far over the keys that write it.</summary>
    public static void Digits(TouchArt a, SlantPage h, TouchDigits typed, Func<float, float> left, string name, string range)
    {
        const float y = 112;
        a.A.Text(typed.Text, h.Width - 14, y, T.Rim, 48, SKTextAlign.Right, T.Shade);
        if (name.Length > 0) a.A.Text(name, left(y - 12) + 16, y - 12, T.Rim, shade: T.Shade);
        a.A.Text(range, left(y + 6) + 16, y + 6, TouchArt.Soft, shade: T.Shade);
        typed.Paint(a, v => left(v) + 12, _ => h.Width - 6, 142, h.Height - 54);
    }

    /// <summary>The foot of the right side: what puts back, and the main act.</summary>
    /// <param name="why">What a touch on a main act that can't be done says.</param>
    public static void Ends(TouchArt a, SlantPage h, Func<float, float> edge, string back, Action? undo, string main, Action? keep, Action? why = null)
    {
        var (top, foot) = (h.Height - 48, h.Height - 6);
        float From(float y) => edge(y) + 12;
        var wide = 136 + h.Extra * 0.3f;
        a.Button(SlantPage.Quad(From, y => From(y) + wide, top, foot), back, null, undo, undo is null ? TouchLook.Off : TouchLook.Cold, 24);
        var right = SlantPage.Quad(y => From(y) + wide + 4, _ => h.Width + 6, top, foot);
        a.Button(right, main, null, keep, keep is null ? TouchLook.Off : TouchLook.Lit, 24);
        if (keep is null && why is not null) a.Hit(right, why);
    }

    /// <summary>One before, one after, and between them the iced plate that says where one is.</summary>
    /// <param name="name">Paints on the plate, between two places at a height.</param>
    public static void Bar(TouchArt a, SlantPage h, string layer, object key, bool before, bool after, Action<int> turn, Action? open, Action<TouchArt, float, float, float> name)
    {
        const float top = 1, bottom = 43;
        DialPoint[] At(float left, float right, float y0 = top, float y1 = bottom) => SlantPage.Quad(y => h.L(y, left), y => h.L(y, right), y0, y1);
        a.Layer(layer, (key, before, after), b =>
        {
            foreach (var way in (int[])[-1, 1])
            {
                var on = way < 0 ? before : after;
                b.A.Plate(way < 0 ? At(2, 50) : At(h.Box - 50, h.Box - 2), on ? DialPlate.Cold : DialPlate.Rest);
                TouchArt.Chevron(b.A, h.L(21, way < 0 ? 26 : h.Box - 26), 21, way, !on ? T.Faint : T.Light ? T.ColdInk : SKColors.White, 6);
            }
            b.A.Plate(At(54, h.Box - 54), DialPlate.Gloss, shadow: true);
            name(b, h.L(24, 66), h.L(24, h.Box - 66), 24);
        }, new(h.L(bottom) - 4, 0, h.L(top) + h.Box + 6, 47));
        a.Hit(At(0, 52, 0, 46), before ? () => turn(-1) : null);
        a.Hit(At(h.Box - 52, h.Box, 0, 46), after ? () => turn(1) : null);
        if (open is not null) a.Hit(At(52, h.Box - 52, 0, 46), open);
    }
}

/// <summary>What a leaning list shows, and how a row of it is painted.</summary>
/// <param name="Left">Its sides at a height.</param>
/// <param name="Key">All a row's picture depends on.</param>
/// <param name="Row">Paints a row with its top at a height, and registers what it does.</param>
internal sealed record SlantRows(Func<float, float> Left, Func<float, float> Right, float Top, float Bottom, int Count, float Pitch, Func<int, object> Key, Action<TouchArt, int, float> Row)
{
    /// <summary>The room under the last row.</summary>
    public float Tail { get; init; } = 6;
    /// <summary>One row stands open at a height, this tall: the others pass under it, and the list rests with a row there.</summary>
    public (float Top, float Tall)? Open { get; init; }

    public float Most => Open is null ? MathF.Max(0, Count * Pitch + Tail - (Bottom - Top)) : MathF.Max(0, (Count - 1) * Pitch);

    public float Place(int row, float offset)
    {
        if (Open is not { } open) return Top + row * Pitch - offset;
        var d = row * Pitch - offset;
        return open.Top + d + (open.Tall + TouchPage.Gap - Pitch) * Math.Clamp(d / Pitch, 0, 1);
    }

    public (int First, int Last) Seen(float offset)
    {
        var above = Open is { } open ? open.Top - Top : 0;
        return (Math.Max(0, (int)MathF.Floor((offset - above) / Pitch)), Math.Min(Count - 1, (int)MathF.Ceiling((offset - above + Bottom - Top) / Pitch)));
    }
}

/// <summary>
/// A leaning list turned by the finger pixel by pixel: it follows, flies on, and has a thumb wide enough to be held.
/// Leaning evenly, a row keeps its one picture wherever it goes.
/// </summary>
internal sealed class SlantList(IDispatcher dispatcher) : ITouchGrip
{
    public const float ThumbWide = 22;

    private sealed class Strip
    {
        public required SKImage Image;
        public required SKRectI Area;
        public required object Key;
        public int Stirred;
        public bool Waits;
        public List<TouchHit> Hits = [];
    }

    private readonly Dictionary<int, Strip> _strips = [];
    private readonly TouchGlide _rest = new();
    private TouchScroller? _scroller;
    private TouchBoard? _board;
    private SlantRows? _rows;
    private SlantPage? _page;
    private (float, int, bool, float, float) _made;
    private float _offset, _thumb;
    private bool _onThumb, _dragging;

    /// <summary>How far down the list is, in units.</summary>
    public float Offset => _offset;

    /// <summary>The finger moves it, or it still goes where it was thrown.</summary>
    public bool Rolling => _dragging || _onThumb || _scroller is { Gliding: true };

    /// <summary>The finger moved it.</summary>
    public Action? Moved { get; set; }

    /// <summary>Goes straight to a place; it stops there.</summary>
    public void Set(float offset)
    {
        Stop();
        _offset = MathF.Max(0, offset);
        _rest.Set(_offset);
    }

    /// <summary>Goes there by itself; from far away it comes in from close by.</summary>
    public void Go(float offset)
    {
        if (!MotionSetting.Decorative) { Set(offset); return; }
        if (_rest.Moving && _rest.Goal == offset) return;
        Stop();
        var room = 4 * (_rows?.Pitch ?? 44);
        _rest.Go(Math.Clamp(_offset, offset - room, offset + room), offset, 190);
        _board?.Redraw();
    }

    /// <summary>Brings a whole row in sight, by the shortest way.</summary>
    public void Reveal(SlantRows rows, int row) =>
        Set(Math.Clamp(_offset, MathF.Min(row * rows.Pitch, (row + 1) * rows.Pitch + rows.Tail - (rows.Bottom - rows.Top)), row * rows.Pitch));

    public void Stop()
    {
        _scroller?.Stop();
        _rest.Set(_offset);
        (_dragging, _onThumb) = (false, false);
    }

    public void Free()
    {
        Stop();
        foreach (var strip in _strips.Values) Gone(strip);
        _strips.Clear();
    }

    private static void Gone(Strip strip)
    {
        strip.Image.Dispose();
        foreach (var hit in strip.Hits) hit.Shape.Dispose();
    }

    public void Paint(TouchArt a, SlantPage page, SlantRows rows)
    {
        (_board, _rows, _page) = (a.Board, rows, page);
        var p = a.P;
        _scroller ??= new TouchScroller(dispatcher, () => _offset, To, () => _rows?.Most ?? 0, () => _rows is { } r ? r.Bottom - r.Top : 1,
            static () => new SKRect(1e6f, 0, 1e6f, 1), Math.Max(4, FingerTracker.Slop() / p.Unit), 0);
        var made = (p.Unit, ColorTheme.Version, PixelArt.On, rows.Left(rows.Top), rows.Right(rows.Top));
        if (_made != made) { foreach (var strip in _strips.Values) Gone(strip); _strips.Clear(); }
        _made = made;
        if (!Rolling)
        {
            // Let go between two rows, it goes the rest of the way.
            var to = Math.Clamp(rows.Open is null ? _offset : MathF.Round(_offset / rows.Pitch) * rows.Pitch, 0, rows.Most);
            if (_rest.Moving) _offset = _rest.Now(a.Board);
            else if (MathF.Abs(to - _offset) > 0.01f && rows.Open is not null) { if (MotionSetting.Decorative) { _rest.Go(_offset, to, 140); a.Board.Again(); } else _offset = to; }
        }
        _offset = Math.Clamp(_offset, 0, rows.Most);
        if (rows.Count > 0) Lay(a, page, rows);
        if (rows.Most <= 0) return;
        Rail(a, page, rows);
        a.Grip(SlantPage.Quad(rows.Left, y => rows.Right(y) + ThumbWide + 16, rows.Top, rows.Bottom, 0), this);
    }

    private void Lay(TouchArt a, SlantPage page, SlantRows rows)
    {
        var (p, c, u) = (a.P, a.A.Canvas, a.P.Unit);
        var (first, last) = rows.Seen(_offset);
        foreach (var gone in _strips.Keys.Where(row => row < first - 2 || row > last + 2).ToList())
        {
            Gone(_strips[gone]);
            _strips.Remove(gone);
        }
        for (var row = first; row <= last; row++)
        {
            var key = rows.Key(row);
            if (!_strips.TryGetValue(row, out var strip) || !strip.Key.Equals(key) || strip.Waits && strip.Stirred != a.Board.Stirred) Again(row, key);
        }
        c.Save();
        c.ClipRect(new SKRect(-10, rows.Top - 1, p.Width + 10, rows.Bottom));
        c.SetMatrix(a.Board.Base);
        var within = new SKRect(-10, rows.Top, p.Width + 10, rows.Bottom);
        for (var row = first; row <= last; row++)
        {
            if (!_strips.TryGetValue(row, out var strip)) continue;
            // By whole screen pixels, or its letters would shiver.
            var down = rows.Place(row, _offset) - rows.Top;
            var (dx, dy) = (MathF.Round(-down * page.K * u), MathF.Round(down * u));
            c.DrawImage(strip.Image, strip.Area.Left + dx, strip.Area.Top + dy);
            foreach (var hit in strip.Hits) a.Add(hit.Moved(dx / u, dy / u, within));
        }
        c.Restore();

        void Again(int row, object key)
        {
            if (_strips.Remove(row, out var was)) Gone(was);
            const float edge = 6;
            var (y, foot) = (rows.Top, rows.Top + rows.Pitch);
            var area = new SKRectI((int)MathF.Floor((rows.Left(foot) - edge) * u), (int)MathF.Floor((y - edge) * u),
                (int)MathF.Ceiling((rows.Right(y) + edge) * u), (int)MathF.Ceiling((foot + edge) * u));
            using var surface = SKSurface.Create(new SKImageInfo(area.Width, area.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
            if (surface is null) return;
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.Translate(-area.Left, -area.Top);
            p.Chip.Enter(surface.Canvas);
            var hits = new List<TouchHit>();
            a.Board.Waiting = false;
            a.Board.PaintsRow = true;
            try { rows.Row(new TouchArt(a.Board, new ChipArt(surface.Canvas, p.Chip), p, hits, null), row, y); }
            finally { a.Board.PaintsRow = false; }
            _strips[row] = new Strip { Image = surface.Snapshot(), Area = area, Key = key, Hits = hits, Waits = a.Board.Waiting, Stirred = a.Board.Stirred };
        }
    }

    // ── Its thumb ──────────────────────────────────────────────────────────

    private static (float Top, float Bottom) Track(SlantPage page, SlantRows rows) => (rows.Top, MathF.Min(rows.Bottom, page.Height - 4));

    private (float Top, float Tall) Held(SlantPage page, SlantRows rows)
    {
        var (top, bottom) = Track(page, rows);
        var seen = rows.Bottom - rows.Top;
        var tall = MathF.Max(54, (bottom - top) * seen / (seen + rows.Most));
        return (top + (bottom - top - tall) * Math.Clamp(_offset / rows.Most, 0, 1), tall);
    }

    private void Rail(TouchArt a, SlantPage page, SlantRows rows)
    {
        var t = DialTone.Current;
        var ((from, to), (top, tall)) = (Track(page, rows), Held(page, rows));
        float Left(float y) => rows.Right(y) + 5;
        a.A.Plate(SlantPage.Quad(y => Left(y) + 6, y => Left(y) + 16, from, to, 0), new(t.Light ? t.Line : t.Dark, t.Light ? t.Line : t.Dark, t.Line, 1));
        a.A.Plate(SlantPage.Quad(Left, y => Left(y) + ThumbWide, top, top + tall), DialPlate.Gloss, shadow: true);
        for (var i = -1; i <= 1; i++)
        {
            var y = top + tall / 2 + i * 5;
            var x = Left(y) + ThumbWide / 2;
            a.A.Rect(x - 6, y - 1, x + 6, y + 1, t.Ink);
        }
    }

    private void To(float offset)
    {
        _offset = offset;
        _rest.Set(offset);
        Moved?.Invoke();
        _board?.Redraw();
    }

    // ── Under the finger ───────────────────────────────────────────────────

    bool ITouchGrip.Down(SKPoint at)
    {
        if (_rows is not { Most: > 0 } rows || _page is not { } page || _scroller is not { } scroller) return false;
        var moving = scroller.Gliding || _rest.Moving;
        if (_rest.Moving) _rest.Set(_offset);
        (_dragging, _onThumb) = (false, false);
        var (top, tall) = Held(page, rows);
        var across = at.X - rows.Right(at.Y) - 5;
        // The thumb is wider for the finger than it is painted.
        if (across > -1 || across > -10 && at.Y >= top - 4 && at.Y <= top + tall + 4)
        {
            scroller.Stop();
            _onThumb = true;
            // On it, it is held where it was taken; elsewhere on the track it comes under the finger.
            _thumb = at.Y >= top && at.Y <= top + tall ? at.Y - top : tall / 2;
            Slide(at.Y);
            return true;
        }
        scroller.Handle(SKTouchAction.Pressed, at);
        return moving;
    }

    private void Slide(float y)
    {
        if (_rows is not { } rows || _page is not { } page) return;
        var (from, to) = Track(page, rows);
        var room = to - from - Held(page, rows).Tall;
        if (room > 0) To(Math.Clamp((y - _thumb - from) / room, 0, 1) * rows.Most);
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to) => _dragging = _onThumb || MathF.Abs(to.Y - from.Y) >= MathF.Abs(to.X - from.X);

    void ITouchGrip.Move(SKPoint to)
    {
        if (_onThumb) Slide(to.Y);
        else _scroller?.Handle(SKTouchAction.Moved, to);
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_onThumb) _scroller?.Handle(cut ? SKTouchAction.Cancelled : SKTouchAction.Released, at);
        (_dragging, _onThumb) = (false, false);
        _board?.Redraw();
    }
}

/// <summary>
/// An amount under the right thumb, on a leaning drum: one value to a notch, the one across from its line is the one
/// that counts. Whoever shows it hears every value as it comes by; an interrupted finger puts back what it was.
/// </summary>
internal sealed class SlantDrum : ITouchGrip
{
    private const float Notch = 34, More = 23, RestMs = 300;

    private readonly TouchGlide _glide = new();
    private TouchBoard? _board;
    private float _at, _grab, _grabAt, _before;
    private int _least, _most, _told;
    private bool _held;

    /// <summary>Another value came across from the line.</summary>
    public Action<int>? Turned { get; set; }

    /// <summary>Stands on a value at once.</summary>
    public void Set(int value)
    {
        _held = false;
        _glide.Set(value);
        (_at, _told) = (value, value);
    }

    /// <summary>Turns to a value; far away, it comes in from close by.</summary>
    public void Go(int value)
    {
        value = Math.Clamp(value, _least, _most);
        _held = false;
        if (!MotionSetting.Decorative) { _glide.Set(value); _at = value; }
        else _glide.Go(Math.Clamp(_at, value - 5, value + 5), value, 190);
        // What counts is where it goes: it is known before the drum is there.
        Say(value);
        _board?.Redraw();
    }

    private void Say(int value)
    {
        if (value == _told) return;
        _told = value;
        Turned?.Invoke(value);
    }

    /// <param name="middle">Its middle at a height.</param>
    /// <param name="line">The height of the line it stands across from.</param>
    /// <param name="tap">A touch on the value itself: to write it by its digits.</param>
    public void Paint(TouchArt a, SlantPage h, Func<float, float> middle, float line, float top, float foot, int value, int least, int most, Action? tap)
    {
        _board = a.Board;
        (_least, _most) = (least, most);
        if (value != _told) Set(value);
        if (!_held) _at = _glide.Now(a.Board);
        var (t, d) = (DialTone.Current, a.A);
        var body = SlantPage.Quad(y => middle(y) - 42, y => middle(y) + 42, top, foot, 0);
        d.Plate(body, new(t.Dark, t.Dark, t.Edge, 1));
        d.Canvas.Save();
        using (var clip = DialArt.Path(body)) d.Canvas.ClipPath(clip);
        var now = (int)MathF.Round(_at);
        float Y(float v) => line + (v - _at) * Notch + Math.Clamp(v - _at, -1, 1) * More;
        for (var v = Math.Max(least, now - 7); v <= Math.Min(most, now + 7); v++)
        {
            var y = Y(v);
            var away = MathF.Abs(v - _at);
            var ink = PksmPaint.Mix(t.Dark, t.Edge, MathF.Max(0.12f, 1 - away / 5));
            for (var j = 0; j < 4; j++)
            {
                var ty = y + j * 8.5f;
                if (MathF.Abs(ty - line) < 40) continue;
                d.Rect(middle(ty) - 38, ty, middle(ty) - (j == 0 ? 24 : 31), ty + 1, ink);
            }
            if (MathF.Abs(y - line) < 26) continue;
            d.Text(v.ToString(CultureInfo.InvariantCulture), middle(y) + 8, y + 1, PksmPaint.Mix(t.Dark, t.ColdInk, MathF.Max(0.12f, 1 - away / 5)), 24, SKTextAlign.Center);
            var there = v;
            var (from, to) = (MathF.Max(top, y - Notch / 2), MathF.Min(foot, y + Notch / 2));
            if (to - from > 12) a.Hit(SlantPage.Quad(q => middle(q) - 42, q => middle(q) + 42, from, to, 0), () => Go(there));
        }
        d.Canvas.Restore();
        var lit = SlantPage.Quad(y => middle(y) - 47, y => middle(y) + 49, line - 35, line + 35);
        d.Plate(lit, DialPlate.Gloss, shadow: true);
        var word = Math.Clamp(now, least, most).ToString(CultureInfo.InvariantCulture);
        d.Text(word, middle(line) - 1, line + 1, t.Ink, ChipArt.Measure(word, 48) <= 82 ? 48 : ChipArt.Measure(word, 36) <= 82 ? 36 : 24, SKTextAlign.Center, SaveDial.Under);
        if (tap is not null) a.Hit(lit, tap);
        a.Grip(SlantPage.Quad(y => middle(y) - 48, y => middle(y) + 60, top, foot, 0), this);
    }

    bool ITouchGrip.Down(SKPoint at)
    {
        _before = MathF.Round(_glide.Moving ? _glide.Goal : _at);
        if (!_glide.Moving) return false;
        // It stops at the value it is on.
        _glide.Set(_at = _before = Math.Clamp(MathF.Round(_at), _least, _most));
        Say((int)_at);
        return true;
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to)
    {
        if (MathF.Abs(to.X - from.X) > MathF.Abs(to.Y - from.Y)) return false;
        (_held, _grab, _grabAt) = (true, to.Y, _at);
        return true;
    }

    void ITouchGrip.Move(SKPoint to)
    {
        var wanted = _grabAt - (to.Y - _grab) / Notch;
        _at = Math.Clamp(wanted, _least - 0.4f, _most + 0.4f);
        // Past an end the finger does not wind up.
        if (_at != wanted) (_grab, _grabAt) = (to.Y, _at);
        Say(Math.Clamp((int)MathF.Round(_at), _least, _most));
        _board?.Redraw();
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_held) return;
        _held = false;
        // A long range answers a flick with a longer way.
        var gear = MathF.Abs(speed.Y) > 0.6f ? Math.Clamp((_most - _least) / 40f, 1, 8) : 1;
        var on = MathF.Abs(speed.Y) * RestMs < Notch / 2 ? 0 : -speed.Y * RestMs / Notch * gear;
        var to = (int)(cut ? _before : Math.Clamp(MathF.Round(_at + on), _least, _most));
        if (cut) { _glide.Set(to); _at = to; }
        else _glide.Go(_at, to, on == 0 || !MotionSetting.Decorative ? 90 : 380);
        Say(to);
        _board?.Redraw();
    }
}
