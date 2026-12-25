using System.Diagnostics;
using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// A page opened over another one, both screens painted on the art grid with the save page's plates
/// and curves. What it shows, what its keys do and how it moves is each page's own; how it opens and
/// closes, its key bar, touch, the pictures it waits for and its clock are the same in all of them.
/// </summary>
internal abstract partial class DialScreen : IPadPagingHandler, ILowerPage
{
    // The pages open now, the last opened last: the lower screen is that one's.
    private static readonly List<DialScreen> Opened = [];
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private readonly GamepadRouter? _router;
    private readonly SecondScreenState? _second;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly StatusToast _toast = new(foot: true);
    private readonly Grid _overlay;
    private readonly FrameInvalidator _frame;
    private SecondScreenClaim? _claim;
    private bool _closed;

    protected Grid Host { get; }
    protected ISpriteService Sprites { get; }

    /// <summary>A command is running: the buttons and touch wait for it.</summary>
    protected bool Busy { get; private set; }
    protected bool Closed => _closed;

    public event Action? Changed;

    protected DialScreen(Grid host, ISpriteService sprites)
    {
        (Host, Sprites) = (host, sprites);
        var services = IPlatformApplication.Current?.Services;
        _router = services?.GetService<GamepadRouter>();
        _second = services?.GetService<SecondScreenState>();
        _frame = new FrameInvalidator(_canvas);
        (_above, _below) = (new(_frame.Request), new(() => MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke())));
        _canvas.PaintSurface += PaintGuard.Wrap($"{GetType().Name}.Paint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap($"{GetType().Name}.OnTouch", OnTouch);
        _overlay = new Grid { Children = { _canvas, _toast } };
    }

    // ── What a page says of itself ─────────────────────────────────────────

    /// <summary>Paints the page over its grid; the key bar is laid over it afterwards.</summary>
    protected abstract void Paint(ChipArt a);

    /// <summary>Paints the lower screen (413 units across or more) over its grid.</summary>
    protected abstract void PaintLower(ChipArt a);

    /// <summary>The key bar: the artist's glyph and what it does.</summary>
    protected abstract IReadOnlyList<(string Key, string Text)> Keys { get; }

    /// <summary>What the key bar tells at its left; <c>Bad</c>: why something can't be.</summary>
    protected virtual (string Who, string More, bool Bad) Told => ("", "", false);

    protected abstract void Press(PadButton button);

    /// <summary>All that up, down, left and right can change on the page: when it is the same after a press, no tick is heard.</summary>
    protected abstract object CursorState { get; }

    /// <summary>Holding L or R keeps turning the pages.</summary>
    public virtual bool ShouldersRepeat => false;

    /// <summary>The page is about to go.</summary>
    protected virtual void Closing() { }

    // ── Opening and closing ────────────────────────────────────────────────

    protected void Open()
    {
        Host.Add(_overlay);
        Grid.SetRowSpan(_overlay, Math.Max(1, Host.RowDefinitions.Count));
        Grid.SetColumnSpan(_overlay, Math.Max(1, Host.ColumnDefinitions.Count));
        StatusToast.RaiseIn(Host);
        _router?.Push(this);
        Opened.Add(this);
        Host.Unloaded += OnHostUnloaded;
        TouchMode.Changed += StyleChanged;
        if (_second is null) return;
        _second.PageLower = this;
        _claim = _second.Routes.OpenOverlay(SecondScreenOwner.Page);
    }

    /// <summary>Takes the page away; false when it already was.</summary>
    protected bool Shut()
    {
        if (_closed) return false;
        _closed = true;
        _glide?.Stop();
        TouchMode.Changed -= StyleChanged;
        Host.Unloaded -= OnHostUnloaded;
        Closing();
        _router?.Remove(this);
        Opened.Remove(this);
        _claim?.Release();
        if (_second is not null && ReferenceEquals(_second.PageLower, this)) _second.PageLower = Opened.LastOrDefault();
        Host.Remove(_overlay);
        foreach (var kept in _kept.Values) kept.Layer.Free();
        _board?.Free();
        return true;
    }

    /// <summary>The page under this one is gone: it closes, and whoever opened it gets its answer all the same.</summary>
    protected abstract void HostGone();

    // It is also unloaded while another page stands in front of it: then this one waits with it.
    private void OnHostUnloaded(object? sender, EventArgs args) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (!_closed && !WidgetLinks.IsOpen(Host)) HostGone();
    });

    /// <summary>A notice at the left of the key bar.</summary>
    protected void Tell(string text) => Tell(text, StatusNotice.ToneOf(text));

    protected void Tell(string text, NoticeTone tone)
    {
        _waits = false;
        _toast.Show(text, tone);
    }

    // The notice on screen says to wait: it goes with what was waited for.
    private bool _waits;

    /// <summary>Runs a command with the buttons held; what goes wrong is said, never thrown.</summary>
    protected async void Run(Func<Task> command)
    {
        if (Busy || _closed) return;
        Busy = true;
        try { await command(); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("page", $"{GetType().Name} could not do it", error);
            if (!_closed) Tell(ErrorText.Plain(error), NoticeTone.Problem);
        }
        finally { Busy = false; }
        if (_closed) return;
        if (_waits) _toast.Dismiss();
        _waits = false;
        Redraw();
    }

    // ── Motion ─────────────────────────────────────────────────────────────

    private readonly Dictionary<string, (double From, float Seconds)> _plays = new(StringComparer.Ordinal);

    /// <summary>Starts a movement by its name; without decorative motion it is already over.</summary>
    protected void Play(string name, float seconds, float after = 0)
    {
        if (MotionSetting.Decorative) _plays[name] = (Clock.Elapsed.TotalSeconds + after, seconds);
        _frame.Request();
    }

    /// <summary>How far a movement is, 0 to 1; 1 when it is not playing.</summary>
    protected float At(string name)
    {
        if (!_plays.TryGetValue(name, out var play)) return 1;
        return Math.Clamp((float)((Clock.Elapsed.TotalSeconds - play.From) / play.Seconds), 0, 1);
    }

    protected bool Playing(string name) => _plays.ContainsKey(name);

    /// <summary>Ends a movement where it would have ended.</summary>
    protected void Skip(string name) => _plays.Remove(name);

    /// <summary>Set by a page while its lower screen moves too.</summary>
    protected bool LowerMoves { get; set; }

    // ── What it shows changed ──────────────────────────────────────────────

    private int _pictures;
    private Action? _every, _shown;

    // The part being painted now, on the thread that paints it.
    [ThreadStatic] private static Kept? _painting;

    /// <summary>Both screens paint again.</summary>
    protected void Redraw()
    {
        _frame.Request();
        MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
    }

    /// <summary>
    /// A picture came in, on whichever thread: what shows pictures is painted again with it. Asked for while a part
    /// is painted, it is that part's too; the parts that never ask, the words and the keys, stay as they are.
    /// </summary>
    protected Action Arrived
    {
        get
        {
            if (_board is { PaintsPart: true } board) return board.Arrived;
            if (_painting is not { } part) return _every ??= Everything;
            part.Pictured = true;
            return _shown ??= Pictures;
        }
    }

    private void Everything()
    {
        Interlocked.Increment(ref _pictures);
        MainThread.BeginInvokeOnMainThread(() => { if (!_closed) Redraw(); });
    }

    // All of them, not only the part that asked: two that wait for one picture are answered once.
    private void Pictures() => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_closed) return;
        foreach (var kept in _kept.Values)
            if (kept.Pictured) kept.Pictures++;
        _board?.Stir();
        Redraw();
    });

    // ── Pictures ───────────────────────────────────────────────────────────

    /// <summary>A Pokémon's large picture; null while it loads.</summary>
    protected DialBody? Front(SpriteLook look)
    {
        if (!Sprites.TryGetShowdownFront(look, Arrived, out var front)) return null;
        return front is null ? Small(look) : Body(front);
    }

    /// <summary>A Pokémon as one game drew it, or its usual large picture when that game has none; null while it loads.</summary>
    protected DialBody? Front(VersionSprites.Game? game, SpriteLook look)
    {
        if (game is null) return Front(look);
        if (!Sprites.TryGetVersionSprite(game, look, Arrived, out var drawn)) return null;
        return drawn is null ? Front(look) : Body(drawn);
    }

    /// <summary>A Pokémon's box picture; null while it loads.</summary>
    protected DialBody? Small(SpriteLook look)
    {
        if (Sprites.GetSprite(look) is { } icon) return Body(icon);
        Sprites.Warm(look, Arrived);
        return null;
    }

    private static DialBody Body(SKBitmap bitmap) => new(SpriteImages.Of(bitmap), ChipArt.Bounds(bitmap));

    // ── Painting ───────────────────────────────────────────────────────────

    private sealed class Kept
    {
        public readonly ChipLayer Layer = new();
        public List<(SKPath Shape, Action Act)> Taps = [];
        /// <summary>It asked for a picture as it was painted, and how many came since.</summary>
        public bool Pictured;
        public int Pictures;
    }

    private readonly Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private readonly List<(SKPath Shape, Action Act)> _topTaps = [], _lowTaps = [];
    private readonly List<(SKRect Where, DialHit Hit)> _keyHits = [];
    private List<(SKPath Shape, Action Act)> _taps = [];
    private SKImageInfo _info;
    private SKMatrix _base;
    private bool _lower;
    private ChipPage? _page, _lowPage;

    /// <summary>
    /// A part of the page painted once and kept until <paramref name="key"/> or a picture changes.
    /// Everything it depends on goes in the key; its taps are kept with it.
    /// </summary>
    protected void Keep(ChipArt a, string name, object key, Action<ChipArt> paint, SKRect? area = null, SKPaint? ink = null)
    {
        name = _lower ? "low:" + name : name;
        if (!_kept.TryGetValue(name, out var kept)) _kept[name] = kept = new Kept();
        var where = new SKRectI(0, 0, _info.Width, _info.Height);
        if (area is { } part)
        {
            var (u, dy) = (a.Page.Unit, a.Page.Spare);
            where = SKRectI.Intersect(where, new SKRectI((int)MathF.Floor(part.Left * u), (int)MathF.Floor((part.Top + dy) * u), (int)MathF.Ceiling(part.Right * u), (int)MathF.Ceiling((part.Bottom + dy) * u)));
            if (where.Width <= 0 || where.Height <= 0) return;
        }
        var (outer, around) = (_taps, _painting);
        a.Canvas.Save();
        a.Canvas.SetMatrix(_base);
        kept.Layer.Draw(a.Canvas, _info, a.Page, where, (key, kept.Pictures, Volatile.Read(ref _pictures)), art =>
        {
            foreach (var (shape, _) in kept.Taps) shape.Dispose();
            _taps = kept.Taps = [];
            (_painting, kept.Pictured) = (kept, false);
            try { paint(art); }
            finally { (_taps, _painting) = (outer, around); }
        }, ink);
        a.Canvas.Restore();
        // What stands in another part is painted again by it.
        if (kept.Pictured && around is not null) around.Pictured = true;
        // Copies: the lists are emptied each frame, the kept ones stay.
        foreach (var (shape, act) in kept.Taps) outer.Add((new SKPath(shape), act));
    }

    /// <summary>A touch inside a shape does something; what is painted last is touched first.</summary>
    protected void Tap(ReadOnlySpan<DialPoint> shape, Action act) => _taps.Add((DialArt.Path(shape), act));

    /// <summary>The same for a shape already made, which is then the page's to throw away.</summary>
    protected void Tap(SKPath shape, Action act) => _taps.Add((shape, act));

    protected void Tap(SKRect where, Action act)
    {
        var path = new SKPath();
        path.AddRect(where);
        _taps.Add((path, act));
    }

    private static void Forget(List<(SKPath Shape, Action Act)> taps)
    {
        foreach (var (shape, _) in taps) shape.Dispose();
        taps.Clear();
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var c = args.Surface.Canvas;
        c.Clear(DialTone.Current.Page);
        if (_closed) return;
        if (ByTouch) { OnPaintTouch(c, args.Info); Moves(); return; }
        (_info, _base, _lower) = (args.Info, c.TotalMatrix, false);
        var page = _page = new ChipPage(args.Info);
        Forget(_topTaps);
        _taps = _topTaps;
        c.Save();
        page.Enter(c);
        var a = new ChipArt(c, page);
        Keep(a, "ground", 0, art => SaveDial.Ground(art, page));
        Paint(a);
        var (battery, low) = BankChip.BatteryNow();
        var (keys, (who, more, bad)) = (Keys, Told);
        Keep(a, "keys", (string.Join('|', keys.Select(k => k.Key + k.Text)), who, more, bad, battery, low), art =>
        {
            _keyHits.Clear();
            SaveDial.KeyBar(art, new Dial(page), keys, who, more, true, battery, low, _keyHits, bad);
        }, new SKRect(0, 330 + page.Spare, page.Width + 1, 361 + page.Spare));
        Light(a, _above, _topTaps, _keyHits);
        c.Restore();
        Moves();
    }

    // Goes on painting while something moves.
    private void Moves()
    {
        if (_plays.Count == 0) return;
        var now = Clock.Elapsed.TotalSeconds;
        foreach (var (name, play) in _plays.ToArray())
            if (now >= play.From + play.Seconds) _plays.Remove(name);
        // One more after the last movement: everything in its place.
        _frame.Request();
        if (LowerMoves) MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
    }

    void ILowerPage.Paint(SKCanvas canvas, SKImageInfo info)
    {
        if (_closed) return;
        (_info, _base, _lower) = (info, canvas.TotalMatrix, true);
        var page = _lowPage = ChipPage.Lower(info);
        Forget(_lowTaps);
        _taps = _lowTaps;
        canvas.Save();
        page.Enter(canvas);
        var a = new ChipArt(canvas, page);
        Keep(a, "ground", 0, art => SaveDial.Ground(art, page));
        PaintLower(a);
        Light(a, _below, _lowTaps, []);
        canvas.Restore();
        _lower = false;
    }

    /// <summary>What a finger presses lights at once, whatever it does takes to come.</summary>
    private void Light(ChipArt a, FingerTracker finger, List<(SKPath Shape, Action Act)> taps, List<(SKRect Where, DialHit Hit)> keys)
    {
        if (Busy || finger.Pressed is not { } touch) return;
        var at = a.Page.ToArt(touch);
        var t = DialTone.Current;
        var light = (t.Light ? t.GlossTop : SKColors.White).WithAlpha(0x46);
        var lit = new DialPlate(light, light, t.Rim, 1.5f);
        if (KeyAt(keys, at) is { } key)
        {
            var foot = new Dial(a.Page).Foot;
            a.Plate(DialArt.Lean(key.Where.Left + 1, key.Where.Right - 1, foot + 3, foot + 27, 0), lit);
        }
        // A place as large as the page would flash all of it.
        else if (!_stopped && Under(taps, at) is { } tap && tap.Shape.Bounds is var b && b.Width * b.Height < a.Page.Width * 90) a.Plate(tap.Shape, lit);
    }

    // ── The buttons and touch ──────────────────────────────────────────────

    public bool OnPadButton(PadButton button)
    {
        if (_closed || Busy) { _router?.Still(); return true; }
        // A button takes over from the finger: what it held may not be on the page any more.
        LetGo();
        var was = CursorState;
        Press(button);
        if (was.Equals(CursorState)) _router?.Still();
        return true;
    }

    // One finger for each screen; the last to come down is the one followed.
    private readonly FingerTracker _above, _below;
    // A finger is down or its list still glides; the page used its drag; it came down on a list still gliding.
    private bool _touching, _dragged, _stopped;
    // It came down while a command ran: the page may be another one as it lifts.
    private bool _early;

    /// <summary>A finger dragged across the page: from where, to where, and whether it was let go. True when the page used it.</summary>
    protected virtual bool Drag(SKPoint from, SKPoint to, bool ended) => false;

    /// <summary>The same on the lower screen.</summary>
    protected virtual bool DragLow(SKPoint from, SKPoint to, bool ended) => false;

    /// <summary>The finger holds nothing any more: it was let go, or a button, a menu or the system took over.</summary>
    protected virtual void DragOver() { }

    /// <summary>
    /// The finger let go of a list in full swing: whether it would still move if it went on to <paramref name="rest"/>.
    /// While it does, the list gets the same drag as if the finger had gone on, slower and slower.
    /// </summary>
    protected virtual bool GoesOn(SKPoint from, SKPoint rest, bool low) => false;

    /// <summary>The drag is a list's own, after the finger let go of it.</summary>
    protected bool Gliding => _glide is { IsRunning: true };

    /// <summary>How far a finger moves before it drags: a list that follows it leaves that out, or it would jump as it starts.</summary>
    protected float Slack { get; private set; }

    private void LetGo()
    {
        _board?.Drop();
        if (!_touching) return;
        (_touching, _dragged) = (false, false);
        _glide?.Stop();
        _above.Drop();
        _below.Drop();
        DragOver();
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        var own = args;
        if (ByTouch && TouchedAround(ref own)) return;
        Follow(own, _page, false);
        args.Handled = own.Handled;
    }

    void ILowerPage.Touch(SKTouchEventArgs args) => Follow(args, _lowPage, true);

    private void Follow(SKTouchEventArgs args, ChipPage? seen, bool low)
    {
        var (finger, other) = low ? (_below, _above) : (_above, _below);
        var slop = low ? FingerTracker.Slop() : FingerTracker.Slop(_canvas);
        var result = finger.Handle(args, slop);
        if (_closed || seen is not { } page) { LetGo(); return; }
        // A second finger on the same screen is not followed.
        if (args.ActionType == SKTouchAction.Pressed && finger.Pressed == args.Location)
        {
            var glided = Gliding;
            _glide?.Stop();
            other.Drop();
            if (_touching) DragOver();
            (_touching, _dragged, _stopped, _early, Slack) = (true, false, glided, Busy, slop / page.Unit);
            return;
        }
        var (from, to) = (page.ToArt(finger.Start), page.ToArt(finger.At));
        switch (result)
        {
            case FingerResult.None: return;
            case FingerResult.Cancelled: LetGo(); return;
            case FingerResult.Tap:
                LetGo();
                Touched(from, low);
                return;
        }
        if (Busy || _early) { LetGo(); return; }
        // Told once more as it lifts: a quick flick may have had no move of its own.
        _dragged |= Dragged(from, to, false, low);
        if (result == FingerResult.Drag) return;
        if (_dragged && Glides(finger, page, slop, low)) return;
        var used = _dragged;
        if (used) Dragged(from, to, true, low);
        LetGo();
        // Across a page that has nothing for it, a swipe turns what L and R turn.
        if (used || low || result is not (FingerResult.SwipeLeft or FingerResult.SwipeRight) || Keys.All(k => k.Key != "LR")) return;
        OnPadButton(result == FingerResult.SwipeLeft ? PadButton.R : PadButton.L);
    }

    private bool Dragged(SKPoint from, SKPoint to, bool ended, bool low) => low ? DragLow(from, to, ended) : Drag(from, to, ended);

    // ── A list that goes on by itself ──────────────────────────────────────

    // What a list keeps of its speed every 16 ms, and how long it would take to its rest at the speed it has.
    private const float StillFast = 0.95f, RestMs = 312;

    private VsyncLoop? _glide;
    private (SKPoint From, SKPoint At, SKPoint Speed, bool Low) _on;

    private bool Glides(FingerTracker finger, ChipPage page, float slop, bool low)
    {
        var speed = finger.Speed;
        if (MathF.Max(MathF.Abs(speed.X), MathF.Abs(speed.Y)) * 16 < slop * 0.25f) return false;
        _on = (page.ToArt(finger.Start), page.ToArt(finger.At), new(speed.X / page.Unit, speed.Y / page.Unit), low);
        if (!GoesOn(_on.From, Rest(), low)) return false;
        (_glide ??= new VsyncLoop(Glide)).Start();
        return true;
    }

    private SKPoint Rest() => new(_on.At.X + _on.Speed.X * RestMs, _on.At.Y + _on.Speed.Y * RestMs);

    private bool Glide(float elapsed)
    {
        if (!_closed && !Busy)
        {
            var (from, at, speed, low) = _on;
            at += new SKPoint(speed.X * elapsed, speed.Y * elapsed);
            var kept = MathF.Pow(StillFast, elapsed / 16);
            _on = (from, at, new(speed.X * kept, speed.Y * kept), low);
            Dragged(from, at, false, low);
            if (GoesOn(from, Rest(), low)) return true;
        }
        LetGo();
        return false;
    }

    // ── What a tap does ────────────────────────────────────────────────────

    private void Touched(SKPoint at, bool low)
    {
        if (Busy)
        {
            // Never kept for later: the page may be another one by then.
            _toast.Show("Just a moment", NoticeTone.Info);
            _waits = true;
            return;
        }
        if (_early) return;
        if (!low && KeyAt(_keyHits, at) is { } key && ButtonOf(key.Hit) is { } button) { OnPadButton(button); return; }
        // A finger that stops a list only stops it: it would take whatever happened to pass under it.
        if (!_stopped) Under(low ? _lowTaps : _topTaps, at)?.Act();
    }

    /// <summary>A key that goes two ways has two places, its first half told by an index below 0.</summary>
    private static PadButton? ButtonOf(DialHit hit) => hit.Kind switch
    {
        "key:A" => PadButton.A, "key:B" => PadButton.B, "key:X" => PadButton.X, "key:Y" => PadButton.Y, "key:+" => PadButton.Start,
        "key:-" or "key:−" => PadButton.Select, "key:L" => PadButton.L, "key:R" => PadButton.R, "key:R3" => PadButton.R3,
        "key:LR" => hit.Index < 0 ? PadButton.L : PadButton.R,
        "key:◀▶" => hit.Index < 0 ? PadButton.Left : PadButton.Right,
        "key:▲▼" => hit.Index < 0 ? PadButton.Up : PadButton.Down, _ => null,
    };

    private static (SKRect Where, DialHit Hit)? KeyAt(List<(SKRect Where, DialHit Hit)> keys, SKPoint at)
    {
        foreach (var key in keys)
            if (key.Where.Contains(at) && ButtonOf(key.Hit) is not null) return key;
        return null;
    }

    private static (SKPath Shape, Action Act)? Under(List<(SKPath Shape, Action Act)> taps, SKPoint at)
    {
        for (var i = taps.Count - 1; i >= 0; i--)
            if (taps[i].Shape.Contains(at.X, at.Y)) return taps[i];
        return null;
    }
}

/// <summary>A page that is asked for something: it ends with an answer, or without one.</summary>
internal abstract class DialScreen<T>(Grid host, ISpriteService sprites) : DialScreen(host, sprites)
{
    private readonly TaskCompletionSource<T?> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<T?> Completion => _done.Task;

    protected override void HostGone() => Leave();

    protected void Leave(T? answer = default)
    {
        if (Shut()) _done.TrySetResult(answer);
    }
}
