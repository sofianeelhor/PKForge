using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// What is longer than its place on a page whose edges are straight: the finger moves it, throws it, or takes its
/// thumb. The page lays its own rows, from the height <see cref="Lay"/> gives.
/// </summary>
internal sealed class RowSheet(IDispatcher dispatcher) : ITouchGrip
{
    private TouchBoard? _board;
    private TouchScroller? _scroller;
    private object? _who;
    private float _offset, _tall, _top, _bottom, _grab;
    private bool _onThumb, _slim;
    private Func<float, float> _rail = static _ => 0;

    /// <summary>How far down it is; and a place to go to once it is known how long it is.</summary>
    public float Offset => _offset;
    public float? Wanted { get; set; }
    public bool Moves => Most > 0;

    private float View => _bottom - _top;
    private float Most => MathF.Max(0, _tall - View);

    public void Stop() => _scroller?.Stop();

    /// <summary>Goes straight to a place.</summary>
    public void Set(float offset)
    {
        _scroller?.Stop();
        _offset = Math.Clamp(offset, 0, Most);
    }

    /// <summary>What it holds now; returns the height its first row begins at.</summary>
    /// <param name="who">What it is about: another one is read from its top.</param>
    /// <param name="rail">Where its mark stands at a height, or the left of its thumb.</param>
    /// <param name="slim">Only a mark at its side, no thumb to take.</param>
    public float Lay(TouchArt a, object who, float top, float bottom, float tall, Func<float, float> rail, bool slim = true)
    {
        (_board, _top, _bottom, _tall, _rail, _slim) = (a.Board, top, bottom, tall, rail, slim);
        if (!who.Equals(_who))
        {
            _scroller?.Stop();
            (_who, _offset) = (who, 0);
        }
        if (Wanted is { } wanted) (_offset, Wanted) = (wanted, null);
        _offset = Math.Clamp(_offset, 0, Most);
        return top - MathF.Round(_offset * a.P.Unit) / a.P.Unit;
    }

    /// <summary>Paints rows between two heights only, and lets them answer only there.</summary>
    public static void Within(TouchArt a, float top, float bottom, Action<TouchArt> paint)
    {
        var hits = new List<TouchHit>();
        var sight = new SKRect(0, top, a.P.Width, bottom);
        a.A.Canvas.Save();
        a.A.Canvas.ClipRect(sight);
        paint(new TouchArt(a.Board, a.A, a.P, hits, null));
        a.A.Canvas.Restore();
        foreach (var hit in hits)
        {
            a.Add(hit.Moved(0, 0, hit.Within is { } within ? SKRect.Intersect(within, sight) : sight));
            hit.Shape.Dispose();
        }
    }

    /// <summary>Its thumb, and the place a finger moves it from.</summary>
    public void Rail(TouchArt a, ReadOnlySpan<DialPoint> area)
    {
        if (Most <= 0) return;
        var (top, tall) = Thumb();
        var t = DialTone.Current;
        if (_slim) a.A.Plate(TouchPage.Band(_rail, y => _rail(y) + 3, top, top + tall, 0), DialPlate.Flat(t.Light ? t.Edge : t.Rim));
        else
        {
            a.A.Plate(TouchPage.Band(y => _rail(y) + 7, y => _rail(y) + 15, _top + 2, _bottom - 2, 0), DialPlate.Flat(t.Light ? t.Line : t.Shade));
            a.A.Plate(TouchPage.Band(_rail, y => _rail(y) + 22, top, top + tall), DialPlate.Gloss, shadow: true);
            for (var i = -1; i <= 1; i++)
            {
                var y = top + tall / 2 + i * 5;
                a.A.Rect(_rail(y) + 5, y, _rail(y) + 17, y + 1, t.Ink);
            }
        }
        a.Grip(area, this);
    }

    private (float Top, float Tall) Thumb()
    {
        var tall = MathF.Max(MathF.Min(_slim ? 24 : 54, View * 0.7f), (View - 4) * View / MathF.Max(1, _tall));
        return (_top + 2 + (View - 4 - tall) * (Most > 0 ? Math.Clamp(_offset / Most, 0, 1) : 0), tall);
    }

    private void Slide(float y)
    {
        var (_, tall) = Thumb();
        To(Math.Clamp((y - _grab - _top - 2) / MathF.Max(1, View - 4 - tall), 0, 1) * Most);
    }

    private void To(float offset)
    {
        _offset = Math.Clamp(offset, 0, Most);
        _board?.Redraw();
    }

    bool ITouchGrip.Down(SKPoint at)
    {
        if (_board?.Page is not { } p || Most <= 0) return false;
        _scroller ??= new TouchScroller(dispatcher, () => _offset, To, () => Most, () => View, static () => new SKRect(1e6f, 0, 1e6f, 1), Math.Max(4, FingerTracker.Slop() / p.Unit), 0);
        var gliding = _scroller.Gliding;
        // The thumb is wider for the finger than it is painted.
        _onThumb = !_slim && at.X > _rail(at.Y) - 10;
        if (_onThumb)
        {
            _scroller.Stop();
            var (top, tall) = Thumb();
            _grab = at.Y >= top && at.Y <= top + tall ? at.Y - top : tall / 2;
            Slide(at.Y);
            return true;
        }
        _scroller.Handle(SKTouchAction.Pressed, at);
        return gliding;
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to) => _onThumb || MathF.Abs(to.Y - from.Y) >= MathF.Abs(to.X - from.X);

    void ITouchGrip.Move(SKPoint to)
    {
        if (_onThumb) Slide(to.Y);
        else _scroller?.Handle(SKTouchAction.Moved, to);
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_onThumb) _scroller?.Handle(cut ? SKTouchAction.Cancelled : SKTouchAction.Released, at);
        _onThumb = false;
        _board?.Redraw();
    }
}
