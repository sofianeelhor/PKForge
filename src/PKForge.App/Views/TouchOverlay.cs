using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// A page made for the fingers that covers the one it was opened from until it is closed. A pad plugged in
/// still walks it: a frame goes from one piece to the next.
/// </summary>
internal abstract class TouchOverlay : IPadHandler
{
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly GamepadRouter? _router;
    private readonly PadFrame _frame;
    private bool _busy;

    protected TouchOverlay(Grid host)
    {
        Host = host;
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        Board = new(_canvas, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface)) { Busy = () => _busy || Closed };
        _frame = new(Board);
        _canvas.PaintSurface += PaintGuard.Wrap(GetType().Name, (_, args) => Board.Paint(args.Surface.Canvas, args.Info, a =>
        {
            Paint(a);
            _frame.Paint(a);
        }));
        _canvas.Touch += TouchGuard.Wrap($"{GetType().Name}.Touch", (_, args) => { args.Handled = true; _frame.Hide(); Board.Touch(args); });
    }

    protected Grid Host { get; }
    protected TouchBoard Board { get; }
    protected bool Closed { get; private set; }

    protected abstract void Paint(TouchArt a);

    /// <summary>The way back.</summary>
    protected abstract void Leave();

    /// <summary>A button with a meaning of its own on this page. False: the frame's.</summary>
    protected virtual bool Pressed(PadButton button) => false;

    protected void Open()
    {
        Host.Add(_canvas);
        Grid.SetRowSpan(_canvas, Math.Max(1, Host.RowDefinitions.Count));
        Grid.SetColumnSpan(_canvas, Math.Max(1, Host.ColumnDefinitions.Count));
        StatusToast.RaiseIn(Host);
        _router?.Push(this);
        Host.Unloaded += OnHostUnloaded;
    }

    protected virtual void Close()
    {
        if (Closed) return;
        Closed = true;
        Host.Unloaded -= OnHostUnloaded;
        _router?.Remove(this);
        Host.Remove(_canvas);
        Board.Free();
    }

    // It is also unloaded while another page stands in front of it: then this one waits with it.
    private void OnHostUnloaded(object? sender, EventArgs args) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (!WidgetLinks.IsOpen(Host)) Close();
    });

    /// <summary>What a touch started; nothing else answers until it is done.</summary>
    protected async Task RunAsync(Func<Task> deed)
    {
        if (_busy || Closed) return;
        _busy = true;
        try { await deed(); }
        // Nobody waits for it: said here, or it would be said nowhere.
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException)) { TouchGuard.Failed("touch", GetType().Name, error); }
        finally { _busy = false; }
        if (!Closed) Refresh();
    }

    protected virtual void Refresh() => Board.Redraw();

    public bool OnPadButton(PadButton button)
    {
        // A button takes over from the finger.
        Board.Drop();
        if (_busy || Pressed(button)) return true;
        if (button == PadButton.B) Leave();
        else if (!_frame.Press(button)) _router?.Still();
        return true;
    }
}

/// <summary>
/// The pad on a page made for the fingers: a frame on one of the pieces that answer a touch, moved to the
/// nearest one that way. It shows from the first button on, and goes as a finger comes down.
/// </summary>
internal sealed class PadFrame(TouchBoard board)
{
    private SKPoint? _at;
    private bool _shown;

    private IEnumerable<(TouchHit Hit, SKRect Box)> Pieces()
    {
        if (board.Page is not { } page) yield break;
        var all = new SKRect(0, 0, page.Width, page.Height);
        foreach (var hit in board.Hits)
        {
            if (hit.Act is null) continue;
            var box = SKRect.Intersect(hit.Shape.Bounds, hit.Within is { } within ? SKRect.Intersect(within, all) : all);
            if (box.Width > 6 && box.Height > 6) yield return (hit, box);
        }
    }

    private static SKPoint Middle(SKRect box) => new(box.MidX, box.MidY);

    /// <summary>The piece the frame is on: the one under its place, else the nearest.</summary>
    private (TouchHit Hit, SKRect Box)? On()
    {
        if (_at is not { } at) return null;
        var pieces = Pieces().ToList();
        if (pieces.Count == 0) return null;
        for (var i = pieces.Count - 1; i >= 0; i--) if (pieces[i].Hit.Shape.Contains(at.X, at.Y)) return pieces[i];
        return pieces.MinBy(p => SKPoint.Distance(Middle(p.Box), at));
    }

    public void Hide() => _shown = false;

    /// <summary>False when it stayed where it was.</summary>
    public bool Press(PadButton button)
    {
        if (button == PadButton.A)
        {
            if (!Show()) return true;
            var act = On()?.Hit.Act;
            act?.Invoke();
            board.Redraw();
            return act is not null;
        }
        var (x, y) = button switch { PadButton.Left => (-1, 0), PadButton.Right => (1, 0), PadButton.Up => (0, -1), PadButton.Down => (0, 1), _ => (0, 0) };
        if (x == 0 && y == 0) return false;
        if (!Show() || On() is not { } on) return true;
        var from = Middle(on.Box);
        (TouchHit Hit, SKRect Box)? best = null;
        var least = float.MaxValue;
        foreach (var piece in Pieces())
        {
            var to = Middle(piece.Box);
            var along = (to.X - from.X) * x + (to.Y - from.Y) * y;
            // Beside it that way: a wide one counts from its near side.
            var side = x != 0 ? Gap(on.Box.Top, on.Box.Bottom, piece.Box.Top, piece.Box.Bottom) : Gap(on.Box.Left, on.Box.Right, piece.Box.Left, piece.Box.Right);
            if (along < 4) continue;
            var far = along + side * 4 + (x != 0 ? MathF.Abs(to.Y - from.Y) : MathF.Abs(to.X - from.X) * 0.3f);
            if (far < least) (least, best) = (far, piece);
        }
        if (best is not { } next) return false;
        _at = Inside(next.Hit, next.Box);
        board.Redraw();
        return true;

        static float Gap(float a0, float a1, float b0, float b1) => MathF.Max(0, MathF.Max(a0, b0) - MathF.Min(a1, b1));
    }

    private static SKPoint Inside(TouchHit hit, SKRect box)
    {
        var at = Middle(box);
        for (var k = 0.5f; k > 0; k -= 0.1f)
            if (hit.Shape.Contains(box.Left + box.Width * k, at.Y)) return new(box.Left + box.Width * k, at.Y);
        return at;
    }

    /// <summary>True when it was there already; else it shows, and that is all the button did.</summary>
    private bool Show()
    {
        if (_shown) return true;
        // The way back is the first piece of every page: B does that.
        if (_at is null) _at = Pieces().Skip(1).Select(p => (SKPoint?)Inside(p.Hit, p.Box)).FirstOrDefault();
        _shown = true;
        board.Redraw();
        return false;
    }

    public void Paint(TouchArt a)
    {
        if (!_shown || On() is not { } on) return;
        a.A.Canvas.Save();
        if (on.Hit.Within is { } within) a.A.Canvas.ClipRect(within);
        a.A.Outline(on.Hit.Shape, DialTone.Current.Shade, 5);
        a.A.Outline(on.Hit.Shape, DialTone.Current.Rim, 2);
        a.A.Canvas.Restore();
    }
}
