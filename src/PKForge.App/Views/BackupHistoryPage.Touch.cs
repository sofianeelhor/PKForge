using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The restore points for the fingers: the games along the top, what kinds of change to show under them, the pile at
/// the left of the cut, and the moment gone back to at the right with what can be done with it under the thumb.
/// </summary>
public sealed partial class BackupHistoryPage
{
    private const float Head = 61, PileTop = 113, Line = 40, Tall = 36;

    private SKCanvasView? _touch;
    private TouchBoard? _board;
    private CutList? _pile;
    private CutRows? _pileRows;
    private SideGrip? _gamesGrip;
    private readonly TouchStrips<int> _slabs = new();
    private float _gamesMost, _gamesRoom;
    private int _gamesOf = -1;
    /// <summary>The cursor went somewhere else: its row comes into sight.</summary>
    private bool _reveal;
    /// <summary>This page closes: nothing on it answers any more.</summary>
    private bool _leaving;

    /// <summary>Puts on the look the player chose: the pad's page, or the fingers'.</summary>
    private void Dress()
    {
        var touch = TouchMode.On;
        _canvas.IsVisible = !touch;
        if (_touch is not null) _touch.IsVisible = touch;
        if (!touch) DropTouch();
        else if (_touch is null)
        {
            var canvas = _touch = new SKCanvasView { EnableTouchEvents = true };
            var frame = new FrameInvalidator(canvas);
            _board = new TouchBoard(canvas, frame.Request)
            {
                Busy = () => _leaving || _busy || IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == false,
                Swiped = way => { if (_choices is null) Turn(way, atOnce: true); },
            };
            _pile = new CutList(Dispatcher) { Moved = () => _loose = true };
            canvas.PaintSurface += PaintGuard.Wrap("RestorePoints.Touch", (_, args) => _board.Paint(args.Surface.Canvas, args.Info, PaintTouch));
            canvas.Touch += TouchGuard.Wrap("RestorePoints.Touch", (_, args) => _board.Touch(args));
            _host.Insert(1, canvas);
        }
        _reveal = true;
        Settle();
    }

    private void DropTouch()
    {
        _board?.Drop();
        _pile?.Stop();
        _gamesGrip?.Stop();
    }

    /// <summary>The row beside the cursor's, or the nearest in sight when the finger moved the pile away from it.</summary>
    private int NextInSight(int by)
    {
        if (!_loose || _pile is not { } pile || _pileRows is not { } rows) return _cursor + by;
        var seen = Enumerable.Range(0, _rows.Count).Where(i => rows.At(i) >= pile.Offset - .5f && rows.At(i) + Tall <= pile.Offset + rows.Bottom - rows.Top + .5f).ToList();
        return seen.Count == 0 || seen.Contains(_cursor) ? _cursor + by : _cursor < seen[0] ? seen[0] : seen[^1];
    }

    /// <summary>What a plate does to the point it was painted for, and to no other.</summary>
    private Action With(BackupInfo point, Func<Task> work) => () =>
    {
        if (Point?.BackupId == point.BackupId) _ = GuardAsync(work);
    };

    // ── The page ───────────────────────────────────────────────────────────

    private void PaintTouch(TouchArt a)
    {
        var p = a.P;
        a.Ground();
        // Everything leans as it does on a phone, however tall the page.
        var (from, lean) = (542 + MathF.Round((p.Width - TouchPage.Wide) * .5f), 120 / p.Height);
        float Edge(float y) => from - y * lean;
        void Leave()
        {
            if (_choices is not null) { Press(PadButton.B); return; }
            if (_leaving) return;
            _leaving = true;
            _ = Navigation.PopAsync();
        }

        if (!_loaded || _shelf.Count == 0)
        {
            var t = DialTone.Current;
            a.A.Text("Restore points", 62, 21, t.Rim, 24, shade: t.Shade);
            if (_loaded)
            {
                a.A.Text("No restore points yet", p.Width / 2, p.Height / 2 - 12, t.Rim, 24, SKTextAlign.Center, t.Shade);
                a.A.Text("PKForge keeps one before every change it makes to a save.", p.Width / 2, p.Height / 2 + 16, TouchArt.Soft, align: SKTextAlign.Center);
            }
            a.Back(Leave);
            return;
        }
        if (_rows.Count > 0)
        {
            PaintPile(a, Edge, lean);
            a.Layer("moment", (_version, _choices), b => PaintMoment(b, Edge, lean), new(Edge(p.Height) - 2, Head - 1, p.Width + 1, p.Height + 1));
            PaintSorts(a, Edge);
        }
        PaintShelf(a);
        a.Back(Leave);
    }

    // ── The games ──────────────────────────────────────────────────────────

    private void PaintShelf(TouchArt a)
    {
        const float pitch = 45;
        var (p, t, here) = (a.P, a.A.T, _shelf[_at]);
        a.A.Rect(0, 0, p.Width + 1, Head, t.Panel);
        a.A.Rect(0, Head - 1, p.Width + 1, Head, t.Mid);
        var many = _shelf.Count > 1;
        var x = many ? 118f : 74;
        var twin = _shelf.Count(entry => entry.Game == here.Game) > 1;
        var under = here.Points.Count == 1 ? "1 restore point" : $"{here.Points.Count} restore points";
        if (twin && here.Save?.TrainerName is { Length: > 0 } who) under += $" · {who}";
        var (name, size) = TouchArt.Sized(Name(here), 260);
        var wide = MathF.Max(150, 62 + MathF.Max(ChipArt.Measure(name, size), ChipArt.Measure(under)) + 26);
        a.A.Poly(t.On, new(x + 18, 5), new(x + wide, 5), new(x + wide - 18, Head - 1), new(x, Head - 1));
        PaintGame(a.A, _at, x + 34, 32, 42);
        a.A.Text(name, x + 64, 24, t.OnInk, size);
        a.A.Text(under, x + 60, 46, PksmPaint.Mix(t.OnInk, t.On, 0.28f));
        // Nothing under it answers.
        a.Hit(new SKRect(x, 0, x + wide, Head), null);
        if (!many) return;

        foreach (var way in (int[])[-1, 1])
        {
            var left = way < 0 ? 62f : x + wide + 12;
            a.A.Plate([new(left + 7, 2, 2), new(left + 51, 2, 2), new(left + 37, 44, 2), new(left - 7, 44, 2)], DialPlate.Cold);
            TouchArt.Chevron(a.A, left + 22, 23, way, DialTone.Current.Light ? DialTone.Current.ColdInk : SKColors.White);
            a.Hit([new(left + 5, 0), new(left + 53, 0), new(left + 39, 47), new(left - 9, 47)], () => Turn(way, atOnce: true));
        }
        // The other games, from the one that comes next; the finger pushes them along.
        var start = x + wide + 68;
        (_gamesRoom, _gamesMost) = (p.Width - start, MathF.Max(0, (_shelf.Count - 1) * pitch - 6 - (p.Width - start)));
        _gamesGrip ??= new SideGrip(Dispatcher, () => _gamesMost, () => _gamesRoom, Repaint);
        if (_gamesOf != _at) (_gamesOf, _) = (_at, Reset());
        if (_gamesMost > 0) a.Cut(0, Head - 1);
        var c = a.A.Canvas;
        c.Save();
        c.ClipRect(new SKRect(start - 2, 0, p.Width + 1, Head - 1));
        for (var i = 1; i < _shelf.Count; i++)
        {
            var (to, at) = ((_at + i) % _shelf.Count, start + (i - 1) * pitch - MathF.Min(_gamesGrip.Offset, _gamesMost));
            if (at + pitch < start || at > p.Width) continue;
            PaintGame(a.A, to, at + 21, 25, 32);
            a.A.Text($"{_shelf[to].Points.Count}", at + 21, 51, t.Soft, align: SKTextAlign.Center);
            a.Hit(new SKRect(MathF.Max(start - 1, at - 1), 0, at + pitch - 1, Head), () => Turn(to - _at, atOnce: true));
        }
        c.Restore();
        if (_gamesMost > 0) a.Grip([new(start, 0), new(p.Width + 1, 0), new(p.Width + 1, Head), new(start, Head)], _gamesGrip);

        bool Reset()
        {
            _gamesGrip.Set(0);
            return true;
        }
    }

    private void PaintGame(ChipArt a, int index, float x, float y, float side)
    {
        if (index < _icons.Length) Game(a, index, x, y, side);
    }

    // ── What kinds of change ───────────────────────────────────────────────

    /// <summary>Every kind this save has points for; those there is no room for are behind "More".</summary>
    private void PaintSorts(TouchArt a, Func<float, float> edge) => a.Layer("sorts", (_version, _at, _choices is null), b =>
    {
        const float top = 66, bottom = 108, lean = 14;
        var (sorts, t) = (Sorts(), DialTone.Current);
        var room = edge(top) - 20;
        float Asks(Sort sort) => MathF.Max(54, ChipArt.Measure(sort.Name) + 5 + ChipArt.Measure($"{sort.Count}") + 24);
        var chosen = Math.Max(0, sorts.ToList().FindIndex(sort => sort.Kind == _sort.Kind && sort.Kept == _sort.Kept));
        const float more = 74;
        var shown = Enumerable.Range(0, sorts.Count).ToList();
        if (24 + shown.Sum(i => Asks(sorts[i]) + 3) > room)
        {
            // The chosen one always shows: the last ones give way to it.
            shown = [chosen];
            for (var i = 0; i < sorts.Count; i++)
                if (i != chosen)
                {
                    if (24 + shown.Sum(j => Asks(sorts[j]) + 3) + Asks(sorts[i]) + 3 + more > room) break;
                    shown.Add(i);
                }
            shown.Sort();
        }
        var x = 24f;
        foreach (var i in shown)
        {
            var (sort, on) = (sorts[i], i == chosen);
            var wide = Asks(sort);
            b.A.Plate(DialArt.Lean(x, x + wide, top, bottom, -lean, 2), on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            var word = ChipArt.Measure(sort.Name);
            var at = x - 7 + (wide - word - 5 - ChipArt.Measure($"{sort.Count}")) / 2;
            b.A.Text(sort.Name, at, 88, on ? t.Ink : t.ColdInk, shade: on ? SaveDial.Under : t.Shade);
            b.A.Text($"{sort.Count}", at + word + 5, 88, on ? t.Ink : TouchArt.Soft, shade: on ? SaveDial.Under : t.Shade);
            b.Hit(DialArt.Lean(x - 1, x + wide + 2, top - 3, bottom + 3, -lean, 0), on ? null : () => TakeSort(sort));
            x += wide + 3;
        }
        if (shown.Count < sorts.Count)
        {
            var open = _choices is not null;
            b.Button(DialArt.Lean(x, x + more - 3, top, bottom, -lean, 2), "More", "px_all", () => Press(open ? PadButton.B : PadButton.Select), open ? TouchLook.Lit : TouchLook.Cold);
        }
    }, new(0, Head, edge(Head) + 2, PileTop - 2));

    private void TakeSort(Sort sort)
    {
        _choices = null;
        _sort = sort;
        Sift(Point?.BackupId);
        Settle();
    }

    // ── The pile ───────────────────────────────────────────────────────────

    private void PaintPile(TouchArt a, Func<float, float> edge, float lean)
    {
        var (p, t) = (a.P, a.A.T);
        float Side(float y) => 128 - (y - 112) * lean;
        var rows = _pileRows = new CutRows(edge, PileTop, p.Height, _rows.Count, Line, (row, y) => PaintPoint(a, edge, lean, row, y)) { Apart = (_cursor, 6) };
        if (_reveal) _pile!.Reveal(rows, _cursor);
        _reveal = false;
        _slabs.Begin(a);
        var c = a.A.Canvas;
        c.Save();
        c.ClipRect(new SKRect(0, PileTop - 1, p.Width, p.Height + 1));
        _pile!.Paint(a, rows);

        // The way back: from the save as it is now down to the state the chosen point returns to.
        var at = Math.Clamp((int)_undone, 0, _rows.Count - 1);
        var next = Math.Min(at + 1, _rows.Count - 1);
        float Foot(int row) => PileTop + rows.At(row) - _pile.Offset + Tall + 2;
        var line = ChipArt.Round(Foot(at) + (Foot(next) - Foot(at)) * (_undone - at));
        var top = MathF.Max(PileTop, PileTop - _pile.Offset);
        if (line > top)
        {
            var end = MathF.Min(line, p.Height + 2);
            a.A.Poly(t.Keys, new(Side(top) - 14, top), new(Side(top) - 13, top), new(Side(end) - 13, end), new(Side(end) - 14, end));
            if (line < p.Height)
            {
                a.A.Rect(Side(line) - 26, line, edge(line) - CutList.Room + 4, line + 1, t.Keys);
                var tip = Side(line) - 13;
                for (var k = 0; k < 6; k++) a.A.Rect(tip - 5 + k, line - 6 + k, tip + 6 - k, line - 5 + k, t.Keys);
            }
        }
        c.Restore();
    }

    private void PaintPoint(TouchArt a, Func<float, float> edge, float lean, int row, float y)
    {
        var (p, point, on) = (a.P, Here!.Points[_rows[row]], row == _cursor);
        var gone = Math.Clamp(_undone - row, 0, 1);
        var drained = !on && gone > .5f;
        var tale = TaleOf(point);
        const float home = 100;
        var (left, right) = (128 - (home - 112) * lean, edge(home) - CutList.Room);
        var time = RestorePoints.Day(point.CreatedUtc, DateTimeOffset.Now) == "Today" ? Hour(point) : Moment(point);
        // Painted once, and slid down the lean with its row.
        _slabs.Lay(a, row, (point.BackupId, point.Pinned, tale, on, drained, time), new(left - 20, home, right + 2, home + Tall), new(Slide * (gone - (drained ? 1 : 0)) - (y - home) * lean, y - home),
            new(0, PileTop, edge(PileTop) - CutList.Room + 3, p.Height + 1), b => PaintSlab(b, point, tale, on, drained, time, left + (drained ? Slide : 0), right, home, lean));
        var (y0, y1) = (MathF.Max(PileTop, y - 2), y + Line - 2);
        if (y1 > y0 + 1) a.Hit([new(-2, y0), new(edge(y0) - CutList.Room + 2, y0), new(edge(y1) - CutList.Room + 2, y1), new(-2, y1)], on ? null : () => Move(row));
    }

    private void PaintSlab(TouchArt b, BackupInfo point, RestoreTale tale, bool on, bool drained, string time, float left, float right, float y, float lean)
    {
        var (a, t) = (b.A, b.A.T);
        void Slab(float tall, SKColor ink) => a.Poly(ink, new(left, y), new(right, y), new(right - (tall - 1) * lean, y + tall - 1), new(left - (tall - 1) * lean, y + tall - 1));
        Slab(Tall, on ? t.On : PksmPaint.Mix(t.Plate, t.Panel, drained ? .8f : 0));
        if (!on) Slab(drained ? 1 : 2, PksmPaint.Mix(t.Lit, t.Panel, drained ? .75f : 0));
        var ink = on ? t.OnInk : drained ? PksmPaint.Mix(t.Soft, t.Panel, .45f) : t.Ink;
        var soft = on ? PksmPaint.Mix(t.OnInk, t.On, .28f) : drained ? ink : t.Soft;
        var (middle, off) = (y + Tall / 2, -Tall / 2 * lean);
        if (tale.IsEgg || tale.Look is not null)
        {
            using var faint = drained ? Faded(t.Panel, .5f, .75f) : null;
            BankChip.Icon(a, tale.Look ?? default, null, tale.IsEgg, left + off + 24, tale.IsEgg ? middle + 11 : middle + 19, tale.IsEgg ? 3 : 4, _sprites, b.Board.Arrived, faint);
        }
        else a.Icon(IconOf(RestorePoints.KindOf(point.ChangeDescription)), left + off + 14, middle - 8, ink);
        var end = right + off - 12;
        a.Text(time, end, middle + 1, soft, align: SKTextAlign.Right);
        end -= ChipArt.Measure(time) + 10;
        if (point.Pinned)
        {
            SaveDial.Icon(a, "px_preset", end - 8, middle, ink, 1);
            end -= 24;
        }
        var words = ChipArt.Fit(tale.Text, end - left - off - 48);
        a.Text(words, left + off + 46, middle + 1, ink);
        if (drained) a.Rect(left + off + 43, middle + 1, left + off + 49 + ChipArt.Measure(words), middle + 2, ink);
    }

    // ── The moment ─────────────────────────────────────────────────────────

    private void PaintMoment(TouchArt b, Func<float, float> edge, float lean)
    {
        var (a, p, t) = (b.A, b.P, b.A.T);
        a.Poly(PksmPaint.Mix(t.Panel, t.Plate, 0.85f), new(edge(Head), Head), new(p.Width + 2, Head), new(p.Width + 2, p.Height + 2), new(edge(p.Height + 2), p.Height + 2));
        a.Poly(t.On, new(edge(Head), Head), new(edge(Head) + 1, Head), new(edge(p.Height + 2) + 1, p.Height + 2), new(edge(p.Height + 2), p.Height + 2));
        if (_choices is { } choices) { PaintChoices(b, choices, edge); return; }
        if (Here is not { } entry || Point is not { } point) return;
        float X(float y, float k = 16) => edge(y) + k;
        var (end, spare) = (p.Width - 16, p.Height - TouchPage.Tall);
        var foot = p.Height - 58;

        a.Text("Back to", X(76), 76, t.Soft);
        var (when, size) = TouchArt.Sized(Moment(point), end - X(95));
        a.Text(when, X(96), 95, t.Ink, size, shade: t.Out);
        var y = 118 + spare * .04f;
        if (RestoreTales.Where(point.ChangeDescription) is { } where) a.Text(ChipArt.Fit(where, end - X(y)), X(y), y, t.Soft);
        if (Unreadable(point)) a.Text("This one can't be read.", X(150), 150, TouchArt.DangerInk);
        else if (_then.GetValueOrDefault(point.BackupId) is { } then) PaintThen(b, then, entry.Save is { } save ? _now.GetValueOrDefault(save.DocumentId) : null, edge, spare, end);

        if (entry.TargetOf(point) is null) a.Text("PKForge can't find this save's file.", X(foot - 10), foot - 10, TouchArt.DangerInk);
        var (x, slant) = (X(foot, 12), -48 * lean);
        b.Button(DialArt.Lean(x, x + 92, foot, p.Height - 10, slant, 2), point.Pinned ? "Don't keep" : "Keep", "px_preset", With(point, KeepAsync), stacked: true);
        x += 96;
        DialPoint[] shape = [new(x, foot, 2), new(p.Width - 6, foot, 2), new(p.Width - 6, p.Height - 10, 2), new(x + slant, p.Height - 10, 2)];
        var act = entry.TargetOf(point) is null || Unreadable(point) ? null : With(point, GoBackAsync);
        var look = act is null ? TouchLook.Off : TouchLook.Lit;
        var undone = entry.UndoneBy(_rows[_cursor]);
        if (act is null || undone == 0)
        {
            b.Button(shape, "Restore", "art_reset", act, look, 24, scale: 2);
            return;
        }
        a.Plate(shape, TouchArt.PlateOf(look), shadow: true);
        var middle = (x + p.Width - 6) / 2 + 12;
        SaveDial.Icon(a, "art_reset", middle - 68, foot + 24, TouchArt.InkOf(look), 2);
        a.Text("Restore", middle - 42, foot + 14, TouchArt.InkOf(look), 24, shade: SaveDial.Under);
        a.Text(undone == 1 ? "Undoes 1 change" : $"Undoes {undone} changes", middle - 45, foot + 37, TouchArt.InkOf(look), shade: SaveDial.Under);
        b.Hit(shape, act);
    }

    /// <summary>The save as it was then, against what it is now.</summary>
    private void PaintThen(TouchArt b, RestoreState then, RestoreState? now, Func<float, float> edge, float spare, float end)
    {
        var (a, p, t) = (b.A, b.P, b.A.T);
        float X(float y, float k = 16) => edge(y) + k;
        var y = 142 + spare * .08f;
        if (then.Team.Count > 0)
        {
            a.Text("Your team then", X(y), y, t.Soft);
            // On a tall page in two rows, twice as large.
            var (big, first) = (spare > 120, y + 44);
            var columns = big ? 3 : 6;
            for (var i = 0; i < Math.Min(6, then.Team.Count); i++)
            {
                var mon = then.Team[i];
                var bottom = big ? y + 78 + i / 3 * 72 : first;
                var left = X(bottom - 18, 6);
                var cx = left + (end + 4 - left) / columns * (i % columns + .5f);
                if (mon.IsEgg) BankChip.Icon(a, mon.Look, mon.Name, true, cx, bottom - 6, big ? 6 : 3, _sprites, b.Board.Arrived);
                else BankChip.Icon(a, mon.Look, mon.Name, false, cx, bottom + (big ? 8 : 6), big ? 9 : 5, _sprites, b.Board.Arrived);
            }
            y += big ? 176 : 58 + spare * .1f;
        }
        var facts = new List<(string What, string Then, string? Now)>();
        if (then.PlayMinutes is { } minutes) facts.Add(("Played", Clock(minutes), now?.PlayMinutes is { } played ? Clock(played) : null));
        facts.Add(("Pokémon", $"{then.Pokemon}", now is null ? null : $"{now.Pokemon}"));
        if (then.Badges is { } badges) facts.Add(("Badges", $"{badges.Earned}", now?.Badges is { } won ? $"{won.Earned}" : null));
        if (then.Money > 0 || now is { Money: > 0 }) facts.Add(("Money", Museum.Count((int)then.Money), now is null ? null : Museum.Count((int)now.Money)));
        a.Text("Then", X(y), y, t.Soft);
        if (now is not null) a.Text("Now", end, y, t.Soft, align: SKTextAlign.Right);
        y += 11;
        var pitch = MathF.Round(18 + MathF.Min(8, spare * .05f));
        for (var i = 0; i < facts.Count; i++, y += pitch)
        {
            if (i % 2 == 0) a.Poly(t.Panel, new(edge(y) + 4, y), new(p.Width + 2, y), new(p.Width + 2, y + pitch - 1), new(edge(y + pitch - 1) + 4, y + pitch - 1));
            var (what, before, today) = facts[i];
            var m = y + pitch / 2 + 1;
            a.Text(before, X(m), m);
            a.Text(what, (X(m) + end) / 2, m, t.Soft, align: SKTextAlign.Center);
            if (today is not null) a.Text(today, end, m, today == before ? t.Soft : t.Keys, align: SKTextAlign.Right);
        }
    }

    private void PaintChoices(TouchArt b, IReadOnlyList<Sort> choices, Func<float, float> edge)
    {
        var columns = choices.Count > 6 ? 2 : 1;
        var lines = (choices.Count + columns - 1) / columns;
        var pitch = MathF.Min(50, (b.P.Height - 8 - 68) / lines);
        for (var i = 0; i < choices.Count; i++)
        {
            var (index, sort, column) = (i, choices[i], i / lines);
            var (top, bottom) = (68 + i % lines * pitch, 68 + i % lines * pitch + pitch - 4);
            float Side(float y, int n) => edge(y) + 12 + (b.P.Width - 6 - edge(y) - 12 + 4) / columns * n;
            var on = i == _choice;
            var shape = TouchPage.Band(y => Side(y, column), y => Side(y, column + 1) - 4, top, bottom);
            b.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            var m = (top + bottom) / 2;
            var (t, x, end) = (DialTone.Current, Side(m, column) + 12, Side(m, column + 1) - 14);
            b.A.Icon(sort.Kept ? "kept" : sort.Kind is { } kind ? IconOf(kind) : "all", x, m - 8, on ? t.Ink : t.ColdInk);
            b.A.Text($"{sort.Count}", end, m, on ? t.Ink : TouchArt.Soft, align: SKTextAlign.Right);
            b.A.Text(ChipArt.Fit(sort.Name, end - x - 26 - ChipArt.Measure($"{sort.Count}")), x + 22, m, on ? t.Ink : t.ColdInk, shade: on ? SaveDial.Under : t.Shade);
            b.Hit(shape, () => { if (_choices is not null) Choose(index); });
        }
    }
}
