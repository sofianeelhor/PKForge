using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain.Achievements;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// Chooses the color scheme: every theme as a small preview of the box and the editor in its own
/// colors. D-pad moves, A picks, B cancels; tap picks. A theme an achievement unlocks
/// (<see cref="ColorTheme.RewardKey"/>) shows under a flat veil until it is earned, its name
/// replaced by what it asks for ("Have a Gengar", "???" for a secret); A on it says which
/// achievement opens it, in the hint bar's place for a moment, and picks nothing.
/// </summary>
public sealed class ThemePicker : IPadPagingHandler
{
    private const float TileAspect = 100f / 160f;

    private readonly TaskCompletionSource<ColorTheme?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly GamepadRouter? _router;
    private readonly SKCanvasView _canvas;
    private readonly FramePacer _pacer;
    private readonly SKTypeface _face = BoxBrowserPage.PixelTypeface();
    private readonly IReadOnlyList<ColorTheme> _themes = ColorThemes.All;
    private readonly string _currentId;
    private readonly Spring _scroll = new(0);
    // A finger drags and flings the grid; the pad (and a tap) bring the cursor's tile into view.
    private readonly TouchScroller _touchScroll;
    private bool _follow = true;
    private float _maxScroll;
    private float _viewHeight = 1;
    private int _cursor;
    private int _columns = 4;
    private float _density = 1;
    private readonly List<(SKRect Rect, int Index)> _hits = [];
    private (SKRect Rect, PadButton Button)[] _hintHits = [];
    // The short notice A gives on a locked theme, shown in the hint bar's place until it expires.
    private string? _notice;
    private long _noticeUntil;
    private const int NoticeMs = 2800;

    public static Task<ColorTheme?> ShowAsync(Grid host) => TouchMode.On ? ThemeSheet.ShowAsync(host) : new ThemePicker(host)._result.Task;

    private ThemePicker(Grid host)
    {
        _host = host;
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _currentId = ColorTheme.Current.Id;
        _cursor = Math.Max(0, _themes.ToList().FindIndex(theme => theme.Id == _currentId));

        _canvas = new SKCanvasView { EnableTouchEvents = true };
        _canvas.PaintSurface += PaintGuard.Wrap("ThemePicker.Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap("ThemePicker.Touch", Touch);
        _pacer = new FramePacer(new FrameInvalidator(_canvas));
        _touchScroll = new TouchScroller(_canvas.Dispatcher, () => _scroll.Value, offset => { _scroll.Snap(offset); _pacer.Kick(); },
            () => _maxScroll, () => _viewHeight, () => new SKRect(float.MaxValue, 0, float.MaxValue, 1), slop: 10 * (float)Math.Max(1, DeviceDisplay.Current.MainDisplayInfo.Density), grabWidth: 0);
        var window = new Border { Content = _canvas, StrokeThickness = 0, BackgroundColor = Colors.Transparent, Margin = new Thickness(40, 16) };
        _overlay = Kit.AttachOverlay(host, window, () => Close(null));
        _router?.Push(this);
    }

    public bool OnPadButton(PadButton button)
    {
        var was = _cursor;
        var taken = Press(button);
        // The cursor is where it was: no tick.
        if (_cursor == was) _router?.Still();
        return taken;
    }

    private bool Press(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left: Move(_cursor - 1); return true;
            case PadButton.Right: Move(_cursor + 1); return true;
            case PadButton.Up: Move(_cursor >= _columns ? _cursor - _columns : _cursor); return true;
            case PadButton.Down: Move(Math.Min(_themes.Count - 1, _cursor + _columns)); return true;
            case PadButton.A: Choose(_cursor); return true;
            case PadButton.B: Close(null); return true;
            default: return true;
        }
    }

    private void Move(int index)
    {
        _cursor = Math.Clamp(index, 0, _themes.Count - 1);
        _touchScroll.Stop();
        _follow = true;
        _pacer.Kick();
    }

    /// <summary>Picks the theme at <paramref name="index"/>, or says what a locked one asks for.</summary>
    private void Choose(int index)
    {
        var theme = _themes[index];
        if (RewardGate.IsUnlocked(theme))
        {
            Close(theme);
            return;
        }
        _notice = "Locked · " + (RewardGate.Requirement(theme.RewardKey) ?? "an achievement opens it.");
        _noticeUntil = Environment.TickCount64 + NoticeMs;
        _pacer.Kick();
    }

    private void Close(ColorTheme? chosen)
    {
        _router?.Remove(this);
        _host.Remove(_overlay);
        _result.TrySetResult(chosen);
    }

    private void Touch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        // Touch locations arrive in canvas pixels, like the tile rects.
        if (args.ActionType == SKTouchAction.Pressed) _follow = false;
        if (_touchScroll.Handle(args) is not { } point) return;
        foreach (var (rect, button) in _hintHits)
        {
            if (!rect.Contains(point)) continue;
            OnPadButton(button);
            return;
        }
        foreach (var (rect, index) in _hits)
        {
            if (!rect.Contains(point)) continue;
            if (index == _cursor) Choose(index);
            else Move(index);
            return;
        }
    }

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var canvas = args.Surface.Canvas;
        var info = args.Info;
        _scroll.Step(_pacer.Advance(), 300f, 34.6f);
        _density = _canvas.Width > 0 ? info.Width / (float)_canvas.Width : 1;
        _columns = info.Width / _density >= 700 ? 4 : 2;
        canvas.Clear(SKColors.Transparent);
        PksmPaint.Panel(canvas, new SKRect(0, 0, info.Width, info.Height), Pksm.Housing, 10 * _density);

        using var title = new SKFont(_face, 22 * _density);
        using var small = new SKFont(_face, 15 * _density);
        PksmPaint.CenterText(canvas, "Color scheme", 16 * _density, 24 * _density, title, ColorTheme.Current.Bright, Pksm.LogoVoid);

        var hint = 40 * _density;
        var area = new SKRect(0, 44 * _density, info.Width, info.Height - hint);
        var gap = 12 * _density;
        var caption = 22 * _density;
        var tileW = (area.Width - gap * (_columns + 1)) / _columns;
        var tileH = tileW * TileAspect;
        var rowH = tileH + caption + gap;
        var rows = (_themes.Count + _columns - 1) / _columns;

        // Scroll so the cursor's row stays in view (unless a finger moved the grid since).
        var cursorTop = _cursor / _columns * rowH;
        var top = _scroll.Target;
        if (_follow && cursorTop < top) top = cursorTop;
        else if (_follow && cursorTop + rowH > top + area.Height) top = cursorTop + rowH - area.Height + gap;
        _maxScroll = Math.Max(0, rows * rowH + gap - area.Height);
        _viewHeight = area.Height;
        _scroll.Target = Math.Clamp(top, 0, _maxScroll);
        var offset = area.Top + gap * 0.5f - _scroll.Value;

        canvas.Save();
        canvas.ClipRect(area);
        _hits.Clear();
        for (var i = 0; i < _themes.Count; i++)
        {
            var tile = SKRect.Create(gap + i % _columns * (tileW + gap), offset + i / _columns * rowH, tileW, tileH);
            if (tile.Bottom + caption < area.Top || tile.Top > area.Bottom) continue;
            var theme = _themes[i];
            var locked = !RewardGate.IsUnlocked(theme);
            ThemePreviewPaint.Paint(canvas, tile, theme, _face);
            if (locked)
            {
                // A flat veil of the picker's own void: the theme shows through, dim, until it is earned.
                using var veil = new SKPaint { Color = Pksm.LogoVoid.WithAlpha(0xC4), IsAntialias = true };
                canvas.DrawRoundRectPx(tile, tileH * 0.04f, tileH * 0.04f, veil);
            }
            using var border = new SKPaint
            {
                Color = i == _cursor ? Pksm.ShinyGold : Pksm.PanelWhite.WithAlpha(0x50),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = (i == _cursor ? 4 : 1.5f) * _density,
                IsAntialias = true,
            };
            canvas.DrawRoundRectPx(tile, tileH * 0.04f, tileH * 0.04f, border);
            var name = locked ? Hint(theme) : theme.Id == _currentId ? $"{theme.Name} (in use)" : theme.Name;
            PksmPaint.CenterText(canvas, name, tile.MidX, tile.Bottom + caption * 0.6f, small,
                i == _cursor ? Pksm.ShinyGold : locked ? ColorTheme.Current.InkSoft : ColorTheme.Current.Bright, SKColors.Black, SKTextAlign.Center);
            _hits.Add((SKRect.Create(tile.Left, tile.Top, tile.Width, tile.Height + caption), i));
        }
        canvas.Restore();

        var hintBar = new SKRect(0, info.Height - hint, info.Width, info.Height);
        (string, string)[] prompts = [("A", "Choose"), ("B", "Cancel")];
        PksmPaint.HintBar(canvas, hintBar, prompts, small);
        PadButton[] buttons = [PadButton.A, PadButton.B];
        _hintHits = [.. PksmPaint.HintBarHitRects(hintBar, prompts, small).Select((r, i) => (r, buttons[i]))];
        var noticing = _notice is not null && Environment.TickCount64 < _noticeUntil;
        if (noticing)
        {
            // The notice takes the hint bar's place: one flat line, gone after a moment.
            var inset = SKRect.Inflate(hintBar, -6 * _density, -4 * _density);
            using var plate = new SKPaint { Color = Pksm.LogoVoid, IsAntialias = true };
            canvas.DrawRoundRectPx(inset, 6 * _density, 6 * _density, plate);
            using var rim = new SKPaint { Color = Pksm.SelectBorder, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2 * _density };
            canvas.DrawRoundRectPx(inset, 6 * _density, 6 * _density, rim);
            PksmPaint.CenterText(canvas, _notice!, hintBar.MidX, hintBar.MidY, small, Pksm.OnDark(ColorTheme.Current.Bright), SKColors.Black, SKTextAlign.Center);
        }
        else _notice = null;
        _pacer.Continue(!_scroll.Settled || noticing);
    }

    /// <summary>What a locked theme asks for, in its name's place: "???" while its achievement is a secret.</summary>
    internal static string Hint(ColorTheme theme) =>
        AchievementRewards.Find(theme.RewardKey) is { } reward ? reward.Secret ? "???" : reward.Hint : "???";
}
