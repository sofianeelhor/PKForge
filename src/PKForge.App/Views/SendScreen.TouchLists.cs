using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What opens over the trip for two thumbs: every game, all that changes, the check, and the box they land in.</summary>
internal sealed partial class SendScreen
{
    // One list for whichever is open: they are never there together.
    private TouchList? _lines;
    // The list opens on the row under the cursor.
    private bool _aim;
    private (MonSummary Mon, string Where)? _checked;

    private void Check(MonSummary mon, string where)
    {
        if (mon.Legal is null) return;
        _checked = (mon, where);
        Over(Face.Checks);
    }

    private void TouchOver(TouchArt a)
    {
        var p = a.P;
        TouchHub(a, 0, false);
        TouchWho(a, acts: _face != Face.Checks);
        // A row's left side follows the disc's rim closely enough.
        var (left, right) = (DiscX + DiscRim + 12, p.Width - 6);
        _lines ??= new(Host.Dispatcher);
        switch (_face)
        {
            case Face.Games: TouchGames(a, left, right); break;
            case Face.Checks: TouchChecks(a, left, right); break;
            default: TouchChanges(a, left, right); break;
        }
        a.Back(Close);
    }

    // ── Every game ─────────────────────────────────────────────────────────

    private void TouchGames(TouchArt a, float left, float right)
    {
        var p = a.P;
        a.Title("Choose a game", left + p.E(24) + 10, 330);
        var rows = new TouchRows(left, right, p.Top, p.Height, _sights.Length, 45,
            i => (i == _row, _sights[i].Version, _copy, _sights[i].Icon, _stamp), (b, i, y) => TouchGame(b, i, y, left, right - TouchList.ThumbRoom));
        if (_aim) { _aim = false; _lines!.Reveal(rows, _row); }
        _lines!.Paint(a, rows);
    }

    private void TouchGame(TouchArt a, int i, float y, float left, float right)
    {
        var (d, sight, on) = (a.A, _sights[i], i == _row);
        var barred = sight.Barred;
        var shape = a.P.Bent(left, right, y, y + 42);
        d.Plate(shape, on ? DialPlate.Gloss : barred ? DialShapes.Dark with { Line = T.Edge } : DialPlate.Cold, shadow: on);
        var bend = a.P.E(y + 21);
        var x = left + bend + 26;
        if (sight.Icon is { } icon) Picture(d, icon, new(x, y + 21), 0, 28, barred && !on);
        x += 23;
        var end = right + bend - 12;
        var shade = on ? SaveDial.Under : T.Shade;
        var who = sight.Place.Open ? $"{sight.Place.Who}, open now".TrimStart(',', ' ') : sight.Place.Who;
        who = ChipArt.Fit(who, (end - x) * 0.6f);
        var (name, size) = TouchArt.Sized(Short(sight.Place.Name, end - x - ChipArt.Measure(who) - 12, 12), end - x - ChipArt.Measure(who) - 12, 16);
        d.Text(name, x, y + 13, barred && !on ? Quiet : T.Ink, size, shade: shade);
        d.Text(who, end, y + 13, on ? T.Ink : barred ? Quiet : T.Value, align: SKTextAlign.Right, shade: shade);
        d.Text(ChipArt.Fit(Answer(sight, end - x), end - x), x, y + 30, on ? T.Ink : Soft, shade: shade);
        a.Hit(shape, () =>
        {
            var was = _at;
            Close();
            Go(i, i > was ? 1 : -1);
        });
    }

    // ── All that changes ───────────────────────────────────────────────────

    /// <summary>One row of the changes: how tall it is at most, and how it is painted from a height down.</summary>
    private readonly record struct ChangeRow(float Tall, Action<ChipArt, Ground, float> Paint);

    private (object Key, List<ChangeRow> Rows)? _changeRows;

    private List<ChangeRow> ChangeRows(TouchPage p, Func<float, float> rim, Func<float, float> side, float right)
    {
        var key = (_at, _stamp, Here.Version, Who, _copy, p.Width, p.Height, Here.Check is null);
        if (_changeRows is { } made && made.Key.Equals(key)) return made.Rows;
        var rows = new List<ChangeRow>();
        using var nowhere = new SKNoDrawCanvas(1, 1);
        var blank = new ChipArt(nowhere, p.Chip);
        // Measured where the page bends the most: nowhere else do the words take more lines.
        var tight = new Ground(_ => rim(p.Height), _ => side(p.Height), right, 0, p.Height, 14);
        void Row(Painter paint)
        {
            var y = 0f;
            paint(blank, tight, ref y);
            rows.Add(new(y, (d, at, from) => paint(d, at, ref from)));
        }
        if (Here.Check is null) Row((ChipArt d, Ground at, ref float y) => Said(d, at, ref y, DialPlate.Rest, $"Reading {Here.Place.Name}", []));
        else if (Here.Barred || Now is { Goes: false }) Row(Why);
        else if (Now is { After: { } after } now)
        {
            if (after.Legal != true && (Here.Read is { Judged: true } or { Judges: false })) Row((ChipArt d, Ground at, ref float y) => { y -= 1; Judged(d, at, ref y, now, after); });
            var lines = Crossing.InOrder(now.Lines);
            foreach (var line in lines.Where(line => !line.Kept)) Row((ChipArt d, Ground at, ref float y) => Moves(d, at, ref y, line, after));
            var kept = lines.Where(line => line.Kept).ToList();
            if (kept.Count > 0)
                Row((ChipArt d, Ground at, ref float y) =>
                {
                    y += 3;
                    Band(d, at, ref y, kept.Count == lines.Count ? "Everything stays" : "The rest stays");
                    Kept(d, at, ref y, kept, after);
                });
        }
        _changeRows = (key, rows);
        return rows;
    }

    private delegate void Painter(ChipArt d, Ground at, ref float y);

    private void TouchChanges(TouchArt a, float left, float right)
    {
        var p = a.P;
        if (_sights.Length > 1) a.Turner(left, right, Short(Here.Place.Name, 200, 12), TurnTo, () => Over(Face.Games), ChipArt.Fit(Here.Place.Who, 120));
        else a.NamePlate(Here.Place.Name, left + 4, 300, ChipArt.Fit(Here.Place.Who, 120));
        float Rim(float y) => left + 190 + p.E(y);
        float Side(float y) => left + p.E(y);
        var end = right - TouchList.ThumbRoom;
        var all = ChangeRows(p, Rim, Side, end);
        var edges = new List<float> { 0 };
        foreach (var row in all) edges.Add(edges[^1] + row.Tall);
        var key = (_at, _stamp, Here.Version, Who, _copy);
        // Asked for here, an item that comes in later has its row painted again.
        foreach (var line in Now?.Lines ?? [])
            if (line.Topic == CrossingTopic.Item)
                foreach (var item in new[] { line.Before, line.After })
                    if (item.Length > 0) _ = ChipItems.Of(item, a.Board.Arrived);
        _lines!.Paint(a, new(left, right, p.Top, p.Height, all.Count, 21, i => (i, key), (b, i, y) =>
        {
            // The items' pictures come in later than the rest.
            _ = b.Board.Arrived;
            all[i].Paint(b.A, new Ground(Rim, Side, end, 0, p.Height, 14), y);
        }) { Edges = edges });
    }

    // ── The check ──────────────────────────────────────────────────────────

    private void TouchChecks(TouchArt a, float left, float right)
    {
        if (_checked is not { } check) return;
        var p = a.P;
        a.Title($"{Verdict(check.Mon.Legal == true)} in {check.Where}", left + p.E(24) + 10, right - left - 30);
        IReadOnlyList<(string Name, LegalityJudgement Mood, IReadOnlyList<string> Why)> all = check.Mon.LegalityChecks is { Count: > 0 } checks
            ? [.. checks.OrderBy(one => one.Judgement != LegalityJudgement.Invalid).Select(one => (one.Name, one.Judgement, one.Reasons))]
            : [.. check.Mon.LegalityLines.Select(line => (line, check.Mon.Legal == true ? LegalityJudgement.Valid : LegalityJudgement.Invalid, (IReadOnlyList<string>)[]))];
        var end = right - TouchList.ThumbRoom;
        var told = all.Select(one => one.Why.SelectMany(why => TouchArt.Words(why, end - left - 56, 6)).ToList()).ToList();
        var edges = new List<float> { 0 };
        foreach (var lines in told) edges.Add(edges[^1] + 31 + lines.Count * 14);
        _lines!.Paint(a, new(left, right, p.Top, p.Height, all.Count, 31, i => (i, check), (b, i, y) =>
        {
            var (name, mood, _) = all[i];
            var tall = edges[i + 1] - edges[i] - 3;
            var bad = mood == LegalityJudgement.Invalid;
            b.A.Plate(b.P.Bent(left, end, y, y + tall), bad ? TouchArt.Danger with { Line = null } : DialPlate.Flat(T.Dark));
            SaveDial.Icon(b.A, bad ? "art_illegal" : "art_legal", left + b.P.E(y + 14) + 20, y + 14, bad ? TouchArt.DangerInk : TouchArt.FineInk, 1);
            b.A.Text(ChipArt.Fit(name, end - left - 56), left + b.P.E(y + 14) + 38, y + 14, T.Rim, shade: T.Shade);
            var line = y + 30f;
            foreach (var text in told[i])
            {
                b.A.Text(text, left + b.P.E(line) + 38, line, bad ? TouchArt.DangerInk : TouchArt.Soft, shade: T.Shade);
                line += 14;
            }
        }) { Edges = edges });
    }

    // ── Where they land ────────────────────────────────────────────────────

    private SKPoint? _carried;
    private Carry? _carry;

    /// <summary>The Pokémon under the finger, from the slot it would take to another.</summary>
    private sealed class Carry(SendScreen screen) : ITouchGrip
    {
        private bool _held;
        public Func<SKPoint, int> At { get; set; } = static _ => -1;
        public bool Down(SKPoint at) => false;
        public bool Take(SKPoint from, SKPoint to) => _held = true;
        public void Move(SKPoint to)
        {
            screen._carried = to;
            screen.Redraw();
        }
        public void Let(SKPoint at, SKPoint speed, bool cut)
        {
            if (!_held) return;
            _held = false;
            screen._carried = null;
            if (!cut && At(at) is >= 0 and var slot) screen.MoveTo(slot);
            screen.Redraw();
        }
    }

    private void TouchPlace(TouchArt a)
    {
        var (p, d, w, h) = (a.P, a.A, a.P.Width, a.P.Height);
        const float aside = -78;
        TouchHub(a, aside, false);
        TouchWho(a, 58, false, false, room: 96);
        a.Back(() => { SyncBox(); Close(); });
        if (Here.Read is not { } read) return;
        var more = Spare(p) * 0.5f;
        var (left, right) = (242f, 532 + more);
        var (top, bottom) = (47f, h - 6);
        var landing = SlotPlanning.FreeSlotsFrom(read.Slots, new SlotRef(_box, _slot)).Select(at => (SlotRef?)at).FirstOrDefault();
        TouchLands(a, read, landing);

        // The box itself, with who stands there.
        var capacity = Capacity(read, _box);
        var columns = Dial.ColumnsOf(capacity);
        var lines = Math.Max(1, (capacity + columns - 1) / columns);
        SKPoint Slot(int slot)
        {
            var y = top + 2 + (bottom - top - 2) * (slot / columns + 0.5f) / lines;
            return new(left + 7 + (right - left - 13) * (slot % columns + 0.5f) / columns + p.E(y), y);
        }
        var scene = Scene(read);
        var filled = read.Slots.Count(slot => slot.Box == _box && slot.Species is not null);
        a.Turner(left - 6, right - 2, Named(read, _box), TurnBox, null, $"{filled}/{capacity}");
        a.Layer("place", (_at, Here.Version, _box), b =>
        {
            _ = b.Board.Arrived;
            using var body = DialArt.Path(b.P.Bent(left, right, top, bottom, 3));
            b.A.Plate(body, DialPlate.Flat(T.Panel), shadow: true);
            SaveDial.Wallpaper(b.A, scene.Wall ?? BoxWalls.Of(BoxWalls.Asset(_box, read.Walls[_box]), b.Board.Arrived, out _), body);
            SaveDial.Edge(b.A, body);
            _boxes.TouchStanding(b, Slot, scene);
        }, new(left - 66, 40, right + 6, h));
        if (MayPlace && !Closes)
            for (var i = 0; i < capacity; i++)
            {
                var (at, slot) = (Slot(i), i);
                var (dx, dy) = ((right - left) / columns / 2, (bottom - top) / lines / 2);
                a.Hit(new SKRect(at.X - dx, at.Y - dy, at.X + dx, at.Y + dy), () => MoveTo(slot));
            }

        var coming = Coming(read);
        var first = landing is { } to && to.Box == _box ? to.Slot : -1;
        if (_carried is { } finger && coming.Count > 0)
        {
            var near = Nearest(finger);
            if (near >= 0) Corners(d, Slot(near));
            _boxes.TouchComing(a, [(finger.X, finger.Y - 20, coming[0].Mon)], scene.Bdsp);
        }
        else
        {
            // Where the page had put it, faint, while another place is looked at.
            if (Proposed(read) is { } proposed && proposed.Box == _box && proposed.Slot != first && coming.Count > 0 && coming.TrueForAll(one => one.Slot != proposed.Slot))
                _boxes.TouchComing(a, [(Slot(proposed.Slot).X, Slot(proposed.Slot).Y, coming[0].Mon)], scene.Bdsp, faint: true);
            if (first >= 0) Corners(d, Slot(first));
            _boxes.TouchComing(a, [.. coming.Select(one => (Slot(one.Slot).X, Slot(one.Slot).Y, one.Mon))], scene.Bdsp);
        }
        if (first >= 0 && MayPlace && !Closes)
        {
            (_carry ??= new(this)).At = Nearest;
            var at = Slot(first);
            a.Grip([new(at.X - 26, at.Y - 28), new(at.X + 26, at.Y - 28), new(at.X + 26, at.Y + 28), new(at.X - 26, at.Y + 28)], _carry);
        }

        int Nearest(SKPoint at)
        {
            if (at.X < left + p.E(at.Y) - 10 || at.X > right + p.E(at.Y) + 10 || at.Y < top - 10) return -1;
            return Enumerable.Range(0, capacity).DefaultIfEmpty(-1).MinBy(i => i < 0 ? 0 : SKPoint.DistanceSquared(Slot(i), at));
        }
        TouchBoxes(a, read, right + 12, landing);
    }

    /// <summary>Where the first of them stood as the box opened.</summary>
    private SlotRef? Proposed(TransferRehearsal read) => Closes ? null : Here.Start ?? read.Going.FirstOrDefault()?.Lands;

    /// <summary>The game in question at the disc's foot, and the place it gives.</summary>
    private void TouchLands(TouchArt a, TransferRehearsal read, SlotRef? landing)
    {
        var (d, h) = (a.A, a.P.Height);
        var (top, bottom) = (h - 48, h - 6);
        var (box, slot) = landing is { } at ? (ChipArt.Fit(Named(read, at.Box), 62), $"Slot {at.Slot + 1}") : ("", "");
        var x = Here.Icon is null ? 12f : 33;
        var (name, size) = TouchArt.Sized(Short(Here.Place.Name, 110, 12), 110);
        var column = x + ChipArt.Measure(name, size) + 6;
        d.Plate(Leaning(-9, column + MathF.Max(ChipArt.Measure(box), ChipArt.Measure(slot)) + 8, top, bottom), DialPlate.Flat(T.Dark));
        if (Here.Icon is { } icon) d.PictureAt(icon, new(16, h - 27), 0, 28);
        d.Text(name, x, h - 26, T.Ink, size, shade: T.Shade);
        d.Text(box, column, h - 34, T.Ink, shade: T.Shade);
        d.Text(slot, column, h - 19, T.Best, shade: T.Shade);
    }

    /// <summary>Every box of the other game under the right thumb, the first free slot over them, what keeps the place under them.</summary>
    private void TouchBoxes(TouchArt a, TransferRehearsal read, float left, SlotRef? landing)
    {
        var (p, w, h) = (a.P, a.P.Width, a.P.Height);
        a.Panel(-4, false, left);
        a.Button(TouchPage.Band(y => left - 10 + p.E(y), _ => w - 5, 2, 42), "First free slot", null, ToFirstFree, size: 24);
        var (_, second, bad) = ToldSlot();
        var few = !bad && !One && second.StartsWith("fit", StringComparison.Ordinal);
        var end = h - 54f;
        if (bad || few)
        {
            var (said, more, _) = ToldSlot();
            a.A.Text(ChipArt.Fit($"{said} {more}", w - 12 - left - p.E(h - 58) - 14), w - 8, h - 59, bad ? TouchArt.DangerInk : T.Best, align: SKTextAlign.Right, shade: T.Shade);
            end -= 18;
        }
        const float gap = 4, top = 49;
        const int across = 4;
        var n = read.BoxNames.Count;
        var rows = (n + across - 1) / across;
        var tall = MathF.Min(84, MathF.Floor((h - 54 - top - gap * 3) / 4));
        if (rows * (tall + gap) - gap <= end - top + 0.5f)
        {
            // They all fit: straight columns against the page's edge.
            var (x0, x1) = (left + 11, w - 5);
            var wide = (x1 - x0 - gap * 3) / across;
            a.Layer("boxes", (_at, Here.Version, _box), b =>
            {
                for (var i = 0; i < n; i++) TouchBox(b, read, i, x0 + i % across * (wide + gap), top + i / across * (tall + gap), wide, tall);
            }, new(x0 - 4, top - 4, w + 1, end + 4));
        }
        else
        {
            var (x0, x1) = (left + 8, w - 6);
            var wide = (x1 - TouchList.ThumbRoom - x0 - gap * 3) / across;
            var list = new TouchRows(x0, x1, top, end, rows, tall + gap, row => (_at, Here.Version, _box / across == row ? _box : -1), (b, row, y) =>
            {
                for (var i = row * across; i < Math.Min(n, (row + 1) * across); i++)
                    TouchBox(b, read, i, x0 + b.P.E(y + tall / 2) + i % across * (wide + gap), y, wide, tall);
            });
            (_grid ??= new(Host.Dispatcher)).Paint(a, list);
            if (_shown != _box) { _shown = _box; _grid.Reveal(list, _box / across); a.Board.Again(); }
        }
        var moved = Here.Start ?? read.Going.FirstOrDefault()?.Lands;
        var back = moved is { } was && was != landing && !(Closes && was.Box == _box);
        var (y0, y1) = (h - 48, h - 6);
        var middle = (left + 14 + p.E(y0) + w - 5) / 2;
        a.Button(TouchPage.Band(y => left + 14 + p.E(y), _ => middle - 1.5f, y0, y1), "Undo", null, back ? () => { SyncBox(); Redraw(); } : null, back ? TouchLook.Cold : TouchLook.Off, 24);
        a.Button(TouchPage.Band(_ => middle + 1.5f, _ => w - 5, y0, y1), "Done", null, landing is null ? null : PutHere, landing is null ? TouchLook.Off : TouchLook.Lit, 24);
    }

    private TouchList? _grid;
    private int _shown = -1;

    private void TouchBox(TouchArt a, TransferRehearsal read, int box, float x, float y, float wide, float tall)
    {
        var (d, on) = (a.A, box == _box);
        (x, y) = (ChipArt.Round(x), ChipArt.Round(y));
        var (free, room) = (read.Slots.Count(slot => slot.Box == box && slot.Species is null), Capacity(read, box));
        var full = free == 0;
        const float foot = 18;
        var area = new SKRect(x, y, x + wide, y + tall);
        d.Rect(area.Left, area.Top, area.Right, area.Bottom, T.Panel);
        if (BoxWalls.Of(BoxWalls.Asset(box, read.Walls[box]), a.Board.Arrived, out _) is { } wall)
        {
            var part = new SKRect(x, y, x + wide, y + tall - foot);
            // A piece of its middle, the game's small ones at their own pixels.
            var k = wall.Art.Width < 200 ? 1f : 150f / wall.Art.Width;
            var from = SKRect.Create((wall.Art.Width - part.Width / k) / 2, wall.Art.Height * 0.12f, part.Width / k, part.Height / k);
            using var night = full ? new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(T.Dark.WithAlpha(158), SKBlendMode.SrcATop) } : null;
            d.Canvas.DrawImage(wall.Art, from, part, k == 1 ? ChipArt.Nearest : ChipArt.Soft, night);
        }
        d.Rect(x, y + tall - foot, x + wide, y + tall, on ? T.GlossBottom : full ? T.Dark : T.ColdBottom);
        using (var rim = new SKPath())
        {
            rim.AddRect(SKRect.Inflate(area, -0.5f, -0.5f));
            d.Outline(rim, on ? T.Rim : full ? T.Line : T.Edge, on ? 2 : 1);
        }
        d.Text((box + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), x + 6, y + tall - 8, full && !on ? Soft : T.Ink, shade: T.Shade);
        d.Text(full ? "Full" : (room - free).ToString(System.Globalization.CultureInfo.InvariantCulture), x + wide - 5, y + tall - 8, on ? T.Ink : Soft, align: SKTextAlign.Right, shade: T.Shade);
        a.Hit(area, () => ToBox(box));
    }
}
