using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

// For two thumbs: its form and colours, its Trainers, how it looks, its egg.
internal sealed partial class DialEditor
{
    // ── Form ───────────────────────────────────────────────────────────────

    // The forms only other games or a battle have stand there too.
    private bool _allForms;
    private bool _moreForms;
    private object? _formSeen;

    private static readonly SKColor Gold = new(255, 205, 60);

    private void ReadForm() =>
        _moreForms = !HaXMode.IsOn && MonFieldService.IsSupported(Session) && Ask(() => MonFieldService.GetForm(Session, _box, _slot)) is { } form && form.Choices.Any(c => c.Form != form.Form && (!c.InGame || c.BattleOnly));

    private void FormMiddle(TouchArt a, EditScene s)
    {
        var forms = s.Cells.Where(c => c.Kind == EditKind.Form).ToList();
        if (forms.Count == 0)
        {
            a.Layer("middle", (s, "faces"), b =>
            {
                if (Of(s, "shiny") is { } shiny) Colours(b, s, shiny, true);
                if (Of(s, "normal") is { } normal) Colours(b, s, normal, false);
                Hexes(b, s, y0: 308, y1: 353, card: false);
            });
            return;
        }
        const int columns = 3;
        var list = List("forms");
        var on = forms.FindIndex(c => c.On);
        var rows = new TouchRows(_p.Left, _p.Right, V(46), _p.Height, (forms.Count + columns - 1) / columns, 115, row => (s, row), (b, row, y) =>
        {
            var t = DialTone.Current;
            var wide = (_p.Right - TouchList.ThumbRoom + 6 - _p.Left + TouchPage.Gap) / columns;
            for (var i = row * columns; i < Math.Min(forms.Count, (row + 1) * columns); i++)
            {
                var cell = forms[i];
                var from = _p.Left + i % columns * wide;
                var shape = _p.Bent(from, from + wide - TouchPage.Gap, y, y + 112);
                var lit = cell.On || Padded(cell.Key);
                b.A.Plate(shape, lit ? DialPlate.Gloss : cell.Dark ? DialPlate.Rest : DialPlate.Cold, shadow: lit);
                var (l, r) = TouchArt.Across(shape, y + 48);
                if (cell.Look is { } look) _dial.Stand(b, look, (l + r) / 2, y + 90, wide - 18, 80);
                (l, r) = TouchArt.Across(shape, y + 100);
                b.A.Text(ChipArt.Fit(cell.Value, r - l - 6), (l + r) / 2, y + 100, lit ? t.Ink : cell.Dark ? TouchArt.Soft : t.ColdInk, align: SKTextAlign.Center, shade: lit ? SaveDial.Under : t.Shade);
                if (!cell.On) b.Hit(shape, Press1(cell.Key));
            }
        }) { Tail = 8 };
        var seen = _byPadOn("form") is { } at ? at : on;
        if (!Equals(_formSeen, (_detail.Form, seen, _allForms))) { if (seen >= 0) list.Reveal(rows, seen / columns); _formSeen = (_detail.Form, seen, _allForms); }
        list.Paint(a, rows);
    }

    /// <summary>One of its two colours, over half of the page: the slanted line between them is theirs both.</summary>
    private void Colours(TouchArt a, EditScene s, EditCell cell, bool shiny)
    {
        var t = DialTone.Current;
        var (top, bottom) = (V(46), V(306) - TouchPage.Gap);
        var high = bottom - top;
        float Split(float y) => (_p.Left + _p.Before(_p.Cy, 12)) / 2 + 22 - (y - top) * 90 / high;
        Func<float, float> left = shiny ? y => Split(y) + TouchPage.Gap : y => X(_p.Left, y), right = shiny ? y => R(y, 12) : Split;
        var (lit, name) = (cell.On || Padded(cell.Key), bottom - 47);
        var shape = TouchPage.Band(left, right, top, bottom);
        a.A.Plate(shape, new(t.Panel, t.Panel, lit ? t.Rim : t.Edge, lit ? 1.5f : 1));
        MonCard.Bands(a, [.. s.Types.Where(TypeFacts.IsValid)], TouchPage.Band(y => left(y) + 1, y => right(y) - 1, top + 1, name, 0), (left(top) + right(top)) / 2 - (shiny ? 90 : 50), top, MonCard.Around, lit ? 0.25f : 0.7f);
        var middle = (top + name) / 2;
        if (cell.Look is { } look) _dial.Front(a, look, (left(middle) + right(middle)) / 2, middle, 190, name - top - 28);
        var plate = TouchPage.Band(left, right, name, bottom);
        a.A.Plate(plate, lit ? DialPlate.Gloss : DialPlate.Cold, shadow: lit);
        var m = (name + bottom) / 2;
        var (l, r) = TouchArt.Across(plate, m);
        var (word, size) = TouchArt.Sized(cell.Value, r - l - 40);
        var x = (l + r) / 2 + (shiny ? 9 : 0);
        a.A.Text(word, x, m, lit ? t.Ink : t.ColdInk, size, SKTextAlign.Center, lit ? SaveDial.Under : t.Shade);
        if (shiny) Big(a, DialArt.Star, x - ChipArt.Measure(word, size) / 2 - 17, m, 2, Gold);
        a.Hit(shape, Press1(cell.Key));
    }

    /// <summary>What it is made from, in the game's own hexadecimal.</summary>
    private void Hexes(TouchArt a, EditScene s, float y0, float y1, bool card)
    {
        var fields = new[] { "pid", "ec", "argument" }.Where(k => Of(s, k) is not null).ToList();
        for (var i = 0; i < fields.Count; i++)
        {
            var (from, to) = (i / (float)fields.Count, (i + 1) / (float)fields.Count);
            if (fields.Count == 1 && Of(s, fields[i]) is { Value.Length: <= 10 } cell)
            {
                // Alone, it is one large line.
                var t = DialTone.Current;
                var (shape, on) = (card ? Col(0, 1, y0, y1) : Mid1(0, 1, y0, y1), Look(cell.Key) == TouchLook.Lit);
                a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
                var (top, bottom) = Span(shape);
                var m = (top + bottom) / 2;
                var x = TouchArt.Across(shape, m).Left + 14;
                a.A.Text(cell.Label, x, m, on ? t.Ink : TouchArt.Soft);
                a.A.Text(cell.Value, x + ChipArt.Measure(cell.Label) + 12, m, on ? t.Ink : t.Rim, 24, shade: on ? SaveDial.Under : t.Shade);
                a.Hit(shape, Press1(cell.Key));
                return;
            }
            FieldOf(a, s, fields[i], card ? Col(from, to, y0, y1) : Mid1(from, to, y0, y1), fields[i] == "ec" ? "EC" : null, fields.Count == 1 ? 24 : 12);
        }
    }

    private void FormCard(TouchArt a, EditScene s) => a.Layer("card", (s, _allForms, _moreForms, "form"), b =>
    {
        var t = DialTone.Current;
        var forms = s.Cells.Any(c => c.Kind == EditKind.Form);
        if (_moreForms) Tops(b, [("In this game", null, !_allForms, Seeing(() => _allForms = false)), ("Show all", null, _allForms, Seeing(() => _allForms = true))]);
        void Tags()
        {
            if (_moreForms) return;
            var x = L(14, 118);
            foreach (var type in s.Types.Where(TypeFacts.IsValid).Take(2)) x = b.A.TypeTag(type, x, 14) + 4;
        }
        if (!forms) { Tags(); return; }
        var top = C(150);
        Stands(b, s, top, (L(top) + R(top)) / 2 + 22, top - 4, 130, top - (_moreForms ? 52 : 34), tags: !_moreForms);
        string[] both = ["normal", "shiny"];
        for (var i = 0; i < 2; i++)
        {
            if (Of(s, both[i]) is not { } cell) continue;
            var shape = Col(i / 2f, (i + 1) / 2f, 158, 247);
            var lit = cell.On || Padded(cell.Key);
            b.A.Plate(shape, lit ? DialPlate.Gloss : DialPlate.Cold, shadow: lit);
            var (y0, y1) = Span(shape);
            var (l, r) = TouchArt.Across(shape, y0 + 34);
            if (cell.Look is { } look) _dial.Stand(b, look, (l + r) / 2, y1 - 24, 60, y1 - y0 - 32);
            (l, r) = TouchArt.Across(shape, y1 - 12);
            var x = (l + r) / 2 + (i == 1 ? 7 : 0);
            b.A.Text(cell.Value, x, y1 - 12, lit ? t.Ink : t.ColdInk, align: SKTextAlign.Center, shade: lit ? SaveDial.Under : t.Shade);
            if (i == 1) b.A.Glyph(DialArt.Star, x - ChipArt.Measure(cell.Value) / 2 - 13, y1 - 17, Gold);
            b.Hit(shape, Press1(cell.Key));
        }
        Hexes(b, s, 251, 303, card: true);
    }, CardArea);

    // ── Trainers ───────────────────────────────────────────────────────────

    private TrainerIds? _ids;

    private void Owner(TouchArt a, EditScene s, string key, bool handler, float from, float to, float y0, float y1, float wide, bool card)
    {
        if (Of(s, key) is not { } name) return;
        var sex = Of(s, key + "g");
        DialPoint[] At(float q0, float q1) => card ? Col(q0, q1, y0, y1) : Mid1(q0, q1, y0, y1);
        var until = sex is null ? to : to - wide * 2;
        var shape = At(from, until);
        var (top, bottom) = Span(shape);
        if (_typing == key) Typing(a, shape, "Its first Trainer", card ? 10 : 20);
        else Field(a, shape, handler ? "Traded to" : "Its first Trainer", name.Value.Length == 0 ? "No name" : name.Value, Press1(key), Look(key), size: bottom - top > 84 ? 48 : bottom - top > 70 ? 36 : 24, inset: card ? 10 : 20);
        if (sex is null) return;
        var now = sex.Icon == "art_female" ? 1 : 0;
        for (var i = 0; i < 2; i++)
        {
            var g = i;
            a.Button(At(until + wide * i, until + wide * (i + 1)), "", GenderIcons[i], g == now ? null : Doing(() =>
            {
                MonFieldService.ApplyTrainerEdit(Session, _box, _slot, handler ? new(HandlerGender: g) : new(OtGender: g));
                Edited();
            }), g == now ? TouchLook.Lit : TouchLook.Cold);
        }
    }

    /// <summary>How close it is to one Trainer: the heart, the number, how full it is.</summary>
    private void Friend(TouchArt a, EditScene s, string key, DialPoint[] shape, bool large)
    {
        if (Of(s, key) is not { } cell) return;
        var t = DialTone.Current;
        var (now, look) = (_num == key && _live is { } live ? live : cell.Numbers[0], Look(key));
        var on = look == TouchLook.Lit;
        a.A.Plate(shape, TouchArt.PlateOf(look), shadow: on);
        var (top, bottom) = Span(shape);
        var m = (top + bottom) / 2;
        var size = !large ? 12 : bottom - top > 96 ? 48 : 24;
        var pink = Pksm.Signal(new(255, 128, 150), new(0xC8, 0x30, 0x58));
        var (y, row) = (large ? MathF.Max(top + 17, m - 42) : m - 9, large ? m + (size == 48 ? 14 : 10) : m + 8);
        a.A.Text("Friendship", TouchArt.Across(shape, y).Left + (large ? 20 : 10), y, on ? t.Ink : TouchArt.Soft);
        var (l, r) = TouchArt.Across(shape, row);
        var scale = size == 48 ? 2f : 1;
        SaveDial.Icon(a.A, "art_friendship", l + (large ? 14 : 8) + 10 * scale, row, pink, scale);
        var x = l + (large ? 20 : 11) + 20 * scale;
        a.A.Text($"{now}", x, row, on ? t.Ink : t.Rim, size, shade: on ? SaveDial.Under : t.Shade);
        var from = x + ChipArt.Measure("255", size) + (large ? 12 : 5);
        if (r - from > 24) SaveDial.Meter(a.A, from, r - (large ? 18 : 8), row - 2, 5, now / 255f, pink);
        a.Hit(shape, on ? WriteNumber("Friendship") : Choose(key));
    }

    /// <summary>What it remembers with one of its Trainers.</summary>
    private void Memory(TouchArt a, EditScene s, string key, DialPoint[] shape)
    {
        if (Of(s, key) is not { } cell) return;
        var t = DialTone.Current;
        var on = Look(key) == TouchLook.Lit;
        a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        var (top, bottom) = Span(shape);
        var m = (top + bottom) / 2;
        SaveDial.Icon(a.A, "art_info", TouchArt.Across(shape, m).Left + 20, m, on ? t.Ink : t.ColdInk, 1);
        var lines = TouchArt.Words(cell.Value, TouchArt.Across(shape, m).Right - TouchArt.Across(shape, m).Left - 50, Math.Max(2, (int)((bottom - top - 8) / 15)));
        for (var i = 0; i < lines.Count; i++)
        {
            var y = m + (i - (lines.Count - 1) / 2f) * 15;
            a.A.Text(lines[i], TouchArt.Across(shape, y).Left + 36, y, on ? t.Ink : t.ColdInk, shade: on ? SaveDial.Under : t.Shade);
        }
        a.Hit(shape, Press1(key));
    }

    private void TrainersMiddle(TouchArt a, EditScene s) => a.Layer("middle", (s, _num, _writing, _num.Length > 0 ? _live : null), b =>
    {
        var ids = _ids;
        void Ids(float y0, float y1, float size)
        {
            if (ids is not { } own) return;
            var secret = Of(s, "sid") is not null;
            IdPlate(b, false, Mid1(0, secret ? 0.5f : 1, y0, y1), own, size);
            if (secret) IdPlate(b, true, Mid1(0.5f, 1, y0, y1), own, size);
        }
        if (Of(s, "otm") is null)
        {
            var friends = Of(s, "otf") is not null;
            Owner(b, s, "ot", false, 0, 1, 46, friends ? 138 : 180, 0.193f, false);
            Ids(friends ? 141 : 183, friends ? 226 : 353, 36);
            Friend(b, s, "otf", Mid1(0, 1, 229, 353), true);
            return;
        }
        Owner(b, s, "ot", false, 0, 1, 46, 126, 0.16f, false);
        Ids(129, 196, 24);
        Friend(b, s, "otf", Mid1(0, 1, 199, 268), true);
        Memory(b, s, "otm", Mid1(0, 1, 271, 353));
    }, MidArea);

    private void TrainersCard(TouchArt a, EditScene s)
    {
        if (_num == "htf" || _num == "otf" && Of(s, "htf") is not null) { NumberCard(a, s); return; }
        a.Layer("card", (s, _num, "trainers"), b =>
        {
            var t = DialTone.Current;
            var kept = Of(s, "htblock") is not null;
            var top = C(kept ? 112 : 146);
            Stands(b, s, top, (L(top) + R(top)) / 2 + (kept ? 58 : 22), top - 4, kept ? 100 : 130, top - 16, tags: !kept);
            if (_num == "otf")
            {
                b.Button(Col(0, 0.5f, 154, 226), "0", null, Go(0), size: 36);
                b.Button(Col(0.5f, 1, 154, 226), "255", null, Go(255), size: 36);
                DeedPlate(b, "Make it mine", "Make mine", Col(0, 1, 230, 302), 24, 1.6667f);
                return;
            }
            if (!kept)
            {
                if (Of(s, "ht") is not null) FieldOf(b, s, "ht", Col(0, 1, 154, 226), "Traded to");
                DeedPlate(b, "Make it mine", "Make mine", Of(s, "ht") is null ? Col(0, 1, 154, 302) : Col(0, 1, 230, 302), 24, 1.6667f);
                return;
            }
            // Whose hands it is in.
            if (Of(s, "htblock") is { On: true })
            {
                b.A.Text("It is with", L(top - 28, 14), top - 28, t.Rim, shade: t.Shade);
                b.A.Text("them now", L(top - 13, 14), top - 13, t.Rim, shade: t.Shade);
            }
            Owner(b, s, "ht", true, 0, 1, 120, 171, 0.22f, true);
            var tongue = Of(s, "htl") is not null;
            if (tongue) FieldOf(b, s, "htl", Col(0, 0.42f, 174, 221), size: 12);
            Friend(b, s, "htf", Col(tongue ? 0.42f : 0, 1, 174, 221), false);
            Memory(b, s, "htm", Col(0, 1, 224, 303));
        }, CardArea);
    }

    // ── Looks ──────────────────────────────────────────────────────────────

    private string? _mark;
    // A contest bar under a finger, and how full it is now.
    private (int Bar, int Value)? _pull;
    private CosmeticInfo? _cosmetics;

    private void ReadLooks()
    {
        _cosmetics = Ask(() => Session.GetCosmetics(_box, _slot));
        // Nothing else to show beside the bars: the first of them is there to change.
        if (_num.Length == 0 && _stops.ContainsKey("contest0") && !_cells.Any(c => c.Kind == EditKind.Fact) && !_deeds.Any(d => d.Shown.Name == "Cooking and care")) _num = "contest0";
    }

    private float BarTop => V(62) + 9;
    private float BarFoot => V(289) - TouchPage.Gap - 40;

    private void LooksMiddle(TouchArt a, EditScene s)
    {
        var bars = s.Cells.Any(c => c.Kind == EditKind.Bar);
        var marks = s.Cells.Where(c => c.Kind == EditKind.Mark).ToList();
        if (!bars && marks.Count == 0) { Facts1(a, s, card: false); return; }
        a.Layer("middle", (s, _num, _mark, _pull), b =>
        {
            var t = DialTone.Current;
            if (bars)
            {
                b.A.Text("Contest", X(_p.Left + 6, 53), 53, TouchArt.Soft);
                for (var i = 0; i < 6; i++) ContestBar(b, s, i);
            }
            if (marks.Count == 0) return;
            var (y0, y1) = bars ? (305f, 353f) : (62f, 353f);
            if (bars) b.A.Text("Marks", X(_p.Left + 6, V(296)), V(296), TouchArt.Soft);
            else b.A.Text("Marks", X(_p.Left + 6, 53), 53, TouchArt.Soft);
            var columns = bars ? marks.Count : Math.Min(3, marks.Count);
            var rows = (marks.Count + columns - 1) / columns;
            for (var i = 0; i < marks.Count; i++)
            {
                var (row, column) = (i / columns, i % columns);
                var tall = (y1 - y0 + TouchPage.Gap) / rows;
                Mark(b, marks[i], i, Mid1(column / (float)columns, (column + 1) / (float)columns, y0 + row * tall, y0 + (row + 1) * tall - TouchPage.Gap), bars ? 2 : 4);
            }
        }, MidArea);
        if (!bars) return;
        for (var i = 0; i < 6; i++)
            if (_stops.ContainsKey($"contest{i}")) a.Grip(BarShape(i), Pull(i));
    }

    private DialPoint[] BarShape(int i) => Mid1(i / 6f, (i + 1) / 6f, 62, 286);

    private void ContestBar(TouchArt a, EditScene s, int i)
    {
        if (Of(s, $"contest{i}") is not { } cell) return;
        var t = DialTone.Current;
        var shape = BarShape(i);
        var on = Look(cell.Key) == TouchLook.Lit;
        var now = _pull is { } pull && pull.Bar == i ? pull.Value : cell.Numbers[0];
        a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Rest, shadow: on);
        var bottom = Span(shape).Bottom;
        float Side(float y, bool right) { var (l, r) = TouchArt.Across(shape, y); return right ? r - 6 : l + 6; }
        a.A.Plate(TouchPage.Band(y => Side(y, false), y => Side(y, true), BarTop, BarFoot, 1), DialPlate.Flat(t.Dark));
        if (now > 0)
        {
            var c = cell.Ink ?? t.Best;
            var y0 = BarFoot - (BarFoot - BarTop) * now / 255;
            if (BarFoot - y0 > 2) a.A.Plate(TouchPage.Band(y => Side(y, false), y => Side(y, true), y0, BarFoot, 1), new(PksmPaint.Mix(c, SKColors.White, 0.15f), PksmPaint.Mix(c, t.Dark, 0.2f), null, 0));
        }
        var (l1, r1) = TouchArt.Across(shape, bottom - 27);
        a.A.Text(cell.Label, (l1 + r1) / 2, bottom - 27, on ? t.Ink : TouchArt.Soft, align: SKTextAlign.Center);
        (l1, r1) = TouchArt.Across(shape, bottom - 12);
        a.A.Text($"{now}", (l1 + r1) / 2, bottom - 12, on ? t.Ink : t.Rim, align: SKTextAlign.Center);
        var facts = s.Cells.Any(c => c.Kind == EditKind.Fact);
        a.Hit(shape, on && _num == cell.Key && facts ? Seeing(() => _num = "") : Seeing(() => { Aim(cell.Key); (_num, _mark) = (cell.Key, null); }));
    }

    /// <summary>A finger fills a bar: where it is, is how full.</summary>
    private sealed class BarGrip(DialEditor page, int bar) : ITouchGrip
    {
        private int At(float y) => (int)MathF.Round(Math.Clamp((page.BarFoot - y) / Math.Max(1, page.BarFoot - page.BarTop), 0, 1) * 255);
        public bool Down(SKPoint at) => false;
        public bool Take(SKPoint from, SKPoint to)
        {
            if (page._busy || page._closed || page._writing is not null || MathF.Abs(to.X - from.X) > MathF.Abs(to.Y - from.Y)) return false;
            (page._num, page._mark) = ($"contest{bar}", null);
            Move(to);
            return true;
        }
        public void Move(SKPoint to)
        {
            page._pull = (bar, At(to.Y));
            page.Board.Redraw();
        }
        public void Let(SKPoint at, SKPoint speed, bool cut)
        {
            var value = page._pull?.Value;
            page._pull = null;
            if (!cut && value is { } full) page.Safely(() => { if (page._num == $"contest{bar}") page.Typed(page._num, full); });
            page.Board.Redraw();
        }
    }

    private readonly BarGrip?[] _pulls = new BarGrip?[6];
    private BarGrip Pull(int bar) => _pulls[bar] ??= new(this, bar);

    private static SKColor MarkInk(int value) => value switch
    {
        1 => Pksm.Signal(new(110, 176, 255), new(0x1E, 0x5A, 0xAA)),
        2 => Pksm.Signal(new(255, 128, 124), new(0xB0, 0x2E, 0x3C)),
        _ => PksmPaint.Mix(DialTone.Current.ColdInk, DialTone.Current.ColdBottom, 0.55f),
    };

    private void Mark(TouchArt a, EditCell cell, int i, DialPoint[] shape, float size)
    {
        var on = _mark == cell.Key || Padded(cell.Key);
        a.A.Plate(shape, on ? DialPlate.Gloss : cell.Mood > 0 ? DialPlate.Cold : DialPlate.Rest, shadow: on);
        var (top, bottom) = Span(shape);
        var m = (top + bottom) / 2;
        var (l, r) = TouchArt.Across(shape, m);
        MarkGlyph(a, cell.Label, (l + r) / 2, m, size, MarkInk(cell.Mood));
        // Two colours are chosen by name over the card; one is only there or not.
        var colours = _cosmetics is { } c && i < c.Markings.Count && c.Markings[i].MaxValue > 1;
        a.Hit(shape, !colours ? Press1(cell.Key) : Seeing(() => { Aim(cell.Key); _mark = on && _mark is not null ? null : cell.Key; if (_num.StartsWith("contest", StringComparison.Ordinal)) _num = ""; }));
    }

    private static void MarkGlyph(TouchArt a, string name, float x, float y, float size, SKColor ink)
    {
        Big(a, SaveDial.MarkOf(name), x, y, size, ink);
    }

    private static void Big(TouchArt a, string[] rows, float x, float y, float size, SKColor ink)
    {
        using var paint = new SKPaint { Color = ink };
        var (x0, y0) = (ChipArt.Round(x - rows[0].Length * size / 2), ChipArt.Round(y - rows.Length * size / 2));
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (rows[r][c] == '#') a.A.Canvas.DrawRect(x0 + c * size, y0 + r * size, size, size, paint);
    }

    /// <summary>The rest of how it looks: its size, its mint, what is on or off.</summary>
    private void Facts1(TouchArt a, EditScene s, bool card)
    {
        a.Layer(card ? "facts" : "middle", (s, _num, _writing, "facts"), b =>
        {
            // What has a value stands at the left, where a plate is wider; what is on or off at the right.
            bool Narrow(EditCell c) => c.Mood == 1 || c.Key == "mint";
            var (values, chips) = (s.Cells.Where(c => c.Kind == EditKind.Fact && !Narrow(c)).ToList(), s.Cells.Where(c => c.Kind == EditKind.Fact && Narrow(c)).ToList());
            var facts = new List<EditCell>();
            while (values.Count + chips.Count > 0)
                foreach (var (side, other) in new[] { (values, chips), (chips, values) })
                    if ((side.Count > 0 ? side : other) is [var next, ..] taken) { facts.Add(next); taken.RemoveAt(0); }
            var care = _deeds.Any(d => d.Shown.Name == "Cooking and care");
            var rows = (facts.Count + 1) / 2;
            var (y0, y1) = card ? (126f, care ? 258f : 303f) : (46f, care ? 298f : 353f);
            var pitch = rows == 0 ? 0 : MathF.Min(card ? 62 : 80, (y1 - y0 + TouchPage.Gap) / rows);
            for (var i = 0; i < facts.Count; i++)
            {
                var (row, right) = (i / 2, i % 2 == 1);
                var (from, to) = (right ? 0.56f : 0, right || i == facts.Count - 1 ? 1 : 0.56f);
                var shape = card ? Col(from, to, y0 + row * pitch, y0 + (row + 1) * pitch - TouchPage.Gap) : Mid1(from, to, y0 + row * pitch, y0 + (row + 1) * pitch - TouchPage.Gap);
                var cell = facts[i];
                if (cell.Mood == 1)
                {
                    OnOff(b, cell, shape);
                    continue;
                }
                var act = cell.Key == "social" ? Write("Sociability", (int)Math.Min(_cosmetics?.Sociability ?? 0, int.MaxValue), 0, int.MaxValue, v => Run(() =>
                {
                    if (Session.GetCosmetics(_box, _slot).Sociability != (uint)v) ApplyLooks(new CosmeticEdit(Sociability: (uint)v));
                    return Task.CompletedTask;
                })) : null;
                FieldOf(b, s, cell.Key, shape, cell.Key == "dynamax" && card ? "Dynamax" : null, 12, act: act, bare: true, inset: card ? 8 : 12);
            }
            var at = y0 + rows * pitch;
            if (care) DeedPlate(b, "Cooking and care", "Cooking and care", card ? Col(0, 1, MathF.Max(at, 226), 303) : Mid1(0, 1, facts.Count == 0 ? 160 : at, facts.Count == 0 ? 240 : 353), 12);
        }, card ? CardArea : MidArea);
    }

    /// <summary>A narrow switch: its name over its chip.</summary>
    private void OnOff(TouchArt a, EditCell cell, DialPoint[] shape)
    {
        var (top, bottom) = Span(shape);
        var m = (top + bottom) / 2;
        var on = Padded(cell.Key);
        a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        var (l, r) = TouchArt.Across(shape, m - 9);
        a.A.Text(ChipArt.Fit(cell.Label, r - l - 10), l + 7, m - 9, on ? DialTone.Current.Ink : TouchArt.Soft);
        a.Chip(TouchArt.Across(shape, m + 9).Left + 52, m + 9, cell.On);
        a.Hit(shape, Press1(cell.Key));
    }

    private void LooksCard(TouchArt a, EditScene s)
    {
        var t = DialTone.Current;
        if (_num.StartsWith("contest", StringComparison.Ordinal) && Of(s, _num) is { } bar)
        {
            var name = NumberName(s);
            var top = C(210);
            a.Layer("card", (s, _num, "contest"), b =>
            {
                Stands(b, s, top, (L(top) + R(top)) / 2 + 40, top - 5, 130, top - 52);
                b.A.Text(name, L(22, 22), 22, TouchArt.Soft, 24, shade: t.Shade);
                b.A.Text("of 255", L(112, 24), 112, TouchArt.Soft, shade: t.Shade);
                b.Button(Col(0, 0.5f, 220, 303), "0", null, Go(0), size: 36);
                b.Button(Col(0.5f, 1, 220, 303), "255", null, Go(255), size: 36);
            }, CardArea);
            Big(a, $"{(_pull is { } pull ? pull.Value : bar.Numbers[0])}", 74, name);
            return;
        }
        var mark = _mark is { } key ? Of(s, key) : null;
        var facts = s.Cells.Any(c => c.Kind is EditKind.Fact) || _deeds.Any(d => d.Shown.Name == "Cooking and care");
        var spread = s.Cells.Any(c => c.Kind is EditKind.Bar or EditKind.Mark);
        if (!facts || !spread) { InfoCard(a, s); if (mark is null) return; }
        a.Layer("card", (s, _mark, "looks"), b =>
        {
            var top = C(118);
            if (facts && spread) Stands(b, s, top, (L(top) + R(top)) / 2 + 22, top - 4, 130, top - (mark is null ? 16 : 50));
            if (mark is null) return;
            var i = int.Parse(mark.Key.AsSpan(4), CultureInfo.InvariantCulture);
            var (from, wide) = (_p.Card - 34, (_p.Width - 104 - (_p.Card - 34) + TouchPage.Gap) / 3);
            for (var v = 0; v < 3; v++)
            {
                var value = v;
                var x = from + v * wide;
                var lit = mark.Mood == v;
                DialPoint[] shape = [new(x, 2, 2), new(x + wide - TouchPage.Gap, 2, 2), new(x + wide - TouchPage.Gap, 44, 2), new(x, 44, 2)];
                b.Button(shape, v switch { 0 => "Off", 1 => "Blue", _ => "Red" }, null, lit ? null : Doing(() =>
                {
                    var next = Session.GetCosmetics(_box, _slot).Markings.Select(m => m.Value).ToArray();
                    if (i >= next.Length) return;
                    next[i] = value;
                    ApplyLooks(new CosmeticEdit(Markings: next));
                }), lit ? TouchLook.Lit : TouchLook.Cold);
                if (v > 0) MarkGlyph(b, mark.Label, x + 15, 23, 1.6667f, MarkInk(v));
            }
        }, CardArea);
        if (facts && spread) Facts1(a, s, card: true);
    }

    // ── Egg ────────────────────────────────────────────────────────────────

    private EggStatus? _eggs;
    private int _worn;

    private void ReadEgg()
    {
        _eggs = EggService.IsSupported(Session) ? Ask(() => EggService.Get(Session, _box, _slot)) : null;
        _worn = Ask(() => Session.GetRibbons(_box, _slot))?.Count(r => r.Value != 0) ?? 0;
    }

    private void Hatches(GenerationOutcome outcome)
    {
        if (!outcome.Success) throw new InvalidOperationException(outcome.Message);
        Edited();
        _wide = true;
    }

    private void EggMiddle(TouchArt a, EditScene s) => a.Layer("middle", (s, _num, _num.Length > 0 ? _live : null, "egg"), b =>
    {
        var t = DialTone.Current;
        var egg = _eggs;
        var could = egg is { IsEgg: true } or { MakeEggRefusal: null };
        if (could) MonCard.Bands(b, [.. s.Types.Where(TypeFacts.IsValid)], TouchPage.Band(y => X(_p.Left, y), y => X(_p.Card - 2, y), 0, _p.Height + 1, 0), 146, 0, MonCard.Around, 0.5f, 0.9f);
        var inside = egg is { IsEgg: true };
        var u = b.P.Unit;
        var foot = V(inside ? 245 : 268);
        // Whole pixels: as many of the screen's as there is room for.
        var step = MathF.Max(1, MathF.Floor(MathF.Min(foot - 62, 126 * _p.Height / 360) * u / EggSprite.Height)) / u;
        var (wide, tall) = (EggSprite.Width * step, EggSprite.Height * step);
        var middle = (_p.Left + _p.Right) / 2 + 4;
        if (!could) b.A.Canvas.SaveLayer(new SKPaint { Color = SKColors.White.WithAlpha(90) });
        EggSprite.Draw(b.A.Canvas, SKRect.Create(ChipArt.Round(middle - wide / 2), ChipArt.Round(foot - tall), wide, tall));
        if (!could) b.A.Canvas.Restore();
        if (!inside)
        {
            var words = egg is null ? s.Empty ?? "" : egg.MakeEggRefusal ?? $"{egg.Species} could be in there";
            // Two lines of about the same length.
            var lines = TouchArt.Words(words, could ? ChipArt.Measure(words) / 2 + 12 : 250, 4);
            var size = could && lines.All(l => ChipArt.Measure(l, 24) < 260) ? 24f : 12;
            for (var i = 0; i < lines.Count; i++) b.A.Text(lines[i], middle, V(291) + i * (size > 12 ? 27 : 16), could ? t.Rim : TouchArt.Soft, size, SKTextAlign.Center, t.Shade);
            return;
        }
        var shape = Mid1(0, 1, 253, 353);
        var on = Look("cycles") == TouchLook.Lit;
        b.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        var (y0, y1) = Span(shape);
        var left = _live is { } live && _num == "cycles" ? live : egg!.HatchCounter;
        var m = y0 + (y1 - y0) * 0.45f;
        var x = TouchArt.Across(shape, m).Left + 18;
        b.A.Text($"{left}", x, m, on ? t.Ink : t.Rim, 48, shade: on ? SaveDial.Under : t.Shade);
        x += ChipArt.Measure($"{left}", 48) + 14;
        b.A.Text(left == 1 ? "cycle left" : "cycles left", x, m - 9, on ? t.Ink : t.Rim, 24, shade: on ? SaveDial.Under : t.Shade);
        if (left == egg!.HatchCounter) b.A.Text(string.Create(CultureInfo.InvariantCulture, $"about {egg.StepsLeft:N0} steps"), x, m + 12, on ? t.Ink : TouchArt.Soft);
        var y = y1 - 20;
        var (l, r) = TouchArt.Across(shape, y);
        var most = Math.Max(1, Math.Max(egg.MaxHatchCounter, left));
        SaveDial.Meter(b.A, l + 16, r - 16, y, 6, Math.Clamp((most - left) / (float)most, 0, 1), Pksm.Legal);
        b.Hit(shape, Choose("cycles"));
    }, MidArea);

    private void EggCard(TouchArt a, EditScene s) => a.Layer("card", (s, "egg"), b =>
    {
        var t = DialTone.Current;
        if (_eggs is not { } egg || egg is { IsEgg: false, MakeEggRefusal: not null })
        {
            var at = C(146);
            Stands(b, s, at, (L(at) + R(at)) / 2 + 22, at - 4, 130, at - 16, tags: true);
            return;
        }
        if (egg.IsEgg) { InsideCard(b, s, egg); return; }
        var top = C(146);
        Stands(b, s, top, (L(top) + R(top)) / 2 + 22, top - 4, 130, top - 16, tags: true);
        void Line(float y, string name, string value, bool dark)
        {
            y = C(y);
            if (dark) b.A.Plate(TouchPage.Band(v => L(v, 2), v => R(v, 8), y - 9.5f, y + 9.5f, 0), DialPlate.Flat(t.Dark));
            b.A.Text(name, L(y, 14), y, t.Label);
            b.A.Text(value, R(y), y, t.Rim, align: SKTextAlign.Right);
        }
        b.A.Text("It loses", L(C(158), 14), C(158), TouchArt.Soft);
        var moves = new[] { _detail.Move1, _detail.Move2, _detail.Move3, _detail.Move4 }.Count(m => m != 0);
        Line(177.5f, "Level", $"{_detail.Level}", true);
        Line(196.5f, "Moves", $"{moves}", false);
        Line(215.5f, "Ribbons", _worn == 0 ? "None" : $"{_worn}", true);
        b.A.Text(egg.Judged ? "It keeps, where that is legal" : "It keeps", L(C(238), 14), C(238), TouchArt.Soft);
        Line(257.5f, "Nature", Named(_data.NatureNames, _detail.Nature), true);
        Line(276.5f, "IVs", "", false);
        b.A.Stars(R(C(276.5f)) - 42, C(276.5f) - 5, IvRank.Stars(_detail.IVs));
        if (!egg.Judged) Line(295.5f, "Colors", _detail.IsShiny ? "Shiny" : "Normal", true);
    }, CardArea);

    /// <summary>What an egg holds: where it is from, who will hatch, what it will know.</summary>
    private void InsideCard(TouchArt a, EditScene s, EggStatus egg)
    {
        var t = DialTone.Current;
        a.Panel(0);
        if (Of(s, "from") is { } from)
        {
            var shape = Col(0, 1, 10, 63);
            Field(a, shape, from.Label, from.Value, Press1("from"), Look("from"), size: 12);
            var (y0, y1) = Span(shape);
            var y = (y0 + y1) / 2 + 9;
            a.A.Text(from.Note, TouchArt.Across(shape, y).Right - 10, y, TouchArt.Soft, align: SKTextAlign.Right);
        }
        if (Of(s, "inside") is { } inside)
        {
            var end = R(C(97));
            _dial.Stand(a, _detail.Look, end - 28, C(128), 56, C(128) - C(66));
            a.A.Text(inside.Label, L(C(73), 16), C(73), TouchArt.Soft);
            var (name, size) = TouchArt.Sized(inside.Value, end - 60 - L(C(92), 16));
            a.A.Text(name, L(C(92), 16), C(92), t.Rim, size, shade: t.Shade);
            a.A.Text(ChipArt.Fit(inside.Note, end - 58 - L(C(112), 16)), L(C(112), 16), C(112), t.ColdInk);
        }
        a.A.Text("Starting moves", L(C(140), 14), C(140), TouchArt.Soft);
        for (var i = 0; i < 4; i++)
            if (Of(s, $"start{i}") is { } cell)
                SmallMove(a, cell, Col(i % 2 / 2f, (i % 2 + 1) / 2f, 151 + i / 2 * 77, 225 + i / 2 * 77), Press1($"start{i}"), Padded($"start{i}"), tagged: true);
    }
}
