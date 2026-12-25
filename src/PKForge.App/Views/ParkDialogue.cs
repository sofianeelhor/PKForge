using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>What a Pokémon of the park says, in a box along the bottom of the screen over the live
/// park, with no scrim. Touch and the pad both drive it.</summary>
public sealed class ParkDialogue : IPadHandler, IPadSounds
{
    // A dialogue is heard by its letters, not its window.
    public MenuSound? Opens => null;
    public MenuSound? Closes => null;

    private readonly Grid _host;
    private readonly SKCanvasView _view = new() { EnableTouchEvents = true, IgnorePixelScaling = false };
    private readonly GamepadRouter? _router;
    private readonly TaskCompletionSource _result = new();
    private readonly Func<SKBitmap?>? _portrait;
    private readonly string _speaker = "", _text = "";
    private readonly IDispatcherTimer _timer;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private SKImage? _portraitImage;
    private SKBitmap? _portraitSource;
    // In design pixels (the screen 1920 wide).
    private SKRect _panel;
    private readonly TalkVoice _voice;
    private (string Page, Talk Talk)? _said;
    private float _unit = 1;
    private bool _revealed, _closed;
    // A dialogue longer than the box is read a page at a time.
    private IReadOnlyList<string> _dialoguePages = [""];
    private (float Width, bool Portrait) _dialogueLayout;
    private int _dialoguePage;
    private long _dialoguePageStart;

    public static Task ShowAsync(Grid host, string speaker, string text, Func<SKBitmap?>? portrait = null, TalkVoice voice = default) =>
        new ParkDialogue(host, portrait, speaker, text, voice)._result.Task;

    private ParkDialogue(Grid host, Func<SKBitmap?>? portrait, string speaker, string text, TalkVoice voice)
    {
        _voice = voice;
        _host = host; _portrait = portrait; _speaker = speaker; _text = text;
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _view.BackgroundColor = Colors.Transparent;
        _view.PaintSurface += PaintGuard.Wrap("ParkDialogue.Paint", Paint);
        _view.Touch += TouchGuard.Wrap("ParkDialogue.Touch", Touch);
        host.Add(_view);
        Grid.SetRowSpan(_view, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(_view, Math.Max(1, host.ColumnDefinitions.Count));
        _timer = host.Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(33);
        // Redrawn while it rises and while its words appear, then a few times a second.
        _timer.Tick += (_, _) =>
        {
            var now = _clock.ElapsedMilliseconds;
            if (now < 300 || !_revealed || now - _lastPaint >= 250) Redraw();
        };
        _timer.Start();
        App.Suspended += Suspended;
        _view.Unloaded += Unloaded;
        _router?.Push(this);
    }

    private long _lastPaint;

    private void Redraw()
    {
        _lastPaint = _clock.ElapsedMilliseconds;
        _view.InvalidateSurface();
    }

    private void Paint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        c.Clear(SKColors.Transparent);
        _unit = e.Info.Width / 1920f;
        c.Save();
        c.Scale(_unit);
        var bottom = e.Info.Height / _unit - ParkPanelPaint.Gap;
        _panel = new SKRect(40, bottom - ParkPanelPaint.DialogueHeight, 1880, bottom);
        // The panel rises into place over its first 150 ms.
        var rise = Services.MotionSetting.Decorative ? Math.Max(0, 1 - _clock.ElapsedMilliseconds / 150f) : 0;
        c.Translate(0, rise * 60);
        var portrait = Portrait();
        // The pages depend on the room the text has: cut again when it changes (the
        // portrait arriving, the window resizing).
        var layout = (_panel.Width, portrait is not null);
        if (layout != _dialogueLayout)
        {
            _dialogueLayout = layout;
            _dialoguePages = ParkPanelPaint.DialoguePages(_panel, _text, layout.Item2);
            _dialoguePage = Math.Min(_dialoguePage, _dialoguePages.Count - 1);
        }
        var page = _dialoguePages[_dialoguePage];
        // With motion off the text is simply there; the arrow below does not blink
        // unless decorative motion is on.
        if (!Services.MotionSetting.Any) _revealed = true;
        // The page is cut in lines, but said in one go.
        if (_said is not { } said || said.Page != page) _said = said = (page, new Talk(page.Replace('\n', ' '), _voice));
        var shown = _revealed ? page.Length : said.Talk.Written(_clock.ElapsedMilliseconds - _dialoguePageStart);
        if (!_revealed) MenuSounds.Say(said.Talk, shown);
        if (shown >= page.Length) _revealed = true;
        ParkPanelPaint.PaintDialogue(c, _panel, _speaker, page[..shown], portrait,
            _revealed && _dialoguePage < _dialoguePages.Count - 1,
            Services.MotionSetting.Decorative ? _clock.ElapsedMilliseconds : 0);
        c.Restore();
    }

    // The portrait changes with the mood: keep one image per bitmap.
    private SKImage? Portrait()
    {
        var bitmap = _portrait?.Invoke();
        if (bitmap is null) return null;
        if (!ReferenceEquals(bitmap, _portraitSource))
        {
            _portraitImage?.Dispose();
            _portraitImage = SKImage.FromBitmap(bitmap);
            _portraitSource = bitmap;
        }
        return _portraitImage;
    }

    private void Touch(object? sender, SKTouchEventArgs e)
    {
        Redraw();
        e.Handled = true;
        if (e.ActionType != SKTouchAction.Released) return;
        Advance();
    }

    // The dialogue's A or tap: show the whole page first, then turn to the next one, and
    // close after the last.
    private void Advance()
    {
        if (!_revealed) _revealed = true;
        else if (_dialoguePage < _dialoguePages.Count - 1)
        {
            _dialoguePage++;
            _dialoguePageStart = _clock.ElapsedMilliseconds;
            _revealed = false;
        }
        else Close();
    }

    public bool OnPadButton(PadButton button)
    {
        Redraw();
        if (button == PadButton.A) Advance();
        else if (button == PadButton.B) Close();
        else _router?.Still();
        return true;
    }

    private void Suspended() => Close();
    private void Unloaded(object? sender, EventArgs e) => Close();

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        _timer.Stop();
        App.Suspended -= Suspended;
        _view.Unloaded -= Unloaded;
        _router?.Remove(this);
        _host.Remove(_view);
        _portraitImage?.Dispose();
        _result.TrySetResult();
    }
}
