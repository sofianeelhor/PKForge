using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// The fan for two thumbs: the cards open between the wheels, the best one first and each as tall as its value.
// What they are ranked on is chosen beside the left wheel, and the right one acts on the chosen card.
internal sealed partial class CompareFan
{
    private const float RowsTop = 61;

    private readonly TouchWheel _where = new("where", false);
    private DeedWheel? _deeds;
    private DeedWheel DeedsWheel => _deeds ??= new(Redraw);
    // The buttons are in use where the others are asked about.
    private bool _byButton;
    // Which place each card came from, and the order they stand in.
    private float[] _from = [];
    private int[] _stood = [];

    private IReadOnlyList<Deed> Deeds()
    {
        var can = Actions();
        Deed Of(CompareWish wish, string name, string icon) => can.Find(c => c.Wish == wish) is { } row
            ? new(row.Name, row.Icon, () => Grant(wish), wish == CompareWish.Release) : new(name, icon, null);
        if (DeedsWheel.More) return [Of(CompareWish.Release, "Release", "art_release"), Of(CompareWish.Another, "Another one", "px_range"), Of(CompareWish.Lock, "Lock", "art_lock"), DeedsWheel.Rest(true)];
        var rest = can.Exists(c => c.Wish is CompareWish.Another or CompareWish.Lock or CompareWish.Release);
        var kept = _kept.Contains(_chosen);
        return [Of(CompareWish.Edit, "Edit", "art_edit"), new("Summary", "art_info", Summary), Of(CompareWish.Move, "Move", "px_move"), Of(CompareWish.Send, "Send", "px_send"),
            new(kept ? "Don't keep" : "Keep", kept ? "art_selected" : "art_select", () => Keep(_chosen)), DeedsWheel.Rest(rest)];
    }

    private void Grant(CompareWish wish)
    {
        // Its list is read again: what could be done may have changed since it was painted.
        if (!Actions().Exists(c => c.Wish == wish)) return;
        if (_table.DoHere(_chosen, wish) is not { } said) { Leave(new(wish, _chosen, _page, [.. _kept.Order()])); return; }
        Tell(said);
        Redraw();
    }

    /// <summary>The buttons where the page for the fingers has its own places; false: they do what they always do.</summary>
    private bool PressTouch(PadButton button)
    {
        if (_asking is { Done: false }) _asking = null;
        if (_asking is null) return DeedsWheel.Press(button, Deeds());
        _byButton = true;
        return false;
    }

    protected override void Swiped(int way)
    {
        if (_asking is null && !DeedsWheel.More) Step(way);
    }

    // ── The page ───────────────────────────────────────────────────────────

    private static string IconOf(ComparePage page) => page switch
    {
        ComparePage.Profile => "art_info", ComparePage.IVs => "ivs", ComparePage.EVs => "px_train", ComparePage.Stats => "art_stats",
        ComparePage.Base => "px_level", ComparePage.Moves => "art_moves", _ => "art_origin",
    };

    private float RowsEnd => OnNumbers ? 256 : 292;

    /// <summary>The edge between two places of the fan at a height: bent like the wheel that is nearer.</summary>
    private float EdgeAt(TouchPage p, float place, float y) => DialShapes.Between(RowsEnd + 6 + p.E(y), p.Before(y, 7), place / Count);

    protected override bool PaintTouch(TouchArt a)
    {
        a.Ground();
        if (_asking is { Done: true } asking) { TouchDone(a, asking); return true; }
        var p = a.P;
        var pose = Now();
        if (!_order.SequenceEqual(_stood))
        {
            _from = _stood.Length != Count ? [] : [.. Enumerable.Range(0, Count).Select(i => (float)Array.IndexOf(_stood, i))];
            _stood = [.. _order];
        }
        var moves = At("move") < 1;
        var middle = new SKRect(70, 0, p.Width - 70, p.Height + 1);
        if (moves) Cards(a, pose);
        else a.Layer("cards", (_page, _chosen, Row, string.Join(',', _order), string.Join(',', _kept.Order()), _model), b => Cards(b, pose), middle);
        for (var place = 0; place < Count; place++)
        {
            var (mon, at) = (_order[place], place);
            a.Hit(TouchPage.Band(y => EdgeAt(p, at, y), y => EdgeAt(p, at + 1, y), RowsTop, p.Height, 0), () => { if (mon == _chosen) Summary(); else Choose(mon); });
        }

        a.Layer("rows", (_page, _chosen, Row, _model), TouchRows, middle);
        for (var i = 0; i < Rows; i++)
        {
            var row = i;
            if (_page != ComparePage.Moves || MoveAt(i) is not null) a.Hit(RowAt(p, i), () => Rank(row));
        }

        var pages = _model.Pages;
        _where.Paint(a, [.. pages.Select(x => new TouchSlice(_model[x].Title, IconOf(x), () => { DeedsWheel.Reset(); Turn(x); Redraw(); }, x == _page ? TouchLook.Lit : TouchLook.Cold))], "pages");
        DeedsWheel.Paint(a, Deeds());
        var one = Mon;
        Trips.Crown(a, MonComparison.NameOf(one), (one.Look, one.IsEgg), () => one.IsEgg ? BodyOf(_chosen) : Small(one.Look), () => Choose(_order[(Array.IndexOf(_order, _chosen) + 1) % Count]));
        Trips.Named(a, true, true, new(MonComparison.NameOf(one), one.IsEgg ? 2 : one.Gender, one.IsShiny, one.IsEgg ? null : one.Level, _table.Entries[_chosen].Where, one.Legal == false), Summary,
            CryButton.Shows(one.Species, one.Form, one.Generation, one.Traits.Gigantamax, one.IsEgg) ? () => Run(() => CryButton.PlayAsync(one.Species, one.Form, one.Generation, one.Traits.Gigantamax, one.IsEgg, Tell)) : null);
        if (_kept.Count > 0) a.Button(DialArt.Lean(p.Width - 250, p.Width - 113, 4, 46, -12, 2), $"{_kept.Count} to keep", "art_selected", () => { _byButton = false; AskDone(); }, TouchLook.Lit, size: 16);
        if (More() is { Length: > 0 } said) Trips.Said(a, char.ToUpperInvariant(said[0]) + said[1..], (300 + p.Width - (_kept.Count > 0 ? 250 : 130)) / 2, 25);
        a.Back(() => { if (DeedsWheel.More) DeedsWheel.Show(false); else Leave(); });
        return true;
    }

    // ── What they are ranked on ────────────────────────────────────────────

    private float Pitch(TouchPage p) => MathF.Min(72, (p.Height - RowsTop - 3) / Math.Max(1, Rows));

    private DialPoint[] RowAt(TouchPage p, int i)
    {
        var pitch = Pitch(p);
        var top = RowsTop + (p.Height - RowsTop - 3 - pitch * Rows) / 2 + i * pitch;
        return p.Bent(143, RowsEnd, MathF.Round(top), MathF.Round(top + pitch) - 3);
    }

    /// <summary>The chosen one's own values: each is a row the cards can be ranked on.</summary>
    private void TouchRows(TouchArt a)
    {
        var (t, d, p) = (DialTone.Current, a.A, a.P);
        var brief = OnNumbers && _model[_page].Numbers.Any(r => !r.IsTotal && r.Values[_chosen] > 99);
        for (var i = 0; i < Rows; i++)
        {
            var shape = RowAt(p, i);
            var (y0, y1) = (shape.Min(s => s.Y), shape.Max(s => s.Y));
            var (mid, on) = ((y0 + y1) / 2, i == Row);
            var move = _page == ComparePage.Moves ? MoveAt(i) : null;
            var off = _page == ComparePage.Moves && move is null;
            d.Plate(shape, off ? DialPlate.Rest : on ? DialPlate.Gloss : DialPlate.Cold, shadow: on && !off);
            var (ink, soft, shade) = (off ? t.Faint : on ? t.Ink : t.ColdInk, on ? t.Ink : TouchArt.Soft, on ? SaveDial.Under : t.Shade);
            var (left, right) = (143 + p.E(mid), RowsEnd + p.E(mid));
            var color = OnNumbers ? _model[_page].Numbers[i].IsTotal ? (SKColor?)null : DialShapes.StatInks[i]
                : move is not null && TypeFacts.IsValid(move.Type) ? InfoKit.TypeColor(move.Type).ToSKColor() : null;
            if (color is { } own) d.Rect(left + 7, y0 + 8, left + 11, y1 - 8, own);
            var x = left + (color is null ? 9 : 17);
            var room = right - x - 9;
            if (OnNumbers)
            {
                var row = _model[_page].Numbers[i];
                var label = row.IsTotal || !brief ? LongStats[i] : MonComparison.StatLabels[i];
                d.Text(label, x, mid + 1, on ? t.Ink : t.ColdInk, shade: shade);
                var (value, size) = TouchArt.Sized(MonComparison.Said(row.Values[_chosen]), room - ChipArt.Measure(label) - 4);
                d.Text(value, right - 10, mid + 1, on || row.Best(_chosen) ? t.Ink : t.Value, size, SKTextAlign.Right, shade);
                continue;
            }
            var (top, under) = move is not null ? (move.Name, move.Power > 0 ? $"Power {move.Power}, {move.MaxPP} PP" : $"{move.MaxPP} PP")
                : off ? (MonComparison.Missing, "") : (_model[_page].Words[i].Label, _model[_page].Words[i].Values[_chosen]);
            var (first, tall) = move is null ? (ChipArt.Fit(top, room), 12f) : TouchArt.Sized(top, room, 16);
            d.Text(first, x, mid - (under.Length > 0 ? 7 : -1), move is null ? soft : ink, tall, shade: shade);
            if (under.Length > 0) d.Text(ChipArt.Fit(under, room), x, mid + 9, move is null ? ink : soft, shade: shade);
        }
    }

    // ── The cards ──────────────────────────────────────────────────────────

    private void Cards(TouchArt a, Pose pose)
    {
        var p = a.P;
        var q = DialShapes.Settle(At("move"));
        // Those on their way pass behind the one that is chosen.
        foreach (var mon in _order.OrderBy(m => m == _chosen))
        {
            var place = (float)Array.IndexOf(_order, mon);
            if (_from.Length == Count) place = DialShapes.Between(_from[mon], place, q);
            var longest = p.Height - RowsTop - 2;
            var top = p.Height - longest * DialShapes.Between(0.56f, 1, pose.Length[mon]) * (1 - pose.Sunk);
            TouchCard(a, mon, y => EdgeAt(p, place, y) + (place > 0 ? 1.5f : 0), y => EdgeAt(p, place + 1, y) - 1.5f, top, _kept.Contains(mon), mon == _chosen, true);
        }
    }

    /// <summary>One Pokémon between two edges, standing at the page's foot in its types' colours.</summary>
    private void TouchCard(TouchArt a, int mon, Func<float, float> left, Func<float, float> right, float top, bool kept, bool on, bool valued)
    {
        var (t, d, p, who) = (DialTone.Current, a.A, a.P, _model.Mons[mon]);
        var foot = p.Height + 1;
        var shape = TouchPage.Band(left, right, top, foot + 3);
        d.Plate(shape, DialPlate.Flat(t.Panel), shadow: true);
        d.Inside(shape, () =>
        {
            var types = TypesOf(who);
            for (var i = 0; i < Rays.Length; i++)
            {
                var (from, width, type) = Rays[i];
                var color = PksmPaint.Mix(types[type % types.Length], t.Panel, on ? 0.35f : 0.55f);
                d.Plate(TouchPage.Band(y => DialShapes.Between(left(y), right(y), from), y => DialShapes.Between(left(y), right(y), from + width), top - 2, foot + 3, 0), DialPlate.Flat(color));
            }
            if (BodyOf(mon) is not { } body) return;
            var face = FaceOf(mon, body);
            var wide = right(foot - 80) - left(foot - 80);
            // Its face in the middle of the card; what doesn't fit goes under the edges.
            var step = Trips.Fit(a, body, MathF.Max(wide * 2.2f, 150), foot - top - (valued ? 52 : 26), (who.IsEgg ? 5 : wide > 170 ? 12 : wide > 110 ? 9 : wide > 75 ? 8 : 7) * MathF.Min(1.5f, p.Height / TouchPage.Tall));
            var (bw, bh) = (body.Drawn.Width * step / 3, body.Drawn.Height * step / 3);
            var y = foot - 22;
            var eyes = y - bh * (1 - face.Y);
            d.Body(body, new((left(eyes) + right(eyes)) / 2 + bw * (0.5f - face.X), y), step);
        });
        // Its name at the foot, green when it is kept.
        var name = MonComparison.NameOf(who);
        d.Plate(TouchPage.Band(left, right, foot - 21, foot + 3, 0), kept ? DialShapes.Good : DialPlate.Flat(t.Dark));
        var (x, room) = ((left(foot - 10) + right(foot - 10)) / 2, right(foot - 10) - left(foot - 10) - 8);
        var star = who.IsShiny && ChipArt.Measure(name) + 13 <= room ? 13 : 0;
        d.Text(ChipArt.Fit(name, room), x - star / 2f, foot - 10, kept ? t.Rim : on ? t.Ink : t.Value, align: SKTextAlign.Center, shade: t.Shade);
        if (star > 0) d.Glyph(DialArt.Star, x + ChipArt.Measure(name) / 2 - 3, foot - 15, Pksm.ShinyGold);
        if (valued)
        {
            // What they are ranked on: the best one's stands out, and what is shared with the chosen one.
            var (text, best) = (Value(mon), OnNumbers ? Numbers.Best(mon) : Alike(mon));
            var lines = OnNumbers ? [text] : TouchArt.Words(text, right(top + 14) - left(top + 14) - 8, 2);
            var tall = lines.Count > 1 ? 34 : 29;
            d.Plate(TouchPage.Band(left, right, top, top + tall), best ? new DialPlate(t.ColdTop, t.ColdBottom, null, 0) : DialPlate.Flat(t.Dark));
            var size = OnNumbers ? TouchArt.Sized(text, right(top + 14) - left(top + 14) - 8).Size : 12;
            for (var i = 0; i < lines.Count; i++)
            {
                var y = top + tall / 2f + 1 + (i - (lines.Count - 1) / 2f) * 14;
                d.Text(lines[i], (left(y) + right(y)) / 2, y, best ? t.Ink : t.Value, size, SKTextAlign.Center, t.Shade);
            }
        }
        using var around = DialArt.Path(shape);
        d.Outline(around, on ? t.Rim : t.Edge, on ? 2 : 1);
    }

    // ── The others ─────────────────────────────────────────────────────────

    /// <summary>Those to keep, and what becomes of the others.</summary>
    private void TouchDone(TouchArt a, Asking asking)
    {
        var (t, p) = (DialTone.Current, a.P);
        int[] stars = [.. _order.Where(_kept.Contains)];
        var edge = p.Width - 336;
        a.Layer("kept", (string.Join(',', stars), _model), b =>
        {
            float Edge(int i, float y) => i == 0 ? -4 : 12 + (edge - 12) * i / stars.Length + p.E(y) * i / stars.Length;
            for (var i = 0; i < stars.Length; i++)
            {
                var at = i;
                TouchCard(b, stars[i], y => Edge(at, y) + (at > 0 ? 1.5f : 0), y => Edge(at + 1, y) - 1.5f, 52, true, false, false);
            }
        }, new(0, 48, edge + 2, p.Height + 1));
        a.Back(CloseAsk);
        a.Title($"{_kept.Count} to keep", 62, 260);
        var top = MathF.Max(70, p.Height / 2 - 40 * asking.Rows.Count);
        for (var i = 0; i < asking.Rows.Count; i++)
        {
            var (row, which, y0) = (asking.Rows[i], i, top + i * 80);
            var shape = TouchPage.Band(y => edge + 12 + p.E(y), _ => p.Width + 1, y0, y0 + 74);
            a.Button(shape, row.Name, row.Icon, () => Do(which), row.Wish == CompareWish.ReleaseOthers ? TouchLook.Red : TouchLook.Cold, 16, small: row.Why);
            if (!_byButton || asking.Row != i) continue;
            using var around = DialArt.Path(shape);
            a.A.Outline(around, t.Rim, 2.5f);
        }
        var y = top + asking.Rows.Count * 80 + 14;
        if (asking.Stays.Length == 0) return;
        foreach (var line in TouchArt.Words(asking.Stays, 280, 3))
        {
            a.A.Text(line, edge + 30 + p.E(y), y, t.Value, shade: t.Shade);
            y += 16;
        }
    }
}
