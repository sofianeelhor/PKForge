using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>An entry in a <see cref="PickerMenu"/>: id, display name, optional icon file,
/// optional detail under the name (a nature's "+Atk −SpA", a move's numbers, an item's
/// effect). The init-only extras draw the shared <see cref="InfoKit"/> pieces on the row:
/// a type badge, the move category icon, a right-hand tag ("Lv 32", "HIDDEN") and a muted
/// name for entries outside the legal set.</summary>
public sealed record PickItem(int Id, string Name, string? IconPath = null, string? Detail = null)
{
    public int? TypeId { get; init; }
    public MoveCategory? Category { get; init; }
    public string? Tag { get; init; }
    public Color? TagColor { get; init; }
    public bool Muted { get; init; }
    /// <summary>Search also matches this text (a move's type, an ability's slot).</summary>
    public string? Keywords { get; init; }
    /// <summary>Stats it raises (▲, red) and lowers (▼, blue), drawn before <see cref="Detail"/> (a nature's).</summary>
    public IReadOnlyList<(bool Up, string Stat)>? Marks { get; init; }
}

/// <summary>
/// A two-state list filter with its own chip and the Y button ("Legal only" / "Show all").
/// <paramref name="Keep"/> decides which items the filtered state shows.
/// </summary>
public sealed record PickerFilter(string OnLabel, string OffLabel, Func<PickItem, bool> Keep, bool StartOn = true);

/// <summary>
/// A live card beside a picker's list that follows the highlighted row (the move's card, the
/// nature's stat hexagon): a view laid over the space the picker leaves, or, with
/// <see cref="Paint"/>, a card the picker paints there itself (it gets the redraw to call when a
/// sprite arrives). A tap aims a row and a second tap picks, so touch users see the card too.
/// </summary>
public sealed record PickerPreview(View? Panel, Action<PickItem?> OnHighlight)
{
    public Action<SKCanvas, SKRect, Action>? Paint { get; init; }
}

/// <summary>
/// The searchable choice window for big lists (held items, moves, abilities, balls…), painted
/// in the pop-ups' language by <see cref="PickerCard"/>. Touch: tap the search plate to type (the list
/// follows each key), tap a row to aim it and tap it again to pick, drag to scroll. Pad: the
/// d-pad moves the chip, L/R page, A picks, Y flips the filter, X cuts to a type, Select
/// searches, B cancels. Owns the gamepad while open.
/// </summary>
public sealed partial class PickerMenu : IPadHandler
{
    // Decoded row art by file path, shared by every picker: a list of 2000 items decodes each
    // sprite once, and only when its row first scrolls into view.
    private static readonly Dictionary<string, SKImage?> Icons = [];

    // Icons are tinted with the theme's colours: a new colour scheme starts a fresh cache.
    // The old images are not disposed here: a menu still on screen may be drawing them; once
    // nothing holds them, their finalizer frees them.
    static PickerMenu() => ColorTheme.Changed += () => { lock (Icons) Icons.Clear(); };

    private readonly TaskCompletionSource<PickItem?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly IReadOnlyList<PickItem> _all;
    private readonly string _title;
    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly GamepadRouter? _router;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly PickerPreview? _livePreview;
    private readonly PickerFilter? _filter;
    private readonly bool _detailRows;
    private readonly bool _icons;
    private readonly Dictionary<PickItem, PickerLine> _lines = [];
    private bool _filterOn;
    // Lists of moves can be cut to one type (X): every type present in the list is offered.
    private readonly bool _hasTypes;
    private int? _typeFilter;
    private string _query = "";
    private List<PickItem> _filtered;
    private int _index;
    private float _offset; // the list's scroll, design pixels
    private bool _centerPending = true; // the first paint centres the current value
    private bool _keepPending; // the next paint brings the chip into view
    private bool _armed; // the highlighted row was aimed by a tap: a second tap picks it
    private bool _busy; // a search prompt or the type menu is open over the picker
    private bool _closed;
    private PickerHits? _hits;
    private readonly FingerTracker _finger;
    private bool _stopped; // the finger came down on the list still moving
    private float _velocity; // design pixels per millisecond, for the fling
    private VsyncLoop? _fling;

    public static Task<PickItem?> ShowAsync(Grid host, string title, IReadOnlyList<PickItem> items, int? currentId = null,
        PickerPreview? preview = null, PickerFilter? filter = null) =>
        new PickerMenu(host, title, items, currentId, preview, filter)._result.Task;

    private PickerMenu(Grid host, string title, IReadOnlyList<PickItem> items, int? currentId, PickerPreview? livePreview,
        PickerFilter? filter)
    {
        _host = host;
        _all = items;
        _title = Kit.Tidy(title);
        // The page for the fingers shows who it is about itself.
        if (_touch) livePreview = null;
        _livePreview = livePreview;
        _filter = filter;
        // The current value always stays reachable: a filter that would hide it starts off.
        _filterOn = filter is not null && filter.StartOn
            && (currentId is not { } cur || items.FirstOrDefault(x => x.Id == cur) is not { } held || filter.Keep(held));
        _hasTypes = items.Count(x => x.TypeId is not null) > 1;
        _detailRows = items.Any(x => x.Detail is not null);
        _icons = items.Any(x => !string.IsNullOrEmpty(x.IconPath));
        _filtered = Filter("");
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();

        _currentId = currentId;
        if (currentId is { } id)
        {
            var current = _filtered.FindIndex(x => x.Id == id);
            if (current >= 0) _index = current;
        }

        _finger = new(Invalidate);
        if (_touch) _board = new(_canvas, Invalidate) { Busy = () => _busy || _closed };
        _canvas.PaintSurface += PaintGuard.Wrap("PickerMenu.OnPaint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap("PickerMenu.OnTouch", OnTouch);
        _overlay = Kit.AttachOverlay(host, _canvas);
        if (livePreview?.Panel is not null)
        {
            // The live card rides over the frame the painter leaves for it (placed on paint).
            livePreview.Panel!.HorizontalOptions = LayoutOptions.Start;
            livePreview.Panel.VerticalOptions = LayoutOptions.Start;
            livePreview.Panel.IsVisible = false;
            _overlay.Add(livePreview.Panel);
        }
        UpdatePreview();
        _router?.Push(this);
    }

    private List<PickItem> Filter(string query)
    {
        IEnumerable<PickItem> source = _all;
        if (_filterOn && _filter is not null) source = source.Where(_filter.Keep);
        if (_typeFilter is { } type) source = source.Where(x => x.Id == 0 || x.TypeId == type);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            source = source.Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || (x.Keywords?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
        }
        return source.ToList();
    }

    // ---------- Painting ----------

    private PickerLine LineOf(int index)
    {
        var item = _filtered[index];
        if (_lines.TryGetValue(item, out var line)) return line;
        line = new PickerLine(item.Name, item.Detail, IconOf(item.IconPath),
            item.TypeId is { } t ? TypeFacts.Name(t) : null,
            item.TypeId is { } tc ? InfoKit.TypeColor(tc).ToSKColor() : null,
            item.Category is { } k ? (int)k : null,
            item.Tag, item.TagColor?.ToSKColor(), item.Muted, item.TypeId) { Marks = item.Marks };
        _lines[item] = line;
        return line;
    }

    private static SKImage? IconOf(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        lock (Icons)
        {
            if (Icons.TryGetValue(path, out var cached)) return cached;
            SKImage? image = null;
            try
            {
                using var bitmap = File.Exists(path) ? SKBitmap.Decode(path) : null;
                if (bitmap is not null)
                {
                    // Cropped to the opaque pixels so the art fills its box in whole steps.
                    var all = new SKRectI(0, 0, bitmap.Width, bitmap.Height);
                    var bounds = StoragePaint.OpaqueBounds(bitmap, all);
                    using var whole = SKImage.FromBitmap(bitmap);
                    image = Kit.SubsetOf(whole, bounds.IsEmpty ? all : bounds);
                }
            }
            catch (Exception) { image = null; }
            Icons[path] = image;
            return image;
        }
    }

    private PickerScene Scene()
    {
        var chips = new List<PickerChip>();
        if (_hasTypes)
            chips.Add(new PickerChip(_typeFilter is { } t ? TypeFacts.Name(t) : "All types", _typeFilter is not null,
                _typeFilter is { } tc ? InfoKit.TypeColor(tc).ToSKColor() : null));
        if (_filter is not null) chips.Add(new PickerChip(_filter.OnLabel, _filterOn));
        var keys = new List<(string, string)> { ("A", "Choose") };
        if (_hasTypes) keys.Add(("X", "Type"));
        if (_filter is not null) keys.Add(("Y", _filter.OnLabel));
        keys.Add(("-", "Search"));
        keys.Add(("LR", "Page"));
        keys.Add(("B", "Back"));
        Action<SKCanvas, SKRect>? paint = _livePreview?.Paint is { } own ? (c, r) => own(c, r, Invalidate) : null;
        return new PickerScene(_title, _query, _filtered.Count, LineOf, _index, _offset, chips, keys,
            _detailRows, _icons, _livePreview is not null, (c, r, k) => PickerCard.CategoryPlate(c, r, (MoveCategory)k),
            TypePlates.Paint, paint);
    }

    private PickItem? Current => _index >= 0 && _index < _filtered.Count ? _filtered[_index] : null;

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        args.Surface.Canvas.Clear(SKColors.Transparent);
        if (_board is { } board) { board.Paint(args.Surface.Canvas, args.Info, PaintTouch); return; }
        _hits = Paint(args.Surface.Canvas, args.Info);
        // The first paint learns the list's height: centre the current value, keep the chip in view.
        var before = _offset;
        if (_centerPending)
        {
            _centerPending = false;
            _offset = _index * _hits.RowHeight - (_hits.ListHeight - _hits.RowHeight) / 2f;
        }
        else if (_keepPending) KeepInView();
        _keepPending = false;
        _offset = Math.Clamp(_offset, 0f, _hits.MaxOffset);
        if (MathF.Abs(before - _offset) > 0.01f) _hits = Paint(ClearAndGet(args), args.Info);
        Light(args.Surface.Canvas, args.Info, _hits);
        PlacePreview(args.Info);
    }

    /// <summary>What a finger presses lights at once.</summary>
    private void Light(SKCanvas c, SKImageInfo info, PickerHits hits)
    {
        if (_busy || _finger.Pressed is not { } at) return;
        SKRect Under(IEnumerable<SKRect> places) => places.FirstOrDefault(r => r.Contains(at));
        var key = Under(hits.Keys.Select(k => k.Rect));
        var row = key.IsEmpty && !_stopped && hits.List.Contains(at) ? Under(hits.Rows.Select(r => r.Rect)) : SKRect.Empty;
        var chip = key.IsEmpty && row.IsEmpty ? Under(hits.Chips) : SKRect.Empty;
        var lit = !key.IsEmpty ? key : !row.IsEmpty ? row : chip;
        if (lit.IsEmpty) return;
        c.Save();
        if (!row.IsEmpty) c.ClipRect(hits.List);
        if (!SaveDial.Over(_host))
        {
            using var over = new SKPaint { Color = SKColors.White.WithAlpha(0x30) };
            c.DrawRectPx(lit, over);
            c.Restore();
            return;
        }
        var page = new ChipPage(info);
        page.Enter(c);
        var ((left, top), (right, bottom)) = (Art(lit.Left, lit.Top), Art(lit.Right, lit.Bottom));
        var (bend, foot) = (Dial.E((top + bottom) / 2), new Dial(page).Foot);
        var shape = !key.IsEmpty ? DialArt.Lean(left + 1, right - 1, foot + 3, foot + 27, 0)
            : !row.IsEmpty ? Dial.Arc(left - bend, right - bend - (hits.MaxOffset > 0 ? 8 : 0), top, bottom - 3, 3, 3, 3, 3)
            : DialArt.Lean(left, right - 4, top + 4, bottom - 4, 3);
        var t = DialTone.Current;
        var light = (t.Light ? t.GlossTop : SKColors.White).WithAlpha(0x46);
        new ChipArt(c, page).Plate(shape, new DialPlate(light, light, t.Rim, 1.5f));
        c.Restore();

        (float X, float Y) Art(float x, float y) => page.ToArt(new(x, y)) is var p ? (p.X, p.Y) : default;
    }

    // Over the save page the list opens on the page itself, beside the disc.
    private PickerHits Paint(SKCanvas canvas, SKImageInfo info) =>
        SaveDial.Over(_host) ? SaveDial.PaintPick(canvas, info, Scene()) : PickerCard.Paint(canvas, info, Scene());

    private static SKCanvas ClearAndGet(SKPaintSurfaceEventArgs args)
    {
        args.Surface.Canvas.Clear(SKColors.Transparent);
        return args.Surface.Canvas;
    }

    private void KeepInView()
    {
        if (_hits is not { } hits) return;
        var top = _index * hits.RowHeight;
        if (top < _offset) _offset = top;
        else if (top + hits.RowHeight > _offset + hits.ListHeight) _offset = top + hits.RowHeight - hits.ListHeight;
    }

    /// <summary>Lays the live card over the frame the painter left for it, in device-independent units.</summary>
    private void PlacePreview(SKImageInfo info)
    {
        if (_livePreview?.Panel is null || _hits is not { } hits || hits.Side.IsEmpty || _canvas.Width <= 0) return;
        var scale = (float)(info.Width / _canvas.Width);
        var side = hits.Side;
        var panel = _livePreview.Panel;
        const double inset = 10;
        var margin = new Thickness(side.Left / scale + inset, side.Top / scale + inset, 0, 0);
        var width = side.Width / scale - 2 * inset;
        var height = side.Height / scale - 2 * inset;
        if (panel.Margin != margin) panel.Margin = margin;
        if (Math.Abs(panel.WidthRequest - width) > 0.5) panel.WidthRequest = width;
        if (Math.Abs(panel.MaximumHeightRequest - height) > 0.5) panel.MaximumHeightRequest = height;
        panel.IsVisible = true;
    }

    private void Invalidate() => _canvas.InvalidateSurface();

    // ---------- Touch ----------

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        if (_board is { } board) { board.Touch(args); return; }
        var result = _finger.Handle(_canvas, args);
        if (_hits is not { } hits || _busy || _closed) { _finger.Drop(); return; }
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed == args.Location)
        {
            // A finger that stops the list only stops it: it would take the row that happened to pass under it.
            _stopped = _fling is { IsRunning: true } && hits.List.Contains(args.Location);
            StopFling();
            return;
        }
        if (result == FingerResult.Tap && !_stopped) OnTap(hits, _finger.Start);
        if (result is FingerResult.None or FingerResult.Tap or FingerResult.Cancelled || !hits.List.Contains(_finger.Start)) return;
        _offset = Math.Clamp(_offset - _finger.Delta.Y / hits.Unit, 0f, hits.MaxOffset);
        Invalidate();
        if (result == FingerResult.Drag) return;
        _velocity = -_finger.Speed.Y / hits.Unit;
        if (MathF.Abs(_velocity) > 0.3f) StartFling();
    }

    private void StartFling()
    {
        // Stepped on each screen refresh by the time that really passed (see VsyncLoop).
        _fling ??= new VsyncLoop(OnFling);
        _fling.Start();
    }

    private bool OnFling(float elapsed)
    {
        if (_hits is not { } hits || _closed) return false;
        _offset = Math.Clamp(_offset + _velocity * elapsed, 0f, hits.MaxOffset);
        _velocity *= MathF.Pow(0.94f, elapsed / 16f);
        Invalidate();
        return !(MathF.Abs(_velocity) < 0.05f || _offset <= 0f || _offset >= hits.MaxOffset);
    }

    private void StopFling() => _fling?.Stop();

    private void OnTap(PickerHits hits, SKPoint at)
    {
        foreach (var (key, rect) in hits.Keys)
        {
            if (!rect.Contains(at)) continue;
            switch (key)
            {
                case "A": PickHighlighted(); break;
                case "X": _ = ChooseTypeAsync(); break;
                case "Y": ToggleFilter(); break;
                case "-": _ = SearchAsync(); break;
                // It has two places, L's the one on the left.
                case "LR": Page(hits.Keys.Any(k => k.Key == key && k.Rect.Left > rect.Left) ? -1 : 1); break;
                default: Close(null); break;
            }
            return;
        }
        if (!hits.Panel.Contains(at)) { Close(null); return; }
        if (hits.Search.Contains(at)) { _ = SearchAsync(); return; }
        for (var i = 0; i < hits.Chips.Count; i++)
        {
            if (!hits.Chips[i].Contains(at)) continue;
            // The chips are laid type first, then the filter, as Scene() lists them.
            if (_hasTypes && i == 0) _ = ChooseTypeAsync();
            else ToggleFilter();
            return;
        }
        foreach (var (index, rect) in hits.Rows)
        {
            if (!rect.Contains(at) || !hits.List.Contains(at)) continue;
            // A tap aims the row (the live card follows); a second tap on it picks.
            if (index == _index && _armed) { PickHighlighted(); return; }
            _index = index;
            _armed = true;
            _keepPending = true;
            UpdatePreview();
            return;
        }
    }

    // ---------- Pad ----------

    public bool OnPadButton(PadButton button)
    {
        if (_busy) { _router?.Still(); return true; }
        // A button takes over from the finger.
        _finger.Drop();
        _board?.Drop();
        _byPad = true;
        switch (button)
        {
            case PadButton.Up: Move(-1); return true;
            case PadButton.Down: Move(1); return true;
            case PadButton.L: case PadButton.Left: Page(-1); return true;
            case PadButton.R: case PadButton.Right: Page(1); return true;
            case PadButton.A: PickHighlighted(); return true;
            case PadButton.B: Close(null); return true;
            case PadButton.Y: ToggleFilter(); return true;
            case PadButton.X: _ = ChooseTypeAsync(); return true;
            case PadButton.Select: case PadButton.Start: _ = SearchAsync(); return true;
            default: return true; // the picker owns the pad while open
        }
    }

    private int PageRows => _hits is { } hits ? Math.Max(1, (int)(hits.ListHeight / hits.RowHeight) - 1) : 8;

    private void Page(int direction) => Move(direction * PageRows);

    private void Move(int delta)
    {
        var to = Math.Clamp(_index + delta, 0, Math.Max(0, _filtered.Count - 1));
        if (to == _index) _router?.Still();
        if (_filtered.Count == 0) return;
        StopFling();
        _index = to;
        _armed = false;
        _keepPending = true;
        UpdatePreview();
    }

    // ---------- Search and filters ----------

    /// <summary>The search prompt: the list filters behind it on every key; Cancel puts the old search back.</summary>
    private async Task SearchAsync()
    {
        if (_busy || _closed) return;
        _busy = true;
        StopFling();
        var before = _query;
        var keep = Current?.Id;
        try
        {
            var typed = await TextPopup.ShowLineAsync(_host, "Search", "Part of the name", _query, confirm: "Search",
                changed: text => { _query = text; Refilter(null); });
            _query = typed ?? before;
            Refilter(typed is null ? keep : null);
        }
        finally { _busy = false; }
    }

    private void ToggleFilter()
    {
        if (_filter is null) return;
        var keep = Current?.Id;
        _filterOn = !_filterOn;
        Refilter(keep);
    }

    /// <summary>Cuts the list to one type, picked from the types the list holds.</summary>
    private async Task ChooseTypeAsync()
    {
        if (!_hasTypes || _busy || _closed) return;
        _busy = true;
        try
        {
            const string All = "All types";
            var types = _all.Where(x => x.TypeId is not null).Select(x => x.TypeId!.Value).Distinct().Order().ToList();
            var options = new List<PadOption> { new(All, IconPath: "all") };
            options.AddRange(types.Select(t => new PadOption(TypeFacts.Name(t), Glyph: "●", Accent: InfoKit.TypeColor(t))));
            var choice = await PadMenu.ShowAsync(_host, "Move type", null, [.. options]);
            if (choice is null) return;
            var keep = Current?.Id;
            _typeFilter = choice == All ? null : types.FirstOrDefault(t => TypeFacts.Name(t) == choice, -1) is var found and >= 0 ? found : null;
            Refilter(keep);
        }
        finally { _busy = false; }
    }

    /// <summary>Rebuilds the visible list, keeping the highlight on <paramref name="keepId"/> when it survives.</summary>
    private void Refilter(int? keepId)
    {
        _filtered = Filter(_query);
        _index = keepId is { } id ? Math.Max(0, _filtered.FindIndex(x => x.Id == id)) : 0;
        _armed = false;
        if (keepId is null) { _offset = 0; _list?.Set(0); }
        else _centerPending = true;
        UpdatePreview();
    }

    private void PickHighlighted()
    {
        if (Current is { } item) Close(item);
    }

    private void UpdatePreview()
    {
        _livePreview?.OnHighlight(Current);
        Invalidate();
    }

    private void Close(PickItem? result)
    {
        if (_closed) return;
        _closed = true;
        StopFling();
        _board?.Free();
        _list?.Free();
        _router?.Remove(this);
        _host.Remove(_overlay);
        _result.TrySetResult(result);
    }
}
