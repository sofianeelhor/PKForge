using System.Diagnostics;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// Every box at a glance, painted by <see cref="BankOverviewPaint"/>: what the Bank's overview
/// and a save's box manager share. The d-pad walks the cards and wraps, L/R page, A opens a box,
/// Y (or a long press) picks one up to carry it, X switches between moving and swapping while
/// it is held and opens the box menu otherwise. The two differ in where the boxes come from and
/// in what a drop writes.
/// </summary>
public abstract class BoxOverview : IPadPagingHandler
{
    protected enum Carry { None, Move, Swap }

    private readonly Grid _overlay;
    private readonly GamepadRouter? _router;
    private readonly SKCanvasView _canvas;
    private readonly FrameInvalidator _frame;
    private readonly SKTypeface _face = BoxBrowserPage.PixelTypeface();
    private readonly SKImage? _padlock;

    private BankOverviewCard?[] _cards = [];
    private Carry _carry;
    private bool _dragging;

    // The scroll, in design pixels. With full motion it eases to its target in a few frames
    // (no spring, no overshoot); otherwise it jumps there.
    private float _scroll;
    private float _scrollFrom;
    private float _scrollTo;
    private readonly Stopwatch _scrollClock = new();
    private const float ScrollMs = 110f;

    private BankOverviewLayout? _layout;
    private BankOverviewHits? _hits;
    private IReadOnlyList<(string Key, string Label, PadButton Button)> _prompts = [];

    // Touch: a long press lifts the card under the finger; dragging then moves the cursor.
    private SKPoint? _pressAt;
    private bool _scrolling;
    private float _scrollStart;
    private int _followed = -1;
    private IDispatcherTimer? _longPress;

    protected BoxOverview(Grid host, ISpriteService sprites)
    {
        Host = host;
        Sprites = sprites;
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _canvas = new SKCanvasView { EnableTouchEvents = true };
        _canvas.PaintSurface += PaintGuard.Wrap("BoxOverview.Paint", Paint);
        _canvas.Touch += Touch;
        _frame = new FrameInvalidator(_canvas);
        using (var padlock = SKBitmap.Decode(PksmIcons.GetPng("padlock", PksmIcons.White)))
            if (padlock is not null) _padlock = SKImage.FromBitmap(padlock);

        var window = new Border
        {
            Content = _canvas,
            Padding = 0,
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            Margin = new Thickness(10, 8),
        };
        // Tapping outside does what B does: cancel a carry, else close.
        _overlay = Kit.AttachOverlay(host, window, () =>
        {
            if (Busy) return;
            if (Held is not null) CancelCarry();
            else Close(null);
        });
    }

    // ── What each overview brings ──────────────────────────────────────────

    /// <summary>How many boxes there are.</summary>
    protected abstract int BoxCount { get; }

    /// <summary>The runs on screen, in reading order.</summary>
    protected abstract IReadOnlyList<BankOverviewRun> Runs();

    protected abstract int Occupied(int box);

    /// <summary>A box's card; <paramref name="complete"/> turns false while its art loads, and the
    /// card is then built again on the next frame.</summary>
    protected abstract BankOverviewCard BuildCard(int box, ref bool complete);

    /// <summary>The banner.</summary>
    protected abstract string Title { get; }

    /// <summary>The line at the right of the footer when nothing just happened.</summary>
    protected abstract string Summary { get; }

    protected abstract string NameOf(int box);

    /// <summary>The footer while nothing is held.</summary>
    protected abstract IReadOnlyList<(string Key, string Label, PadButton Button)> Prompts();

    /// <summary>The held box lands on <paramref name="target"/> (another box).</summary>
    protected abstract void Drop(int held, int target, bool swap);

    /// <summary>X with nothing held.</summary>
    protected abstract void OpenMenu();

    /// <summary>SELECT with nothing held.</summary>
    protected abstract void OnSelect();

    /// <summary>START with nothing held.</summary>
    protected virtual void OnStart() { }

    /// <summary>The overview closed on a box to open, or on none.</summary>
    protected abstract void OnClosed(int? box);

    /// <summary>False, having said why, when the boxes cannot change places.</summary>
    protected virtual bool CanPickUp() => true;

    /// <summary>The banner's chevrons step through views.</summary>
    protected virtual bool CanCycleView => false;

    protected virtual void CycleView(int delta) { }

    protected virtual string EmptyNote => "";

    // ── Shared state ───────────────────────────────────────────────────────

    protected Grid Host { get; }

    protected ISpriteService Sprites { get; }

    /// <summary>The box under the cursor.</summary>
    protected int Cursor { get; set; }

    protected int? Held { get; private set; }

    /// <summary>A menu is open or a write is running: buttons and touches wait.</summary>
    protected bool Busy { get; set; }

    /// <summary>What just happened, until the cursor moves.</summary>
    protected string Status { get; set; } = "";

    /// <summary>The next frame shows the cursor's card at once instead of scrolling to it.</summary>
    protected bool SnapNext { get; set; }

    /// <summary>The boxes on screen, in reading order.</summary>
    protected List<int> Shown() => [.. Runs().SelectMany(r => r.Boxes)];

    protected void Open()
    {
        SnapNext = true;
        _router?.Push(this);
    }

    /// <summary>The boxes changed: every card is built again.</summary>
    protected void ForgetCards()
    {
        _cards = new BankOverviewCard?[BoxCount];
        _layout = null;
        Cursor = Math.Clamp(Cursor, 0, Math.Max(0, BoxCount - 1));
        Repaint();
    }

    protected void ForgetLayout() => _layout = null;

    protected void Repaint() => _frame.Request();

    private BankOverviewCard Card(int box)
    {
        if (_cards[box] is { } cached) return cached;
        var complete = true;
        var card = BuildCard(box, ref complete);
        if (complete) _cards[box] = card;
        return card;
    }

    /// <summary>
    /// A Pokémon as the box grid shows it: the box icon (Showdown's sheet, 40×30), a shiny in
    /// its own colours at that icon's size, PKHeX's art for an egg or a look without an icon.
    /// </summary>
    protected (SKImage? Icon, SKRect? Place) IconOf(SpriteLook look, bool egg, ref bool complete)
    {
        if (!egg)
        {
            if (!Sprites.TryGetShowdownIcon(look, Repaint, out var sheet, out var cell)) { complete = false; return default; }
            if (sheet is not null)
            {
                if (look.Shiny)
                {
                    if (!Sprites.TryGetShinySprite(look, Repaint, out var shiny)) { complete = false; return default; }
                    if (shiny is not null)
                    {
                        var footprint = BoxGridRenderer.FootprintOf(sheet, cell);
                        var scale = Math.Min((float)footprint.Width / shiny.Width, (float)footprint.Height / shiny.Height);
                        var (w, h) = (shiny.Width * scale, shiny.Height * scale);
                        var middle = footprint.MidX - cell.Left;
                        var ground = footprint.Bottom - cell.Top;
                        return (SpriteImages.Of(shiny), new SKRect(middle - w / 2f, ground - h, middle + w / 2f, ground));
                    }
                }
                return (CutIcon(sheet, cell), null);
            }
        }
        if (Sprites.GetSprite(look) is { } sprite) return (SpriteImages.Of(sprite), null);
        complete = false;
        Sprites.Warm(look, Repaint);
        return default;
    }

    // One image per icon cell of the sheet, cut once for the app's lifetime (a few hundred at most).
    private static readonly Dictionary<(SKBitmap, SKRectI), SKImage> Icons = [];

    private static SKImage? CutIcon(SKBitmap sheet, SKRectI cell)
    {
        lock (Icons)
        {
            if (Icons.TryGetValue((sheet, cell), out var icon)) return icon;
            icon = SpriteImages.Of(sheet).Subset(cell);
            if (icon is not null) Icons[(sheet, cell)] = icon;
            return icon;
        }
    }

    // ── Input ──────────────────────────────────────────────────────────────

    public bool OnPadButton(PadButton button)
    {
        if (Busy) return true;
        switch (button)
        {
            case PadButton.Left: Walk(-1); return true;
            case PadButton.Right: Walk(1); return true;
            case PadButton.Up: Climb(-1); return true;
            case PadButton.Down: Climb(1); return true;
            case PadButton.L: Jump(-1); return true;
            case PadButton.R: Jump(1); return true;
            case PadButton.Select:
                if (Held is null) OnSelect();
                return true;
            case PadButton.A:
                if (Held is not null) SetDown();
                else if (Shown().Contains(Cursor)) Close(Cursor);
                return true;
            case PadButton.Y:
                if (Held is not null) SetDown();
                else if (Shown().Contains(Cursor)) PickUp(Cursor);
                return true;
            case PadButton.X:
                if (Held is not null) ToggleCarryMode();
                else OpenMenu();
                return true;
            case PadButton.Start:
                if (Held is null) OnStart();
                return true;
            case PadButton.B:
                if (Held is not null) CancelCarry();
                else Close(null);
                return true;
            default:
                return true;
        }
    }

    /// <summary>Left/right: the previous or next card in reading order, wrapping.</summary>
    private void Walk(int delta)
    {
        var shown = Shown();
        if (shown.Count == 0) return;
        var at = shown.IndexOf(Cursor);
        Cursor = shown[((at < 0 ? 0 : at + delta) % shown.Count + shown.Count) % shown.Count];
        Moved();
    }

    /// <summary>Up/down: the card in the row above or below, the nearest column.</summary>
    private void Climb(int delta)
    {
        if (_layout is not { } layout || layout.Cards.Count == 0) return;
        var here = layout.Cards.FirstOrDefault(c => c.Box == Cursor);
        if (here.Rect.Height <= 0) { Cursor = layout.Cards[0].Box; Moved(); return; }
        var row = layout.Cards.Where(c => c.Row == here.Row + delta).ToList();
        if (row.Count == 0) return;
        Cursor = row.MinBy(c => Math.Abs(c.Column - here.Column)).Box;
        Moved();
    }

    /// <summary>L/R: the first box of the previous or next group. With one run, a page of rows.</summary>
    private void Jump(int delta)
    {
        var runs = Runs().Where(r => r.Boxes.Count > 0).ToList();
        if (runs.Count == 0) return;
        if (runs.Count == 1)
        {
            var shown = runs[0].Boxes;
            var rows = _layout is { } layout ? Math.Max(1, (int)(layout.Viewport.Height / BankOverviewPaint.RowPitch)) : 2;
            var at = Math.Max(0, shown.ToList().IndexOf(Cursor));
            Cursor = shown[Math.Clamp(at + delta * BankOverviewPaint.Columns * rows, 0, shown.Count - 1)];
            Moved();
            return;
        }
        var current = runs.FindIndex(r => r.Boxes.Contains(Cursor));
        var next = current < 0 ? 0 : ((current + delta) % runs.Count + runs.Count) % runs.Count;
        Cursor = runs[next].Boxes[0];
        Moved();
    }

    protected void Moved()
    {
        Status = "";
        Repaint();
    }

    protected void PickUp(int box)
    {
        if (!CanPickUp()) { _dragging = false; Repaint(); return; }
        Held = box;
        _carry = Carry.Move;
        Repaint();
    }

    private void ToggleCarryMode()
    {
        _carry = _carry == Carry.Move ? Carry.Swap : Carry.Move;
        Repaint();
    }

    private void CancelCarry()
    {
        if (Held is { } held) Cursor = held;
        Held = null;
        _carry = Carry.None;
        _dragging = false;
        Repaint();
    }

    private void SetDown()
    {
        if (Held is not { } held) return;
        var target = Cursor;
        var swap = _carry == Carry.Swap;
        Held = null;
        _carry = Carry.None;
        _dragging = false;
        if (held != target) Drop(held, target, swap);
        Repaint();
    }

    protected void Close(int? box)
    {
        _longPress?.Stop();
        _router?.Remove(this);
        Host.Remove(_overlay);
        _padlock?.Dispose();
        OnClosed(box);
    }

    // ── Touch ──────────────────────────────────────────────────────────────

    private int? BoxAt(SKPoint point) =>
        _hits is { } hits && hits.Viewport.Contains(point) ? hits.Cards.FirstOrDefault(c => c.Rect.Contains(point)) is { Rect.Width: > 0 } hit ? hit.Box : null : null;

    private void Touch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (Busy || _hits is not { } hits) return;
        var point = args.Location;
        switch (args.ActionType)
        {
            case SKTouchAction.Pressed:
                _pressAt = point;
                _scrolling = false;
                _scrollStart = _scrollTo;
                StartLongPress();
                break;
            case SKTouchAction.Moved when _pressAt is { } start:
                if (_dragging)
                {
                    if (BoxAt(point) is { } over && over != Cursor) { Cursor = over; Repaint(); }
                }
                else if (_scrolling || Math.Abs(point.Y - start.Y) > 18 * hits.Unit)
                {
                    _longPress?.Stop();
                    _scrolling = true;
                    SetScroll(_scrollStart - (point.Y - start.Y) / hits.Unit, snap: true);
                }
                break;
            case SKTouchAction.Released:
            case SKTouchAction.Cancelled:
                _longPress?.Stop();
                var tapped = args.ActionType == SKTouchAction.Released && !_scrolling && _pressAt is not null;
                _pressAt = null;
                _scrolling = false;
                if (_dragging) { SetDown(); break; }
                if (!tapped) break;
                if (hits.Prompts.Select((r, i) => (r, i)).FirstOrDefault(p => p.r.Contains(point)) is { r.Width: > 0 } prompt && prompt.i < _prompts.Count)
                {
                    OnPadButton(_prompts[prompt.i].Button);
                    break;
                }
                if (hits.Previous.Contains(point)) { if (Held is null) CycleView(-1); break; }
                if (hits.Next.Contains(point)) { if (Held is null) CycleView(1); break; }
                if (BoxAt(point) is { } box)
                {
                    if (Held is not null) { Cursor = box; SetDown(); }
                    else if (box == Cursor) Close(box); // a second tap opens it
                    else { Cursor = box; Moved(); }
                }
                break;
        }
    }

    private void StartLongPress()
    {
        _longPress ??= Application.Current?.Dispatcher.CreateTimer();
        if (_longPress is null) return;
        _longPress.Stop();
        _longPress.Interval = TimeSpan.FromMilliseconds(380);
        _longPress.IsRepeating = false;
        _longPress.Tick -= OnLongPress;
        _longPress.Tick += OnLongPress;
        _longPress.Start();
    }

    private void OnLongPress(object? sender, EventArgs e)
    {
        if (_pressAt is not { } start || _scrolling || Held is not null || BoxAt(start) is not { } box) return;
        Cursor = box;
        _dragging = true;
        PickUp(box);
    }

    // ── Paint ──────────────────────────────────────────────────────────────

    private void SetScroll(float target, bool snap)
    {
        var max = _layout is { } layout ? Math.Max(0, layout.ContentHeight - layout.Viewport.Height) : target;
        target = Math.Clamp(target, 0, max);
        if (Math.Abs(target - _scrollTo) < 0.5f && !snap) return;
        _scrollFrom = _scroll;
        _scrollTo = target;
        if (snap || !MotionSetting.Decorative) _scroll = target;
        else _scrollClock.Restart();
        Repaint();
    }

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var canvas = args.Surface.Canvas;
        var info = args.Info;
        canvas.Clear(SKColors.Transparent);
        var runs = Runs();
        var layout = _layout = BankOverviewPaint.Layout(runs, info.Size);
        // The view follows the cursor when it moves; a finger may scroll away from it.
        if (SnapNext || _followed != Cursor) SetScroll(BankOverviewPaint.ScrollFor(layout, Cursor, _scrollTo), SnapNext);
        _followed = Cursor;
        SnapNext = false;
        if (_scroll != _scrollTo)
        {
            var t = Math.Clamp(_scrollClock.ElapsedMilliseconds / ScrollMs, 0f, 1f);
            var eased = 1 - (1 - t) * (1 - t);
            _scroll = t >= 1f ? _scrollTo : _scrollFrom + (_scrollTo - _scrollFrom) * eased;
        }

        PksmPaint.LogoGrid(canvas, new SKRect(0, 0, info.Width, info.Height), 32 * info.Width / BankOverviewPaint.DesignWidth);
        // Only the cards near the view get their art: a Bank of hundreds of boxes never loads it all at once.
        var cards = new BankOverviewCard[BoxCount];
        for (var box = 0; box < cards.Length; box++)
            cards[box] = _cards[box] ?? new BankOverviewCard(box, "", 0, false, false, [], null, default, default);
        foreach (var (box, _, _, rect) in layout.Cards)
        {
            var near = rect.Bottom > _scroll - BankOverviewPaint.RowPitch && rect.Top < _scroll + layout.Viewport.Height + BankOverviewPaint.RowPitch;
            if (near || box == Held) cards[box] = Card(box);
            else if (_cards[box] is null) cards[box] = cards[box] with { Count = Occupied(box) };
        }

        _prompts = Held is null ? Prompts()
            : [("A", "Drop here", PadButton.A), ("X", _carry == Carry.Swap ? "Move instead" : "Swap instead", PadButton.X), ("B", "Cancel", PadButton.B)];
        var status = Status.Length > 0 ? Status
            : Held is { } held ? $"{(_carry == Carry.Swap ? "Swapping" : "Moving")} {NameOf(held)}"
            : Summary;
        var scene = new BankOverviewScene(cards, runs, Title, CanCycleView && Held is null, Cursor, _scroll, Held,
            _carry == Carry.Swap, status, [.. _prompts.Select(p => (p.Key, p.Label))], BoxBackground.Style, _padlock, EmptyNote);
        _hits = BankOverviewPaint.Paint(canvas, info, scene, _face);
        if (_scroll != _scrollTo) Repaint();
    }
}
