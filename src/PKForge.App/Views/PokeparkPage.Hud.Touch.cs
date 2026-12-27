using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>The fingers and the sticks: what is under the finger comes first, then the Pokémon, then the park itself.</summary>
public sealed partial class PokeparkPage
{
    // The PKForge statue in the middle of the home park (art pixels): tapping it shows its ranks and the credits.
    private static readonly SKRect StatueArea = new(482, 845, 526, 902);
    // The snowman someone built at the edge of the lava lake, on the volcano.
    private static readonly SKRect SnowmanArea = new(170, 2, 198, 34);

    private const long LongPress = 450;
    private readonly Dictionary<long, SKPoint> _touches = new();
    private SKPoint _touchStart, _pinchMiddle, _dragFrom;
    private long _touchStartTime, _lastMoveTime, _lastTapTime;
    private bool _dragging, _longPressed, _leaning;
    private float _pinchSpread, _speedX, _speedY, _slop = 24;
    // A list let go of on the move: its speed, how far it is into its next line, and the page it runs in.
    private float _runs, _run;
    private (ParkMode, object?, object?) _runsIn;
    private bool _stopped;
    private Action? _downHit;
    private string? _downActor;
    /// <summary>The berry a finger took from the hand.</summary>
    private int? _heldBerry;

    private SKPoint InUnits(SKPoint px) => new(px.X / _pen.Cloth.Unit, px.Y / _pen.Cloth.Unit);
    private ParkPoint OnMap(SKPoint px) { var p = _scene.Camera.ToMap(px.X + _edge, px.Y); return new(p.X, p.Y); }

    /// <summary>Whether a finger on the ground moves the park.</summary>
    private bool CameraFree => _mode is ParkMode.Explore or ParkMode.Photo or ParkMode.Carry;
    private bool Listing => _mode is ParkMode.About or ParkMode.Games or ParkMode.Window || _mode == ParkMode.Park && _page is not null;

    private void OnTouch(SKTouchEventArgs e)
    {
        if (_thumbs) { OnThumb(e); return; }
        var now = Clock;
        var viewport = _scene.Viewport;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _touches[e.Id] = e.Location;
                if (_mode == ParkMode.Watch) Go(ParkMode.Explore);
                if (_touches.Count == 1) Down(e.Location, now);
                else if (_touches.Count == 2)
                {
                    _dragging = true;
                    (_downHit, _downActor, _heldBerry) = (null, null, null);
                    if (_leaning) { _leaning = false; _over = -1; }
                    BeginPinch();
                }
                break;
            case SKTouchAction.Moved:
                if (!_touches.TryGetValue(e.Id, out var last)) break;
                _touches[e.Id] = e.Location;
                if (_touches.Count >= 2)
                {
                    if (!CameraFree && _mode != ParkMode.Throw && _mode != ParkMode.Hide) break;
                    var (middle, spread) = Pinch();
                    viewport.Drag(middle.X - _pinchMiddle.X, middle.Y - _pinchMiddle.Y);
                    if (_pinchSpread > 0) viewport.Pinch(spread / _pinchSpread, middle.X + _edge, middle.Y);
                    _pinchMiddle = middle;
                    break;
                }
                if (_mode == ParkMode.Brush) { Brushing(last, e.Location); _dragging = true; break; }
                if (!_dragging && SKPoint.Distance(e.Location, _touchStart) < _slop) break;
                if (!_dragging) { _dragging = true; _dragFrom = e.Location; }
                Moved(last, e.Location, now);
                break;
            case SKTouchAction.Released:
            case SKTouchAction.Cancelled:
                if (!_touches.Remove(e.Id)) break;
                viewport.EndPinch();
                if (_touches.Count == 1) { _speedX = _speedY = 0; (_downHit, _downActor) = (null, null); break; }
                if (_touches.Count > 1) { BeginPinch(); break; }
                Heard(() => Up(e.Location, now, e.ActionType == SKTouchAction.Cancelled), true);
                break;
        }
    }

    private void Down(SKPoint at, long now)
    {
        _scene.Viewport.Stop();
        _slop = FingerTracker.Slop();
        // A finger on a list still running stops it, and chooses nothing.
        (_stopped, _runs) = (_runs != 0, 0);
        _touchStart = _dragFrom = at;
        _touchStartTime = _lastMoveTime = now;
        _dragging = _longPressed = _leaning = false;
        _speedX = _speedY = 0;
        _heldBerry = null;
        _downHit = _pen.Cloth.Hits.AsEnumerable().Reverse().Where(h => h.Area.Contains(at)).Select(h => h.Tap).FirstOrDefault();
        _downActor = _downHit is null ? ActorAt(at) : null;
        if (_mode != ParkMode.Carry || _downHit is null) return;
        // A berry leaves the hand with the finger that takes it.
        var u = InUnits(at);
        var berry = (int)MathF.Floor((u.X - (_pen.W - 278 + 34 - 13)) / 27);
        if (u.Y < _pen.H - 72 || u.Y > _pen.H - 26 || berry is < 0 or > 4) return;
        _downHit();
        _downHit = null;
        _heldBerry = berry;
    }

    private void Moved(SKPoint last, SKPoint at, long now)
    {
        if (_heldBerry is not null) return;
        var unit = _pen.Cloth.Unit;
        // From a Pokémon, the finger leans toward one of its four blades.
        if (_leaning || _downActor is not null && _mode is ParkMode.Explore or ParkMode.Rose)
        {
            if (!_leaning)
            {
                if (_mode == ParkMode.Explore || _downActor != _aim) Heard(() => Open(_downActor!), false);
                if (_mode != ParkMode.Rose) { _downActor = null; return; }
                _leaning = true;
            }
            var (gx, gy) = ((at.X - _touchStart.X) / unit, (at.Y - _touchStart.Y) / unit);
            _over = MathF.Sqrt(gx * gx + gy * gy) < 22 ? -1 : MathF.Abs(gx) > MathF.Abs(gy) * 1.3f ? gx > 0 ? 1 : 3 : gy > 0 ? 2 : 0;
            return;
        }
        if (_mode == ParkMode.Throw && !_thrown) { var p = OnMap(at); MoveMark(p.X, p.Y); return; }
        if (Listing)
        {
            // A list follows the finger one line at a time.
            var (dx, dy) = ((at.X - _dragFrom.X) / unit, (at.Y - _dragFrom.Y) / unit);
            _speedY = _speedY * .3f + (at.Y - last.Y) / unit / Math.Max(1, now - _lastMoveTime) * .7f;
            _lastMoveTime = now;
            if (MathF.Abs(dy) >= Line)
            {
                var lines = (int)(dy / Line);
                // The line's rest stays under the finger: none is lost on a long drag.
                _dragFrom = new(at.X, _dragFrom.Y + lines * Line * unit);
                for (var i = Math.Abs(lines); i > 0 && Listing && StepLine(dy > 0); i--) { }
            }
            else if (MathF.Abs(dx) >= 60 && _mode != ParkMode.Games) { PressNow(dx > 0 ? PadButton.Left : PadButton.Right); _dragFrom = at; }
            return;
        }
        if (!CameraFree) return;
        float mx = at.X - last.X, my = at.Y - last.Y;
        _scene.Viewport.Drag(mx, my);
        var dt = Math.Max(1, now - _lastMoveTime);
        (_speedX, _speedY) = (_speedX * .3f + mx / dt * .7f, _speedY * .3f + my / dt * .7f);
        _lastMoveTime = now;
    }

    private void Up(SKPoint at, long now, bool cancelled)
    {
        var (hit, actor, held, leaning) = (_downHit, _downActor, _heldBerry, _leaning);
        (_downHit, _downActor, _heldBerry, _leaning) = (null, null, null, false);
        if (leaning)
        {
            var way = _over;
            _over = -1;
            if (way >= 0 && !cancelled) PressNow(way switch { 0 => PadButton.Up, 1 => PadButton.Right, 2 => PadButton.Down, _ => PadButton.Left });
            return;
        }
        if (cancelled || _longPressed || _stopped && !_dragging) return;
        if (held is { } berry)
        {
            if (_dragging && ActorAt(at) is { } id && _scene.Residents.FirstOrDefault(r => r.Id == id) is { } mon)
            {
                Aim(id, true);
                Give(mon, berry, InUnits(at));
            }
            return;
        }
        if (_dragging)
        {
            if (_mode == ParkMode.Throw && !_thrown) PressNow(PadButton.A);
            // Only a finger still moving when it lifts throws the map.
            else if (CameraFree && now - _lastMoveTime < 80) _scene.Viewport.Fling(_speedX, _speedY);
            else if (Listing && now - _lastMoveTime < 80 && MathF.Abs(_speedY) > 0.1f) (_runs, _run, _runAt, _runsIn) = (_speedY, 0, now, (_mode, _page, _window));
            return;
        }
        if (hit is not null) hit();
        else if (now - _touchStartTime < 500) Tap(at, actor, now);
        _lastInput = now;
    }

    private const float Line = 27;
    private long _runAt;

    /// <summary>A list flicked runs on line by line, slower and slower, as the app's lists do.</summary>
    private void StepRun(long now)
    {
        if (_runs == 0) return;
        if (_menuOpen || !Listing || _runsIn != (_mode, _page, _window)) { _runs = 0; return; }
        var passed = Math.Min(50, now - _runAt);
        _runAt = now;
        _run += _runs * passed;
        _runs *= MathF.Pow(0.95f, passed / 16f);
        var up = _runs > 0;
        if (MathF.Abs(_runs) < 0.04f) _runs = 0;
        for (; MathF.Abs(_run) >= Line; _run -= MathF.Sign(_run) * Line)
        {
            // The end of the list, or a page that left: it stops there.
            if (StepLine(up) && _runsIn == (_mode, _page, _window)) continue;
            _runs = 0;
            return;
        }
    }

    /// <summary>One line up or down under a finger; false at the end of the list, where the pad would go round to the other one.</summary>
    private bool StepLine(bool up)
    {
        var (was, row, on) = (MenuCursor, _sel, (_mode, _page, _window));
        Heard(() =>
        {
            Answer(up ? PadButton.Up : PadButton.Down);
            if (on == (_mode, _page, _window) && (up ? _sel > row : _sel < row)) Answer(up ? PadButton.Down : PadButton.Up);
        }, true);
        return !Equals(was, MenuCursor);
    }

    private void Tap(SKPoint at, string? actor, long now)
    {
        var point = OnMap(at);
        switch (_mode)
        {
            case ParkMode.Explore:
                if (_words is not null) { PressNow(PadButton.A); return; }
                if (actor is not null) { Open(actor); _lastTapTime = 0; return; }
                if (StatueArea.Contains(point.X, point.Y)) { Go(ParkMode.Window, new StatueWindow(this, false)); return; }
                if (SnowmanArea.Contains(point.X, point.Y))
                {
                    Speak(null, Random.Shared.Next(10) == 0
                        ? "You lock eyes with the snowman. It looks at you with a sense of pride and fulfillment. You feel that, just for now, things will be okay."
                        : "Just a snowman. Not much to see here.", "Normal");
                    return;
                }
                _keysAt = now;
                if (now - _lastTapTime < 350) { _scene.Viewport.Reset(); _lastTapTime = 0; }
                else _lastTapTime = now;
                break;
            case ParkMode.Rose:
                if (_words is not null) PressNow(PadButton.A);
                else if (actor is not null && actor == _aim) { if (AimedResident is not null) PressNow(PadButton.A); }
                else if (actor is not null) Open(actor);
                else Shut();
                break;
            case ParkMode.Carry:
                if (actor is not null && !ParkLife.IsVisitor(actor)) { Aim(actor, true); PressNow(PadButton.A); }
                else PressNow(PadButton.B);
                break;
            case ParkMode.Throw:
                if (_thrown) break;
                MoveMark(point.X, point.Y);
                PressNow(PadButton.A);
                break;
            case ParkMode.Race:
                if (actor is not null && _scene.Life.Game?.Players.Contains(actor) == true) { _scene.Life.Cheer(actor); _cheeredAt = now; }
                else PressNow(PadButton.A);
                break;
            case ParkMode.Spar or ParkMode.Photo: PressNow(PadButton.A); break;
            case ParkMode.Games or ParkMode.About: PressNow(PadButton.B); break;
            case ParkMode.Park:
                if (_page == PageResidents && actor is not null && !ParkLife.IsVisitor(actor)) { Shut(); Open(actor); }
                else PressNow(PadButton.B);
                break;
        }
    }

    private void BeginPinch()
    {
        _scene.Viewport.BeginPinch();
        (_pinchMiddle, _pinchSpread) = Pinch();
    }

    private (SKPoint Middle, float Spread) Pinch()
    {
        var points = _touches.Values.Take(2).ToArray();
        return (new SKPoint((points[0].X + points[1].X) / 2, (points[0].Y + points[1].Y) / 2), SKPoint.Distance(points[0], points[1]));
    }

    // A finger held still on a Pokémon pats it; held on the grass, it calls the one aimed at.
    private void CheckLongPress(long now)
    {
        if (_touches.Count != 1 || _dragging || _longPressed || _menuOpen || _mode != ParkMode.Explore || _downHit is not null || _thumbs && (_pinching || _finger is null) || now - _touchStartTime < LongPress) return;
        if (_downActor is { } id)
        {
            if (ParkLife.IsVisitor(id)) return;
            _longPressed = true;
            Aim(id, true);
            Pat(id);
            return;
        }
        if (AimedResident is not { } mon) return;
        _longPressed = true;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); }
        catch (FeatureNotSupportedException) { }
        var at = OnMap(_touchStart);
        _called = (at, now);
        var call = _scene.Life.Call(mon.Id, at);
        if (call.Accepted) Deed(ParkDeed.Called, mon.Id);
        Say(mon.Id, call);
    }

    private bool Brushing(SKPoint from, SKPoint to)
    {
        if (_scene.Life.Game is not { Kind: ParkGameKind.Brush, Stage: ParkGameStage.Playing } game || _scene.Life[game.HostId] is not { } host) return false;
        var (a, b) = (OnMap(from), OnMap(to));
        if (MathF.Abs(b.X - host.X) > 18 || b.Y > host.Y + 6 || b.Y < host.Y - 34) return false;
        _scene.Life.Brush(MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)));
        if (MathF.Abs(b.X - a.X) > 0.3f) (_rubbed, _rubbedAt) = (b.X > a.X ? 1 : 3, Clock);
        return true;
    }

    // ── The sticks ─────────────────────────────────────────────────────────

    private SKPoint _stick;
    private int _stickWay = -1;
    private long _stickAt, _stepAt;

    // The left stick glides across the map, gently near the middle and faster as it leans; the right one zooms.
    // Where the camera stands still, the left stick is the four directions.
    public void OnStick(float leftX, float leftY, float rightX, float rightY)
    {
        static float Curve(float value) => value * MathF.Abs(value);
        if ((leftX != 0 || leftY != 0 || rightX != 0 || rightY != 0) && WakeUp()) return;
        lock (_renderGate)
        {
            var moved = leftX != 0 || leftY != 0 || rightY != 0;
            if (moved) (_lastInput, _padHand) = (Clock, true);
            if (moved && _mode == ParkMode.Watch) Go(ParkMode.Explore);
            _stick = new SKPoint(leftX, leftY);
            var free = CameraFree && !_menuOpen;
            _scene.Viewport.Stick(free ? Curve(leftX) : 0, free ? Curve(leftY) : 0, free || _mode is ParkMode.Throw or ParkMode.Hide ? Curve(rightY) : 0);
        }
    }

    private void StepStick(long now)
    {
        var passed = Math.Min(60, now - _stepAt);
        _stepAt = now;
        if (_menuOpen) return;
        var far = MathF.Sqrt(_stick.X * _stick.X + _stick.Y * _stick.Y);
        if (CameraFree)
        {
            // Whoever comes under the middle of the view is the one aimed at.
            _stickWay = -1;
            if (far < 0.05f || _mode == ParkMode.Photo) return;
            var under = ActorAt(new SKPoint(_canvas.CanvasSize.Width / 2 - _edge, _canvas.CanvasSize.Height / 2), 34);
            if (under is not null && under == _aim) _handAt = now;
            else if (under is not null && (_mode != ParkMode.Carry || !ParkLife.IsVisitor(under))) Aim(under, false);
            return;
        }
        if (_mode == ParkMode.Throw)
        {
            if (far > 0.1f && !_thrown) MoveMark(_mark.X + _stick.X * passed * 0.11f, _mark.Y + _stick.Y * passed * 0.11f);
            return;
        }
        var way = far < (_stickWay < 0 ? 0.6f : 0.4f) ? -1 : MathF.Abs(_stick.X) > MathF.Abs(_stick.Y) ? _stick.X > 0 ? 1 : 3 : _stick.Y > 0 ? 2 : 0;
        if (way < 0) { _stickWay = -1; return; }
        if (way == _stickWay && (!Listing || now < _stickAt)) return;
        _stickAt = now + (way == _stickWay ? 110 : 340);
        _stickWay = way;
        PressNow(way switch { 0 => PadButton.Up, 1 => PadButton.Right, 2 => PadButton.Down, _ => PadButton.Left });
    }
}
