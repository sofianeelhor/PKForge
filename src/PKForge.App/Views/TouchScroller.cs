using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// Touch scrolling for the lists drawn on a canvas: drag, a flick that keeps going and slows
/// down, and a scroll thumb you can grab (or tap on its track) to jump through a long list.
/// It works in whatever units the caller measures in (the touch point, the offset and the
/// track share them); a press that neither drags nor grabs the thumb comes back as a tap.
/// The thumb is for touch: it shows when a finger touches the list and fades out shortly
/// after the list stops moving, so pad players never see it.
/// </summary>
internal sealed class TouchScroller
{
    private const float FlingFriction = 0.95f; // velocity kept per 16 ms frame
    private const long ShowMs = 900;  // the thumb stays this long after the last movement
    private const long FadeMs = 300;  // then fades out over this long
    private readonly IDispatcher _dispatcher;
    private readonly Func<float> _offset;
    private readonly Action<float> _scrollTo;
    private readonly Func<float> _max;
    private readonly Func<float> _viewport;
    private readonly Func<SKRect> _track;
    private readonly float _slop;
    private readonly float _grabWidth;
    private readonly Func<SKPoint, bool>? _dragArea;

    private SKPoint _start;
    private float _startOffset;
    private float _grab;
    private bool _dragging;
    private bool _pressing; // a press that has not moved, held nor stopped anything
    private bool _scrolls; // the press started where a drag scrolls
    private bool _stopped; // this press stopped a list still moving: its release is not a tap
    private long? _finger; // the finger followed; another one beside it is ignored
    private readonly List<(long Ms, float Y)> _trail = [];
    private Services.VsyncLoop? _fling;
    private IDispatcherTimer? _fade;
    private float _velocity; // units per ms
    private long _lastActive = long.MinValue / 2;

    /// <param name="track">The scrollbar's track, where the thumb runs.</param>
    /// <param name="slop">How far a finger moves before a press becomes a drag.</param>
    /// <param name="grabWidth">How far left of the track a press still grabs the thumb.</param>
    /// <param name="dragArea">Where a press may start a drag, when the canvas holds more than the list. A finger
    /// that slides from elsewhere scrolls nothing, and is no tap either.</param>
    public TouchScroller(IDispatcher dispatcher, Func<float> offset, Action<float> scrollTo, Func<float> max,
        Func<float> viewport, Func<SKRect> track, float slop, float grabWidth, Func<SKPoint, bool>? dragArea = null)
    {
        _dispatcher = dispatcher;
        _offset = offset;
        _scrollTo = scrollTo;
        _max = max;
        _viewport = viewport;
        _track = track;
        _slop = slop;
        _grabWidth = grabWidth;
        _dragArea = dragArea;
    }

    /// <summary>True while the thumb is held: the caller draws it wider.</summary>
    public bool HoldingThumb { get; private set; }

    /// <summary>How visible the thumb is, 0 to 1: the caller scales its alpha and skips it at 0.</summary>
    public float Visibility
    {
        get
        {
            if (HoldingThumb || _dragging) return 1;
            var idle = Environment.TickCount64 - _lastActive;
            return idle <= ShowMs ? 1 : Math.Clamp(1 - (idle - ShowMs) / (float)FadeMs, 0, 1);
        }
    }

    /// <summary>The point pressed right now, while lifting there would be a tap: what to paint as pressed.
    /// Repaint on each press, move and release to follow it.</summary>
    public SKPoint? Pressed => _pressing ? _start : null;

    /// <summary>Where a list that shows whole rows would come to rest: true when that is where it stands already.
    /// It stops there, or it would look still long before a tap counts again.</summary>
    public Func<float, bool>? Rests { get; init; }

    // A touch or a moving list keeps the thumb shown; once it rests, a timer repaints the fade.
    private void Touched()
    {
        _lastActive = Environment.TickCount64;
        if (_fade is null)
        {
            _fade = _dispatcher.CreateTimer();
            _fade.Interval = TimeSpan.FromMilliseconds(32);
            _fade.Tick += (_, _) =>
            {
                if (Environment.TickCount64 - _lastActive < ShowMs) return;
                _scrollTo(_offset()); // repaint
                if (Visibility <= 0) _fade!.Stop();
            };
        }
        _fade.Start();
    }

    /// <summary>The thumb's rectangle on the track, or empty when the list fits.</summary>
    public SKRect Thumb()
    {
        var max = _max();
        if (max <= 0) return SKRect.Empty;
        var track = _track();
        var viewport = _viewport();
        var length = Math.Max(Math.Min(track.Height, 48 * Math.Max(1, _slop / 8)), track.Height * viewport / (viewport + max));
        var top = track.Top + (track.Height - length) * Math.Clamp(_offset() / max, 0, 1);
        return new SKRect(track.Left, top, track.Right, top + length);
    }

    public void Stop() => _fling?.Stop();

    /// <summary>True while the list still glides after a flick.</summary>
    public bool Gliding => _fling is { IsRunning: true };

    /// <summary>
    /// Feeds one touch event; returns the point of a tap (where a press landed, released without dragging).
    /// A press on a list still gliding only stops it and is not a tap: it would open the row that
    /// happened to pass under the finger.
    /// </summary>
    public SKPoint? Handle(SKTouchEventArgs args)
    {
        if (args.ActionType == SKTouchAction.Pressed)
        {
            // Android numbers the first finger down 0: the end of the touch followed before was never heard.
            if (_finger is { } other && args.Id != other)
            {
                if (args.Id != 0) return null;
                _finger = null;
                return Handle(SKTouchAction.Cancelled, args.Location);
            }
            _finger = args.Id;
        }
        else if (_finger is null) return null;
        // Android takes a whole touch back at once, and names one finger only.
        else if (args.ActionType != SKTouchAction.Cancelled && args.Id != _finger) return null;
        if (args.ActionType is SKTouchAction.Released or SKTouchAction.Cancelled) _finger = null;
        return Handle(args.ActionType, args.Location);
    }

    /// <inheritdoc cref="Handle(SKTouchEventArgs)"/>
    public SKPoint? Handle(SKTouchAction action, SKPoint point)
    {
        var now = Environment.TickCount64;
        switch (action)
        {
            case SKTouchAction.Pressed:
                _scrolls = _dragArea?.Invoke(point) ?? true;
                // A key beside the list did not move under the finger: it answers at once.
                _stopped = Gliding && _scrolls;
                Stop();
                _pressing = !_stopped;
                if (!_scrolls)
                {
                    _start = point;
                    _dragging = false;
                    return null;
                }
                // Only a thumb the player can see is grabbed; a hidden one leaves the press to the list.
                var visible = Visibility > 0;
                Touched();
                _start = point;
                _startOffset = _offset();
                _dragging = false;
                _trail.Clear();
                _trail.Add((now, point.Y));
                var thumb = Thumb();
                if (visible && !thumb.IsEmpty && point.X >= _track().Left - _grabWidth)
                {
                    // On the thumb: hold it where it was taken. On the track: the thumb jumps under the finger.
                    (HoldingThumb, _pressing) = (true, false);
                    _grab = point.Y >= thumb.Top && point.Y <= thumb.Bottom ? point.Y - thumb.Top : thumb.Height / 2;
                    MoveThumb(point.Y);
                }
                return null;
            case SKTouchAction.Moved:
                if (_scrolls) Touched();
                if (HoldingThumb) { MoveThumb(point.Y); return null; }
                // Any move past the slop is a drag: a finger that slid sideways off a row does not choose another.
                if (!_dragging && FingerGesture.PastSlop(_start.X, _start.Y, point.X, point.Y, _slop) is { } edge)
                {
                    (_dragging, _pressing) = (true, false);
                    // It counts from the slop's edge: the list does not jump as it starts to follow.
                    _start = new SKPoint(edge.X, edge.Y);
                }
                if (_dragging && _scrolls)
                {
                    var wanted = _startOffset - (point.Y - _start.Y);
                    var offset = Math.Clamp(wanted, 0, _max());
                    // Past an end the finger does not wind up: on its way back the list follows at once.
                    if (offset != wanted) (_start, _startOffset) = (point, offset);
                    _scrollTo(offset);
                    _trail.Add((now, point.Y));
                    if (_trail.Count > 8) _trail.RemoveAt(0);
                }
                return null;
            case SKTouchAction.Released:
                _pressing = false;
                if (_scrolls) Touched();
                if (HoldingThumb) { HoldingThumb = false; _scrollTo(_offset()); return null; }
                if (_dragging)
                {
                    _dragging = false;
                    if (_scrolls) Fling(now);
                    return null;
                }
                if (_stopped) return null;
                return _start;
            case SKTouchAction.Cancelled:
                HoldingThumb = _dragging = _pressing = false;
                return null;
            default:
                return null;
        }
    }

    private void MoveThumb(float y)
    {
        var track = _track();
        var thumb = Thumb();
        var room = track.Height - thumb.Height;
        if (room <= 0) return;
        var fraction = Math.Clamp((y - _grab - track.Top) / room, 0, 1);
        _scrollTo(fraction * _max());
    }

    private void Fling(long now)
    {
        // The finger's speed over its last ~100 ms; a finger that stopped before lifting does not fling.
        var recent = _trail.Where(t => now - t.Ms <= 100).ToList();
        if (recent.Count < 2 || recent[^1].Ms == recent[0].Ms) return;
        _velocity = -(recent[^1].Y - recent[0].Y) / (recent[^1].Ms - recent[0].Ms);
        if (Math.Abs(_velocity) * 16 < _slop * 0.25f) return;
        // On each screen refresh, by the time that really passed: the glide is even, and as long
        // as it was when a 16 ms timer stepped it.
        _fling ??= new Services.VsyncLoop(elapsed =>
        {
            var target = Math.Clamp(_offset() + _velocity * elapsed, 0, _max());
            _velocity *= MathF.Pow(FlingFriction, elapsed / 16f);
            Touched();
            _scrollTo(target);
            // What is left of the glide, each 16 ms keeping its share of the speed.
            var end = target + _velocity * 16 / (1 - FlingFriction);
            if (Rests?.Invoke(Math.Clamp(end, 0, _max())) == true) return false;
            return !(target <= 0 || target >= _max() || Math.Abs(_velocity) * 16 < _slop * 0.05f);
        });
        _fling.Start();
    }
}

/// <summary>
/// Drag and fling for the painted lists that scroll a whole row at a time (the pad menus,
/// the trainer card, the Hall of Fame): the finger moves a pixel offset through a
/// <see cref="TouchScroller"/> and the list shows the row it rounds to. These lists keep
/// their own scroll marks, so no thumb is drawn or grabbed. A press outside the drag area
/// never scrolls; it comes back as a tap like any other.
/// </summary>
internal sealed class RowTouchScroller
{
    private readonly TouchScroller _scroller;
    private readonly Func<int> _row;
    private readonly Action<int> _setRow;
    private readonly Func<int> _maxRow;
    private readonly Func<float> _rowHeight;
    private float _offset;

    /// <param name="row">The first row shown.</param>
    /// <param name="setRow">Shows another first row (and repaints).</param>
    /// <param name="maxRow">The last first row the list allows.</param>
    /// <param name="rowHeight">One row's pitch, in the touch point's units.</param>
    /// <param name="dragArea">Where a press may start a drag.</param>
    /// <param name="slop">How far a finger moves before a press becomes a drag.</param>
    public RowTouchScroller(IDispatcher dispatcher, Func<int> row, Action<int> setRow, Func<int> maxRow,
        Func<float> rowHeight, Func<SKPoint, bool> dragArea, float slop)
    {
        _row = row;
        _setRow = setRow;
        _maxRow = maxRow;
        _rowHeight = rowHeight;
        // The track sits past any touch, so the thumb is never grabbed.
        _scroller = new TouchScroller(dispatcher, Offset, ScrollTo, () => Math.Max(0, _maxRow()) * Pitch,
            () => Pitch, () => new SKRect(float.MaxValue, 0, float.MaxValue, 1), slop, grabWidth: 0, dragArea)
        { Rests = end => RowAt(end) == _row() };
    }

    private float Pitch => Math.Max(1, _rowHeight());

    private int RowAt(float offset) => Math.Clamp((int)MathF.Round(offset / Pitch), 0, Math.Max(0, _maxRow()));

    // The list moved by itself since the finger (the pad, a jump to a section): it stays where it went.
    // Otherwise the repaint that fades the thumb, a second after a touch, would put the old rows back.
    private float Offset()
    {
        var row = _row();
        if (RowAt(_offset) != row) _offset = row * Pitch;
        return _offset;
    }

    private void ScrollTo(float offset)
    {
        _offset = offset;
        var row = RowAt(offset);
        if (row != _row()) _setRow(row);
    }

    public void Stop() => _scroller.Stop();

    /// <summary>Feeds one touch event; returns the point of a tap (a press released without moving,
    /// on a list that was not gliding).</summary>
    public SKPoint? Handle(SKTouchEventArgs args)
    {
        // A list still gliding keeps its place between two rows; a still one starts from the row it shows.
        if (args.ActionType == SKTouchAction.Pressed && !_scroller.Gliding) _offset = _row() * Pitch;
        return _scroller.Handle(args);
    }
}
