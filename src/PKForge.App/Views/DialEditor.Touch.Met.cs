using System.Globalization;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// For two thumbs: where it comes from, what it can become, its ribbons.
internal sealed partial class DialEditor
{
    // ── Met ────────────────────────────────────────────────────────────────

    // Which of its two places the card lists, which of its dates is open and which part of it the thumb turns.
    private string? _place;
    private string _date = "met";
    private int _part = 1;
    private MetInfo? _met;
    private IReadOnlyList<NamedChoice> _places = [];
    private DateOnly _day;
    private bool _dated;

    private static string MonthName(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(Math.Clamp(month, 1, 12));

    private void ReadMet()
    {
        var m = _met = Session.GetMetInfo(_box, _slot);
        if (_place is null || !_stops.ContainsKey(_place)) _place = _stops.ContainsKey("met") ? "met" : _stops.ContainsKey("egg") ? "egg" : null;
        _places = _place is null ? [] : Ask(() => Session.GetLocationChoices(_box, _slot, _place == "egg")) ?? [];
        if (_stops.ContainsKey("met")) _stops["metlv"] = new(null, $"Met level {m.MetLevel}", Turn: Reeled(m.MetLevel, 0, 100, v => ApplyMet(new MetEdit(MetLevel: v))));
        if (_sight != Sight.Date) return;
        var egg = _date == "egg";
        var text = egg ? m.EggDate : m.MetDate;
        _dated = DateOnly.TryParse(text, CultureInfo.InvariantCulture, out _day);
        // The game counts its years from 2000.
        if (!_dated) _day = DateOnly.FromDateTime(DateTime.Today);
        var (now, least, most) = _part switch { 0 => (_day.Month, 1, 12), 1 => (_day.Day, 1, DateTime.DaysInMonth(_day.Year, _day.Month)), _ => (_day.Year, Math.Min(2000, _day.Year), Math.Max(2099, _day.Year)) };
        // Each date by its own key, and put back as itself: the other one may be open by then.
        _stops[OpenDate] = new(null, $"{_date} {text}", Turn: Reeled(now, least, most, v => PutDate(With(v)), () => PutDate(text, egg)));
        _stops[egg ? "date-met" : "date-egg"] = new(null, egg ? $"met {m.MetDate}" : $"egg {m.EggDate}");
    }

    /// <summary>The open date with the part under the thumb at a value.</summary>
    private DateOnly With(int value)
    {
        var (year, month, day) = _part switch { 0 => (_day.Year, value, _day.Day), 1 => (_day.Year, _day.Month, value), _ => (value, _day.Month, _day.Day) };
        return new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
    }

    private void PutDate(DateOnly day) => PutDate(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private string OpenDate => $"date-{_date}";

    private void PutDate(string text) => PutDate(text, _date == "egg");

    private void PutDate(string text, bool egg) => ApplyMet(egg ? new MetEdit(EggDate: text) : new MetEdit(MetDate: text));

    private void SetId(bool secret, int value) => Run(() =>
    {
        var ids = Session.GetMetInfo(_box, _slot).Ids;
        if (value == (secret ? ids.ShownSid : ids.ShownTid)) return Task.CompletedTask;
        var next = secret ? ids.WithShownSid(value) : ids.WithShownTid(value);
        ApplyMet(new MetEdit(TID: next.Tid, SID: next.Sid));
        return Task.CompletedTask;
    });

    private void IdPlate(TouchArt a, bool secret, DialPoint[] shape, TrainerIds ids, float size = 24)
    {
        var (key, name) = secret ? ("sid", "Secret ID") : ("tid", "Trainer ID");
        Field(a, shape, name, secret ? ids.SidText : ids.TidText, Write(name, secret ? ids.ShownSid : ids.ShownTid, 0, secret ? ids.MaxShownSid : ids.MaxShownTid, v => SetId(secret, v)),
            _writing?.Title == name ? TouchLook.Lit : Look(key), size: size);
    }

    private void MetMiddle(TouchArt a, EditScene s) => a.Layer("middle", (s, _num, _sight, _date, _place, _writing), b =>
    {
        if (_met is not { } m) return;
        var rows = new List<(float Tall, Action<float, float> Paint)>();
        if (Of(s, "egg") is { } laid) rows.Add((66, (y0, y1) => Step(b, laid, "egg", y0, y1, m.SupportsEggDate ? m.EggDate : null, null)));
        if (Of(s, "met") is { } met) rows.Add((rows.Count > 0 ? 66 : 84, (y0, y1) => Step(b, met, "met", y0, y1, m.SupportsMetDate ? m.MetDate : null, m.MetLevel)));
        var balls = Session.Generation >= 3;
        rows.Add((52, (y0, y1) =>
        {
            Game(b, Mid1(0, balls ? 0.5f : 1, y0, y1), m);
            if (!balls) return;
            var ball = Named(_data.BallNames, _detail.Ball);
            Field(b, Mid1(0.5f, 1, y0, y1), "Ball", ball, Doing(EditBallAsync), item: _detail.Ball == 0 ? null : ball, size: 12);
        }));
        var hatched = m.SupportsWasEgg && !m.IsEgg;
        if (Session.Generation >= 3) rows.Add((46, (y0, y1) =>
        {
            if (hatched) b.Switch(Mid1(0, 0.5f, y0, y1), "From an egg", m.WasEgg, Doing(() => { if (Session.GetMetInfo(_box, _slot).WasEgg == m.WasEgg) ApplyMet(new MetEdit(WasEgg: !m.WasEgg)); }));
            b.Switch(Mid1(hatched ? 0.5f : 0, 1, y0, y1), "Fateful", m.Fateful, Press1("fateful"));
        }));
        rows.Add((65, (y0, y1) =>
        {
            IdPlate(b, false, Mid1(0, Session.Generation >= 3 ? 0.5f : 1, y0, y1), m.Ids);
            if (Session.Generation >= 3) IdPlate(b, true, Mid1(0.5f, 1, y0, y1), m.Ids);
        }));
        var gaps = (rows.Count - 1) * TouchPage.Gap;
        var k = MathF.Min(1.5f, (307 - gaps) / rows.Sum(r => r.Tall));
        var y = 46f;
        foreach (var (tall, paint) in rows) { paint(y, y + tall * k); y += tall * k + TouchPage.Gap; }
    }, MidArea);

    /// <summary>A place it went through, the day, and the level it was then: each on its own plate.</summary>
    private void Step(TouchArt a, EditCell cell, string key, float y0, float y1, string? date, int? level)
    {
        var t = DialTone.Current;
        var until = date is null && level is null ? 1 : date is null ? 0.855f : 0.553f;
        var shape = Mid1(0, until, y0, y1);
        var look = _sight == Sight.Page && _writing is null && _num.Length == 0 && _place == key ? TouchLook.Lit : Look(key);
        var on = look == TouchLook.Lit;
        a.A.Plate(shape, TouchArt.PlateOf(look), shadow: on);
        var (top, bottom) = Span(shape);
        var m = (top + bottom) / 2;
        SaveDial.Icon(a.A, cell.Icon!, X(_p.Left + 28, m), m, on ? t.Ink : t.ColdInk, 1.6667f);
        a.A.Text(ChipArt.Fit(cell.Label, _p.Left + 165 - _p.Left - 58), X(_p.Left + 50, m - 13), m - 13, on ? t.Ink : TouchArt.Soft);
        var room = (_p.Right - _p.Left) * until - 58;
        if (ChipArt.Measure(cell.Value, 24) <= room) a.A.Text(cell.Value, X(_p.Left + 50, m + 10), m + 10, t.Rim, 24, shade: t.Shade);
        else
        {
            var lines = TouchArt.Words(cell.Value, room, 2);
            for (var i = 0; i < lines.Count; i++) a.A.Text(lines[i], X(_p.Left + 50, m + 4 + i * 14), m + 4 + i * 14, t.Rim, shade: t.Shade);
        }
        a.Hit(shape, Seeing(() => { Whole(); Aim(key); _place = key; }));
        if (date is not null)
        {
            shape = Mid1(0.553f, level is null ? 1 : 0.855f, y0, y1);
            on = _sight == Sight.Date && _date == key;
            a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            var day = DateOnly.TryParse(date, CultureInfo.InvariantCulture, out var known) ? known : (DateOnly?)null;
            var (l, r) = TouchArt.Across(shape, m - 6);
            var (word, size) = TouchArt.Sized(day?.ToString("MMM d", CultureInfo.InvariantCulture) ?? "No date", r - l - 10);
            a.A.Text(word, (l + r) / 2, m - 6, day is null && !on ? TouchArt.Soft : t.Rim, size, SKTextAlign.Center, t.Shade);
            (l, r) = TouchArt.Across(shape, m + 16);
            if (day is { } d) a.A.Text($"{d.Year}", (l + r) / 2, m + 16, on ? t.Ink : TouchArt.Soft, align: SKTextAlign.Center);
            a.Hit(shape, Seeing(() => { Whole(); (_sight, _date, _part, _num) = (Sight.Date, key, 1, $"date-{key}"); }));
        }
        if (level is not { } lv) return;
        shape = Mid1(0.855f, 1, y0, y1);
        on = Look("metlv") == TouchLook.Lit;
        a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        var (l1, r1) = TouchArt.Across(shape, m);
        a.A.Text("Lv.", (l1 + r1) / 2 - 2, m - 15, on ? t.Ink : TouchArt.Soft, align: SKTextAlign.Center);
        a.A.Text($"{lv}", (l1 + r1) / 2, m + 7, t.Rim, lv > 99 ? 12 : 24, SKTextAlign.Center, t.Shade);
        a.Hit(shape, Seeing(() => { Whole(); Aim("metlv"); _num = "metlv"; }));
    }

    private void Game(TouchArt a, DialPoint[] shape, MetInfo m)
    {
        var t = DialTone.Current;
        var on = Look("game") == TouchLook.Lit;
        a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        var (top, bottom) = Span(shape);
        var y = (top + bottom) / 2;
        var from = 12f;
        if (DialPictures.Icon(m.VersionName, a.Board.Redraw) is { } art)
        {
            a.A.Canvas.DrawImage(art, SKRect.Create(ChipArt.Round(X(_p.Left + 11, y)), ChipArt.Round(y - 16), 32, 32), ChipArt.Soft);
            from = 51;
        }
        a.A.Text("In the game", X(_p.Left + from, y - 9), y - 9, on ? t.Ink : TouchArt.Soft);
        a.A.Text(ChipArt.Fit(m.VersionName, TouchArt.Across(shape, y).Right - X(_p.Left + from, y) - 6), X(_p.Left + from, y + 9), y + 9, t.Rim, shade: t.Shade);
        a.Hit(shape, Press1("game"));
    }

    private void MetCard(TouchArt a, EditScene s)
    {
        if (_place is not { } place || _met is not { } m) { InfoCard(a, s); return; }
        var t = DialTone.Current;
        a.Layer("card", (s, place, "places"), b =>
        {
            b.Panel(C(47));
            var title = place == "egg" ? "Egg from" : m.IsEgg ? "It will hatch at" : m.WasEgg ? "Hatched at" : "Met at";
            var x = L(22, 20);
            var (word, size) = TouchArt.Sized(title, _p.Width - 232 - x);
            b.A.Text(word, x, 23, TouchArt.Soft, size, shade: t.Shade);
            b.Button([new(_p.Width - 226, 2, 2), new(_p.Width - 110, 2, 2), new(_p.Width - 110, 44, 2), new(_p.Width - 226, 44, 2)], "Search", "art_search", Press1(place));
        }, CardArea);
        var now = place == "egg" ? m.EggLocation : m.MetLocation;
        var on = -1;
        for (var i = 0; i < _places.Count && on < 0; i++) if (_places[i].Id == now) on = i;
        var places = _places;
        Pick(a, "places", (place, places.Count), places.Count, on, i => places[i].Id, (b, i, shape) =>
        {
            var (y0, y1) = Span(shape);
            var (l, r) = TouchArt.Across(shape, (y0 + y1) / 2);
            b.A.Text(ChipArt.Fit(places[i].Name, r - l - 22), l + 12, (y0 + y1) / 2, i == on ? t.Ink : t.ColdInk, shade: i == on ? SaveDial.Under : t.Shade);
        }, id => Run(() =>
        {
            ApplyMet(place == "egg" ? new MetEdit(EggLocation: id) : new MetEdit(MetLocation: id));
            return Task.CompletedTask;
        }));
    }

    private void DateCard(TouchArt a, EditScene s)
    {
        var t = DialTone.Current;
        var top = C(146);
        a.Layer("card", (s, _date, _part, _dated, _day, "date"), b =>
        {
            Stands(b, s, top, (L(top) + R(top)) / 2 + 58, top - 4, 100, top - 40);
            var title = _date == "egg" ? "Egg date" : _met is { WasEgg: true } or { IsEgg: true } ? "Hatched on" : "Met on";
            b.A.Text(title, L(22, 22), 22, TouchArt.Soft, 24, shade: t.Shade);
            (string Word, float From, float To)[] parts = [("Month", 0, 0.33f), ("Day", 0.33f, 0.6f), ("Year", 0.6f, 1)];
            for (var i = 0; i < 3; i++)
            {
                var part = i;
                var shape = Col(parts[i].From, parts[i].To, 154, 239);
                var on = i == _part;
                b.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
                var (y0, y1) = Span(shape);
                var m = (y0 + y1) / 2;
                var (l, r) = TouchArt.Across(shape, m);
                b.A.Text(parts[i].Word, (l + r) / 2, m - 20, on ? t.Ink : TouchArt.Soft, align: SKTextAlign.Center);
                b.A.Text(i switch { 0 => MonthName(_day.Month), 1 => $"{_day.Day}", _ => $"{_day.Year}" }, (l + r) / 2, m + 12, !_dated ? TouchArt.Soft : t.Rim, 24, SKTextAlign.Center, t.Shade);
                b.Hit(shape, on ? WriteNumber(parts[i].Word) : Seeing(() => _part = part));
            }
            b.Button(Col(0, 1, 242, 302), _dated ? "No date" : "Today", "px_calendar", Doing(() => { _last = null; if (_dated) PutDate(""); else PutDate(DateOnly.FromDateTime(DateTime.Today)); }));
        }, CardArea);
        var day = _live is { } live && live != (_part switch { 0 => _day.Month, 1 => _day.Day, _ => _day.Year }) ? With(live) : _dated ? _day : (DateOnly?)null;
        var y = C(74);
        a.A.Text(day?.ToString("MMM d", CultureInfo.InvariantCulture) ?? "No date", L(y, 22), y, t.Rim, day is null ? 24 : 36, shade: t.Shade);
        if (day is { } d) a.A.Text($"{d.Year}", L(C(112), 26), C(112), t.ColdInk, 24, shade: t.Shade);
    }

    // ── Potential ──────────────────────────────────────────────────────────

    // What this game has of it, the first of them between the wheels and the others on the card.
    private static readonly string[] Kinds = ["tera", "av", "gv", "hyper", "slot"];

    private static List<(string Kind, List<EditCell> Cells)> Grouped(EditScene s) =>
        [.. Kinds.Select(kind => (kind, s.Cells.Where(c => !c.Still && c.Key.StartsWith(kind, StringComparison.Ordinal)).ToList())).Where(g => g.Item2.Count > 0)];

    private string Heading(string kind) => kind switch { "tera" => "Tera Type", "av" => "Awakening Values", "gv" => "Effort Levels", "hyper" => "Hyper Training", _ => "Ability" };

    private void PotentialMiddle(TouchArt a, EditScene s) => a.Layer("middle", (s, _num), b =>
    {
        if (Grouped(s) is not [var (kind, cells), ..]) return;
        b.A.Text(Heading(kind), X(_p.Left + 6, 53), 53, TouchArt.Soft);
        var columns = kind switch { "tera" => 4, "slot" => 1, _ => 2 };
        var rows = (cells.Count + columns - 1) / columns;
        var tall = MathF.Min(kind == "tera" ? 90 : 96, (291 + TouchPage.Gap) / rows);
        for (var i = 0; i < cells.Count; i++)
        {
            var (row, column) = (i / columns, i % columns);
            var (y0, y1) = (62 + row * tall, 62 + (row + 1) * tall - TouchPage.Gap);
            // The last one has what is left of its row.
            var shape = Mid1(column / (float)columns, i == cells.Count - 1 ? 1 : (column + 1) / (float)columns, y0, y1);
            Part(b, cells[i], shape, kind, 24);
        }
    }, MidArea);

    private void Part(TouchArt a, EditCell cell, DialPoint[] shape, string kind, float size)
    {
        var t = DialTone.Current;
        var (y0, y1) = Span(shape);
        var m = (y0 + y1) / 2;
        var (l, r) = TouchArt.Across(shape, m);
        if (kind == "tera")
        {
            var c = InfoKit.TypeColor(cell.Type).ToSKColor();
            var on = cell.On || Padded(cell.Key);
            a.A.Plate(shape, new(PksmPaint.Mix(c, cell.On ? SKColors.White : t.Dark, cell.On ? 0.18f : 0.2f), PksmPaint.Mix(c, t.Dark, cell.On ? 0.1f : 0.5f), on ? t.Rim : PksmPaint.Mix(c, SKColors.White, 0.2f), on ? 1.5f : 1), shadow: cell.On);
            a.A.Text(ChipArt.Fit(cell.Value, r - l - 4), (l + r) / 2, m, SKColors.White, align: SKTextAlign.Center, shade: PksmPaint.Mix(c, SKColors.Black, 0.6f));
            if (!cell.On) a.Hit(shape, Press1(cell.Key));
            return;
        }
        var look = Look(cell.Key, kind == "slot" && cell.On);
        var good = kind != "slot" && cell.On;
        a.A.Plate(shape, look == TouchLook.Lit ? DialPlate.Gloss : good ? TouchArt.Fine : DialPlate.Cold, shadow: look == TouchLook.Lit);
        var ink = look == TouchLook.Lit ? t.Ink : good ? TouchArt.FineInk : t.ColdInk;
        var large = size > 12 && y1 - y0 >= 58;
        a.A.Text(cell.Label, (l + r) / 2, m - (large ? 14 : 10), look == TouchLook.Lit || good ? ink : TouchArt.Soft, align: SKTextAlign.Center);
        var (word, fit) = TouchArt.Sized(cell.Value, r - l - 8, large ? 24 : 12);
        a.A.Text(word, (l + r) / 2, m + (large ? 10 : 8), ink, fit, SKTextAlign.Center, t.Shade);
        if (kind != "slot" || !cell.On) a.Hit(shape, _stops.GetValueOrDefault(cell.Key)?.Turn is not null ? Choose(cell.Key) : Press1(cell.Key));
    }

    private void PotentialCard(TouchArt a, EditScene s) => a.Layer("card", (s, "potential"), b =>
    {
        var t = DialTone.Current;
        var groups = Grouped(s);
        var rest = groups.Skip(1).Take(2).ToList();
        // A row of names, then its plates: six of them on two rows.
        float Tall(string kind) => kind == "slot" ? 71 : 108;
        var top = MathF.Max(112, 305 - rest.Sum(g => Tall(g.Kind)) - 8);
        if (rest.Count == 0) top = 311;
        Stands(b, s, C(top), (L(C(top)) + R(C(top))) / 2 + 58, C(top) - 4, 100, C(top) - 26);
        if (groups.FirstOrDefault() is { Kind: "tera" } tera && tera.Cells.Find(c => c.On) is { } type)
        {
            b.A.Text(type.Value, L(22, 22), 22, t.Rim, 24, shade: t.Shade);
            var line = 46f;
            foreach (var words in TouchArt.Words(_stops[type.Key].More.Replace(": ", ":\n", StringComparison.Ordinal).Replace('\n', ' '), 116, 4)) { b.A.Text(words, L(line, 22), line, t.Value, shade: t.Shade); line += 15; }
        }
        else
        {
            var y = 10f;
            foreach (var x in s.Types.Where(TypeFacts.IsValid).Take(2)) { b.A.TypeTag(x, L(10, 22), y); y += 17; }
        }
        var at = top;
        foreach (var (kind, cells) in rest)
        {
            b.A.Text(Heading(kind), L(C(at + 12), 14), C(at + 12), TouchArt.Soft);
            var (columns, tall) = kind == "slot" ? (cells.Count, 62f) : (3, 42f);
            for (var i = 0; i < cells.Count; i++)
                Part(b, cells[i], Col(i % columns / (float)columns, (i % columns + 1) / (float)columns, at + 21 + i / columns * 45, at + 21 + i / columns * 45 + (kind == "slot" ? 47 : tall)), kind, 12);
            at += Tall(kind);
        }
    }, CardArea);

    // ── Awards ─────────────────────────────────────────────────────────────

    private sealed record Honours(IReadOnlyList<RibbonEntry> Ribbons);
    private Honours? _awards;
    private string? _rib;
    private object? _ribSeen;

    private void ReadAwards()
    {
        var ribbons = Ask(() => Session.GetRibbons(_box, _slot)) ?? [];
        _awards = new(ribbons);
        if (_rib is null || !ribbons.Any(r => r.Id == _rib)) _rib = (ribbons.FirstOrDefault(r => r.Value != 0) ?? ribbons.FirstOrDefault())?.Id;
        // The pad walked to another one.
        if (_byPadOn("rib") is { } i && i < ribbons.Count) _rib = ribbons[i].Id;
        // Wearing a title looks at the last ribbon the cursor stood on.
        if (RibbonOn is >= 0 and var on) _spot = $"rib{on}";
    }

    private int? _byPadOn(string word) => Padded(_cursor) && _cursor.StartsWith(word, StringComparison.Ordinal) && int.TryParse(_cursor.AsSpan(word.Length), out var i) ? i : null;

    protected override void Aimed()
    {
        if (_page == 5 && ByTouch && _awards is { } awards && _byPadOn("rib") is { } i && i < awards.Ribbons.Count) _rib = awards.Ribbons[i].Id;
    }

    /// <summary>A counted ribbon's number, from the drum.</summary>
    private void Count(string id, int value)
    {
        if (AwardsEditor.TryEdit(() => { Session.SetRibbon(_box, _slot, id, value); return 1; }, out _, out var refusal)) Edited();
        else throw new InvalidOperationException(refusal);
    }

    private int RibbonOn => _awards is { } awards ? awards.Ribbons.ToList().FindIndex(r => r.Id == _rib) : -1;

    private IEnumerable<TouchSlice> RibbonSlices()
    {
        if (_awards is not { } awards || RibbonOn is not (>= 0 and var i)) yield break;
        var ribbon = awards.Ribbons[i];
        Action Put(int value) => Doing(async () =>
        {
            // As it stands now, not as it was painted.
            if (Session.GetRibbons(_box, _slot).FirstOrDefault(r => r.Id == ribbon.Id) is not { } now || (now.Value != 0) == (value != 0)) return;
            await RibbonAsync(now with { MaxValue = 1 });
        });
        var (give, take) = (!ribbon.IsReadOnly && ribbon.Value == 0, !ribbon.IsReadOnly && ribbon.Value != 0);
        yield return new("Give", "px_create", give ? Put(1) : null, give ? TouchLook.Cold : TouchLook.Off);
        yield return new("Take", "px_deselect", take ? Put(0) : null, take ? TouchLook.Cold : TouchLook.Off);
    }

    private const int Across = 5;

    private void AwardsMiddle(TouchArt a, EditScene s)
    {
        if (_awards is not { Ribbons.Count: > 0 } awards) return;
        var (ribbons, on, list) = (awards.Ribbons, RibbonOn, List("ribbons"));
        var rows = new TouchRows(_p.Left, _p.Right, V(46), _p.Height, (ribbons.Count + Across - 1) / Across, 47, row => (awards, _legalRibbons, on / Across == row ? on : -1), (b, row, y) =>
        {
            var wide = (_p.Right - TouchList.ThumbRoom + 6 - _p.Left + TouchPage.Gap) / Across;
            for (var i = row * Across; i < Math.Min(ribbons.Count, (row + 1) * Across); i++)
            {
                var (ribbon, at) = (ribbons[i], i);
                var from = _p.Left + i % Across * wide;
                var shape = _p.Bent(from, from + wide - TouchPage.Gap, y, y + 44);
                Medal(b, ribbon, shape, i == on, CanGain(ribbon));
                b.Hit(shape, Seeing(() =>
                {
                    _rib = ribbon.Id;
                    Aim($"rib{at}");
                    _num = _stops.GetValueOrDefault($"rib{at}")?.Turn is null ? "" : $"rib{at}";
                }));
            }
        }) { Tail = 8 };
        if (!ReferenceEquals(_ribSeen, this) || _byPadOn("rib") is not null) { if (_ribSeen is null) list.Set(0); if (on >= 0) list.Reveal(rows, on / Across); _ribSeen = this; }
        list.Paint(a, rows);
    }

    private static void Medal(TouchArt a, RibbonEntry ribbon, DialPoint[] shape, bool on, bool can)
    {
        var t = DialTone.Current;
        var has = ribbon.Value != 0;
        a.A.Plate(shape, on ? DialPlate.Gloss : has ? DialPlate.Cold : new(PksmPaint.Mix(t.ColdTop, t.Dark, 0.72f), PksmPaint.Mix(t.ColdBottom, t.Dark, 0.72f), t.Edge, 1), shadow: on);
        var (y0, y1) = Span(shape);
        var m = (y0 + y1) / 2;
        var (l, r) = TouchArt.Across(shape, m);
        Badge(a, ribbon, (l + r) / 2, m, 42, has ? 0 : can ? 70 : 150);
        if (ribbon.MaxValue > 1 && has) a.A.Text($"{ribbon.Value}", TouchArt.Across(shape, y1 - 9).Right - 5, y1 - 9, t.Rim, align: SKTextAlign.Right, shade: t.Shade);
    }

    private static void Badge(TouchArt a, RibbonEntry ribbon, float x, float y, float most, int dim)
    {
        var t = DialTone.Current;
        if (SaveDial.SmallPicture(AwardsEditor.RibbonIconPath(ribbon.Id, ribbon.MaxValue, ribbon.Value)) is not { } art) { a.A.Glyph(DialArt.Star, x - 4, y - 4, dim > 0 ? t.Faint : t.Value); return; }
        using var night = dim > 0 ? new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(t.Dark.WithAlpha((byte)dim), SKBlendMode.SrcATop) } : null;
        var step = MathF.Max(1, MathF.Floor(most * a.P.Unit / Math.Max(art.Drawn.Width, art.Drawn.Height))) * 3 / a.P.Unit;
        a.A.Picture(art.Image, art.Drawn, x, y, step, standing: false, night);
    }

    private void AwardsCard(TouchArt a, EditScene s)
    {
        var t = DialTone.Current;
        var top = C(146);
        a.Layer("card", (s, _rib, _num, _legalRibbons, "awards"), b =>
        {
            var ribbon = RibbonOn is >= 0 and var i ? _awards!.Ribbons[i] : null;
            Stands(b, s with { Look = ribbon is null ? s.Look : null, IsEgg = ribbon is null && s.IsEgg }, top, (L(top) + R(top)) / 2 + 22, top - 4, 130, top - 16);
            var middle = (L(top / 2) + R(top / 2)) / 2 + 14;
            if (ribbon is not null)
            {
                Badge(b, ribbon, middle, top / 2 + 3, MathF.Min(128, top - 14), 0);
                var (name, size) = TouchArt.Sized(ribbon.Name, R(C(167)) - L(C(167), 16));
                b.A.Text(name, L(C(167), 16), C(167), t.Rim, size, shade: t.Shade);
                b.A.Text(Sentence(Standing(ribbon)), L(C(188), 16), C(188), ribbon.IsReadOnly || ribbon.Value == 0 ? TouchArt.Soft : RibbonAlbum.Legal(ribbon, _legalRibbons) == false ? TouchArt.DangerInk : Pksm.Legal);
            }
            var fields = new[] { "title", "pokerus", "medals" }.Where(k => Of(s, k) is not null).ToList();
            for (var q = 0; q < fields.Count; q++) FieldOf(b, s, fields[q], Col(q / (float)fields.Count, (q + 1) / (float)fields.Count, 201, 252), size: 12);
            DeedPlate(b, "Every legal one", "All legal", Col(0, 0.5f, 255, 303));
            DeedPlate(b, "Clear them all", "Clear all", Col(0.5f, 1, 255, 303));
        }, CardArea);
        if (Reeling && _stops[_num].Turn!.Now is { } now) Big(a, $"{_live ?? now()}", C(30), NumberName(s));
    }

    /// <summary>One of the page's deeds on a plate of its own.</summary>
    private void DeedPlate(TouchArt a, string name, string word, DialPoint[] shape, float size = 12, float scale = 1)
    {
        if (_deeds.FindIndex(d => d.Shown.Name == name) is not (>= 0 and var i)) return;
        var shown = _deeds[i].Shown;
        a.Button(shape, word, shown.Icon, shown.Off ? null : DealtAt(i), shown.Off ? TouchLook.Off : Padded($"act{i}") ? TouchLook.Lit : TouchLook.Cold, size, scale: scale);
    }
}
