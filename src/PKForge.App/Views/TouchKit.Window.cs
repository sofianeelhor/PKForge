using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The window for two thumbs: its pages on the left wheel, what is on the open one between the wheels, what it is about
/// on the card, what can be done on the right wheel. A window laid out for the pad has it by itself; one that wants its
/// own puts it in place of any of the parts (<see cref="TouchLeft"/>, <see cref="TouchTop"/>, <see cref="TouchMiddle"/>,
/// <see cref="TouchCard"/>, <see cref="TouchRight"/>), or of the whole (<see cref="PaintTouch"/>).
/// </summary>
internal abstract partial class DialWindow
{
    /// <summary>Where the window's parts stand.</summary>
    /// <param name="LeftWheel">The pages have a wheel; without one the middle has its room.</param>
    /// <param name="RightWheel">More than one thing can be done, or a number turns: a wheel stands there.</param>
    protected readonly record struct TouchPlan(bool LeftWheel, bool RightWheel, float Left, float Right, float Card, float Top, float Foot);

    private TouchBoard? _board;
    private TouchWheel? _pagesWheel, _deedsWheel;
    private TouchList? _slider;
    private TouchDrum? _drum;
    private TouchDigits? _digits;

    private bool _touch, _byPad, _writing;
    private float _laidFor, _laidSlack;
    private TouchPlan _plan;

    /// <summary>The window is laid out for the fingers: <see cref="Lay"/> may lay other cells then.</summary>
    protected bool ByTouch => _touch;

    protected TouchPlan Parts => _plan;

    /// <summary>What the window's pieces are painted on; it holds the finger.</summary>
    protected TouchBoard Board => _board ??= new(_canvas, _canvas.InvalidateSurface)
    {
        Busy = () => _busy || _closed,
        Swiped = way => { if (_putBack is null && Pages.Count > 1) Safely(() => TurnPage(_page + way)); },
    };

    // The player chose the other way to play while the window is open.
    private void StyleChanged()
    {
        if (_closed) return;
        LetFingerGo();
        if (!_busy) Build();
    }

    /// <summary>Runs before each layout: which of the two the window is.</summary>
    private void Style()
    {
        if (_touch == TouchMode.On) return;
        _touch = TouchMode.On;
        (_row, _writing) = (0, false);
        _slider?.Free();
    }

    // ── Laid out for the fingers ───────────────────────────────────────────

    /// <summary>A list as the page asked for it, its rows made as they come in sight.</summary>
    private sealed record Lines(string Word, int Count, int Columns, float Top, float Bottom, float Tall, float Gap, float? Until, Func<int, (EditCell Cell, Stop? Stop)> Make)
    {
        public readonly Dictionary<int, (EditCell Cell, Stop? Stop)> Made = [];
        public int Rows => (Count + Columns - 1) / Columns;
    }

    private Lines? _lines;
    private (IReadOnlyList<string> Names, int Active, Action<int> Pick)? _tabs;
    private int _rowSeen;
    private string _listed = "", _seen = "";
    // Where the fixed cells begin, row by row, when they are taller than the page.
    private IReadOnlyList<float>? _edges;
    private Func<float, float> _lay = static y => y;

    private const float LeastRow = 36;

    private void ManyTouch(string word, int count, int columns, float top, float bottom, float tall, float gap, float? until, Func<int, (EditCell Cell, Stop? Stop)> make)
    {
        // No cell narrower or lower than a finger.
        var wide = (until ?? Right) - Left - TouchList.ThumbRoom;
        columns = Math.Clamp((int)((wide + gap) / (TouchPage.Finger + gap)), 1, columns);
        tall = MathF.Max(tall, columns == 1 ? LeastRow : TouchPage.Finger);
        if (_cursor.StartsWith(word, StringComparison.Ordinal) && int.TryParse(_cursor.AsSpan(word.Length), out var held) && held >= count && count > 0) _cursor = $"{word}{count - 1}";
        _lines = new(word, count, columns, top, bottom, tall, gap, until, make);
        _list = (word, columns, 1);
    }

    // The list's cells near the ones in sight, for the pad; and the one chosen, wherever it is.
    private void Listed(float top, float bottom)
    {
        if (_lines is not { } lines) return;
        var pitch = lines.Tall + lines.Gap;
        var rows = Math.Max(1, (int)((bottom - top + lines.Gap) / pitch));
        _list = (lines.Word, lines.Columns, rows);
        _rowsMore = Math.Max(0, lines.Rows - rows);
        _row = Math.Clamp(_row, 0, _rowsMore);
        var shape = Shape(lines, top, bottom);
        var slider = Slider;
        var about = $"{_page}/{_tabOn}/{lines.Word}/{lines.Count}/{lines.Columns}";
        if (about != _listed || _row != _rowSeen) slider.Set(_row * pitch);
        if (about != _listed || _cursor != _seen)
        {
            slider.Stale();
            if (IndexOf(_cursor, lines.Word) is { } i) slider.Reveal(shape, i / lines.Columns);
        }
        (_listed, _seen) = (about, _cursor);
        _row = _rowSeen = Math.Clamp((int)MathF.Round(slider.Offset / pitch), 0, _rowsMore);
        void Put(int i, bool there)
        {
            var (cell, stop) = Made(lines, i);
            var y = top + i / lines.Columns * pitch - slider.Offset;
            if (stop is not null) _stops[cell.Key] = stop;
            if (there) _cells.Add(Placed(lines, cell, stop, i, y));
        }
        for (var i = Math.Max(0, _row) * lines.Columns; i < Math.Min(lines.Count, (_row + rows) * lines.Columns); i++) Put(i, true);
        foreach (var key in (string[])[_cursor, _spot])
            if (IndexOf(key, lines.Word) is { } on && on < lines.Count && !_stops.ContainsKey(key)) Put(on, false);
    }

    private (EditCell Cell, Stop? Stop) Made(Lines lines, int i)
    {
        if (lines.Made.TryGetValue(i, out var made)) return made;
        try
        {
            var (cell, stop) = lines.Make(i);
            made = (cell with { Key = $"{lines.Word}{i}", Still = stop is null }, stop);
        }
        // As when the page is laid out: what this game can't describe is no crash.
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException) { made = (Cell($"{lines.Word}{i}", EditKind.Line) with { Still = true }, null); }
        return lines.Made[i] = made;
    }

    private EditCell Placed(Lines lines, EditCell cell, Stop? stop, int i, float y)
    {
        var right = (lines.Until ?? Right) - (Scrolling(lines) ? TouchList.ThumbRoom : 0);
        var wide = (right - Left + lines.Gap) / lines.Columns;
        return cell with { Left = Left + i % lines.Columns * wide, Right = Left + (i % lines.Columns + 1) * wide - lines.Gap, Top = y, Bottom = y + lines.Tall };
    }

    private bool Scrolling(Lines lines) => _lineFoot is var (top, bottom) && lines.Rows * (lines.Tall + lines.Gap) - lines.Gap > bottom - top;
    private (float Top, float Bottom) _lineFoot = (48, 354);

    private TouchList Slider => _slider ??= new(_canvas.Dispatcher)
    {
        Moved = () =>
        {
            // Where the pad goes on from.
            if (_lines is { } lines) _row = _rowSeen = Math.Clamp((int)MathF.Round(_slider!.Offset / (lines.Tall + lines.Gap)), 0, _rowsMore);
        },
    };

    private TouchRows Shape(Lines lines, float top, float bottom)
    {
        var p = _board?.Page;
        // Rows run to the screen's foot: a list that is cut there says it goes on.
        var foot = Scrolling(lines) ? MathF.Max(bottom, (p?.Height ?? TouchPage.Tall) - 0) : bottom;
        return new(_plan.Left, CellX((lines.Until ?? Right)), top, foot, lines.Rows, lines.Tall + lines.Gap, row => RowKey(lines, row), (a, row, y) => PaintRow(a, lines, row, y)) { Tail = Scrolling(lines) ? 8 : 0 };
    }

    private float CellX(float k) => _plan.Left + (k - Left) * (_plan.Right - _plan.Left) / (Right - Left);

    /// <summary>
    /// Gives a page laid out for the pad its place between the wheels: what can be touched grows to a finger's size, the ground
    /// between shrinks, what is left is shared. When it still doesn't fit, the page turns under the finger.
    /// </summary>
    private void Spread()
    {
        var p = _board?.Page;
        var height = p?.Height ?? TouchPage.Tall;
        (_laidFor, _laidSlack) = (height, p?.Width ?? TouchPage.Wide);
        _plan = PlanTouch(p ?? new TouchPage(new SKImageInfo(2400, 1080)));
        var (top, foot) = (_plan.Top, _plan.Foot);
        var tabs = _cells.Where(c => c.Kind == EditKind.Tab).ToList();
        _cells.RemoveAll(c => c.Kind is EditKind.Tab or EditKind.Rail);
        _edges = null;
        var cuts = _cells.SelectMany(c => (float[])[c.Top, c.Bottom]).Concat(_lines is { } l ? [l.Top, l.Bottom] : []).Order().ToList();
        for (var i = cuts.Count - 1; i > 0; i--) if (cuts[i] - cuts[i - 1] < 0.6f) cuts.RemoveAt(i);
        if (cuts.Count < 2)
        {
            _lay = static y => y;
            _cells.AddRange(tabs);
            return;
        }
        var n = cuts.Count - 1;
        int At(float y) => cuts.FindIndex(c => MathF.Abs(c - y) < 0.7f);
        var spans = _cells.Select(c => (From: At(c.Top), To: At(c.Bottom), Need: Need(c))).Where(s => s.To > s.From).ToList();
        var many = _lines is { } listed ? (From: At(listed.Top), To: At(listed.Bottom)) : (From: -1, To: -1);
        var covered = new bool[n];
        foreach (var (from, to, _) in spans) for (var i = from; i < to; i++) covered[i] = true;
        for (var i = many.From; i >= 0 && i < many.To; i++) covered[i] = true;
        var (least, wish) = (new float[n], new float[n]);
        for (var i = 0; i < n; i++) (least[i], wish[i]) = covered[i] ? (0.3f, cuts[i + 1] - cuts[i]) : (MathF.Min(2, cuts[i + 1] - cuts[i]), MathF.Min(4, cuts[i + 1] - cuts[i]));
        void Grow(float[] rows, int from, int to, float need)
        {
            var now = rows[from..to].Sum();
            if (now >= need) return;
            for (var i = from; i < to; i++) rows[i] = covered[i] ? rows[i] + (need - now) * (cuts[i + 1] - cuts[i]) / Enumerable.Range(from, to - from).Where(j => covered[j]).Sum(j => cuts[j + 1] - cuts[j]) : rows[i];
        }
        foreach (var (from, to, need) in spans.OrderBy(s => s.To - s.From)) { Grow(least, from, to, need); Grow(wish, from, to, need); }
        if (many.From >= 0) { Grow(least, many.From, many.To, 130); Grow(wish, many.From, many.To, 130); }
        var (room, few, all) = (foot - top, least.Sum(), wish.Sum());
        if (all > room && few <= room) for (var i = 0; i < n; i++) wish[i] = least[i] + (wish[i] - least[i]) * (room - few) / MathF.Max(0.01f, all - few);
        else if (all < room && many.From >= 0) Grow(wish, many.From, many.To, wish[many.From..many.To].Sum() + room - all);
        else if (all < room)
        {
            var solid = Enumerable.Range(0, n).Where(i => covered[i]).Sum(i => wish[i]);
            var more = MathF.Min(1.35f, (room - (all - solid)) / solid);
            for (var i = 0; i < n; i++) if (covered[i]) wish[i] *= more;
        }
        var places = new float[n + 1];
        places[0] = top;
        for (var i = 0; i < n; i++) places[i + 1] = places[i] + wish[i];
        _lay = y =>
        {
            if (y <= cuts[0]) return places[0] + y - cuts[0];
            for (var i = 0; i < n; i++) if (y <= cuts[i + 1]) return places[i] + (y - cuts[i]) / (cuts[i + 1] - cuts[i]) * wish[i];
            return places[n] + y - cuts[n];
        };
        // Taller than its place: cut where no cell stands across, and turned by the finger.
        if (many.From < 0 && places[n] > foot + 1)
        {
            var edges = new List<float> { 0 };
            for (var i = 1; i < n; i++)
                if (covered[i] && spans.All(s => s.To <= i || s.From >= i)) edges.Add(places[i] - top);
            edges.Add(places[n] - top + 3);
            _edges = edges;
        }
        for (var i = 0; i < _cells.Count; i++) _cells[i] = _cells[i] with { Top = MathF.Round(_lay(_cells[i].Top)), Bottom = MathF.Round(_lay(_cells[i].Bottom)) };
        _lineFoot = _lines is { } lines0 ? (_lay(lines0.Top), _lay(lines0.Bottom)) : (top, foot);
        Listed(_lineFoot.Top, _lineFoot.Bottom);
        Replan();
        if (_edges is not null)
        {
            var about = $"{_page}/{_tabOn}/fixed";
            if (about != _listed) Slider.Set(0);
            _listed = about;
            Slider.Stale();
        }
        _cells.AddRange(tabs);

        float Need(EditCell c) => c.Still || !Answers(c) ? MathF.Min(c.Bottom - c.Top, c.Kind == EditKind.Caption ? 12 : MathF.Max(c.Kind == EditKind.Totals ? 36 : c.Bottom - c.Top > 26 ? 30 : 16, (c.Bottom - c.Top) * 0.75f))
            : c.Kind == EditKind.Number ? TouchPage.Finger - 2 : MathF.Max(c.Right - c.Left > 250 && c.Kind == EditKind.Line ? LeastRow : TouchPage.Finger, c.Kind is EditKind.Line or EditKind.Type or EditKind.Mark ? 0 : MathF.Min(c.Bottom - c.Top, 64) * 0.9f);
    }

    // What the chosen row does is known once its list is laid out, and changes with the row.
    private void Replan()
    {
        if (_board?.Page is { } p) _plan = _plan with { RightWheel = PlanTouch(p).RightWheel };
    }

    /// <summary>A touch on it does something, or says why it can't.</summary>
    private bool Answers(EditCell cell) => !cell.Still && _stops.GetValueOrDefault(cell.Key) is { } stop
        && (stop.Activate is not null || stop.Turn is not null || stop.Change is not null || stop.More.Length > 0 || Listing(cell.Key));

    private bool Listing(string key) => _list.Columns > 0 && IndexOf(key, _list.Word) is not null;

    /// <summary>Where the parts stand. A window without pages gives the left wheel's room to its middle.</summary>
    protected virtual TouchPlan PlanTouch(TouchPage p)
    {
        var left = Pages.Count > 1 || _tabs is not null;
        var right = Counting && !_writing || Slices().Count > (MainDeed >= 0 || Saving is not null ? 0 : 1);
        if (_writing) right = false;
        return left ? new(true, right, p.Left + 4, p.Right, p.Card, p.Top, p.Foot)
            : new(false, right, 44, p.Right - 25, p.Card - 25, p.Top, p.Foot);
    }

    // ── What the right thumb has ───────────────────────────────────────────

    // Words that throw something away: they go to the top of the wheel, in red.
    private static readonly string[] Risky = ["Throw", "Release", "Empty", "Delete", "Erase", "Take it out", "Clear them all"];

    private bool Red(int deed) => Risky.Any(word => _deeds[deed].Shown.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>What the panel's things are about, as they were painted: a touch is on what the player saw.</summary>
    private Action Dealt(int index)
    {
        var (name, about) = (_deeds[index].Shown.Name, Subject);
        return () => Safely(() =>
        {
            if (about != Subject || index >= _deeds.Count || _deeds[index].Shown.Name != name) return;
            Keep();
            if (index < _deeds.Count && _deeds[index].Shown.Name == name) Deal(index);
        });
    }

    /// <summary>Something the window can do, by the name <see cref="Do(string, string, Func{Task}, string?, string?, bool)"/> gave it; null when it can't now.</summary>
    protected Action? DeedNamed(string name) => _deeds.FindIndex(d => d.Shown.Name == name) is >= 0 and var i && !_deeds[i].Shown.Off ? Dealt(i) : null;

    /// <summary>Runs a touch's act, unless the window can't take one now.</summary>
    protected void Safely(Action act)
    {
        if (_busy || _closed) return;
        _byPad = false;
        act();
        _canvas.InvalidateSurface();
    }

    /// <summary>A number that turns keeps its value: something else was touched.</summary>
    private void Keep()
    {
        if (_putBack is null) return;
        if (_drum?.Owed() is { } owed) TurnTo(owed);
        (_putBack, _writing) = (null, false);
        Show();
        Turned();
    }

    private (string Key, string Text)? Saving => LastKeys.FirstOrDefault(k => k.Item1 == "+") is { Item1: not null } key ? key : null;

    /// <summary>The act the whole page is for, by its place in the panel: it has a plate at the foot of the right side, not a slice.</summary>
    protected virtual int MainDeed => _deeds.FindIndex(d => d.Shown.Pad == "+" && (d.Shown.Icon is "art_legal" or "art_batch" or "art_sort" or "art_preset" or "art_stats" || d.Shown.Name.StartsWith("Make ", StringComparison.Ordinal)));

    // The window's own "Undo" goes beside its "Save".
    private int UndoOf() => Saving is null && MainDeed < 0 ? -1 : _deeds.FindIndex(d => d.Shown.Name == "Undo");

    /// <summary>The deed that is what a touch on the chosen thing does, by its button or by its words.</summary>
    private int Said(string verb) => _deeds.FindIndex(d => d.Shown.Pad == "A" || d.Shown.Name.StartsWith(verb, StringComparison.OrdinalIgnoreCase) || d.Short.Equals(verb, StringComparison.OrdinalIgnoreCase) || (verb, d.Shown.Name) is ("Put back", "Put it back") or ("Place", "Move it here" or "Swap them"));

    /// <summary>What can be done, as the right wheel's slices: what throws away first, the main act last.</summary>
    protected virtual IReadOnlyList<TouchSlice> Slices()
    {
        var verb = "";
        if (!TouchTakes && Listing(_cursor) && _stops.GetValueOrDefault(_cursor) is { Activate: not null } stop && Chosen(_cursor) is { Mood: 0 } or { Kind: not EditKind.Line } && _stops[_cursor].Activate is not null) verb = _stops[_cursor].Verb;
        var said = verb.Length > 0 ? Said(verb) : -1;
        var undo = UndoOf();
        var ends = MainDeed;
        var main = said >= 0 ? said : verb.Length > 0 || ends >= 0 ? -1 : _deeds.FindIndex(d => d.Shown.Pad == "+" && !d.Shown.Off);
        var slices = new List<(int Rank, TouchSlice Slice)>();
        for (var i = 0; i < _deeds.Count; i++)
        {
            if (i == undo || i == ends || PlacedAside(_deeds[i].Shown.Name)) continue;
            var shown = _deeds[i].Shown;
            var red = Red(i);
            var on = _byPad ? _cursor == $"act{i}" : i == main && !red;
            slices.Add((i == main && !red ? 2 : red ? 0 : 1, new(Said(_deeds[i].Shown.Name, _deeds[i].Short),  shown.Icon, shown.Off ? null : Dealt(i), shown.Off ? TouchLook.Off : on ? TouchLook.Lit : red ? TouchLook.Red : TouchLook.Cold)));
        }
        // A way back that says more than "back" is said, once.
        if (verb != "Put back" && Said("Put back") < 0 && LastKeys.FirstOrDefault(k => k.Item1 == "B").Item2 is "Put back") slices.Add((1, new("Put back", "art_undo", Leaves)));
        if (verb.Length > 0 && said < 0)
        {
            var key = _cursor;
            slices.Add((3, new(verb, VerbIcon(verb), () => Safely(() => { if (_cursor != key) return; Keep(); Activate(); }), _byPad ? TouchLook.Cold : TouchLook.Lit)));
        }
        return [.. slices.OrderBy(s => s.Rank).Select(s => s.Slice)];
    }

    // In as few lines as it takes: a word of its own goes before a longer name.
    private static string Said(string name, string shortly) => ChipArt.Measure(name) <= 76 || Fits(name) && ChipArt.Measure(shortly) > 76 ? name : shortly;

    private EditCell? Chosen(string key) => _cells.Find(c => c.Key == key) ?? (_lines is { } lines && IndexOf(key, lines.Word) is { } i && i < lines.Count ? Made(lines, i).Cell : null);

    private static bool Fits(string word) => ChipArt.Measure(word) <= 76 || SaveDial.Wrap(word, 76).ToList() is { Count: <= 2 } lines && lines.All(l => ChipArt.Measure(l) <= 78);

    private static string VerbIcon(string verb) => verb switch
    {
        "Choose" or "Pick" or "Take" => "art_legal", "Caught" => "px_ball", "Seen" => "px_show", "Not seen" => "px_hide", "Type" => "px_rename", "Change" or "Size" or "How many" => "art_edit", "Go to it" => "px_next", "Catch it" => "px_ball", "Who" => "art_dex", "Open" => "px_show", "Leave it" => "px_delete", _ => "art_legal",
    };

    // ── Painted for the fingers ────────────────────────────────────────────

    private void OnPaintTouch(SKCanvas canvas, SKImageInfo info)
    {
        if (_scene is not { } scene) return;
        if (_dial.HasArrived()) Board.Stir();
        Replan();
        Board.Paint(canvas, info, a => PaintTouch(a, scene));
        // The first picture says how large the page is; a screen that turned or folded says it again.
        if (Board.Page is { } page && (page.Height != _laidFor || page.Width != _laidSlack) && !_busy && !_closed)
            MainThread.BeginInvokeOnMainThread(() => { if (!_closed && !_busy && _touch) Build(); });
    }

    /// <summary>Paints the whole window. The base paints its parts one after the other.</summary>
    protected virtual void PaintTouch(TouchArt a, EditScene s)
    {
        a.Ground();
        _topEnd = 0;
        TouchTop(a, s);
        TouchCard(a, s);
        TouchMiddle(a, s);
        TouchRight(a, s);
        TouchLeft(a, s);
        a.Back(Leaves);
    }

    /// <summary>The way back, in the corner: from a number that turns, to the page.</summary>
    private void Leaves() => Safely(() =>
    {
        if (_putBack is not null) { Keep(); return; }
        LeaveAsync().Observe("dial", error => FailedAsync(error).Observe("dial"));
    });

    /// <summary>The left wheel: the window's pages; its tabs when it has one page only.</summary>
    protected virtual void TouchLeft(TouchArt a, EditScene s)
    {
        if (!_plan.LeftWheel) return;
        _pagesWheel ??= new("left", false);
        if (s.Pages.Count > 1)
            _pagesWheel.Paint(a, [.. s.Pages.Select((page, i) => new TouchSlice(page.Name, page.Icon.Length == 0 ? null : page.Icon, i == _page ? static () => { } : () => Safely(() => { Keep(); if (i != _page && i < Pages.Count) TurnPage(i); }), i == s.Page ? TouchLook.Lit : TouchLook.Cold)
            {
                Face = i < s.Faces.Count && s.Faces[i] is { } who ? (b, at, on) =>
                {
                    _dial.Small(b, who.Look, at.X + 4, at.Y);
                    b.A.Text(who.Level.ToString(CultureInfo.InvariantCulture), at.X - 34, at.Y + 1, on ? DialTone.Current.Rim : DialTone.Current.Value, align: SKTextAlign.Center, shade: DialTone.Current.Shade);
                } : null,
                FaceKey = i < s.Faces.Count ? s.Faces[i] : null,
            })], "pages");
        else if (_tabs is { } tabs)
            _pagesWheel.Paint(a, [.. tabs.Names.Select((name, i) => new TouchSlice(name, null, i == tabs.Active ? static () => { } : () => Safely(() => Tab(i, tabs.Names)), i == tabs.Active ? TouchLook.Lit : TouchLook.Cold))], "tabs");
    }

    private void Tab(int to, IReadOnlyList<string> names)
    {
        Keep();
        if (_tabs is not { } tabs || !tabs.Names.SequenceEqual(names) || to == tabs.Active) return;
        _row = 0;
        tabs.Pick(to);
        Build();
    }

    /// <summary>The wheel says what the page is and no tab stands over it: the name of what it is about does.</summary>
    private bool NameOver(EditScene s) => _tabs is null && s.Title is null && s.Aside.Length == 0 && s.Pages.Count > 1 && s.Name.Length > 0;

    // Where the tabs end: the card's name begins after them.
    private float _topEnd;

    /// <summary>Its tabs stand over the middle, though it has one page only.</summary>
    protected virtual bool TabsOver => false;

    /// <summary>The top of the page: its name unless the wheel says it, and its tabs.</summary>
    protected virtual void TouchTop(TouchArt a, EditScene s)
    {
        if (NameOver(s))
        {
            var room = _plan.Card - _plan.Left - (s.Legal is null && !s.Pending ? 20 : 90);
            var plate = a.NamePlate(s.Name, _plan.Left, room);
            if (s.Legal is not null || s.Pending) a.Verdict(plate, 3, s.Legal, s.Legal is null ? null : Check);
            return;
        }
        // Beside the way back, and beside the lit slice where there is a wheel.
        var x = _plan.LeftWheel ? 110f : 66f;
        var end = _plan.Card - 24;
        var title = s.Title ?? s.Pages[s.Page].Name;
        if ((s.Pages.Count > 1 || TabsOver) && _tabs is { } tabs)
        {
            void Go(int to) => Safely(() => Tab(to, tabs.Names));
            var asks = tabs.Names.Sum(n => MathF.Max(TouchPage.Finger, ChipArt.Measure(n) + 22));
            var turns = asks > end - x || asks + ChipArt.Measure(title) + 14 > end - x && tabs.Names.Count > 3;
            // Its name stands first; what is beside it has what is left.
            var spare = end - x - 14 - (turns ? 190 : asks);
            if (title.Length > 0 && spare >= ChipArt.Measure(title)) x = a.Title(title, x, spare, s.Aside) + 10;
            if (turns)
                a.Turner(x + 42, end + 24, tabs.Names[tabs.Active], way => Go((tabs.Active + way + tabs.Names.Count) % tabs.Names.Count));
            else _topEnd = a.Tabs(x, end + 14, tabs.Names, tabs.Active, Go);
            return;
        }
        if (title.Length > 0) a.Title(title, x, end - x, s.Aside);
        else if (s.Aside.Length > 0) a.Title(s.Aside, x, end - x);
    }

    // ── The middle ─────────────────────────────────────────────────────────

    private Dial Bent() => SaveDial.Touching(_board!.Page!, _plan.Left, _plan.Right, _plan.Card, _lay(Dial.BoxTop), _lay(Dial.BoxBottom));

    /// <summary>The key the page shows as chosen: a list's own, the number that turns, what was asked why, or where the pad is.</summary>
    private string Shown(string cursor) => _byPad || _putBack is not null || Listing(cursor) && !TouchTakes || _stops.GetValueOrDefault(cursor) is { Activate: null, Turn: null, Change: null } ? cursor : "";

    /// <summary>A touch on the verdict opens what it says.</summary>
    protected virtual bool Explains => false;

    private Action? Check => Explains ? () => Safely(() => OnHit(new("legal", 0))) : null;

    private EditCell Live(EditCell cell) => cell.Still || Answers(cell) || cell.Kind == EditKind.Number ? cell : cell with { Still = true };

    /// <summary>The window's cells, each where it stands. A list turns under the finger.</summary>
    protected virtual void TouchMiddle(TouchArt a, EditScene s)
    {
        if (a.P.Height != _laidFor) return;
        var at = Bent();
        var lines = _lines;
        var on = Shown(_cursor);
        var fixedCells = s.Cells.Where(c => c.Kind != EditKind.Tab && (lines is null || IndexOf(c.Key, lines.Word) is null)).Select(Live).ToList();
        var scene = s with { Cells = fixedCells, Cursor = on };
        // Rows a page lays out itself turn one by one; their thumb takes its room from them.
        var steps = lines is null && _list.Columns > 0 && _rowsMore > 0;
        var slim = steps ? SaveDial.Touching(a.P, _plan.Left, _plan.Right - TouchList.ThumbRoom, _plan.Card, at.WallTop, at.WallBottom) : at;
        if (_edges is { } edges)
        {
            // Taller than its place: strips of it follow the finger.
            var rows = new TouchRows(_plan.Left, _plan.Right, _plan.Top, a.P.Height, edges.Count - 1, 1, row => (s.Cells, on, s.Turning, row), (b, row, y) =>
            {
                var from = _plan.Top + edges[row];
                var narrow = SaveDial.Touching(b.P, _plan.Left, _plan.Right - TouchList.ThumbRoom, _plan.Card, 0, 0);
                foreach (var cell in fixedCells.Where(c => c.Top >= from - 2 && c.Top < _plan.Top + edges[row + 1] - 2).OrderBy(c => c.Key == on))
                {
                    var placed = cell with { Top = cell.Top - from + y, Bottom = cell.Bottom - from + y };
                    _dial.TouchCell(b, narrow, scene, placed, !cell.Still && On(cell, on));
                    Answer(b, narrow, placed, cell);
                }
            }) { Edges = edges, Tail = 8 };
            Slider.Paint(a, rows);
        }
        else a.Layer("cells", (s.Cells, on, s.Turning, s.Empty, s.Wall, _plan, _laidSlack), b =>
        {
            _dial.TouchCells(b, slim, scene with { Empty = null });
            if (s.Empty is { } empty) Nothing(b, empty, s is { Name.Length: 0, Note.Length: 0, Facts.Count: 0, Look: null, Item: null, Preview: null });
            foreach (var cell in fixedCells) Answer(b, slim, cell, cell);
        });
        if (lines is not null && s.Empty is null) Slider.Paint(a, Shape(lines, _lineFoot.Top, _lineFoot.Bottom));
        if (steps) Steps(a, s);
    }

    /// <summary>What a page without anything says; alone on it, it has the room of the card too.</summary>
    private void Nothing(TouchArt a, string words, bool alone)
    {
        var (p, t) = (a.P, DialTone.Current);
        var (left, right) = (_plan.Left + 12, alone ? _plan.RightWheel ? p.Before(p.Cy, 24) : p.Width - 24 : _plan.Right - 8);
        var large = ChipArt.Measure(words, 24) <= right - left;
        var lines = large ? [words] : SaveDial.Wrap(words, (right - left) * 0.8f).ToList();
        var y = p.Cy - (lines.Count - 1) * 9;
        foreach (var line in lines) { a.A.Text(line, (left + right) / 2, y, large ? TouchArt.Soft : t.Value, large ? 24 : 12, SKTextAlign.Center, t.Shade); y += 18; }
    }

    private static bool On(EditCell cell, string cursor) => cell.Kind == EditKind.Stat ? cursor == $"iv{cell.Numbers[0]}" || cursor == $"ev{cell.Numbers[0]}" : cell.Key == cursor;

    /// <summary>Registers what a touch on a cell does, and shows both ways where there are two.</summary>
    private void Answer(TouchArt a, Dial at, EditCell cell, EditCell was)
    {
        if (cell.Still || cell.Kind == EditKind.Stat) return;
        var (left, right) = (SaveDial.K(at, cell.Left), SaveDial.K(at, cell.Right));
        if (_stops.GetValueOrDefault(cell.Key) is { Change: { }, Activate: null, Turn: null })
        {
            var (m, y) = ((left + right) / 2, (cell.Top + cell.Bottom) / 2);
            TouchArt.Chevron(a.A, left + a.P.E(y) + 12, y, -1, DialTone.Current.ColdInk, 4);
            TouchArt.Chevron(a.A, right + a.P.E(y) - 12, y, 1, DialTone.Current.ColdInk, 4);
            a.Hit(a.P.Bent(left, m, cell.Top, cell.Bottom), () => Safely(() => Pressed(was, -1)));
            a.Hit(a.P.Bent(m, right, cell.Top, cell.Bottom), () => Safely(() => Pressed(was, 1)));
            return;
        }
        // Six rows of numbers are a hair lower than a finger: the ground between them is theirs too.
        var more = cell.Kind == EditKind.Number ? 1 : 0;
        a.Hit(a.P.Bent(left, right, cell.Top - more, cell.Bottom + more), () => Safely(() => Pressed(was, 0)));
    }

    private object RowKey(Lines lines, int row)
    {
        var on = Shown(_cursor);
        var held = IndexOf(on, lines.Word) is { } i && i / lines.Columns == row ? i : -1;
        return (lines, held, _putBack is not null && held >= 0);
    }

    private void PaintRow(TouchArt a, Lines lines, int row, float y)
    {
        var at = Bent();
        var on = Shown(_cursor);
        var scene = _scene! with { Cursor = on };
        foreach (var i in Enumerable.Range(row * lines.Columns, Math.Max(0, Math.Min(lines.Count, (row + 1) * lines.Columns) - row * lines.Columns)).OrderBy(i => $"{lines.Word}{i}" == on))
        {
            var (cell, stop) = Made(lines, i);
            var placed = Placed(lines, cell, stop, i, y);
            _dial.TouchCell(a, at, scene, placed, !placed.Still && placed.Key == on);
            if (!placed.Still) a.Hit(a.P.Bent(SaveDial.K(at, placed.Left), SaveDial.K(at, placed.Right), placed.Top, placed.Bottom), () => Safely(() => Chose(lines, i, cell)));
        }
    }

    /// <summary>A touch in a list: on the thing the player saw there, never on what took its place since.</summary>
    private void Chose(Lines was, int i, EditCell cell)
    {
        Keep();
        if (_lines is not { } lines || lines.Word != was.Word || i >= lines.Count) return;
        var (now, stop) = Made(lines, i);
        if (stop is null || now.Value != cell.Value || now.Label != cell.Label) return;
        _stops[now.Key] = stop;
        // What only flips, and what the page takes at once, is done; anything else is chosen, its acts come under the right thumb.
        var again = now.Key == _cursor && !_byPad;
        Aim(now.Key);
        if (stop.Turn is not null && !Offers || TouchTakes || cell is { Kind: EditKind.Line, Mood: > 0 } || again) Activate();
    }

    private void Pressed(EditCell was, int side)
    {
        if (_putBack is not null && was.Key == _cursor) return;
        Keep();
        if (_cells.Find(c => !c.Still && c.Key == was.Key) is not { } cell) return;
        // A list a page lays out itself: its keys are places, another thing may stand there by now.
        if (Listing(cell.Key) && (cell.Value != was.Value || cell.Label != was.Label)) return;
        var takes = TouchTakes || !Listing(cell.Key) || cell.Key == _cursor;
        Aim(cell.Key);
        if (side != 0 && _stops.GetValueOrDefault(cell.Key)?.Change is { } change) Run(() => { change(side); return Task.CompletedTask; });
        else if (takes) Activate();
    }

    // ── Rows a page lays out itself ────────────────────────────────────────

    private sealed class RowGrip(DialWindow window, bool thumb) : ITouchGrip
    {
        private float _from, _at;
        private int _row;

        public bool Down(SKPoint at) { (_from, _row) = (at.Y, window._row); if (thumb) Move(at); return thumb; }
        public bool Take(SKPoint from, SKPoint to) => thumb || MathF.Abs(to.Y - from.Y) >= MathF.Abs(to.X - from.X);
        public void Let(SKPoint at, SKPoint speed, bool cut) { if (!cut && !thumb && MathF.Abs(speed.Y) > 0.3f) window.Rowed(window._row - Math.Sign(speed.Y) * (window._list.Rows - 1)); }

        public void Move(SKPoint to)
        {
            if (window._busy || window._closed) return;
            _at = to.Y;
            var (top, bottom) = (window._plan.Top, window._plan.Foot);
            if (thumb) window.Rowed((int)MathF.Round((_at - top - 27) / (bottom - top - 54) * window._rowsMore));
            else window.Rowed(_row - (int)MathF.Round((_at - _from) / ((bottom - top) / Math.Max(1, window._list.Rows))));
        }
    }

    private RowGrip? _rowDrag, _rowThumb;

    private void Rowed(int row)
    {
        row = Math.Clamp(row, 0, _rowsMore);
        if (row == _row) return;
        var before = _cursor;
        Bring(row);
        Land(before);
    }

    private void Steps(TouchArt a, EditScene s)
    {
        var (top, bottom) = (_plan.Top, _plan.Foot);
        var tall = MathF.Max(54, (bottom - top) * _list.Rows / (_rowsMore + _list.Rows));
        a.Grip(a.P.Bent(_plan.Left, _plan.Right - TouchList.ThumbRoom, top, bottom), _rowDrag ??= new(this, false));
        TouchList.Rail(a, _plan.Right - TouchList.ThumbWide, top, bottom, top + (bottom - top - tall) * _row / _rowsMore, tall);
        a.Grip(a.P.Bent(_plan.Right - TouchList.ThumbWide - 10, _plan.Right + 10, top, bottom), _rowThumb ??= new(this, true));
    }

    // ── The card ───────────────────────────────────────────────────────────

    /// <summary>What there is to say of the chosen thing, or what was just done.</summary>
    private (string Text, SKColor Ink) Telling(EditScene s)
    {
        var t = DialTone.Current;
        var stop = _stops.GetValueOrDefault(Shown(_cursor));
        var (told, more) = stop is null ? Resting : (stop.Told, stop.More);
        if (s.Refused) return ($"{s.Told} {s.More}".Trim(), TouchArt.DangerInk);
        // The window's own words, of what it just did.
        if (s.Told.Length > 0 && s.Told != told && s.Told != (_stops.GetValueOrDefault(_cursor)?.Told ?? Resting.Told)) return ($"{s.Told} {s.More}".Trim(), t.Best);
        if (stop is null || more.Length == 0 || s.Note.Contains(more.TrimEnd('.'), StringComparison.OrdinalIgnoreCase)) return ("", t.Value);
        // As a sentence of its own: the name it went after stands over it.
        var alone = char.ToUpperInvariant(more[0]) + more[1..];
        return (s.Name.Length == 0 && told.Length > 0 ? $"{told}: {more}" : alone, PksmPaint.Mix(t.Label, t.Value, 0.6f));
    }

    /// <summary>Who or what it is about; or the number that turns.</summary>
    protected virtual void TouchCard(TouchArt a, EditScene s)
    {
        if (Counting) { TouchNumber(a, s); return; }
        var slices = Slices();
        var main = MainDeed;
        var keeps = main >= 0 || Saving is not null;
        var ends = keeps || slices.Count == 1;
        var (told, ink) = Telling(s);
        a.Layer("card", (s, told, ink, _plan, ends, _topEnd, NameOver(s)), b => _stood = _dial.TouchCard(b, s, new(_plan.Card, _plan.RightWheel, a.P.Height - (ends ? 54 : 4), NameOver(s), _topEnd), told, ink, Check, _bare));
        if (!ends) return;
        // One thing to do has a plate of its own; so do what keeps the changes and what takes one back.
        var undo = UndoOf();
        var back = undo >= 0 && !_deeds[undo].Shown.Off ? Dealt(undo) : null;
        if (main >= 0) a.Ends(undo >= 0 ? "Undo" : null, back, _deeds[main].Shown.Name, _deeds[main].Shown.Off ? null : Dealt(main), undo >= 0 ? null : _deeds[main].Shown.Icon, _plan.RightWheel, _plan.Card);
        else if (Saving is { } save) a.Ends(undo >= 0 ? "Undo" : null, back, save.Text, () => Safely(OnPadPlus), wheel: _plan.RightWheel, left: _plan.Card);
        else
        {
            var only = slices[0];
            a.Button(TouchPage.Band(y => _plan.Card + 8 + a.P.E(y), _ => a.P.Width - 10, a.P.Height - 54, a.P.Height - 8), only.Word, only.Icon, only.Act, only.Look == TouchLook.Cold ? TouchLook.Lit : only.Look, 24, scale: 1.6667f);
        }
    }

    // The window as it stands, painted aside; and where who stands on it is, in the units of a page made for the pad.
    private (float X, float Foot, float Step)? PictureTouch(SKSurface surface, SKImageInfo info, EditScene scene, bool bare)
    {
        var aside = new TouchBoard(null, static () => { });
        (_bare, _stood) = (bare, null);
        try { aside.Paint(surface.Canvas, info, a => PaintTouch(a, scene)); }
        finally { _bare = false; }
        var (here, there) = (aside.Page!.Unit, new ChipPage(info));
        aside.Free();
        return !bare || _stood is not { } at ? null : (at.X * here / there.Unit, at.Foot * here / there.Unit - there.Spare, at.Step * here / there.Unit);
    }

    // Who the page is about is somewhere else for now: its place is left empty.
    private bool _bare;

    // What the pad's + does, from its plate.
    private void OnPadPlus()
    {
        Press(PadButton.Start);
        _byPad = false;
    }

    private (float X, float Foot, float Step)? _stood;

    /// <summary>What can be done: on a wheel under the thumb. A number that turns has its drum there.</summary>
    protected virtual void TouchRight(TouchArt a, EditScene s)
    {
        if (Counting) { PaintCount(a); return; }
        if (!_plan.RightWheel) return;
        var slices = Slices();
        (_deedsWheel ??= new("right", true)).Paint(a, slices, $"deeds{_page}", (MainDeed >= 0 || Saving is not null) && slices.Count <= 6 ? a.P.Step : null);
    }

    // ── A number that turns ────────────────────────────────────────────────

    /// <summary>The number under the cursor, and between what it goes.</summary>
    private (int Now, int Least, int Most)? Number
    {
        get
        {
            var turn = _stops.GetValueOrDefault(_cursor)?.Turn;
            var read = Chosen(_cursor) is { } cell ? SaveDial.NumberIn(_cells, cell) : null;
            if (turn?.Now is { } now) return (now(), turn.Least, turn.Most);
            return turn is null ? null : read;
        }
    }

    private void Write()
    {
        if (Number is not { } number) return;
        _digits ??= new();
        _digits.Start(number.Now, number.Most);
        _writing = true;
        _plan = PlanTouch(_board!.Page!);
        Show();
    }

    /// <summary>Turns the number under the cursor to a value: at once when its owner takes one, else by its steps, as many as it takes.</summary>
    private void TurnTo(int target)
    {
        if (_putBack is null || _stops.GetValueOrDefault(_cursor)?.Turn is not { } turn) return;
        Run(() =>
        {
            if (turn.Set is { } set) { set(target); return Task.CompletedTask; }
            // Some count from what the number is now, others from what it was when the page was laid out: these are laid out after each step.
            var counts = true;
            for (var tries = 0; tries < 300 && Number is { } from && from.Now != target; tries++)
            {
                var way = Math.Sign(target - from.Now);
                Stepped(way);
                if (_closed || Number is not { } then) break;
                var by = Math.Abs(then.Now - from.Now);
                // It is at its end, or it went past.
                if (by == 0 || Math.Sign(target - then.Now) != way) break;
                var left = Math.Abs(target - then.Now) / by;
                if (!counts || left < 3) continue;
                var again = _stops.GetValueOrDefault(_cursor)?.Turn;
                for (; left > 0; left--) again?.Step(way);
                Refresh();
                if (_closed) break;
                LayOut();
                counts = Number is { } far && Math.Abs(far.Now - then.Now) > by;
            }
            return Task.CompletedTask;
        });
    }

    private void Stepped(int way)
    {
        _stops.GetValueOrDefault(_cursor)?.Turn?.Step(way);
        Refresh();
        if (!_closed) LayOut();
    }

    /// <summary>How many lines of the note stand over a number that turns.</summary>
    protected virtual int NoteRows => 2;

    /// <summary>The card while a number turns: what it is, its quick values, what else can be done with it, then Undo and Done.</summary>
    protected virtual void TouchNumber(TouchArt a, EditScene s)
    {
        var t = DialTone.Current;
        var p = a.P;
        var turn = _stops.GetValueOrDefault(_cursor)?.Turn;
        var wheel = !_writing;
        float L(float y, float k = 0) => _plan.Card + p.E(y) + k;
        float R(float y, float k = 0) => (wheel ? p.Before(y, 14) : p.Width - 10) - k;
        void Ends() => a.Ends("Undo", _putBack is null ? null : () => Safely(() => { _writing = false; _drum?.Owed(); OnTurning(PadButton.B); }), "Done", () => Safely(() =>
        {
            if (_putBack is null) { LeaveAsync().Observe("dial", error => FailedAsync(error).Observe("dial")); return; }
            if (_writing && _digits is { } typed)
            {
                _writing = false;
                TurnTo((int)Math.Clamp(typed.Value, Number?.Least ?? 0, int.MaxValue));
            }
            else if (_drum?.Owed() is { } owed) TurnTo(owed);
            OnTurning(PadButton.A);
        }), wheel: wheel, left: _plan.Card);
        if (_writing)
        {
            a.Layer("typed", (_digits!.Text, s, _plan), b =>
            {
                b.Panel(70, false, _plan.Card);
                var (name, size) = TouchArt.Sized(Naming(s), 150);
                b.A.Text(name, L(30, 14), 30, t.Rim, size, shade: t.Shade);
                b.A.Text(_digits.Text, p.Width - 18, 34, t.Rim, _digits.Text.Length > 6 ? 36 : 48, SKTextAlign.Right, t.Shade);
            }, new(_plan.Card - 60, 0, p.Width + 1, p.Height + 1));
            _digits.Paint(a, y => L(y, 10), _ => p.Width - 10, 78, p.Height - 54);
            Ends();
            return;
        }
        var deeds = Enumerable.Range(0, _deeds.Count).Where(i => i != UndoOf() && i != MainDeed && !PlacedAside(_deeds[i].Shown.Name)).OrderBy(i => Red(i) ? 0 : 1).Take(6).ToList();
        var rows = (deeds.Count + 1) / 2;
        var foot = p.Height - 54;
        var acts = foot - rows * (TouchPage.Finger + TouchPage.Gap);
        var quick = acts - TouchPage.Finger - 6;
        var note = s.Note.Length == 0 || rows >= 2 ? [] : TouchArt.Words(s.Note.Replace('\n', ' '), R(quick - 34) - L(quick - 34, 20), NoteRows);
        var top = MathF.Max(8, quick - 42 - (note.Count == 0 ? 0 : 2 + 15 * Math.Max(2, note.Count)));
        a.Layer("number", (s, _plan, top), b =>
        {
            var middle = (L(top / 2) + R(top / 2)) / 2;
            b.Panel(top, true, _plan.Card);
            if (top > 90 && s.Look is { } look) _dial.Stand(b, look, middle, top - 3, R(top) - L(top) - 20, top - 10, s.IsEgg);
            else if (top > 60 && s.Item is { } item) _dial.Thing(b, item, middle, top / 2 + 2, MathF.Min(76, top - 14));
            var (name, size) = TouchArt.Sized(Naming(s), R(top + 22) - L(top + 22, 14));
            b.A.Text(name, L(top + 20, 14), top + 20, t.Rim, size, shade: t.Shade);
            var y = top + 40;
            foreach (var line in note) { b.A.Text(line, L(y, 16), y, TouchArt.Soft); y += 15; }
        }, new(_plan.Card - 60, 0, p.Width + 1, p.Height + 1));
        Ends();
        // The two ends of its range, by their own words.
        var ends = (turn?.Ends ?? "").Split(", ", StringSplitOptions.RemoveEmptyEntries);
        var presets = new List<(string Word, Action Act)>();
        if (Number is { } number && turn?.Now is not null)
            foreach (var v in new[] { number.Least, number.Most }.Concat(turn.Quick).Distinct().Order()) presets.Add((v.ToString(CultureInfo.InvariantCulture), () => _drum?.Go(v)));
        else if (ends.Length == 2)
        {
            presets.Add((Capital(ends[1]), () => OnTurning(PadButton.Down)));
            presets.Add((Capital(ends[0]), () => OnTurning(PadButton.Up)));
        }
        for (var i = 0; i < presets.Count; i++)
        {
            var (from, act) = (i, presets[i].Act);
            float Edge(float y, int k) => L(y, 10) + (R(y) - L(y, 10) + 3) * k / presets.Count;
            a.Button(TouchPage.Band(y => Edge(y, from), y => Edge(y, from + 1) - 3, quick, quick + TouchPage.Finger), presets[i].Word, null, () => Safely(act), size: char.IsDigit(presets[i].Word[0]) ? 24 : 12);
        }
        for (var i = 0; i < deeds.Count; i++)
        {
            var (deed, column) = (_deeds[deeds[i]], i % 2);
            var y0 = acts + i / 2 * (TouchPage.Finger + TouchPage.Gap);
            var alone = column == 0 && i == deeds.Count - 1;
            float Edge(float y, int k) => L(y, 10) + (R(y) - L(y, 10) + 3) * k / 2;
            // One that throws away stays small, at the side the thumb isn't.
            var red = Red(deeds[i]);
            a.Button(TouchPage.Band(y => Edge(y, column), y => Edge(y, alone && !red ? 2 : column + 1) - 3, y0, y0 + TouchPage.Finger), alone ? deed.Shown.Name : deed.Short, deed.Shown.Icon, Dealt(deeds[i]), deed.Shown.Off ? TouchLook.Off : red ? TouchLook.Red : TouchLook.Cold);
        }
    }

    /// <summary>The window paints this deed at a place of its own.</summary>
    protected virtual bool PlacedAside(string deed) => false;

    // What the number is of: the thing in a list, or the cell's own name.
    private string Naming(EditScene s)
    {
        if (Chosen(_cursor) is not { } cell) return s.Name;
        if (cell.Kind == EditKind.Number && _cells.Find(c => c.Kind == EditKind.Stat && On(c, _cursor)) is { } row) return $"{row.Label} {(cell.Key.StartsWith("iv", StringComparison.Ordinal) ? "IV" : "EV")}";
        return cell.Kind == EditKind.Bar || cell.Label.Length > 0 ? cell.Label : cell.Value;
    }

    private static string Capital(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];
}
