namespace PKForge.Domain;

/// <summary>What the finger just did on a painted screen.</summary>
public enum FingerPhase { Down, Move, Up, Cancel }

/// <summary>What a touch event means to the screen.</summary>
public enum FingerResult
{
    /// <summary>Nothing yet, or another finger.</summary>
    None,
    /// <summary>The finger lifted where it landed: act on <see cref="FingerGesture.Start"/>.</summary>
    Tap,
    /// <summary>A drag that ended clearly one way.</summary>
    SwipeLeft, SwipeRight, SwipeUp, SwipeDown,
    /// <summary>The finger slides, by <see cref="FingerGesture.Delta"/> since the event before.</summary>
    Drag,
    /// <summary>The end of a drag that was no swipe, or of a long hold: what was carried is set down.</summary>
    Lifted,
    /// <summary>The system took the touch back: nothing is done, what was carried goes back.</summary>
    Cancelled,
}

/// <summary>
/// Follows one finger from its press to its release and says what it does: a tap when it barely
/// moved, a drag while it slides, a swipe when it went clearly one way. A second finger is ignored,
/// and a touch the system takes back (an edge gesture, a notification) is never a tap.
/// </summary>
public sealed class FingerGesture
{
    /// <summary>A swipe is at least this many times the slop.</summary>
    public const float SwipeSlops = 4f;
    /// <summary>The finger's speed is read over this long; one that rested before it lifted has none.</summary>
    private const long SpeedMs = 100;

    private readonly List<(long Ms, float X, float Y)> _trail = [];
    private (float X, float Y) _from;

    /// <summary>The finger followed, or the last one that was.</summary>
    public long Finger { get; private set; }

    public bool Down { get; private set; }

    /// <summary>It went past the slop; still says so once it has lifted, until the next press.</summary>
    public bool Moved { get; private set; }

    /// <summary>It rested long enough to be a long hold (see <see cref="Hold"/>).</summary>
    public bool Held { get; private set; }

    /// <summary>A finger is down and has gone past the slop.</summary>
    public bool Moving => Down && Moved;

    /// <summary>Lifted now, it would be a tap.</summary>
    public bool Pressing => Down && !Moved && !Held;

    /// <summary>Where the finger went down: what a tap is about, even if it lifts a little beside.</summary>
    public (float X, float Y) Start { get; private set; }

    /// <summary>Where the finger is, or lifted.</summary>
    public (float X, float Y) At { get; private set; }

    /// <summary>How far it slid since the event before. The slop is not in it: nothing jumps as a drag starts.</summary>
    public (float X, float Y) Delta => (At.X - _from.X, At.Y - _from.Y);

    /// <summary>How fast it goes, or went as it lifted, per millisecond.</summary>
    public (float X, float Y) Speed { get; private set; }

    /// <summary>Feeds one touch event. <paramref name="slop"/> is how far a tap may drift, <paramref name="now"/>
    /// the time in milliseconds (only the speed needs it).</summary>
    public FingerResult Handle(long finger, FingerPhase phase, float x, float y, float slop, long now = 0)
    {
        if (phase == FingerPhase.Down)
        {
            // Android numbers the first finger down 0: the end of the touch before was never heard
            // (its screen closed under the finger). That one is called off, and the new one waits for its next press.
            if (Down && finger != Finger) return finger == 0 ? End(FingerResult.Cancelled) : FingerResult.None;
            var lost = Down && (Moved || Held);
            (Finger, Down, Moved, Held, Speed) = (finger, true, false, false, default);
            Start = At = _from = (x, y);
            _trail.Clear();
            _trail.Add((now, x, y));
            return lost ? FingerResult.Cancelled : FingerResult.None;
        }
        if (!Down) return FingerResult.None;
        // Android takes a whole touch back at once, and names one finger only.
        if (phase == FingerPhase.Cancel) return End(FingerResult.Cancelled);
        if (finger != Finger) return FingerResult.None;

        (_from, At) = (At, (x, y));
        if (!Moved && PastSlop(Start.X, Start.Y, x, y, slop) is { } edge) (Moved, _from) = (true, edge);
        if (phase == FingerPhase.Move)
        {
            _trail.Add((now, x, y));
            if (_trail.Count > 16) _trail.RemoveAt(0);
            Speed = SpeedAt(now);
            return Moved ? FingerResult.Drag : FingerResult.None;
        }
        Speed = SpeedAt(now);
        if (Held) return End(FingerResult.Lifted);
        return End(Moved ? Swiped(slop) : FingerResult.Tap);
    }

    /// <summary>The finger has rested long enough: its release is no longer a tap. False when it moved or lifted meanwhile.</summary>
    public bool Hold()
    {
        if (!Pressing) return false;
        return Held = true;
    }

    /// <summary>Forgets the finger: what it was doing is over.</summary>
    public void Drop() => Down = false;

    /// <summary>Where a drag leaves the slop's circle on its way to (<paramref name="x"/>, <paramref name="y"/>): it counts from there. Null inside.</summary>
    public static (float X, float Y)? PastSlop(float startX, float startY, float x, float y, float slop)
    {
        var (dx, dy) = (x - startX, y - startY);
        var far = MathF.Sqrt(dx * dx + dy * dy);
        return far > slop ? (startX + dx * slop / far, startY + dy * slop / far) : null;
    }

    private FingerResult End(FingerResult result)
    {
        Down = false;
        return result;
    }

    private FingerResult Swiped(float slop)
    {
        var (dx, dy) = (At.X - Start.X, At.Y - Start.Y);
        var far = slop * SwipeSlops;
        // A finger that was coming back as it lifted changed its mind.
        bool Back(float way, float speed) => way * speed < 0 && Math.Abs(speed) * SpeedMs > slop;
        if (Math.Abs(dx) >= far && Math.Abs(dx) > 1.5f * Math.Abs(dy) && !Back(dx, Speed.X)) return dx < 0 ? FingerResult.SwipeLeft : FingerResult.SwipeRight;
        if (Math.Abs(dy) >= far && Math.Abs(dy) > 1.5f * Math.Abs(dx) && !Back(dy, Speed.Y)) return dy < 0 ? FingerResult.SwipeUp : FingerResult.SwipeDown;
        return FingerResult.Lifted;
    }

    private (float X, float Y) SpeedAt(long now)
    {
        var first = _trail.FindIndex(at => now - at.Ms <= SpeedMs);
        if (first < 0) return default;
        var (from, to) = (_trail[first], _trail[^1]);
        return to.Ms == from.Ms ? default : ((to.X - from.X) / (to.Ms - from.Ms), (to.Y - from.Y) / (to.Ms - from.Ms));
    }
}
