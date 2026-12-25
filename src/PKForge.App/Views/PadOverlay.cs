using PKForge.App.Services;

namespace PKForge.App.Views;

/// <summary>
/// Makes any modal overlay gamepad-safe. While it is alive it owns the top of the
/// <see cref="GamepadRouter"/>, so buttons can never leak to the page underneath (which
/// was popping the page or moving the hidden box cursor). By default B cancels, A
/// confirms, and every other button is swallowed; a handler can intercept first (e.g. a
/// numeric spinner using Up/Down). Dispose on close to hand the pad back.
/// </summary>
public sealed class PadOverlay : IPadHandler, IPadSounds, IDisposable
{
    private readonly bool _silent;

    public MenuSound? Opens => _silent ? null : MenuSound.Open;
    public MenuSound? Closes => _silent ? null : MenuSound.Close;

    private readonly GamepadRouter? _router;
    private readonly Action _cancel;
    private readonly Action _confirm;
    private readonly Func<PadButton, bool>? _intercept;
    private bool _released;

    /// <param name="silent">It only holds the pad: no window opens or closes for the player.</param>
    public PadOverlay(Action cancel, Action confirm, Func<PadButton, bool>? intercept = null, bool silent = false)
    {
        _silent = silent;
        _cancel = cancel;
        _confirm = confirm;
        _intercept = intercept;
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _router?.Push(this);
    }

    public bool OnPadButton(PadButton button)
    {
        if (_intercept is not null && _intercept(button)) return true;
        switch (button)
        {
            case PadButton.B: _cancel(); return true;
            case PadButton.A: _confirm(); return true;
            default: Still(); return true; // swallow everything so nothing reaches the page beneath
        }
    }

    /// <summary>For a handler that took a direction and moved nothing: no tick is heard.</summary>
    public void Still() => _router?.Still();

    public void Dispose()
    {
        if (_released) return;
        _released = true;
        _router?.Remove(this);
    }
}
