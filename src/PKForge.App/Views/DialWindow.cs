using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// A window of the save page: the disc turns between its pages (L and R), the cursor walks the open
/// page's cells and what can be done at the right. A window says what stands on each page
/// (<see cref="Lay"/>); the cursor, the lists, touch and the key bar are the same in all of them.
/// </summary>
internal abstract partial class DialWindow : IPadPagingHandler
{
    /// <summary>What a cell does: A runs <paramref name="Activate"/>, or starts turning its number; left and right change it when it can be changed in place.</summary>
    protected sealed record Stop(Func<Task>? Activate, string Told = "", string More = "", Action<int>? Change = null, Turn? Turn = null, string Verb = "Change");

    /// <summary>A number turned in place: one step (1, -1), to its most (2) or to nothing (-2); and what puts it back.</summary>
    protected sealed record Turn(Action<int> Step, Action Restore, string Ends = "Most, none")
    {
        /// <summary>For the fingers: reads the number, and writes any value between its least and its most. Without them it is read off its cell and goes step by step.</summary>
        public Func<int>? Now { get; init; }
        public Action<int>? Set { get; init; }
        public int Least { get; init; }
        public int Most { get; init; } = 999;
        /// <summary>Values worth a plate of their own, beside the two ends.</summary>
        public IReadOnlyList<int> Quick { get; init; } = [];
    }

    protected sealed record Deed(EditAction Shown, Func<Task> Run, string Short);

    protected const float Left = SaveDial.EditLeft, Mid = 286, Right = SaveDial.EditRight, Foot = SaveDial.EditFoot;

    protected readonly Grid _host;
    protected readonly SaveDial _dial;
    private readonly GamepadRouter? _router;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly Grid _overlay;
    private TaskCompletionSource<bool> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected readonly List<EditCell> _cells = [];
    protected readonly Dictionary<string, Stop> _stops = new(StringComparer.Ordinal);
    protected readonly List<Deed> _deeds = [];
    protected EditScene? _scene;
    /// <summary>Why there is nothing on the page.</summary>
    protected string? _empty;
    protected Action? _putBack;
    protected string _cursor = "", _spot = "";
    protected int _page, _row, _rowsMore;
    /// <summary>The page's list that turns under the cursor: the word its cells' keys begin with, its columns, and the rows in sight.</summary>
    protected (string Word, int Columns, int Rows) _list;
    protected bool _closed, _busy;
    private bool _held;
    private float _aim = 280;

    /// <summary>Completes when the window closes; true when it changed the save.</summary>
    public Task<bool> Completion => _done.Task;

    public bool ShouldersRepeat => false;

    protected DialWindow(Grid host, ISpriteService sprites)
    {
        _host = host;
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _dial = new SaveDial(sprites, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));
        _finger = new(_canvas.InvalidateSurface);
        _canvas.PaintSurface += PaintGuard.Wrap($"{GetType().Name}.OnPaint", (_, args) => OnPaint(args.Surface.Canvas, args.Info));
        _canvas.Touch += TouchGuard.Wrap($"{GetType().Name}.OnTouch", OnTouch);
        _overlay = new Grid();
    }

    /// <summary>Puts the window on the page: its first page is laid out by then.</summary>
    protected void Open()
    {
        Build();
        if (ActOf(_cursor) is null) _spot = _cursor;
        _overlay.Add(_canvas);
        _host.Add(_overlay);
        Grid.SetRowSpan(_overlay, Math.Max(1, _host.RowDefinitions.Count));
        Grid.SetColumnSpan(_overlay, Math.Max(1, _host.ColumnDefinitions.Count));
        StatusToast.RaiseIn(_host);
        _router?.Push(this);
        Opened.Add(this);
        TouchMode.Changed += StyleChanged;
    }

    // ── What a window says of itself ───────────────────────────────────────

    /// <summary>The disc's places.</summary>
    protected abstract IReadOnlyList<(string Name, string Icon)> Pages { get; }

    /// <summary>Lays the open page out: its cells, and what can be done.</summary>
    protected abstract void Lay();

    /// <summary>What stands at the right, and the title, for what the cursor is on.</summary>
    protected abstract EditScene Dress(EditScene scene);

    /// <summary>What the key bar tells when the cursor is on an action.</summary>
    protected virtual (string Told, string More) Resting => ("", "");

    /// <summary>The keys after what the page can do and A.</summary>
    protected virtual IEnumerable<(string, string)> LastKeys => Pages.Count > 1 ? [("LR", "Page"), ("B", "Close")] : [("B", "Close")];

    /// <summary>The key bar repeats the buttons that stand on the panel.</summary>
    protected virtual bool KeysTwice => false;

    /// <summary>Runs before the page is laid out again after a command.</summary>
    protected virtual void Refresh() { }

    /// <summary>A page that could not be read, or a command refused.</summary>
    protected virtual Task FailedAsync(Exception error)
    {
        AppLog.Warn("dial", $"{GetType().Name} refused a change: {error.Message}");
        return PadMenu.ShowAsync(_host, "Not changed", ErrorText.Plain(error), "OK");
    }

    /// <summary>B: closes, unless something is to be asked first. True when it closed.</summary>
    public virtual Task<bool> LeaveAsync()
    {
        Close(Changed);
        return Task.FromResult(true);
    }

    /// <summary>The window wrote something in the save.</summary>
    public bool Changed { get; protected set; }

    /// <summary>A first touch on a list's cell already takes it, as a ribbon is given.</summary>
    protected virtual bool TouchTakes => false;

    /// <summary>A touch on something of the window's own.</summary>
    protected virtual void OnHit(DialHit hit) { }

    // The windows on the page, the last opened last.
    private static readonly List<DialWindow> Opened = [];

    /// <summary>The window paints box wallpapers: it is laid out again when one has loaded.</summary>
    protected virtual bool ShowsWalls => false;

    /// <summary>A box wallpaper has loaded.</summary>
    public static void WallpaperArrived()
    {
        foreach (var window in Opened.ToArray())
        {
            if (!window.ShowsWalls || window._closed) continue;
            if (window._roll is null) { window.Build(); continue; }
            // Under a finger the list keeps moving: its rows take the wallpaper, the page is laid out once it stands.
            window._rowCells.Clear();
            window._layAgain = true;
            window._dial.Reroll();
            window._canvas.InvalidateSurface();
        }
    }

    // ── Laying a page out ──────────────────────────────────────────────────

    protected void Add(EditCell cell, Stop? stop = null)
    {
        _cells.Add(stop is null ? cell with { Still = true } : cell);
        if (stop is not null) _stops[cell.Key] = stop;
    }

    protected void Do(string name, string icon, Func<Task> run, string? pad = null, string? shortly = null, bool off = false) =>
        _deeds.Add(new(new(name, icon, string.IsNullOrEmpty(pad) ? null : pad, off), run, shortly ?? name));

    protected void Do(string name, string icon, Action run, string? pad = null, string? shortly = null, bool off = false) =>
        Do(name, icon, () => { run(); return Task.CompletedTask; }, pad, shortly, off);

    /// <summary>Two cells to a row, from a height down.</summary>
    protected float Pairs(float top, float tall, IReadOnlyList<(EditCell Cell, Stop Stop)> fields, float gap = 4)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            var (cell, stop) = fields[i];
            var y = top + i / 2 * (tall + gap);
            var alone = i % 2 == 0 && i == fields.Count - 1;
            Add(cell with { Left = i % 2 == 0 ? Left : Mid, Right = i % 2 == 0 && !alone ? Mid - 4 : Right, Top = y, Bottom = y + tall }, stop);
        }
        return top + (fields.Count + 1) / 2 * (tall + gap);
    }

    /// <summary>
    /// A list as long as it needs: only the rows in sight are laid out, it turns under the cursor
    /// and under a finger. Its cells' keys are the word and their place in the list.
    /// </summary>
    protected void Many(string word, int count, int columns, float top, float bottom, float tall, Func<int, (EditCell Cell, Stop? Stop)> make, float gap = 3, float? until = null)
    {
        if (_touch) { ManyTouch(word, count, columns, top, bottom, tall, gap, until, make); return; }
        var rows = Math.Max(1, (int)((bottom - top + gap) / (tall + gap)));
        var pitch = (bottom - top + gap) / rows;
        // A cell keeps to about the height asked for when there are few.
        if (pitch > (tall + gap) * 1.35f) pitch = tall + gap;
        _list = (word, columns, rows);
        _rowsMore = Math.Max(0, (count + columns - 1) / columns - rows);
        // The list opens with its cursor in sight.
        if (_cursor.StartsWith(word, StringComparison.Ordinal) && int.TryParse(_cursor.AsSpan(word.Length), out var held))
        {
            if (held >= count && count > 0) _cursor = $"{word}{held = count - 1}";
            _row = Math.Clamp(_row, held / columns - rows + 1, held / columns);
        }
        _row = Math.Clamp(_row, 0, _rowsMore);
        var right = (until ?? Right) - (_rowsMore > 0 ? 7 : 0);
        var wide = (right - Left + gap) / columns;
        (EditCell, Stop?) At(int i, float y)
        {
            var (cell, stop) = make(i);
            return (cell with { Key = $"{word}{i}", Left = Left + i % columns * wide, Right = Left + (i % columns + 1) * wide - gap, Top = y, Bottom = y + pitch - gap }, stop);
        }
        for (var i = _row * columns; i < Math.Min(count, (_row + rows) * columns); i++)
        {
            var (cell, stop) = At(i, top + (i / columns - _row) * pitch);
            Add(cell, stop);
        }
        _rolls = () => new(top, top + rows * pitch - gap, pitch, _rowsMore + rows, rows, right + 3, (row, y) => RowOf(row, y, columns, count, At)) { Offset = _row * pitch };
        if (_rowsMore > 0)
            _cells.Add(new("rail", EditKind.Rail, right + 3, right + 6, top, top + rows * pitch - gap) { Still = true, Numbers = [_row, rows, _rowsMore + rows] });
    }

    private Action<int>? _tabPick;
    private int _tabOn;

    /// <summary>The page's tabs, beside its title: the cursor on one opens it. Too many for the room, one turns through them.</summary>
    protected void Tabs(string title, IReadOnlyList<string> names, int active, Action<int> pick, bool turning = false)
    {
        const float top = 8, bottom = 34;
        var x = SaveDial.TitleEnd(title) - Dial.E(21);
        (_tabPick, _tabOn) = (pick, active);
        _tabs = (names, active, pick);
        turning |= x + names.Sum(n => ChipArt.Measure(n) + 18) > Right + 24;
        if (turning)
        {
            var wide = MathF.Min(Right - x, names.Max(n => ChipArt.Measure(n)) + 40);
            void Go(int way) => pick((active + way + names.Count) % names.Count);
            Add(new("tabs", EditKind.Tab, x, x + wide, top, bottom) { Value = names[active], On = true, Mood = 1 },
                new(() => { Go(1); return Task.CompletedTask; }, names[active], Change: Go, Verb: "Next"));
            return;
        }
        for (var i = 0; i < names.Count; i++)
        {
            var wide = ChipArt.Measure(names[i]) + 16;
            Add(new($"tab{i}", EditKind.Tab, x, x + wide, top, bottom) { Value = names[i], On = i == active }, new(null, names[i]));
            x += wide + 2;
        }
    }

    protected static EditCell Cell(string key, EditKind kind = EditKind.Field) => new(key, kind, 0, 0, 0, 0);

    /// <summary>Which of a list's things the cursor is on, or was before it went to the panel.</summary>
    protected int? At(string word) => IndexOf(_cursor, word) ?? IndexOf(_spot, word);

    private static int? IndexOf(string key, string word) =>
        key.StartsWith(word, StringComparison.Ordinal) && int.TryParse(key.AsSpan(word.Length), out var i) ? i : null;

    protected virtual void Build()
    {
        Settle();
        Style();
        LayOut();
        // What can be done may be about the cell under the cursor: laid out once more when it lands on another.
        // An action that was just done and can't be again gives the cursor back too.
        if (!Exists(_cursor) || (ActOf(_cursor) is { } done && _deeds[done].Shown.Off))
        {
            _cursor = Exists(_spot) ? _spot : _cells.FirstOrDefault(c => !c.Still && (_list.Columns == 0 || c.Key.StartsWith(_list.Word, StringComparison.Ordinal)))?.Key
                ?? _cells.FirstOrDefault(c => !c.Still && c.Kind != EditKind.Tab)?.Key ?? _cells.FirstOrDefault(c => !c.Still)?.Key ?? $"act{Math.Max(0, _deeds.FindIndex(d => !d.Shown.Off))}";
            if (ActOf(_cursor) is null) LayOut();
        }
        Show();
    }

    private void LayOut()
    {
        _cells.Clear();
        _stops.Clear();
        _deeds.Clear();
        _empty = null;
        _list = default;
        _rolls = null;
        (_tabPick, _tabs, _lines) = (null, null, null);
        try { Lay(); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // What this game can't describe is said on the page, never a crash.
            AppLog.Warn("dial", $"{GetType().Name}, page {_page} can't be read: {error.Message}");
            _empty = ErrorText.Plain(error);
        }
        if (_touch) Spread();
        if (_cells.Count == 0) _empty ??= "This game keeps nothing here.";
    }

    protected bool Exists(string key) => _stops.ContainsKey(key) || (ActOf(key) is { } i && i < _deeds.Count);

    protected static int? ActOf(string key) => IndexOf(key, "act");

    protected virtual void Show()
    {
        var stop = _stops.GetValueOrDefault(_cursor);
        var act = ActOf(_cursor);
        List<(string, string)> keys;
        if (_putBack is not null) keys = [("▲▼", stop?.Turn?.Ends ?? "Most, none"), ("◀▶", "Change"), ("A", "Done"), ("B", "Put back")];
        else
        {
            // The panel's own buttons say theirs already.
            keys = KeysTwice ? [.. _deeds.Where(x => x.Shown.Pad is not null and not "+" && !x.Shown.Off).Select(x => (x.Shown.Pad!, x.Short))] : [];
            if ((act is { } deed && deed < _deeds.Count && !_deeds[deed].Shown.Off) || stop?.Activate is not null || stop?.Turn is not null) keys.Add(("A", act is null ? stop!.Verb : "Do it"));
            keys.AddRange(LastKeys);
        }
        var (told, more) = act is not null || stop is null ? Resting : (stop.Told, stop.More);
        _scene = Dress(new EditScene
        {
            Page = _page, Pages = Pages, Name = "", Types = [],
            Cells = [.. _cells], Actions = [.. _deeds.Select(x => x.Shown)], Cursor = _cursor, Turning = _putBack is not null,
            Keys = keys, Told = told, More = more, Empty = _empty,
        });
        _canvas.InvalidateSurface();
    }

    // ── The cursor ─────────────────────────────────────────────────────────

    protected void Aim(string key)
    {
        if (!Exists(key)) return;
        _cursor = key;
        if (ActOf(key) is null) _spot = key;
        if (IndexOf(key, "tab") is { } tab && tab != _tabOn && _tabPick is { } open)
        {
            _row = 0;
            open(tab);
            Build();
            return;
        }
        Aimed();
        Show();
    }

    /// <summary>The cursor moved: what the panel can do may depend on what it is on.</summary>
    protected virtual void Aimed() { }

    protected virtual void TurnPage(int page)
    {
        _page = (page + Pages.Count) % Pages.Count;
        (_cursor, _spot, _row) = ("", "", 0);
        Build();
        if (ActOf(_cursor) is null) _spot = _cursor;
    }

    private IEnumerable<(string Key, SKRect At)> Places()
    {
        foreach (var c in _cells) if (!c.Still) yield return (c.Key, new(c.Left, c.Top, c.Right, c.Bottom));
        if (_scene is null) yield break;
        var y0 = SaveDial.ActionsTop(_scene);
        var pitch = SaveDial.ActionPitch(y0, _deeds.Count);
        for (var i = 0; i < _deeds.Count; i++) yield return ($"act{i}", new(Right + 8, y0 + i * pitch, Right + 200, y0 + (i + 1) * pitch));
    }

    private void Move(int dx, int dy)
    {
        var places = Places().ToList();
        if (places.FindIndex(p => p.Key == _cursor) is not (>= 0 and var i)) { if (places.Count > 0) Aim(places[0].Key); return; }
        var from = places[i].At;
        var acting = ActOf(_cursor) is not null;
        // Back from the panel: to the cell the cursor left.
        if (acting && dx < 0 && _stops.ContainsKey(_spot)) { Aim(_spot); return; }
        if (dy != 0 && (Scroll(dy) || StepRow(dy))) return;
        static float Apart(float a0, float a1, float b0, float b1) => MathF.Max(0, MathF.Max(b0 - a1, a0 - b1));
        string? best = null;
        var least = float.MaxValue;
        foreach (var (key, at) in places)
        {
            if (key == _cursor || (dy != 0 && acting != (ActOf(key) is not null))) continue;
            var along = dx != 0 ? (at.MidX - from.MidX) * dx : (at.MidY - from.MidY) * dy;
            if (along < 4) continue;
            var aside = dx != 0 ? Apart(from.Top, from.Bottom, at.Top, at.Bottom) : Apart(from.Left, from.Right, at.Left, at.Right);
            // Beside: only what stands there. Up and down keep to the column the cursor came along.
            if (dx != 0 && aside > 0 && ActOf(key) is null) continue;
            var score = along + aside * 4 + (dy != 0 ? MathF.Abs(Math.Clamp(_aim, at.Left, at.Right) - _aim) * 0.6f : MathF.Abs(at.MidY - from.MidY) * 0.3f);
            if (score < least) (best, least) = (key, score);
        }
        if (best is null) return;
        if (dx != 0 && ActOf(best) is null) _aim = places.First(p => p.Key == best).At.MidX;
        Aim(best);
    }

    /// <summary>Inside a grid, up and down stay in the column; a short last row gives its last one. True when there was a row.</summary>
    private bool StepRow(int dy)
    {
        var (word, columns, _) = _list;
        if (columns < 2 || IndexOf(_cursor, word) is not { } i) return false;
        for (var (next, start) = (i + dy * columns, (i / columns + dy) * columns); next >= start && next >= 0; next--)
            if (_stops.ContainsKey($"{word}{next}"))
            {
                var cell = _cells.First(c => c.Key == $"{word}{next}");
                _aim = (cell.Left + cell.Right) / 2;
                Aim($"{word}{next}");
                return true;
            }
        return false;
    }

    /// <summary>A list longer than the page turns under the cursor. True when it did.</summary>
    private bool Scroll(int dy)
    {
        var (word, columns, rows) = _list;
        if (columns == 0 || IndexOf(_cursor, word) is not { } i) return false;
        var at = i / columns - _row;
        if (dy > 0 ? at < rows - 1 || _row >= _rowsMore : at > 0 || _row == 0) return false;
        _row += dy;
        var next = i + dy * columns;
        // Laid out around the new row, not the old cursor.
        _cursor = $"{word}{Math.Max(0, next)}";
        Build();
        while (next > 0 && !_stops.ContainsKey($"{word}{next}")) next--;
        Aim($"{word}{next}");
        return true;
    }

    public bool OnPadButton(PadButton button)
    {
        // A button takes over from the finger, and a list that still glides stands where it is by now.
        LetFingerGo();
        if (_touch) (_byPad, _writing) = (true, false);
        if (button is not (PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right)) return Press(button);
        var was = CursorState();
        Press(button);
        // Neither the cursor nor what it is on changed: no tick.
        if (was == CursorState()) _router?.Still();
        return true;
    }

    /// <summary>All that a direction can change: where the cursor is, and the number or the choice under it.</summary>
    private (string, int, int, int, string?, string?, string?, string?, string?) CursorState()
    {
        var (cell, stop) = (_cells.Find(c => c.Key == _cursor), _stops.GetValueOrDefault(_cursor));
        return (_cursor, _page, _row, _tabOn, cell?.Value, cell?.Note, cell?.End, stop?.Told, stop?.More);
    }

    private bool Press(PadButton button)
    {
        if (_busy || _closed) return true;
        if (_putBack is not null) return OnTurning(button);
        switch (button)
        {
            case PadButton.Up: Move(0, -1); return true;
            case PadButton.Down: Move(0, 1); return true;
            case PadButton.Left or PadButton.Right:
                var way = button == PadButton.Left ? -1 : 1;
                if (_stops.GetValueOrDefault(_cursor)?.Change is { } change) Run(() => { change(way); return Task.CompletedTask; });
                else Move(way, 0);
                return true;
            case PadButton.L or PadButton.R when _touch && TabsOver && Pages.Count == 1 && _tabs is { } tabs: Tab((tabs.Active + (button == PadButton.R ? 1 : tabs.Names.Count - 1)) % tabs.Names.Count, tabs.Names); return true;
            case PadButton.L when Pages.Count > 1: TurnPage(_page - 1); return true;
            case PadButton.R when Pages.Count > 1: TurnPage(_page + 1); return true;
            case PadButton.A: Activate(); return true;
            case PadButton.X: Pad("X"); return true;
            case PadButton.Y: Pad("Y"); return true;
            case PadButton.Select: Pad("-"); return true;
            case PadButton.Start: Pad("+"); return true;
            case PadButton.B: LeaveAsync().Observe("dial", error => FailedAsync(error).Observe("dial")); return true;
            default: return true; // the window owns the pad while open
        }
    }

    private void Pad(string key)
    {
        if (_deeds.FindIndex(d => d.Shown.Pad == key) is >= 0 and var i) Deal(i);
    }

    private void Deal(int index)
    {
        if (index >= _deeds.Count || _deeds[index].Shown.Off) return;
        Run(_deeds[index].Run);
    }

    protected void Activate()
    {
        if (ActOf(_cursor) is { } index) { Deal(index); return; }
        if (_stops.GetValueOrDefault(_cursor) is not { } stop) return;
        if (stop.Turn is { } turn)
        {
            _putBack = turn.Restore;
            Turning();
            Show();
        }
        else if (stop.Activate is { } activate) Run(activate);
    }

    private bool OnTurning(PadButton button)
    {
        int? step = button switch { PadButton.Left => -1, PadButton.Right => 1, PadButton.Up => 2, PadButton.Down => -2, _ => null };
        if (step is { } by)
        {
            if (_stops.GetValueOrDefault(_cursor)?.Turn is { } turn) Run(() => { turn.Step(by); return Task.CompletedTask; });
            return true;
        }
        if (button is PadButton.A or PadButton.Start) { _putBack = null; Show(); Turned(); }
        else if (button == PadButton.B)
        {
            var back = _putBack!;
            _putBack = null;
            Run(() => { back(); TurnedBack(); return Task.CompletedTask; });
        }
        return true;
    }

    /// <summary>A number starts turning in place.</summary>
    protected virtual void Turning() { }

    /// <summary>A number turned in place is back to what it was.</summary>
    protected virtual void TurnedBack() { }

    /// <summary>A number turned in place was kept.</summary>
    protected virtual void Turned() { }

    // ── Touch ──────────────────────────────────────────────────────────────

    /// <summary>What a finger has once it moves: nothing yet, the list, its rail, a list turned row by row, the page itself, or what doesn't move.</summary>
    private enum Hand { Empty, List, Rail, Steps, Page, Fixed }

    private readonly FingerTracker _finger;
    private Hand _hand;

    // What was painted last, and what it was about: a touch is on what the player saw, not on what was laid out since.
    private EditScene? _shown;
    private string _shownFor = "";

    /// <summary>What the panel's actions are about.</summary>
    private string Subject => ActOf(_cursor) is null ? _cursor : _spot;

    private void OnPaint(SKCanvas canvas, SKImageInfo info)
    {
        canvas.Clear(SKColors.Transparent);
        if (_touch) { OnPaintTouch(canvas, info); return; }
        if (_scene is not { } scene) return;
        if (_roll is { } roll)
        {
            if (!ReferenceEquals(scene, _aroundOf))
                (_aroundOf, _around) = (scene, scene with { Cells = [.. scene.Cells.Where(c => c.Kind != EditKind.Rail && IndexOf(c.Key, _list.Word) is null)] });
            _dial.PaintRoll(canvas, info, _shown = _around!, roll);
        }
        else _dial.PaintEdit(canvas, info, _shown = scene, _finger.Pressed);
        _shownFor = Subject;
    }

    private void LetFingerGo()
    {
        _finger.Drop();
        _board?.Drop();
        _hand = Hand.Empty;
        Rest();
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        if (_touch) { Board.Touch(args); return; }
        var result = _finger.Handle(_canvas, args);
        if (_busy || _closed)
        {
            _finger.Drop();
            _hand = Hand.Empty;
            return;
        }
        // A finger that comes down stops the list where it is.
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed == args.Location)
        {
            _glide?.Stop();
            _hand = Hand.Empty;
            return;
        }
        if (result == FingerResult.None) return;
        if (result is not (FingerResult.Tap or FingerResult.Cancelled))
        {
            // Told as it lifts too: a quick flick may have had no move of its own.
            if (_hand == Hand.Empty) _hand = Take();
            Follow();
            if (result == FingerResult.Drag) return;
        }
        var hand = _hand;
        _hand = Hand.Empty;
        if (result == FingerResult.Cancelled) Glide(0);
        else if (result == FingerResult.Tap) Tapped(_finger.Start);
        else switch (hand)
        {
            case Hand.List: Glide(-_finger.Speed.Y / _dial.EditUnit); break;
            case Hand.Rail: Glide(0); break;
            case Hand.Steps: Step(-_finger.Speed.Y / _dial.EditUnit * RestMs, _list.Rows - 1); break;
            default:
                Rest();
                // Across the page, a swipe turns what L and R turn.
                if (hand != Hand.Page || Pages.Count < 2 || result is not (FingerResult.SwipeLeft or FingerResult.SwipeRight)) break;
                OnPadButton(result == FingerResult.SwipeLeft ? PadButton.R : PadButton.L);
                break;
        }
    }

    private void Tapped(SKPoint at)
    {
        if (_dial.EditHitAt(at) is not { } hit) { Rest(); return; }
        if (_roll is not null)
        {
            // On a list still moving it only stops it, and what stands on the panel was about the row it left.
            Rest();
            if (hit.Kind is not ("page" or "key:B" or "key:LR")) return;
        }
        if (hit.Kind.StartsWith("key:", StringComparison.Ordinal))
        {
            // A key that goes two ways has two places, its first half told by an index below 0.
            var first = hit.Index < 0;
            PadButton? button = hit.Kind[4..] switch
            {
                "A" => PadButton.A, "B" => PadButton.B, "X" => PadButton.X, "Y" => PadButton.Y, "+" => PadButton.Start, "-" => PadButton.Select,
                "LR" => first ? PadButton.L : PadButton.R, "◀▶" => first ? PadButton.Left : PadButton.Right, "▲▼" => first ? PadButton.Up : PadButton.Down, _ => null,
            };
            if (button is { } pressed) OnPadButton(pressed);
            return;
        }
        var touched = hit.Kind == "cell" ? CellOf(hit.Index) : null;
        if (_putBack is not null)
        {
            // A touch on the number being turned: its left half takes, its right half adds. Anywhere else keeps it.
            if (touched is not null && touched.Key == _cursor) { OnTurning(_dial.EditSide(at, touched) < 0 ? PadButton.Left : PadButton.Right); return; }
            _putBack = null;
            Turned();
        }
        switch (hit.Kind)
        {
            case "page": if (hit.Index != _page && hit.Index < Pages.Count) TurnPage(hit.Index); break;
            case "act":
                if (_shownFor != Subject || hit.Index >= _deeds.Count || _shown?.Actions.ElementAtOrDefault(hit.Index)?.Name != _deeds[hit.Index].Shown.Name) break;
                Aim($"act{hit.Index}");
                Deal(hit.Index);
                break;
            case "cell":
                if (touched is not { } cell) break;
                // In a list, a first touch shows it and a second one takes it.
                var first = !TouchTakes && _list.Columns > 0 && IndexOf(cell.Key, _list.Word) is not null && cell.Key != _cursor;
                Aim(cell.Key);
                // The chip that turns has an arrow at each end: its left half goes back.
                if (cell.Kind == EditKind.Tab && _stops.GetValueOrDefault(cell.Key)?.Change is { } go && _dial.EditSide(at, cell) < 0) Run(() => { go(-1); return Task.CompletedTask; });
                else if (!first) Activate();
                break;
            default: OnHit(hit); break;
        }
    }

    /// <summary>The cell that was painted at a place; null when it is gone, or when its key is another thing's by now.</summary>
    private EditCell? CellOf(int index)
    {
        if (_shown?.Cells.ElementAtOrDefault(index) is not { } was || _cells.Find(c => !c.Still && c.Key == was.Key) is not { } now) return null;
        return IndexOf(now.Key, _list.Word ?? "") is null || (now.Value == was.Value && now.Label == was.Label) ? now : null;
    }

    // ── A list under a finger ──────────────────────────────────────────────

    // How long a list let go of would take to its rest at the speed it has.
    private const float RestMs = 312;

    // Makes the open page's list one that moves; null when it has none, or lays its rows itself.
    private Func<EditRoll>? _rolls;
    private EditRoll? _roll;
    private int _rolledFrom;
    private bool _layAgain;
    private readonly Dictionary<int, IReadOnlyList<EditCell>> _rowCells = [];
    private EditScene? _around, _aroundOf;
    private VsyncLoop? _glide;
    private float _grab, _steps, _rest, _restIn;

    private IReadOnlyList<EditCell> RowOf(int row, float y, int columns, int count, Func<int, float, (EditCell, Stop?)> at)
    {
        if (!_rowCells.TryGetValue(row, out var cells))
        {
            try
            {
                cells = [.. Enumerable.Range(row * columns, Math.Max(0, Math.Min(count, (row + 1) * columns) - row * columns)).Select(i =>
                {
                    var (cell, stop) = at(i, y);
                    return stop is null ? cell with { Still = true } : cell;
                })];
            }
            // As when the page is laid out: what this game can't describe is no crash.
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException) { cells = []; }
            _rowCells[row] = cells;
        }
        return cells.Count == 0 || cells[0].Top == y ? cells : [.. cells.Select(c => c with { Top = y, Bottom = y + c.Bottom - c.Top })];
    }

    private Hand Take()
    {
        // Nothing moves away from a number that is turning.
        if (_putBack is not null) return Hand.Fixed;
        var way = _finger.At - _finger.Start;
        if (MathF.Abs(way.X) > MathF.Abs(way.Y)) return Hand.Page;
        if (_roll is null && _rolls is { } make && _rowsMore > 0) (_roll, _rolledFrom, _layAgain) = (make(), _row, false);
        if (_roll is not { } list)
        {
            _steps = 0;
            return _list.Columns > 0 && _rowsMore > 0 ? Hand.Steps : Hand.Fixed;
        }
        if (_dial.EditPoint(_finger.Start) is not { } at || !_dial.OnRail(_finger.Start, list)) return Hand.List;
        // On its thumb, it is held where it was taken; elsewhere on the rail it comes under the finger.
        _grab = at.Y >= list.ThumbTop && at.Y <= list.ThumbTop + list.Thumb ? at.Y - list.ThumbTop : list.Thumb / 2;
        return Hand.Rail;
    }

    private void Follow()
    {
        if (_hand == Hand.Steps) { Step(-_finger.Delta.Y / _dial.EditUnit, _rowsMore); return; }
        // Laid out again under the finger: it goes on with the new one.
        if (_hand is Hand.List or Hand.Rail && _roll is null) _hand = Take();
        if (_roll is not { } roll) return;
        if (_hand == Hand.List) Roll(roll, roll.Offset - _finger.Delta.Y / _dial.EditUnit);
        else if (_hand == Hand.Rail && _dial.EditPoint(_finger.At) is { } at) Roll(roll, (at.Y - _grab - roll.Top) / (roll.Bottom - roll.Top) * roll.Rows * roll.Pitch);
    }

    private void Roll(EditRoll roll, float to)
    {
        roll.Offset = Math.Clamp(to, 0, roll.Most);
        _canvas.InvalidateSurface();
    }

    /// <summary>Lets the list go at a speed, in units a millisecond: it stops with whole rows in sight.</summary>
    private void Glide(float speed)
    {
        if (_roll is not { } roll) return;
        // Too slow for a flick: it only finds its place.
        if (MathF.Abs(speed) * _dial.EditUnit * 16 < FingerTracker.Slop(_canvas) * 0.25f) speed = 0;
        var at = roll.Offset / roll.Pitch;
        var row = MathF.Round(at + speed * RestMs / roll.Pitch);
        // Never back against the way it goes.
        if (speed != 0) row = speed > 0 ? MathF.Max(row, MathF.Ceiling(at)) : MathF.Min(row, MathF.Floor(at));
        _rest = Math.Clamp(row, 0, roll.Rows - roll.Sight) * roll.Pitch;
        _restIn = speed == 0 ? 60 : Math.Clamp(MathF.Abs(_rest - roll.Offset) / MathF.Abs(speed), 60, RestMs);
        (_glide ??= new VsyncLoop(Glides)).Start();
    }

    private bool Glides(float elapsed)
    {
        if (_closed || _busy || _roll is not { } roll) return false;
        var left = _rest - roll.Offset;
        var step = MathF.Max(MathF.Abs(left) / _restIn, 0.05f) * elapsed;
        if (MathF.Abs(left) <= step)
        {
            roll.Offset = _rest;
            Rest();
            return false;
        }
        Roll(roll, roll.Offset + MathF.Sign(left) * step);
        return true;
    }

    /// <summary>A list that moved stands still, and the page is laid out around it.</summary>
    private void Rest()
    {
        if (_roll is null || _closed || _busy) return;
        var was = (_row, _cursor);
        Settle();
        if (was == (_row, _cursor) && !_layAgain) _canvas.InvalidateSurface();
        else Land(was._cursor);
    }

    /// <summary>The list keeps the row it was moved to, unless the page turned it elsewhere meanwhile.</summary>
    private void Settle()
    {
        if (_roll is not { } roll) return;
        _roll = null;
        _glide?.Stop();
        _dial.EndRoll();
        _rowCells.Clear();
        (_around, _aroundOf) = (null, null);
        if (_row == _rolledFrom) Bring((int)MathF.Round(roll.Offset / roll.Pitch));
    }

    /// <summary>Turns the list to a row. The cursor stays where it is while it is in sight, else it goes along in its column.</summary>
    private void Bring(int row)
    {
        var (word, columns, rows) = _list;
        _row = Math.Clamp(row, 0, _rowsMore);
        if (columns == 0 || IndexOf(_cursor, word) is not { } i) return;
        var to = Math.Clamp(i / columns, _row, _row + rows - 1);
        if (to != i / columns) _cursor = $"{word}{to * columns + i % columns}";
    }

    private void Land(string before)
    {
        Build();
        if (_cursor == before) return;
        if (ActOf(_cursor) is null) _spot = _cursor;
        Aimed();
        Show();
    }

    /// <summary>A list whose page lays its rows itself: a finger turns it by whole rows.</summary>
    private void Step(float by, int most)
    {
        var tops = _cells.Where(c => IndexOf(c.Key, _list.Word) is not null).Select(c => c.Top).Distinct().Order().Take(2).ToList();
        if (tops.Count == 0) return;
        var tall = tops.Count == 2 ? tops[1] - tops[0] : Foot - tops[0];
        _steps += by;
        var rows = Math.Clamp((int)(_steps / tall), -most, most);
        if (rows == 0) return;
        _steps -= rows * tall;
        var (row, cursor) = (_row, _cursor);
        Bring(_row + rows);
        // Past an end the finger does not wind up.
        if (_row == row) _steps = 0;
        else Land(cursor);
    }

    // ── Running a command ──────────────────────────────────────────────────

    protected async void Run(Func<Task> command)
    {
        if (_busy) return;
        // Before it starts: nothing is laid out while a command is at the save.
        Rest();
        _busy = true;
        try
        {
            await command();
            if (_closed) return;
        }
        catch (Exception error)
        {
            // async void: said, never a crash.
            if (_closed) return;
            await FailedAsync(error);
        }
        finally { _busy = false; }
        if (_closed) return;
        Refresh();
        if (!_closed) Build();
    }

    protected virtual void Closing() { }

    /// <summary>Closes for whoever waits for it, but stays in sight, still, until <see cref="LetGo"/> or <see cref="Resume"/>.</summary>
    protected void Hold(bool written)
    {
        if (_closed) return;
        LetFingerGo();
        (_closed, _held) = (true, true);
        TouchMode.Changed -= StyleChanged;
        Opened.Remove(this);
        _router?.Remove(this, stays: true);
        _done.TrySetResult(written);
    }

    /// <summary>A held window goes out of sight; it still has the lower screen.</summary>
    public void Hide() => _overlay.IsVisible = false;

    /// <summary>Whether the page it is on is still the one in front.</summary>
    public bool OnTop => WidgetLinks.IsFront(_host);

    /// <summary>A held window is no longer needed.</summary>
    public void LetGo()
    {
        if (!_held) return;
        _held = false;
        Closing();
        _host.Remove(_overlay);
    }

    /// <summary>A held window is taken up again where it was left.</summary>
    public virtual void Resume()
    {
        if (!_held) return;
        (_closed, _held) = (false, false);
        _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _router?.Push(this);
        Opened.Add(this);
        TouchMode.Changed += StyleChanged;
        Build();
    }

    /// <summary>What the window shows; <paramref name="bare"/>: with nobody in its corner, and where who stood there was.</summary>
    protected BirthStart? Picture(ISpriteService sprites, SKImageInfo info, bool bare)
    {
        if (_scene is not { } scene) return null;
        using var surface = SKSurface.Create(new SKImageInfo(info.Width, info.Height, info.ColorType, SKAlphaType.Premul));
        if (surface is null) return null;
        if (_touch)
        {
            var who = PictureTouch(surface, info, scene, bare);
            return new(surface.Snapshot(), who, false);
        }
        var dial = new SaveDial(sprites, static () => { }) { Still = true };
        var mon = bare && scene.Look is { } look ? dial.Measured(info, look, scene.Name) : null;
        dial.PaintEdit(surface.Canvas, info, bare ? scene with { Look = null } : scene);
        return new(surface.Snapshot(), mon, false);
    }

    private void StopRolling()
    {
        _glide?.Stop();
        _roll = null;
        _dial.EndRoll();
    }

    protected void Close(bool written)
    {
        if (_closed) return;
        _closed = true;
        TouchMode.Changed -= StyleChanged;
        Opened.Remove(this);
        StopRolling();
        Closing();
        _router?.Remove(this);
        _host.Remove(_overlay);
        _slider?.Free();
        _board?.Free();
        _done.TrySetResult(written);
    }
}
