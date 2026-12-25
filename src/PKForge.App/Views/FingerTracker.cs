using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The touch of the painted screens: <see cref="FingerGesture"/> fed from a canvas, with the long
/// hold and what is under the finger right now. A swipe is never taken for a tap on what it ends on.
/// </summary>
/// <param name="repaint">Called as <see cref="Pressed"/> comes and goes, for a screen that paints it.</param>
internal sealed class FingerTracker(Action? repaint = null)
{
    // How far a tap may drift, in dp: a little more than Android's own 8, thumbs roll on a phone.
    private const float SlopDp = 10f;
    private const int HoldMs = 450;
    private readonly FingerGesture _gesture = new();
    private int _press;

    /// <summary>
    /// A finger rested on this point. True when something took it: the device ticks, the finger's moves
    /// go on as drags and its end is <see cref="FingerResult.Lifted"/>, never a tap. False leaves the press as it was.
    /// </summary>
    public Func<SKPoint, bool>? LongHold { get; init; }

    /// <summary>Where the finger went down, in the canvas's pixels.</summary>
    public SKPoint Start => Point(_gesture.Start);

    /// <summary>Where the finger is, or lifted.</summary>
    public SKPoint At => Point(_gesture.At);

    /// <summary>How far a drag slid since the event before, without the slop at its start.</summary>
    public SKPoint Delta => Point(_gesture.Delta);

    /// <summary>How fast the finger goes, or went as it lifted, in pixels per millisecond.</summary>
    public SKPoint Speed => Point(_gesture.Speed);

    /// <summary>The point pressed right now, while lifting there would be a tap: what to paint as pressed.</summary>
    public SKPoint? Pressed => _gesture.Pressing ? Start : null;

    /// <summary>A finger is down and already past the slop.</summary>
    public bool Moving => _gesture.Moving;

    /// <summary>A long hold took the finger, even if it has lifted since.</summary>
    public bool Held => _gesture.Held;

    /// <summary>The slop in <paramref name="canvas"/>'s pixels.</summary>
    public static float Slop(SKCanvasView canvas) =>
        SlopDp * (canvas.Width > 0 && canvas.CanvasSize.Width > 0 ? (float)(canvas.CanvasSize.Width / canvas.Width) : 2f);

    /// <summary>The slop in the main screen's pixels, for a scroller made before its canvas has a size and for the park.</summary>
    public static float Slop() => SlopDp * (float)Math.Max(1, DeviceDisplay.Current.MainDisplayInfo.Density);

    /// <summary>Feeds one touch event; returns what it means.</summary>
    public FingerResult Handle(SKCanvasView canvas, SKTouchEventArgs args) => Handle(args, Slop(canvas));

    /// <summary>Feeds one touch event of a surface that is no <see cref="SKCanvasView"/> (the lower screen's pages, the park).</summary>
    public FingerResult Handle(SKTouchEventArgs args, float slop)
    {
        args.Handled = true;
        FingerPhase? phase = args.ActionType switch
        {
            SKTouchAction.Pressed => FingerPhase.Down,
            SKTouchAction.Moved => FingerPhase.Move,
            SKTouchAction.Released => FingerPhase.Up,
            SKTouchAction.Cancelled => FingerPhase.Cancel,
            _ => null,
        };
        if (phase is not { } known) return FingerResult.None;
        var before = Pressed;
        var result = _gesture.Handle(args.Id, known, args.Location.X, args.Location.Y, slop, Environment.TickCount64);
        if (known == FingerPhase.Down && _gesture.Pressing && args.Id == _gesture.Finger) WaitForHold();
        if (Pressed != before) repaint?.Invoke();
        return result;
    }

    /// <summary>The point of a tap, for the screens that know nothing else.</summary>
    public SKPoint? Tap(SKCanvasView canvas, SKTouchEventArgs args) => Handle(canvas, args) == FingerResult.Tap ? Start : null;

    /// <summary>Forgets the finger: the rest of its touch does nothing.</summary>
    public void Drop()
    {
        var pressed = Pressed is not null;
        _gesture.Drop();
        if (pressed) repaint?.Invoke();
    }

    private void WaitForHold()
    {
        if (LongHold is not { } hold) return;
        var press = ++_press;
        Dispatcher.GetForCurrentThread()?.DispatchDelayed(TimeSpan.FromMilliseconds(HoldMs), () => TouchGuard.Run("A long press", () =>
        {
            if (press != _press || !_gesture.Pressing || !hold(Start)) return;
            try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); }
            catch (FeatureNotSupportedException) { }
            // The screen may have dropped the finger as it took it.
            if (_gesture.Hold()) repaint?.Invoke();
        }));
    }

    private static SKPoint Point((float X, float Y) at) => new(at.X, at.Y);
}
