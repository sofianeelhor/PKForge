using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>How the pile, the shelf of games and the moment to go back to are drawn.</summary>
public sealed partial class BackupHistoryPage
{
    private const float Under = 61, First = 72, Pitch = 28, High = 25, DayHigh = 17, Slide = 18;

    private readonly ChipLayer _ground = new(), _games = new(), _side = new(), _foot = new();
    private ChipPage? _page;
    // Each row's top from the pile's own, and the pile's height.
    private float[] _tops = [];
    private float _tall;
    // Where the pile and the line of what is undone are on their way to the cursor.
    private float _scroll, _undone;
    private int _pictures;

    private static float Foot(ChipPage page) => 332 + page.Spare;
    /// <summary>The lit edge between the pile and the moment.</summary>
    private static float Edge(ChipPage page, float y) => 452 + page.Extra * 0.5f - y / 3;
    private static float Left(float y) => 108 - (y - First) / 3;
    private void Arrived() { Interlocked.Increment(ref _pictures); MainThread.BeginInvokeOnMainThread(Repaint); }

    /// <summary>The game's name; among save files, that it is a Pokémon game goes without saying.</summary>
    private static string Name(RestoreShelfEntry entry) => entry.Game.StartsWith("Pokémon ", StringComparison.Ordinal) ? entry.Game[8..] : entry.Game;

    // ── The pile's own measures ────────────────────────────────────────────

    private void Lay()
    {
        _tops = new float[_rows.Count];
        var (y, day) = (0f, "");
        for (var i = 0; i < _rows.Count; i++)
        {
            var on = Day(Here!.Points[_rows[i]]);
            if (on != day) (day, y) = (on, y + DayHigh);
            _tops[i] = y;
            y += Pitch;
        }
        _tall = y + 6;
    }

    private float Goal()
    {
        if (_page is not { } page || _rows.Count == 0) return 0;
        var room = Foot(page) - First;
        // What is taken off stays in sight above the cursor, and what comes before it below.
        return Math.Clamp(_tops[_cursor] - room * 0.42f, 0, Math.Max(0, _tall - room));
    }

    private void Settle()
    {
        (_scroll, _undone) = (Goal(), _cursor);
        _timer.Stop();
        Repaint();
    }

    private float TopOf(int row) => First + _tops[row] - _scroll + 5 * Math.Clamp(row - _undone, 0, 1);

    private int? RowAt(SKPoint at)
    {
        if (_page is not { } page || at.Y < Under || at.Y >= Foot(page) || at.X >= Edge(page, at.Y)) return null;
        for (var i = 0; i < _rows.Count; i++)
            if (at.Y >= TopOf(i) - 1 && at.Y < TopOf(i) + Pitch - 1) return i;
        return null;
    }

    private ChipHit? HitAt(SKPoint at)
    {
        foreach (var layer in (ChipLayer[])[_foot, _side, _games])
            foreach (var slack in (ReadOnlySpan<float>)[0, 4])
                for (var i = layer.Hits.Count - 1; i >= 0; i--)
                    if (layer.Hits[i].Contains(at.X, at.Y, slack)) return layer.Hits[i];
        return null;
    }

    // ── The page ───────────────────────────────────────────────────────────

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var (c, info) = (args.Surface.Canvas, args.Info);
        var first = _page is null;
        var page = _page = new ChipPage(info);
        if (first) (_scroll, _undone) = (Goal(), _cursor);
        var u = page.Unit;
        int Y(float art) => (int)MathF.Round((art + page.Spare) * u);
        _ground.Draw(c, info, page, new SKRectI(0, 0, info.Width, info.Height), 0, a => a.Ground());
        var (battery, low) = BankChip.BatteryNow();
        var pictures = Volatile.Read(ref _pictures);
        if (_loaded && _shelf.Count == 0)
        {
            c.Save();
            page.Enter(c);
            var a = new ChipArt(c, page);
            a.Text("No restore points yet", page.Width / 2, 150, size: 24, align: SKTextAlign.Center);
            a.Text("PKForge keeps one before every change it makes to a save.", page.Width / 2, 178, a.T.Soft, align: SKTextAlign.Center);
            c.Restore();
        }
        else if (_loaded)
        {
            c.Save();
            c.ClipRect(new SKRect(0, Y(Under), info.Width, Y(Foot(page))));
            page.Enter(c);
            Pile(new ChipArt(c, page));
            c.Restore();
            var left = (int)MathF.Floor((Edge(page, Foot(page)) - 2) * u);
            _side.Draw(c, info, page, new SKRectI(left, Y(Under), info.Width, Y(Foot(page))), (_version, pictures), Side);
            _games.Draw(c, info, page, new SKRectI(0, 0, info.Width, Y(Under)), (_at, _version, _icons.Count(i => i is not null)), Games);
        }
        var keys = Keys();
        _foot.Draw(c, info, page, new SKRectI(0, Y(Foot(page)), info.Width, info.Height), (string.Join('|', keys.Select(k => k.Key + k.Text)), Where(), battery, low), a => a.Legend(keys, Where(), battery, low));
    }

    private List<(string Key, string Text)> Keys()
    {
        if (_choices is not null) return [("A", "Choose"), ("B", "Close")];
        var keys = new List<(string, string)>();
        if (Point is { } point)
        {
            if (Here!.TargetOf(point) is not null && !Unreadable(point)) keys.Add(("A", "Go back"));
            keys.Add(("Y", point.Pinned ? "Don't keep" : "Keep"));
        }
        if (_shelf.Count > 1) keys.Add(("LR", "Game"));
        if (Point is not null) keys.Add(("−", "Filter"));
        keys.Add(("B", "Back"));
        return keys;
    }

    /// <summary>The exact slots of the change under the cursor, which its row leaves out.</summary>
    private string? Where() => _choices is null && Point is { } point ? RestoreTales.Where(point.ChangeDescription) : null;

    // ── The games ──────────────────────────────────────────────────────────

    private void Games(ChipArt a)
    {
        var (page, t) = (a.Page, a.T);
        a.Rect(0, -page.Spare, page.Width + 1, Under, t.Panel);
        a.Rect(0, Under - 1, page.Width + 1, Under, t.Mid);
        var here = _shelf[_at];
        var name = ChipArt.Fit(Name(here), 340, 24);
        var twin = _shelf.Count(entry => entry.Game == here.Game) > 1;
        var under = _sort is { Kind: null, Kept: false } ? $"{here.Points.Count} {(here.Points.Count == 1 ? "point" : "points")}" : $"{_sort.Name}: {_rows.Count} of {here.Points.Count}";
        if (twin && here.Save?.TrainerName is { Length: > 0 } who) under += $" · {who}";
        const float small = 41;
        var wide = 48 + MathF.Max(ChipArt.Measure(name, 24), ChipArt.Measure(under)) + 30;
        var turns = _shelf.Count > 1;
        var (from, to) = turns ? (28f, page.Width - 28) : (12f, page.Width - 12);
        // The chosen one in the middle once they no longer all fit.
        var total = (_shelf.Count - 1) * small + wide + 24;
        var x = from + 18 - Math.Clamp(_at * small + wide / 2 - (to - from) / 2, 0, Math.Max(0, total - (to - from)));
        a.Canvas.Save();
        a.Canvas.ClipRect(new SKRect(from, -page.Spare, to, Under));
        for (var i = 0; i < _shelf.Count; i++)
        {
            var on = i == _at;
            if (on)
            {
                a.Poly(t.On, new(x + 18, 6), new(x + wide, 6), new(x + wide - 18.3f, Under), new(x - 0.3f, Under));
                Game(a, i, x + 28, 33, 42);
                a.Text(name, x + 60, 25, t.OnInk, 24);
                a.Text(under, x + 54, 46, PksmPaint.Mix(t.OnInk, t.On, 0.28f));
                x += wide + 12;
            }
            else
            {
                Game(a, i, x + 16, 27, 30);
                a.Text($"{_shelf[i].Points.Count}", x + 16, 51, t.Soft, align: SKTextAlign.Center);
                a.Hits.Add(new ChipHit("game", i, x, x + small - 4, 4, Under));
                x += small;
            }
        }
        a.Canvas.Restore();
        if (!turns) return;
        a.Key("L", 14, 31);
        a.Key("R", page.Width - 14, 31);
        a.Hits.Add(new ChipHit("key:L", 0, 0, 28, 4, Under));
        a.Hits.Add(new ChipHit("key:R", 0, page.Width - 24, page.Width + 20, 4, Under));
    }

    private void Game(ChipArt a, int index, float cx, float cy, float side)
    {
        if (_icons[index] is not { } icon)
        {
            a.Icon("file", cx - 8, cy - 8, index == _at ? a.T.OnInk : a.T.Soft);
            return;
        }
        var k = side / MathF.Max(icon.Width, icon.Height);
        using var faint = index == _at ? null : Faded(a.T.Panel, 0.3f, 0.35f);
        a.Canvas.DrawImage(icon, SKRect.Create(cx - icon.Width * k / 2, cy - icon.Height * k / 2, icon.Width * k, icon.Height * k), ChipArt.Soft, faint);
    }

    /// <summary>Drains a picture of its colour and lets the ground through it.</summary>
    private static SKPaint Faded(SKColor ground, float into, float grey)
    {
        float k = (1 - into) * (1 - grey), l = (1 - into) * grey;
        float[] Row(int at, float add) => [(at == 0 ? k : 0) + l * 0.3f, (at == 1 ? k : 0) + l * 0.59f, (at == 2 ? k : 0) + l * 0.11f, 0, add * into / 255f];
        return new SKPaint { ColorFilter = SKColorFilter.CreateColorMatrix([.. Row(0, ground.Red), .. Row(1, ground.Green), .. Row(2, ground.Blue), 0, 0, 0, 1, 0]) };
    }

    // ── The pile ───────────────────────────────────────────────────────────

    private void Pile(ChipArt a)
    {
        var (page, t) = (a.Page, a.T);
        var foot = Foot(page);
        var day = "";
        var dim = PksmPaint.Mix(t.Soft, t.Panel, 0.45f);
        using var faint = Faded(t.Panel, 0.5f, 0.75f);
        for (var i = 0; i < _rows.Count; i++)
        {
            var point = Here!.Points[_rows[i]];
            var y = ChipArt.Round(TopOf(i));
            if (Day(point) is var on && on != day)
            {
                day = on;
                if (y > Under - 4 && y - DayHigh < foot) a.Text(day, Left(y - 10) - 2, y - 10, t.Soft);
            }
            if (y + High < Under || y > foot) continue;
            var gone = Math.Clamp(_undone - i, 0, 1);
            var here = i == _cursor;
            var (x0, x1) = (Left(y) + Slide * gone, Edge(page, y) - 7);
            var plate = here ? t.On : PksmPaint.Mix(t.Plate, t.Panel, gone * 0.8f);
            a.Slab(x0, x1, y, y + High, plate);
            if (!here) a.Slab(x0, x1, y, gone > 0.5f ? y + 1 : y + 2, PksmPaint.Mix(t.Lit, t.Panel, gone * 0.75f));
            var ink = here ? t.OnInk : gone > 0.5f ? dim : t.Ink;
            var tale = TaleOf(point);
            var drained = !here && gone > 0.5f;
            if (tale.Look is { } look || tale.IsEgg)
                BankChip.Icon(a, tale.Look ?? default, null, tale.IsEgg, x0 + 17, tale.IsEgg ? y + 20 : y + 27, 3, _sprites, Arrived, drained ? faint : null);
            else a.Icon(IconOf(RestorePoints.KindOf(point.ChangeDescription)), x0 + 8, y + 5, ink);
            var hour = Hour(point);
            var end = x1 - 13;
            a.Text(hour, end, y + 13, here ? PksmPaint.Mix(ink, t.On, 0.25f) : drained ? dim : t.Soft, align: SKTextAlign.Right);
            end -= ChipArt.Measure(hour) + 8;
            if (point.Pinned)
            {
                a.Icon("kept", end - 14, y + 5, here ? ink : drained ? dim : t.Soft);
                end -= 22;
            }
            var text = ChipArt.Fit(tale.Text, end - x0 - 38);
            a.Text(text, x0 + 38, y + 13, ink);
            if (gone > 0.05f && !here) a.Rect(x0 + 36, y + 13, x0 + 36 + (ChipArt.Measure(text) + 4) * gone, y + 14, dim);
        }
        Undone(a);
    }

    /// <summary>The way back: from the save as it is now down to the state the cursor returns to.</summary>
    private void Undone(ChipArt a)
    {
        if (_rows.Count == 0) return;
        var t = a.T;
        var at = Math.Min((int)_undone, _rows.Count - 1);
        var next = Math.Min(at + 1, _rows.Count - 1);
        var line = ChipArt.Round(TopOf(at) + (TopOf(next) - TopOf(at)) * (_undone - at) + High + 2);
        var top = ChipArt.Round(MathF.Max(TopOf(0), Under));
        a.Slab(Left(line) - 24, Edge(a.Page, line), line, line + 1, t.Keys);
        var x = Left(top) - 14;
        if (line - 1 > top) a.Slab(x, x + 2, top, line - 1, t.Keys);
        var tip = Left(line) - 13;
        for (var k = 0; k < 6; k++) a.Rect(tip - 5 + k, line - 6 + k, tip + 6 - k, line - 5 + k, t.Keys);
    }

    internal static string IconOf(RestorePointKind kind) => kind switch
    {
        RestorePointKind.Edit => "editor",
        RestorePointKind.Move => "move",
        RestorePointKind.New => "create",
        RestorePointKind.Release => "release",
        RestorePointKind.Transfer => "bank",
        RestorePointKind.Items => "bag",
        RestorePointKind.World => "map",
        RestorePointKind.Restore => "history",
        RestorePointKind.Snapshot => "file",
        _ => "info",
    };

    // ── The moment ─────────────────────────────────────────────────────────

    private void Side(ChipArt a)
    {
        var (page, t) = (a.Page, a.T);
        var foot = Foot(page);
        var ground = PksmPaint.Mix(t.Panel, t.Plate, 0.85f);
        a.Poly(ground, new(Edge(page, Under), Under), new(page.Width + 1, Under), new(page.Width + 1, foot), new(Edge(page, foot), foot));
        a.Poly(t.On, new(Edge(page, Under), Under), new(Edge(page, Under) + 2, Under), new(Edge(page, foot) + 2, foot), new(Edge(page, foot), foot));
        float E(float y) => Edge(page, y) + 14;
        var end = page.Width - 14;
        if (_choices is { } choices) { Filter(a, choices); return; }
        if (Here is not { } entry || Point is not { } point) return;
        // A long day goes up with the words before it, so the hour is never cut.
        var whole = ChipArt.Measure(Moment(point), 24) <= end - E(96);
        a.Text(whole ? "Back to" : $"Back to {(Day(point) == "Yesterday" ? "yesterday" : Day(point))}", E(78), 78, t.Soft);
        a.Text(whole ? Moment(point) : Hour(point), E(96), 96, size: 24, shade: t.Out);
        if (_then.TryGetValue(point.BackupId, out var then))
        {
            if (then is null) a.Text("This one can't be read.", E(128), 128, t.Soft);
            else Moment(a, then, entry.Save is { } save ? _now.GetValueOrDefault(save.DocumentId) : null);
        }
        const float y0 = 300, y1 = 324;
        if (entry.TargetOf(point) is null)
        {
            a.Text("PKForge can't find this save's file.", E(312), 312, t.Soft);
            return;
        }
        if (Unreadable(point)) return;
        var undone = entry.UndoneBy(_rows[_cursor]);
        a.Slab(E(y0) - 4, page.Width + 20, y0, y1, t.Mid);
        a.Slab(E(y0) - 4, page.Width + 20, y0, y0 + 1, t.Lit);
        a.Text(undone == 0 ? "Go back" : $"Go back, undoes {undone}", E(312) + 8, 312);
        a.Hits.Add(new ChipHit("go", 0, E(y0) - 4, page.Width + 20, y0, y1));
    }

    private void Moment(ChipArt a, RestoreState then, RestoreState? now)
    {
        var (page, t) = (a.Page, a.T);
        float E(float y) => Edge(page, y) + 14;
        var end = page.Width - 14;
        if (then.Team.Count > 0)
        {
            a.Text("Your team then", E(122), 122, t.Soft);
            for (var i = 0; i < Math.Min(6, then.Team.Count); i++)
            {
                var mon = then.Team[i];
                var bottom = i < 3 ? 163 : 197;
                BankChip.Icon(a, mon.Look, mon.Name, mon.IsEgg, E(bottom - 13) + 22 + i % 3 * 58, bottom, 3, _sprites, Arrived);
            }
        }
        var facts = new List<(string What, string Then, string? Now)>();
        if (then.PlayMinutes is { } minutes) facts.Add(("Played", Clock(minutes), now?.PlayMinutes is { } played ? Clock(played) : null));
        facts.Add(("Pokémon", $"{then.Pokemon}", now is null ? null : $"{now.Pokemon}"));
        if (then.Badges is { } badges) facts.Add(("Badges", $"{badges.Earned}", now?.Badges is { } won ? $"{won.Earned}" : null));
        if (then.Money > 0 || now is { Money: > 0 }) facts.Add(("Money", Museum.Count((int)then.Money), now is null ? null : Museum.Count((int)now.Money)));
        a.Text("Then", E(212), 212, t.Soft);
        if (now is not null) a.Text("Now", end, 212, t.Soft, align: SKTextAlign.Right);
        for (var i = 0; i < facts.Count; i++)
        {
            var y = 230 + i * 17;
            if (i % 2 == 0) a.Slab(Edge(page, y - 8) + 4, page.Width + 20, y - 8, y + 9, t.Panel);
            var (what, before, today) = facts[i];
            a.Text(before, E(y), y);
            a.Text(what, (E(y) + end) / 2, y, t.Soft, align: SKTextAlign.Center);
            if (today is not null) a.Text(today, end, y, today == before ? t.Soft : t.Keys, align: SKTextAlign.Right);
        }
    }

    private static string Clock(int minutes) => $"{Museum.Count(minutes / 60)}:{minutes % 60:00}";

    /// <summary>Every kind of change this save has points for, where the moment was.</summary>
    private void Filter(ChipArt a, IReadOnlyList<Sort> choices)
    {
        var (page, t) = (a.Page, a.T);
        for (var i = 0; i < choices.Count; i++)
        {
            var y = 70 + i * 23;
            var x = Edge(page, y) + 10;
            var on = i == _choice;
            a.Plate(x, page.Width + 20, y, y + 21, on, near: true);
            var m = y + 10 - (on ? 1 : 0);
            var ink = on ? t.OnInk : t.Ink;
            a.Icon(choices[i].Kept ? "kept" : choices[i].Kind is { } kind ? IconOf(kind) : "all", Edge(page, m) + 18, m - 8, ink);
            a.Text(choices[i].Name, Edge(page, m) + 42, m, ink);
            a.Text($"{choices[i].Count}", page.Width - 14, m, on ? ink : t.Soft, align: SKTextAlign.Right);
            a.Hits.Add(new ChipHit("sort", i, x, page.Width + 20, y, y + 23));
        }
    }
}
