using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>A menu entry: label plus optional colored glyph badge or image icon - never bare text.
/// <paramref name="Detail"/> is an optional quiet line under the label ("PP 35 → 56");
/// the choice result is still the label.</summary>
/// <param name="Mon">A Pokémon's box icon for the cap, in place of the icon or glyph.</param>
/// <param name="Game">A game's own picture (<see cref="Services.GameIcons"/>) for the cap, before anything else.</param>
public sealed record PadOption(string Label, string? Glyph = null, Color? Accent = null, string? IconPath = null, string? Detail = null, SKImage? Mon = null, SKImage? Game = null);

/// <summary>
/// Every small menu and question, painted by <see cref="PadMenuCard"/>: a card with its title on
/// a plate over the edge, the choices on plates, the cursor's slid out with the ▶. The d-pad
/// moves, A chooses, B leaves; a tap selects and a second tap on the same choice takes it.
/// </summary>
public sealed partial class PadMenu : IPadHandler, IPadSounds
{
    private static readonly Dictionary<string, SKImage?> Icons = [];

    // Icons are tinted with the theme's colours: a new colour scheme starts a fresh cache.
    // The old images are not disposed here: a menu still on screen may be drawing them; once
    // nothing holds them, their finalizer frees them.
    static PadMenu() => ColorTheme.Changed += () => { lock (Icons) Icons.Clear(); };

    private readonly TaskCompletionSource<string?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly PadOption[] _options;
    private readonly PadMenuLine[] _lines;
    private readonly string _title;
    private readonly string? _message;
    private readonly string _leave;
    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly GamepadRouter? _router;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly int _columns;
    // Over the save page the menu is its right panel, not a card.
    private readonly bool _dial;
    private PadMenuHits? _hits;
    private int _index;
    private int _scroll;
    private bool _follow = true;
    private readonly RowTouchScroller _touchScroll;
    private int _messagePage;
    private bool _closed, _calledOff;

    public MenuSound? Opens => QuestionTone.Warns(_message, [.. _options.Select(o => o.Label)]) ? MenuSound.Warning : MenuSound.Open;
    public MenuSound? Closes => _calledOff ? MenuSound.Cancel : MenuSound.Close;

    /// <summary>Shows the menu inside <paramref name="host"/> (a page's root grid) and returns the chosen option or null.</summary>
    public static Task<string?> ShowAsync(Grid host, string title, string? message, params string[] options) =>
        new PadMenu(host, title, message, options.Select(o => new PadOption(o)).ToArray())._result.Task;

    /// <summary>Rich overload: options with glyph badges, accent colors, or image icons.</summary>
    public static Task<string?> ShowAsync(Grid host, string title, string? message, params PadOption[] options) =>
        new PadMenu(host, title, message, options)._result.Task;

    /// <summary>The rich menu with the cursor already on option <paramref name="start"/>: a menu shown
    /// again after a toggle keeps the player's place.</summary>
    public static Task<string?> ShowAtAsync(Grid host, string title, string? message, int start, params PadOption[] options) =>
        new PadMenu(host, title, message, options, start, marks: true)._result.Task;

    /// <summary>The menu with every row in one column, for labels too long to share a row.</summary>
    internal static Task<string?> ShowListAsync(Grid host, string title, string? message, PadOption[] options) =>
        new PadMenu(host, title, message, options, oneColumn: true)._result.Task;

    /// <summary>Two-option confirm box; true when the user picks <paramref name="confirmLabel"/>.</summary>
    public static async Task<bool> ConfirmAsync(Grid host, string title, string? message, string confirmLabel = "OK")
    {
        var choice = await ShowAsync(host, title, message, confirmLabel, "Cancel");
        return choice == confirmLabel;
    }

    private PadMenu(Grid host, string title, string? message, PadOption[] options, int start = 0, bool oneColumn = false, bool marks = false)
    {
        _marks = marks;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        _host = host;
        _title = title;
        _message = message;
        _options = options;
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        // Columns by what the labels need: short labels in a long list share rows.
        var longest = options.Length == 0 ? 0 : options.Max(o => o.Label.Length);
        _dial = SaveDial.Over(host);
        _columns = oneColumn || _touch ? 1 : _dial ? options.Length switch { <= 9 => 1, <= 20 => 2, _ => longest > 16 ? 2 : 3 } : options.Length switch
        {
            <= 4 => 1,
            <= 12 => longest > 24 ? 1 : 2,
            _ => longest > 16 ? 2 : 3,
        };
        _lines = [.. options.Select(o => new PadMenuLine(o.Label, o.Detail, o.Game ?? o.Mon ?? IconOf(o.IconPath), o.IconPath is null && o.Mon is null && o.Game is null ? o.Glyph : null,
            o.Accent is { } accent ? accent.ToSKColor() : null, Mon: o.Mon is not null && o.Game is null, Name: o.Game is null ? o.IconPath : null, Game: o.Game is not null))];
        // B cancels a question, closes a message, and goes back from a menu: the hint says which.
        _leave = options.Any(option => option.Label == "Cancel") ? "Cancel" : options.Length == 1 ? "Close" : "Back";
        _index = Math.Clamp(start, 0, Math.Max(0, options.Length - 1));
        _canvas.PaintSurface += PaintGuard.Wrap("PadMenu.OnPaint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap("PadMenu.OnTouch", OnTouch);
        // A long menu drags and flings a row at a time; a tap still picks.
        _touchScroll = new RowTouchScroller(_canvas.Dispatcher, () => _scroll, row => { _scroll = row; _canvas.InvalidateSurface(); },
            () => _hits is { } h ? (_lines.Length + _columns - 1) / _columns - h.VisibleRows : 0,
            () => _hits is { } h ? RowPitch(h) : 1, at => _hits is { } h && ListBounds(h).Contains(at),
            slop: 10 * (float)Math.Max(1, DeviceDisplay.Current.MainDisplayInfo.Density));
        if (_touch) _board = new(_canvas, _canvas.InvalidateSurface) { Busy = () => _closed };
        _overlay = Kit.AttachOverlay(host, _canvas);
        // The page for the fingers darkens what is under it itself.
        if (_touch) _overlay.Children.RemoveAt(0);
        _router?.Push(this);
        PerfTrace.Log($"menu.open[{options.Length}]", watch);
        PerfTrace.UntilIdle($"menu.open[{options.Length}]", host.Dispatcher);
    }

    /// <summary>A PKSM icon by its semantic name, tinted; null for paths or unknown names.</summary>
    private static SKImage? IconOf(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Contains('/')) return null;
        lock (Icons)
        {
            if (Icons.TryGetValue(name, out var cached)) return cached;
            SKImage? image = null;
            try
            {
                var png = PksmIcons.GetPng(name, PksmIcons.IsNative(name) ? PksmIcons.Native : name == "illegal" ? PksmIcons.Bad : PksmIcons.Cyan);
                using var bitmap = SKBitmap.Decode(png);
                if (bitmap is not null)
                {
                    var bounds = StoragePaint.OpaqueBounds(bitmap, new SKRectI(0, 0, bitmap.Width, bitmap.Height));
                    using var whole = SKImage.FromBitmap(bitmap);
                    image = Kit.SubsetOf(whole, bounds.IsEmpty ? new SKRectI(0, 0, bitmap.Width, bitmap.Height) : bounds);
                }
            }
            catch (Exception) { image = null; }
            Icons[name] = image;
            return image;
        }
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        args.Surface.Canvas.Clear(SKColors.Transparent);
        if (_board is { } board) { board.Paint(args.Surface.Canvas, args.Info, PaintTouch); return; }
        var scene = new PadMenuScene(_title, _message, _lines, _columns, _index, _scroll, _leave, _messagePage);
        _hits = _dial ? SaveDial.PaintAsk(args.Surface.Canvas, args.Info, scene) : PadMenuCard.Paint(args.Surface.Canvas, args.Info, scene);
        // The first paint learns how many rows fit; keep the cursor's row in view. After that
        // only a cursor move does, so a list a finger scrolled stays where it was left.
        if (!_follow) return;
        _follow = false;
        if (KeepInView()) _canvas.InvalidateSurface();
    }

    /// <summary>The choices' area on screen, where a drag scrolls them.</summary>
    private static SKRect ListBounds(PadMenuHits hits)
    {
        if (hits.Lines.Count == 0) return SKRect.Empty;
        var bounds = hits.Lines[0].Rect;
        foreach (var (_, rect) in hits.Lines) bounds.Union(rect);
        return bounds;
    }

    /// <summary>One row's pitch on screen, from two painted rows (one row's height when only one shows).</summary>
    private float RowPitch(PadMenuHits hits)
    {
        if (hits.Lines.Count == 0) return 1;
        var (firstIndex, first) = hits.Lines[0];
        foreach (var (index, rect) in hits.Lines)
        {
            var rows = index / _columns - firstIndex / _columns;
            if (rows > 0) return (rect.Top - first.Top) / rows;
        }
        return first.Height;
    }

    private bool KeepInView()
    {
        if (_hits is not { } hits) return false;
        var row = _index / _columns;
        var scroll = _scroll;
        if (row < scroll) scroll = row;
        else if (row >= scroll + hits.VisibleRows) scroll = row - hits.VisibleRows + 1;
        if (scroll == _scroll) return false;
        _scroll = scroll;
        return true;
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (_board is { } board) { board.Touch(args); return; }
        if (_hits is not { } hits || _touchScroll.Handle(args) is not { } at) return;
        if (hits.Choose.Contains(at)) { Choose(); return; }
        if (hits.Leave.Contains(at) || !hits.Panel.Contains(at)) { Close(null); return; }
        // A message read in pages: a tap on it turns to the next page, round to the first.
        if (hits.MessagePages > 1 && hits.Message.Contains(at)) { TurnPage((_messagePage + 1) % hits.MessagePages); return; }
        foreach (var (index, rect) in hits.Lines)
        {
            if (!rect.Contains(at)) continue;
            if (index == _index) Choose();
            else
            {
                Highlight(index);
                MenuSounds.Play(MenuSound.Cursor);
            }
            return;
        }
    }

    public bool OnPadButton(PadButton button)
    {
        if (_board is { } board)
        {
            // A button takes over from the finger.
            board.Drop();
            _byPad = true;
        }
        switch (button)
        {
            case PadButton.Up: Highlight(_index - _columns); return true;
            case PadButton.Down: Highlight(_index + _columns); return true;
            case PadButton.Left: Highlight(_index - 1); return true;
            case PadButton.Right: Highlight(_index + 1); return true;
            case PadButton.L when _hits is { MessagePages: > 1 }: TurnPage(_messagePage - 1); return true;
            case PadButton.R when _hits is { MessagePages: > 1 }: TurnPage(_messagePage + 1); return true;
            case PadButton.L: Highlight(_index - Math.Max(1, (_hits?.VisibleRows ?? 1) * _columns)); return true;
            case PadButton.R: Highlight(_index + Math.Max(1, (_hits?.VisibleRows ?? 1) * _columns)); return true;
            case PadButton.A: Choose(); return true;
            case PadButton.B: Close(null); return true;
            default: return true; // the menu owns the pad while open
        }
    }

    private void Highlight(int index)
    {
        var to = Math.Clamp(index, 0, Math.Max(0, _options.Length - 1));
        if (to == _index) _router?.Still();
        if (_options.Length == 0) return;
        _index = to;
        _touchScroll.Stop();
        _follow = true;
        KeepInView();
        _canvas.InvalidateSurface();
    }

    private void TurnPage(int page)
    {
        var pages = _hits?.MessagePages ?? 1;
        _messagePage = Math.Clamp(page, 0, pages - 1);
        _canvas.InvalidateSurface();
    }

    private void Choose()
    {
        if (_options.Length > 0) Close(_options[_index].Label);
    }

    private void Close(string? result)
    {
        if (_closed) return;
        _closed = true;
        _calledOff = QuestionTone.CalledOff(result, [.. _options.Select(o => o.Label)]);
        _board?.Free();
        _list?.Free();
        _router?.Remove(this);
        _host.Remove(_overlay);
        _result.TrySetResult(result);
    }
}
