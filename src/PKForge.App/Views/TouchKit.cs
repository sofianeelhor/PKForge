using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// Where things are on a page made for two thumbs: a wheel at each side, what the page is about between
/// them, every edge bent like the wheels. 800 units across and 360 high; a taller screen flattens the
/// wheels and gives its height to the middle, a wider one gives it its width. Its origin is the screen's corner.
/// </summary>
internal sealed class TouchPage
{
    public const float Wide = 800, Tall = 360;
    /// <summary>The least a finger is given, and what stands between two things it can touch.</summary>
    public const float Finger = 42, Gap = 3;

    public TouchPage(SKImageInfo info)
    {
        Chip = ChipPage.Touch(info);
        Height = info.Height / Chip.Unit;
        // How far the screen is on its way from a phone's to a 4:3 tablet's.
        var q = MathF.Max(0, Height - Tall) / 240;
        (Cy, Radius, Rim) = (180 + 145 * q, 300 + 340 * q, 132 + 6 * MathF.Min(1, q));
        Hub = Radius - 89;
        Step = MathF.Asin(MathF.Min(1, (163.4f + 38 * q) / Radius)) * 180 / MathF.PI / 3;
        q = MathF.Min(1, q);
        var extra = MathF.Round(MathF.Max(0, Width - Wide) * 0.5f);
        (Left, Right, Card) = (141 + 6 * q, 445 + 2 * q + extra, 456 + 6 * q + extra);
        (Top, Foot) = (48 + 4 * q, Height - 6 - 4 * q);
    }

    public ChipPage Chip { get; }
    public float Unit => Chip.Unit;
    public float Width => Chip.Width;
    public float Height { get; }

    /// <summary>The wheels: how high their middle is, how far their rim is from it and from the screen's edge, where their slices begin, and how many degrees each of six takes.</summary>
    public float Cy { get; }
    public float Radius { get; }
    public float Rim { get; }
    public float Hub { get; }
    public float Step { get; }

    /// <summary>What stands between the wheels: its sides as on the wheels' middle line, its top and its foot; and where the card at its right begins.</summary>
    public float Left { get; }
    public float Right { get; }
    public float Card { get; }
    public float Top { get; }
    public float Foot { get; }

    /// <summary>How far the left rim stands left of its middle at a height.</summary>
    public float E(float y) => MathF.Sqrt(MathF.Max(0, Radius * Radius - (y - Cy) * (y - Cy))) - Radius;

    /// <summary>The right wheel's side at a height, <paramref name="from"/> units before its rim.</summary>
    public float Before(float y, float from = 0) => Width - Rim - from - E(y);

    public SKPoint At(bool right, float radius, float degrees)
    {
        var a = degrees * MathF.PI / 180;
        var x = Rim - Radius + radius * MathF.Cos(a);
        return new(right ? Width - x : x, Cy + radius * MathF.Sin(a));
    }

    /// <summary>A piece of a wheel between two radii and two angles; the same width of ground on every side of it.</summary>
    public DialPoint[] Slice(bool right, float inner, float outer, float from, float to, float gap = 1.4f, float round = 1.5f)
    {
        const int n = 10;
        var points = new DialPoint[(n + 1) * 2];
        float Off(float r) => MathF.Asin(MathF.Min(1, gap / MathF.Max(1, r))) * 180 / MathF.PI;
        for (var i = 0; i <= n; i++)
        {
            var corner = i is 0 or n ? round : 0;
            var (a, b) = (from + Off(outer), to - Off(outer));
            var p = At(right, outer, a + (b - a) * i / n);
            points[i] = new(p.X, p.Y, corner);
            (a, b) = (from + Off(inner), to - Off(inner));
            p = At(right, inner, b + (a - b) * i / n);
            points[n + 1 + i] = new(p.X, p.Y, corner);
        }
        return points;
    }

    /// <summary>A plate between two edges, each told by its place at a height.</summary>
    public static DialPoint[] Band(Func<float, float> left, Func<float, float> right, float top, float bottom, float round = 2)
    {
        const int n = 14;
        var points = new DialPoint[(n + 1) * 2];
        for (var i = 0; i <= n; i++)
        {
            var y = top + (bottom - top) * i / n;
            points[i] = new(right(y), y, i is 0 or n ? round : 0);
            y = bottom - (bottom - top) * i / n;
            points[n + 1 + i] = new(left(y), y, i is 0 or n ? round : 0);
        }
        return points;
    }

    /// <summary>A plate whose two sides follow the left wheel.</summary>
    public DialPoint[] Bent(float left, float right, float top, float bottom, float round = 2) => Band(y => left + E(y), y => right + E(y), top, bottom, round);

    /// <summary>A plate whose left side follows the left wheel and its right side the right one, <paramref name="before"/> units before its rim.</summary>
    public DialPoint[] Between(float left, float before, float top, float bottom, float round = 2) => Band(y => left + E(y), y => Before(y, before), top, bottom, round);
}

/// <summary>What a thing the finger can touch looks like, and so what it means.</summary>
internal enum TouchLook
{
    /// <summary>It can be touched.</summary>
    Cold,
    /// <summary>The one chosen, or the page's main act: iced, ringed in white.</summary>
    Lit,
    /// <summary>It throws something away.</summary>
    Red,
    /// <summary>It can't be done now.</summary>
    Off,
    /// <summary>It only stands there: dark, without a rim.</summary>
    Read,
}

/// <summary>What a finger can hold and move: a list, a wheel, a drum, a box.</summary>
internal interface ITouchGrip
{
    /// <summary>A finger came down on it. True when that stopped something that still moved: lifting is no tap then.</summary>
    bool Down(SKPoint at);
    /// <summary>The finger moves by now: true when the drag is this grip's, false leaves it to the page (a swipe).</summary>
    bool Take(SKPoint from, SKPoint to);
    void Move(SKPoint to);
    /// <summary>The finger is gone. <paramref name="speed"/> in units a millisecond; <paramref name="cut"/>: it was interrupted, or the drag was not taken: nothing may be done of it.</summary>
    void Let(SKPoint at, SKPoint speed, bool cut);
}

/// <summary>A place that answers the finger, as it was painted.</summary>
internal sealed class TouchHit(SKPath shape, Action? act, object? tag)
{
    public SKPath Shape { get; } = shape;
    public Action? Act { get; } = act;
    /// <summary>What it stands for, for a page that drags something over it.</summary>
    public object? Tag { get; } = tag;
    /// <summary>A finger that rests on it picks it up: what it holds from then on.</summary>
    public Func<SKPoint, ITouchGrip?>? Hold { get; init; }
    public SKRect? Within { get; init; }

    public bool Holds(SKPoint at) => Within?.Contains(at) != false && Shape.Contains(at.X, at.Y);

    public TouchHit Moved(float x, float y, SKRect? within)
    {
        var path = new SKPath(Shape);
        if (x != 0 || y != 0) path.Transform(SKMatrix.CreateTranslation(x, y));
        return new(path, Act, Tag) { Hold = Hold, Within = within ?? Within };
    }
}

/// <summary>
/// A page made for the fingers: the pictures it keeps, what on it answers a touch, and the finger itself.
/// Whatever is painted to be touched registers its own shape as it is painted (<c>TouchArt.Hit</c>),
/// so a touch is always on what the player saw. A tap counts where the finger came down; one that slid,
/// was interrupted or came second is never one.
/// </summary>
internal sealed class TouchBoard
{
    private sealed class Kept
    {
        public readonly ChipLayer Layer = new();
        public List<TouchHit> Hits = [];
        public bool Pictured;
        public int Pictures;
    }

    private readonly SKCanvasView? _canvas;
    private readonly Action _redraw;
    private readonly FingerTracker _finger;
    private readonly Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private readonly List<TouchHit> _hits = [];
    private readonly List<(SKPath Area, ITouchGrip Grip)> _grips = [];
    private Kept? _painting;
    private SKImageInfo _info;
    private SKMatrix _base;
    internal SKMatrix Base => _base;
    /// <summary>A row of a list is being painted: it keeps its own picture.</summary>
    internal bool PaintsRow { get; set; }
    internal bool PaintsPart => _painting is not null || PaintsRow;
    private bool _again;

    /// <param name="canvas">The canvas the page is on; null when it is on the lower screen.</param>
    /// <param name="redraw">Asks for the page to be painted again, from any thread.</param>
    public TouchBoard(SKCanvasView? canvas, Action redraw)
    {
        (_canvas, _redraw) = (canvas, redraw);
        _finger = new(redraw) { LongHold = Held };
    }

    /// <summary>The page can't take a touch now: a command runs. What is touched meanwhile is never kept for later.</summary>
    public Func<bool> Busy { get; init; } = static () => false;

    /// <summary>A finger that went across the page: 1 to what comes next, -1 back.</summary>
    public Action<int>? Swiped { get; set; }

    /// <summary>The page as it was painted last.</summary>
    public TouchPage? Page { get; private set; }

    /// <summary>Where the finger is, in the page's units, while something holds it; else null.</summary>
    public SKPoint? Finger => _taken && Page is { } page ? page.Chip.ToArt(_finger.At) : null;

    public void Redraw() => _redraw();

    // ── Painting ───────────────────────────────────────────────────────────

    public void Paint(SKCanvas c, SKImageInfo info, Action<TouchArt> paint)
    {
        var page = Page = new TouchPage(info);
        (_info, _base, _again) = (info, c.TotalMatrix, false);
        Forget();
        c.Save();
        page.Chip.Enter(c);
        using (Dial.Bend(page.Cy, page.Radius))
        {
            var a = new TouchArt(this, new ChipArt(c, page.Chip), page, _hits, _grips);
            paint(a);
            // What a finger presses lights at once, whatever it does takes to come.
            if (_finger.Pressed is { } touch && !_stopped && !_early && !Busy() && Under(page.Chip.ToArt(touch)) is { Act: not null } hit
                && hit.Shape.Bounds is var b && b.Width * b.Height < page.Width * 90)
            {
                var t = DialTone.Current;
                var light = (t.Light ? t.GlossTop : SKColors.White).WithAlpha(0x46);
                if (hit.Within is { } within) c.ClipRect(within);
                a.A.Plate(hit.Shape, new DialPlate(light, light, t.Rim, 1.5f));
            }
        }
        c.Restore();
        if (_again) _redraw();
    }

    /// <summary>One more picture after this one: something still moves.</summary>
    public void Again() => _again = true;

    private void Forget()
    {
        foreach (var hit in _hits) hit.Shape.Dispose();
        foreach (var (area, _) in _grips) area.Dispose();
        _hits.Clear();
        _grips.Clear();
    }

    /// <summary>The page goes: its pictures too.</summary>
    public void Free()
    {
        Drop();
        foreach (var kept in _kept.Values) kept.Layer.Free();
    }

    internal void Keep(TouchArt outer, string name, object key, Action<TouchArt> paint, SKRect? area, SKPaint? ink, (SKPoint About, float Degrees)? spin = null)
    {
        if (!_kept.TryGetValue(name, out var kept)) _kept[name] = kept = new Kept();
        var (page, c, u) = (outer.P, outer.A.Canvas, outer.P.Unit);
        var where = new SKRectI(0, 0, _info.Width, _info.Height);
        if (area is { } part)
        {
            where = new((int)MathF.Floor(part.Left * u), (int)MathF.Floor(part.Top * u), (int)MathF.Ceiling(part.Right * u), (int)MathF.Ceiling(part.Bottom * u));
            if (spin is null) where = SKRectI.Intersect(where, new(0, 0, _info.Width, _info.Height));
            if (where.Width <= 0 || where.Height <= 0) return;
        }
        var around = _painting;
        c.Save();
        c.SetMatrix(_base);
        if (spin is { } by) c.RotateDegrees(by.Degrees, by.About.X * u, by.About.Y * u);
        kept.Layer.Draw(c, _info, page.Chip, where, (key, kept.Pictures), art =>
        {
            foreach (var hit in kept.Hits) hit.Shape.Dispose();
            kept.Hits = [];
            (_painting, kept.Pictured) = (kept, false);
            try { paint(new TouchArt(this, art, page, kept.Hits, null)); }
            finally { _painting = around; }
        }, ink);
        c.Restore();
        if (kept.Pictured && around is not null) around.Pictured = true;
        foreach (var hit in kept.Hits) outer.Add(hit.Moved(0, 0, null));
    }

    /// <summary>
    /// A picture came in, on whichever thread: what shows pictures is painted again with it. Asked for while a part
    /// is painted, it is that part's too; the parts that never ask stay as they are.
    /// </summary>
    public Action Arrived
    {
        get
        {
            Waits();
            return Came;
        }
    }

    private void Came() => MainThread.BeginInvokeOnMainThread(() =>
    {
        Stir();
        _redraw();
    });

    /// <summary>The part being painted waits for a picture asked for elsewhere: it is painted again at the next <see cref="Stir"/>.</summary>
    internal void Waits()
    {
        Waiting = true;
        if (_painting is { } part) part.Pictured = true;
    }

    /// <summary>Set as a part asks for a picture that isn't there yet; and how many times some came in.</summary>
    internal bool Waiting { get; set; }
    internal int Stirred { get; private set; }

    /// <summary>Pictures came in: the parts that waited for one are painted again.</summary>
    public void Stir()
    {
        Stirred++;
        foreach (var kept in _kept.Values)
            if (kept.Pictured) kept.Pictures++;
    }

    // ── Motion ─────────────────────────────────────────────────────────────

    // ── The finger ─────────────────────────────────────────────────────────

    private ITouchGrip? _grip;
    private Action? _act;
    // The finger's drag belongs to the grip; it came down on something that still moved; or while a command ran.
    private bool _taken, _moved, _stopped, _early;

    private TouchHit? Under(SKPoint at)
    {
        for (var i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Holds(at)) return _hits[i];
        return null;
    }

    /// <summary>What stands under a point, for a page that carries something over it.</summary>
    public object? TagAt(SKPoint at) => Under(at)?.Tag;

    /// <summary>One of the page's pieces is under a point of the screen, in its pixels.</summary>
    internal bool Answers(SKPoint at) => Page is { } page && Under(page.Chip.ToArt(at)) is not null;

    /// <summary>What answers a finger now, for a check of the page.</summary>
    internal IReadOnlyList<TouchHit> Hits => _hits;

    public void Touch(SKTouchEventArgs args)
    {
        var result = _canvas is null ? _finger.Handle(args, FingerTracker.Slop()) : _finger.Handle(_canvas, args);
        if (Page is not { } page) { Drop(); return; }
        // Only the finger that is followed: a second one beside it changes nothing.
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed == args.Location)
        {
            LetGo(default, true);
            (_moved, _stopped, _early) = (false, false, Busy());
            if (_early) return;
            var at = page.Chip.ToArt(_finger.Start);
            // What was on the page as the finger came down, whatever is painted there as it lifts.
            _act = Under(at)?.Act;
            for (var i = _grips.Count - 1; i >= 0 && _grip is null; i--)
                if (_grips[i].Area.Contains(at.X, at.Y)) _grip = _grips[i].Grip;
            _stopped = _grip?.Down(at) == true;
            return;
        }
        if (result == FingerResult.None) return;
        if (result == FingerResult.Cancelled || Busy() || _early) { LetGo(default, true); _act = null; return; }
        if (result == FingerResult.Tap)
        {
            var act = _stopped ? null : _act;
            LetGo(page.Chip.ToArt(_finger.At), false);
            _act = null;
            act?.Invoke();
            _redraw();
            return;
        }
        var (from, to) = (page.Chip.ToArt(_finger.Start), page.Chip.ToArt(_finger.At));
        // Told as it lifts too: a quick flick may have had no move of its own.
        if (!_moved && !_taken)
        {
            (_moved, _act) = (true, null);
            if (_grip is { } wanted && !(_taken = wanted.Take(from, to))) { wanted.Let(to, default, true); _grip = null; }
        }
        if (_taken) _grip?.Move(to);
        if (result == FingerResult.Drag) return;
        var used = _taken;
        LetGo(to, false);
        if (used || result is not (FingerResult.SwipeLeft or FingerResult.SwipeRight)) return;
        Swiped?.Invoke(result == FingerResult.SwipeLeft ? 1 : -1);
    }

    private bool Held(SKPoint device)
    {
        if (Page is not { } page || Busy() || _early || _stopped) return false;
        var at = page.Chip.ToArt(device);
        if (Under(at)?.Hold?.Invoke(at) is not { } grip) return false;
        _grip?.Let(at, default, true);
        (_grip, _taken, _act) = (grip, true, null);
        grip.Down(at);
        return true;
    }

    private void LetGo(SKPoint at, bool cut)
    {
        var grip = _grip;
        (_grip, _taken) = (null, false);
        var u = Page?.Unit ?? 3;
        grip?.Let(at, new(_finger.Speed.X / u, _finger.Speed.Y / u), cut);
    }

    /// <summary>A button, a menu or the page itself takes over from the finger: nothing comes of what it did so far.</summary>
    public void Drop()
    {
        _finger.Drop();
        _act = null;
        LetGo(default, true);
    }
}

/// <summary>What a page made for the fingers is painted with. Everything it paints to be touched it also registers.</summary>
internal sealed partial class TouchArt(TouchBoard board, ChipArt art, TouchPage page, List<TouchHit> hits, List<(SKPath, ITouchGrip)>? grips)
{
    public TouchBoard Board => board;
    public ChipArt A => art;
    public TouchPage P => page;
    private static DialTone T => DialTone.Current;

    /// <summary>How several are chosen at once, on every page that has boxes.</summary>
    public const string SlideHint = "Slide a finger to choose several";

    internal void Add(TouchHit hit) => hits.Add(hit);

    /// <summary>
    /// A part of the page painted once and kept until <paramref name="key"/> or a picture changes: everything it
    /// depends on goes in the key. What it registers to be touched is kept with it.
    /// </summary>
    public void Layer(string name, object key, Action<TouchArt> paint, SKRect? area = null, SKPaint? ink = null) => board.Keep(this, name, key, paint, area, ink);

    /// <summary>The same, laid down turned about a wheel's middle; its area may go past the screen, for what turns into sight.</summary>
    public void Spun(string name, object key, Action<TouchArt> paint, SKRect area, SKPoint about, float degrees) =>
        board.Keep(this, name, key, paint, area, null, (about, degrees));

    /// <summary>A touch inside a shape does something; what is painted last is touched first.</summary>
    /// <param name="hold">A finger that rests there picks something up: what it holds from then on.</param>
    public void Hit(ReadOnlySpan<DialPoint> shape, Action? act, object? tag = null, Func<SKPoint, ITouchGrip?>? hold = null) =>
        hits.Add(new(DialArt.Path(shape), act, tag) { Hold = hold });

    public void Hit(SKRect where, Action? act, object? tag = null, Func<SKPoint, ITouchGrip?>? hold = null)
    {
        var path = new SKPath();
        path.AddRect(where);
        hits.Add(new(path, act, tag) { Hold = hold });
    }

    /// <summary>A place where a finger that moves holds something. Only on the page itself, not in a <see cref="Layer"/>.</summary>
    public void Grip(ReadOnlySpan<DialPoint> area, ITouchGrip grip) =>
        (grips ?? throw new InvalidOperationException("A grip belongs to the page, not to a part that is kept.")).Add((DialArt.Path(area), grip));

    /// <summary>What was painted so far answers no more: something stands over it.</summary>
    public void Cover(float dark = 0.62f)
    {
        foreach (var hit in hits) hit.Shape.Dispose();
        hits.Clear();
        grips?.Clear();
        if (dark <= 0) return;
        var night = new SKColor(4, 8, 22, (byte)(255 * dark));
        ScreenEdge.Veil(night);
        art.Rect(0, 0, page.Width + 1, page.Height + 1, night);
    }
}
