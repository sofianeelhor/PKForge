using System.Diagnostics;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// One of the app's short scenes (the evolution, a transfer between games, an arrival at the
/// Poképark) played over a page. It only ever shows what has been written, never
/// delays a write, and any button or tap ends it at once (once there is something to show: see
/// <see cref="Scene.Making"/>). Scenes play only with the Animations
/// setting on Full; one at a time.
/// </summary>
internal sealed class StageOverlay
{
    /// <param name="Length">Its frames, at <see cref="EvolutionScenePaint.FramesPerSecond"/>.</param>
    /// <param name="ScaleFor">The whole step its art pixels are drawn at on a canvas this size.</param>
    /// <param name="Draw">Draws a frame (canvas, width, height, tick, a paint to use); says where the line goes once it shows.</param>
    /// <param name="Line">What the scene says once it has happened.</param>
    /// <param name="Ended">Runs once as it ends or is skipped (its sound stops).</param>
    /// <param name="Release">Frees its art, once nothing paints it any more.</param>
    internal sealed record Scene(int Length, Func<int, int, int> ScaleFor, Func<SKCanvas, int, int, int, SKPaint, EvolutionCaption?> Draw,
        string Line, Action? Ended, Action Release)
    {
        /// <summary>Its frames; a scene that waits for its line may stay longer for a long one.</summary>
        public int Length { get; set; } = Length;

        /// <summary>What it says; known only once <see cref="Making"/> has ended when it waits for it.</summary>
        public string Line { get; set; } = Line;

        /// <summary>
        /// Set when the scene starts while its subject is still being made: it plays up to
        /// <see cref="HoldAt"/> and stays there, the buttons waiting with it, until this gives the
        /// line. Null: there is nothing to show, and the scene goes without a word.
        /// </summary>
        public Task<string?>? Making { get; init; }

        public int HoldAt { get; init; }

        /// <summary>
        /// With <see cref="Making"/>: the scene keeps its own time while it waits, and says by its
        /// <see cref="Length"/> when it is over, once it knows; an empty line then leaves it playing.
        /// </summary>
        public bool SelfTimed { get; init; }

        /// <summary>
        /// Set for a scene that paints the whole page itself, words included, instead of <see cref="Draw"/>:
        /// the canvas, its size, and the seconds since its first picture was there.
        /// </summary>
        public Action<SKCanvas, SKImageInfo, float>? Whole { get; init; }

        /// <summary>The frame from which such a scene has said its line.</summary>
        public int SaidAt { get; set; }

        /// <summary>Every frame since it started, the wait included (the tick stands still on <see cref="HoldAt"/>).</summary>
        public int Beat { get; set; }
    }

    private static StageOverlay? _current;
    private static Task<bool> _running = Task.FromResult(false);

    private readonly Grid _host;
    private readonly Scene _scene;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true, ZIndex = 60 };
    private readonly FrameInvalidator _frame;
    private readonly PadOverlay _buttons;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SKPaint _dot = new() { IsAntialias = false };
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SKSurface? _art;
    private bool _said;
    private bool _done;
    private bool _waiting;
    private bool _begun;
    private int _waited;

    private int Beat => (int)(_clock.Elapsed.TotalSeconds * EvolutionScenePaint.FramesPerSecond);

    /// <summary>Ends with the last scene asked for, the time it takes to get ready included; already ended when none plays.</summary>
    public static Task WhenEnded => _running;

    /// <summary>Ends the scene on screen, if any (the page is leaving).</summary>
    public static void Stop() => _current?.Finish();

    /// <summary>
    /// Plays what <paramref name="prepare"/> makes over <paramref name="host"/> (a page's root grid).
    /// Completes when it has ended, or at once when it does not play: Animations not on Full, the
    /// page gone, or nothing to show (<paramref name="prepare"/> gave null). Says whether it
    /// played: when it did not, the caller says what happened.
    /// </summary>
    public static Task<bool> PlayAsync(Grid host, Func<Task<Scene?>> prepare) => _running = RunAsync(host, prepare);

    private static async Task<bool> RunAsync(Grid host, Func<Task<Scene?>> prepare)
    {
        if (!MotionSetting.Decorative || host.Handler is null) return false;
        Scene? scene;
        // The buttons wait for the scene rather than act on the page under it.
        using var hold = new PadOverlay(() => { }, () => { }, silent: true);
        // A scene is a nicety: whatever goes wrong making one must not fail what it follows.
        try { scene = await prepare(); }
        catch (Exception error)
        {
            AppLog.Error("scene", "A scene could not be made", error);
            return false;
        }
        if (scene is null) return false;
        if (host.Handler is null)
        {
            scene.Ended?.Invoke();
            scene.Release();
            return false;
        }
        _current?.Finish();
        _current = new StageOverlay(host, scene);
        hold.Dispose();
        await _current._ended.Task;
        return true;
    }

    private StageOverlay(Grid host, Scene scene)
    {
        _host = host;
        _scene = scene;
        _frame = new FrameInvalidator(_canvas);
        host.Add(_canvas);
        Grid.SetRowSpan(_canvas, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(_canvas, Math.Max(1, host.ColumnDefinitions.Count));
        _canvas.PaintSurface += Paint;
        _canvas.Touch += Touch;
        // Every button skips it, and none reaches the page while it plays.
        _buttons = new PadOverlay(Skip, Skip, _ => { Skip(); return true; }, silent: true);
        // The scene says it: the page's notice of the same thing does not sit over it.
        foreach (var toast in host.Children.OfType<StatusToast>()) toast.Dismiss();
        if (_scene.Making is { } making) _ = WaitAsync(making);
        else EndOnItsOwn();
    }

    /// <summary>If the screen stops painting (the page left), the scene still gives the buttons back.</summary>
    private void EndOnItsOwn() =>
        _host.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(_scene.Length / (double)EvolutionScenePaint.FramesPerSecond + (_scene.Whole is null ? 0.5 : 3)), Finish);

    private async Task WaitAsync(Task<string?> making)
    {
        _waiting = true;
        string? line = null;
        // Whoever makes it reports what went wrong; the scene only has nothing to show.
        try { line = await making; }
        catch (Exception) { }
        if (_done) return;
        _scene.Line = line ?? "";
        if (line is null) { Finish(); return; }
        if (_scene.SelfTimed)
        {
            _waiting = false;
            foreach (var toast in _host.Children.OfType<StatusToast>()) toast.Dismiss();
            var left = Math.Max(0, _scene.Length - Beat) / (double)EvolutionScenePaint.FramesPerSecond;
            _host.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(left + 3), Finish);
            return;
        }
        _waited = Math.Max(0, Beat - _scene.HoldAt);
        _waiting = false;
        foreach (var toast in _host.Children.OfType<StatusToast>()) toast.Dismiss();
        EndOnItsOwn();
    }

    private void Skip()
    {
        if (_waiting) _buttons.Still(); else Finish();
    }

    private void Touch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (args.ActionType == SKTouchAction.Pressed) Skip();
    }

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var probe = PaintClock.Start();
        PaintFrame(args);
        PaintClock.Stop("Scene", probe);
    }

    private void PaintFrame(SKPaintSurfaceEventArgs args)
    {
        var canvas = args.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (_done) return;
        if (_scene.Whole is { } whole && !_begun)
        {
            // Everything it shows is painted once here: the time begins when that picture is there.
            _begun = true;
            whole(canvas, args.Info, 0);
            _clock.Restart();
            _frame.Request();
            return;
        }
        _scene.Beat = Beat;
        var tick = _waiting && !_scene.SelfTimed ? Math.Min(_scene.Beat, _scene.HoldAt) : _scene.Beat - _waited;
        if (tick >= _scene.Length)
        {
            // Queued, never run inside this paint: taking the view off the page while SkiaSharp
            // is still drawing it frees its bitmap under it (see PortalOverlay).
            _canvas.Dispatcher.Dispatch(Finish);
            return;
        }
        if (_scene.Whole is { } page)
        {
            if (!_waiting) _said |= tick >= _scene.SaidAt;
            page(canvas, args.Info, (float)_clock.Elapsed.TotalSeconds);
            _frame.Request();
            return;
        }
        // Art pixels at a whole step of the screen, drawn small and enlarged with nearest sampling.
        var scale = _scene.ScaleFor(args.Info.Width, args.Info.Height);
        var width = (args.Info.Width + scale - 1) / scale;
        var height = (args.Info.Height + scale - 1) / scale;
        if (_art is null || _art.Canvas.DeviceClipBounds.Width != width || _art.Canvas.DeviceClipBounds.Height != height)
        {
            _art?.Dispose();
            _art = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        }
        if (_art is null) return;
        _art.Canvas.Clear(SKColors.Transparent);
        var caption = _scene.Draw(_art.Canvas, width, height, tick, _dot);
        using (var frame = _art.Snapshot())
            canvas.DrawImage(frame, SKRect.Create(0, 0, width * scale, height * scale), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        if (caption is { } line)
        {
            _said |= line.Shown >= _scene.Line.Length;
            // The same letters in every scene, whatever its art's scale.
            var letters = EvolutionScenePaint.ScaleFor(args.Info.Width, args.Info.Height);
            EvolutionScenePaint.Caption(canvas, line, SKPoint.Empty, scale, _scene.Line, BoxBrowserPage.PixelTypeface(),
                letters >= 4 ? letters - 1 : letters);
        }
        _frame.Request();
    }

    private void Finish()
    {
        if (_done) return;
        _done = true;
        if (_current == this) _current = null;
        _scene.Ended?.Invoke();
        _buttons.Dispose();
        _canvas.PaintSurface -= Paint;
        _canvas.Touch -= Touch;
        _canvas.InputTransparent = true;
        _canvas.IsVisible = false;
        // Skipped before its line was written out: the page's notice says it instead.
        if (!_said && _scene.Line.Length > 0) foreach (var toast in _host.Children.OfType<StatusToast>().ToList()) toast.Show(_scene.Line, NoticeTone.Success);
        // Off the page and freed on the next turn: a touch or paint of this view may still be running.
        _host.Dispatcher.Dispatch(() =>
        {
            _host.Remove(_canvas);
            _scene.Release();
            _art?.Dispose();
            _dot.Dispose();
        });
        _ended.TrySetResult();
    }
}
