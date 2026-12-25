using PKForge.App.Services;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// "How do you play?": the same save page twice, cut by a leaning line. Left of it the page with its
/// buttons, right of it the page made for the fingers. A half is touched, or chosen with the pad.
/// </summary>
internal sealed partial class PlayStyleScreen : IPadHandler
{
    private readonly Grid _host;
    private readonly ISpriteService _sprites;
    private readonly GamepadRouter? _router;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly FingerTracker _finger;
    private readonly TaskCompletionSource<PlayStyle?> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private PlayStyle _lit;
    private bool _closed;

    private PlayStyleScreen(Grid host, ISpriteService sprites, PlayStyle lit)
    {
        (_host, _sprites, _lit) = (host, sprites, lit);
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _finger = new FingerTracker(_canvas.InvalidateSurface);
        _canvas.PaintSurface += PaintGuard.Wrap("PlayStyleScreen.Paint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap("PlayStyleScreen.OnTouch", OnTouch);
    }

    /// <param name="lit">The half lit first.</param>
    /// <returns>What the player chose; null when they left without an answer.</returns>
    public static Task<PlayStyle?> ShowAsync(Grid host, ISpriteService sprites, PlayStyle lit)
    {
        var screen = new PlayStyleScreen(host, sprites, lit);
        host.Add(screen._canvas);
        Grid.SetRowSpan(screen._canvas, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(screen._canvas, Math.Max(1, host.ColumnDefinitions.Count));
        screen._router?.Push(screen);
        host.Unloaded += screen.OnHostUnloaded;
        return screen._done.Task;
    }

    private void Close(PlayStyle? answer)
    {
        if (_closed) return;
        _closed = true;
        _host.Unloaded -= OnHostUnloaded;
        _router?.Remove(this);
        _host.Remove(_canvas);
        _page.Free();
        _done.TrySetResult(answer);
    }

    // It is also unloaded while another page stands in front of it: then this one waits with it.
    private void OnHostUnloaded(object? sender, EventArgs args) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (!WidgetLinks.IsOpen(_host)) Close(null);
    });

    public bool OnPadButton(PadButton button)
    {
        // A button takes over from the finger.
        _finger.Drop();
        var was = _lit;
        switch (button)
        {
            case PadButton.Left: _lit = PlayStyle.Handheld; break;
            case PadButton.Right: _lit = PlayStyle.Touch; break;
            case PadButton.A: Close(_lit); return true;
            case PadButton.B: Close(null); return true;
        }
        if (_lit == was) _router?.Still();
        else _canvas.InvalidateSurface();
        return true;
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        if (_finger.Tap(_canvas, args) is { } tap && HalfAt(tap) is { } half) Close(half);
    }
}
