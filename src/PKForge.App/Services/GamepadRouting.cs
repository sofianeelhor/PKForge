namespace PKForge.App.Services;

/// <summary>The console's buttons. R3 is a press on the right stick (the cry button where every face button is taken).</summary>
public enum PadButton { A, B, X, Y, Start, L, R, Up, Down, Left, Right, Select, R3 }

/// <summary>A screen that owns the gamepad while visible. Return false to let the system handle the press.</summary>
public interface IPadHandler
{
    bool OnPadButton(PadButton button);
}

/// <summary>
/// A screen where the phone's own Back is not the B button. Everywhere else they are the same; on
/// Home, B stays in PKForge while Back leaves it.
/// </summary>
public interface ISystemBackHandler : IPadHandler
{
    /// <summary>Returns false to let Android go back itself.</summary>
    bool OnSystemBack();
}

/// <summary>A screen that also needs to know when a button is let go (hold gestures).</summary>
public interface IPadReleaseHandler
{
    void OnPadReleased(PadButton button);
}

/// <summary>A screen that reads the analog sticks itself (the Poképark's camera). Values are -1 to 1,
/// past the dead zone, held until the next call; a screen that stops being on top gets zeros.</summary>
public interface IPadStickHandler
{
    void OnStick(float leftX, float leftY, float rightX, float rightY);
}

/// <summary>A screen that reads the right stick only; the left one goes on moving its cursor.</summary>
public interface IPadRightStickHandler
{
    void OnRightStick(float x, float y);
}

/// <summary>
/// A screen where L/R step through boxes or pages: holding a shoulder keeps stepping.
/// Screens where L/R open something stay one press, one action.
/// </summary>
public interface IPadPagingHandler : IPadHandler
{
    /// <summary>False while L/R would write something (moving a held save box), so a hold never repeats a write.</summary>
    bool ShouldersRepeat => true;
}

/// <summary>
/// Routes physical buttons to the top-most visible screen. Pages push themselves in
/// OnAppearing and remove themselves in OnDisappearing, so mapping is always per-screen
/// and never falls through to stale handlers.
/// </summary>
public sealed class GamepadRouter
{
    private readonly List<IPadHandler> _stack = [];

    public void Push(IPadHandler handler)
    {
        // A menu opening over a screen with a stick held: that screen lets go.
        if (_stack.Count > 0 && _stack[^1] != handler && _stack[^1] is IPadStickHandler covered) Guarded(covered, "a stick", () => covered.OnStick(0, 0, 0, 0));
        // A screen that comes back after what it opened is not opening again.
        var known = _stack.Remove(handler) || _heard.TryGetValue(handler, out _);
        _stack.Add(handler);
        if (known || handler is Page) return;
        _heard.Add(handler, handler);
        MenuSounds.Opened(handler);
    }

    // The windows whose opening was heard; one no longer used leaves by itself.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IPadHandler, object> _heard = [];
    private bool _still;

    /// <param name="stays">It steps aside but stays in sight: nothing is heard closing.</param>
    public void Remove(IPadHandler handler, bool stays = false)
    {
        if (handler is IPadStickHandler leaving) Guarded(leaving, "a stick", () => leaving.OnStick(0, 0, 0, 0));
        if (_stack.Remove(handler) && !stays && handler is not Page) MenuSounds.Closed(handler);
    }

    /// <summary>The sticks, to the top-most screen when it reads them; false lets Android turn them into d-pad steps.</summary>
    public bool DispatchStick(float leftX, float leftY, float rightX, float rightY)
    {
        if (_stack.Count > 0 && _stack[^1] is IPadRightStickHandler right) Guarded(right, "the right stick", () => right.OnRightStick(rightX, rightY));
        if (_stack.Count == 0 || _stack[^1] is not IPadStickHandler handler) return false;
        Guarded(handler, "a stick", () => handler.OnStick(leftX, leftY, rightX, rightY));
        return true;
    }

    /// <summary>True when this screen is the one the pad speaks to: nothing is open over it.</summary>
    public bool IsTop(IPadHandler handler) => _stack.Count > 0 && ReferenceEquals(_stack[^1], handler);

    public bool Dispatch(PadButton button)
    {
        if (_stack.Count == 0) return false;
        var screen = _stack[^1];
        _still = false;
        MenuSounds.Pressed(button);
        var taken = Guarded(screen, button.ToString(), () => screen.OnPadButton(button));
        // The cursor's tick: a screen that did not move says so, and one that moves a camera has none.
        if (taken && !_still && button is (PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right)
            && screen is not IPadStickHandler && IsTop(screen)) MenuSounds.Play(MenuSound.Cursor);
        return taken;
    }

    /// <summary>The phone's own Back, key or gesture: B, unless the top-most screen tells them apart.</summary>
    public bool DispatchBack()
    {
        if (_stack.Count == 0 || _stack[^1] is not ISystemBackHandler screen) return Dispatch(PadButton.B);
        MenuSounds.Pressed(PadButton.B);
        return Guarded(screen, "Back", screen.OnSystemBack);
    }

    /// <summary>An answer that fails is logged and told, and counts as taken: Android must not act on the button too.</summary>
    private bool Guarded(object screen, string what, Func<bool> answer)
    {
        try { return answer(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _still = true;
            Views.TouchGuard.Failed("pad", $"{screen.GetType().Name} on {what}", error);
            return true;
        }
    }

    private void Guarded(object screen, string what, Action answer) => Guarded(screen, what, () => { answer(); return true; });

    /// <summary>Said by a screen while it answers a direction: nothing moved, so nothing is heard.</summary>
    public void Still() => _still = true;

    /// <summary>True when the top-most screen pages with L/R (see <see cref="IPadPagingHandler"/>).</summary>
    public bool TopPagesWithShoulders => _stack.Count > 0 && _stack[^1] is IPadPagingHandler { ShouldersRepeat: true };

    /// <summary>Tells the top-most screen a button was released, when it listens for that.</summary>
    public void DispatchRelease(PadButton button)
    {
        if (_stack.Count > 0 && _stack[^1] is IPadReleaseHandler handler)
            Guarded(handler, $"{button} let go", () => handler.OnPadReleased(button));
    }
}
