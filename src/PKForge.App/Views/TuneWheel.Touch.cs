using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// For the fingers: a row for each stat with both of its numbers, the one touched on the drum under the right thumb.
// All of it stays in the wheel's own numbers until Done.
internal sealed partial class TuneWheel
{
    private readonly TouchWheel _parts = new("left", false);
    private TouchDrum? _drum;
    private TouchDigits? _typed;
    private TouchList? _ready;
    private SaveDial? _card;
    private (TunePage Page, int Stat) _reelOf;

    /// <summary>What the drum turns through on the open page.</summary>
    private int[] Rungs => _page == TunePage.Level ? [.. Enumerable.Range(1, 100)] : DialEditor.Ladder(_limits, _now, Part, _stat);

    private bool Reels => _sets is null && Why is null && (_page == TunePage.Level || Turns(_stat));

    /// <summary>A number still turning is kept before anything else is done.</summary>
    private void Settle()
    {
        if (_drum?.Owed() is { } at) Landed(at);
    }

    private void Landed(int rung)
    {
        if (_reelOf != (_page, _stat) || !Reels) return;
        var rungs = Rungs;
        Give(rungs[Math.Clamp(rung, 0, rungs.Length - 1)]);
    }

    private void Give(int value)
    {
        if (_page == TunePage.Level) SetLevel(value); else Set(_stat, value);
        Redraw();
    }

    private Action Then(Action act) => () =>
    {
        if (Busy || Closed) return;
        Settle();
        act();
        Redraw();
    };

    private void ToPart(TunePage page, int? stat = null) => Then(() =>
    {
        _typed = null;
        if (_sets is not null) CloseSets(0);
        GoTo(page);
        if (stat is { } to) Pick(to);
    })();

    protected override bool PaintTouch(TouchArt a)
    {
        var p = a.P;
        _card ??= new(Sprites, Redraw);
        a.Ground();
        var live = _now;
        if (Reels && _typed is null)
        {
            var rungs = Rungs;
            if (_reelOf != (_page, _stat)) (_, _reelOf) = (_drum?.Owed(), (_page, _stat));
            _drum ??= new() { Kept = Landed };
            var value = _page == TunePage.Level ? _now.Level : _now.Of(Part)[_stat];
            _drum.Paint(a, Array.IndexOf(rungs, value), 0, rungs.Length - 1, i => $"{rungs[Math.Clamp(i, 0, rungs.Length - 1)]}", Type);
            var now = rungs[Math.Clamp(_drum.Now, 0, rungs.Length - 1)];
            live = _page == TunePage.Level ? _now with { Level = now } : TuneMath.Set(_limits, _now, Part, _stat, now);
        }
        else if (_typed is null) a.A.Plate(p.Slice(true, 1, p.Radius + 3, -90, 90, 0, 0), DialPlate.Flat(DialTone.Current.Shade));
        Card(a, live);
        if (_sets is { } sets) Ready(a, sets);
        else if (_page == TunePage.Nature) Natures(a);
        else Rows(a, live);
        a.NamePlate(Name, p.Left, p.Card - p.Left - 40);
        _parts.Paint(a, [.. _pages.Select(page => new TouchSlice(NameOf(page), page switch { TunePage.Training => "art_stats", TunePage.IVs => "ivs", TunePage.Nature => "px_nature", _ => "px_level" },
            () => ToPart(page), page == _page ? TouchLook.Lit : TouchLook.Cold))], "parts");
        a.Back(Then(() => { if (_typed is not null) _typed = null; else if (_sets is not null) CloseSets(0); else Run(BackAsync); }));
        return true;
    }

    private void Type()
    {
        if (!Reels) return;
        Settle();
        _typed = new();
        _typed.Start(_page == TunePage.Level ? _now.Level : _now.Of(Part)[_stat], _page == TunePage.Level ? 100 : _limits.Most(Part, _stat, _now));
        Redraw();
    }

    // ── The middle ─────────────────────────────────────────────────────────

    private void Rows(TouchArt a, TuneValues live)
    {
        var (p, t) = (a.P, DialTone.Current);
        var pitch = (p.Height - 60 - 3) / 6;
        a.Layer("rows", (live, _page, _stat), b =>
        {
            float X(float k, float y) => k + p.E(y);
            b.A.Text(GameBoy ? "DV" : "IV", X(p.Left + 146, 52), 52, TouchArt.Soft, align: SKTextAlign.Center);
            b.A.Text(TrainingName.TrimEnd('s'), X(p.Left + 207, 52), 52, TouchArt.Soft, align: SKTextAlign.Center);
            b.A.Text($"Lv. {live.Level}", X(p.Right - 12, 52), 52, TouchArt.Soft, align: SKTextAlign.Right);
            var stats = _bench?.Stats(live);
            for (var i = 0; i < 6; i++)
            {
                var stat = i;
                var (y0, y1) = (60 + i * pitch, 60 + (i + 1) * pitch - 3);
                var m = (y0 + y1) / 2;
                var on = Filling && i == _stat;
                b.A.Plate(p.Bent(p.Left, p.Right, y0, y1), on ? DialPlate.Gloss : DialPlate.Rest, shadow: on);
                b.A.Plate(p.Bent(p.Left + 8, p.Left + 13, y0 + 7, y1 - 7, 0), DialPlate.Flat(SaveDial.StatInks[i]));
                var mood = _limits.HasNature ? NatureFacts.Raised(live.Nature) == i ? 1 : NatureFacts.Lowered(live.Nature) == i ? -1 : 0 : 0;
                var (name, size) = TouchArt.Sized(StatName(i), mood != 0 ? 88 : 98);
                b.A.Text(name, X(p.Left + 20, m), m, on ? t.Ink : t.ColdInk, size, shade: on ? SaveDial.Under : t.Shade);
                if (mood != 0) b.A.Glyph(mood > 0 ? DialArt.Up : DialArt.Down, X(p.Left + 24, m) + ChipArt.Measure(name, size), m - 3, mood > 0 ? Pksm.Legal : TouchArt.DangerInk);
                Number(TunePage.IVs, 123, 171, live.IVs[i], _limits.IvMax);
                Number(TunePage.Training, 174, 241, live.Training[i], _limits.Kind == TrainingKind.Grit ? GritMath.Top : _limits.TrainingMax);
                b.A.Text(stats is null ? "?" : $"{stats[i]}", X(p.Right - 13, m), m, on ? t.Ink : t.Best, 24, SKTextAlign.Right, on ? SaveDial.Under : t.Shade);

                void Number(TunePage page, float from, float to, int value, int most)
                {
                    var held = on && _page == page;
                    var turns = _limits.Turns(PartOf(page), stat);
                    b.A.Plate(p.Bent(p.Left + from, p.Left + to, y0 + 2, y1 - 2), held ? new(t.Dark, t.Dark, t.Rim, 2) : turns ? DialPlate.Cold : DialPlate.Flat(t.Dark));
                    var word = _limits.ValuesKnown ? value.ToString(CultureInfo.InvariantCulture) : "?";
                    b.A.Text(word, X(p.Left + (from + to) / 2, m - 3), m - 3, held || value > 0 && turns ? t.Rim : TouchArt.Soft, ChipArt.Measure(word, 24) > to - from - 6 ? 12 : 24, SKTextAlign.Center, t.Shade);
                    SaveDial.Meter(b.A, X(p.Left + from + 9, y1 - 10), X(p.Left + to - 9, y1 - 10), y1 - 11, 4, _limits.ValuesKnown ? value / (float)Math.Max(1, most) : 0, SaveDial.StatInks[stat]);
                    // Where a stat has none to turn, the page still opens: it says why.
                    b.Hit(p.Bent(p.Left + from - 1, p.Left + to + 1, y0 - 1, y1 + 1), held ? Then(Type) : () => ToPart(page, turns ? stat : null));
                }
            }
        });
    }

    private void Natures(TouchArt a)
    {
        var p = a.P;
        var pitch = (p.Height - 66 - 3) / 5;
        a.Layer("natures", (_now.Nature, _nature, Why), b =>
        {
            var wide = (p.Right - p.Left + 3) / 5;
            for (var column = 0; column < 5; column++)
            {
                var up = NatureFacts.Raised(NatureAt[column, column == 0 ? 1 : 0]);
                if (up is { } stat) b.A.Text($"+ {NatureFacts.StatNames[stat]}", p.Left + p.E(54) + (column + 0.5f) * wide, 54, Pksm.Legal, align: SKTextAlign.Center);
                for (var ring = 0; ring < 5; ring++)
                {
                    var nature = NatureAt[column, ring];
                    var (y0, y1) = (66 + ring * pitch, 66 + (ring + 1) * pitch - 3);
                    var (m, on) = ((y0 + y1) / 2, nature == _nature);
                    var shape = p.Bent(p.Left + column * wide, p.Left + (column + 1) * wide - 3, y0, y1);
                    b.A.Plate(shape, on ? DialPlate.Gloss : Why is null ? DialPlate.Cold : DialPlate.Rest, shadow: on);
                    var x = p.Left + p.E(m) + (column + 0.5f) * wide - 1.5f;
                    var ink = on ? DialTone.Current.Ink : DialTone.Current.Rim;
                    b.A.Text(NatureName(nature), x, m - 7, ink, align: SKTextAlign.Center, shade: on ? SaveDial.Under : null);
                    b.A.Text(NatureFacts.Lowered(nature) is { } down ? $"- {NatureFacts.StatNames[down]}" : "neutral", x, m + 9, on ? ink : NatureFacts.Lowered(nature) is null ? TouchArt.Soft : TouchArt.DangerInk, align: SKTextAlign.Center);
                    if (Why is null) b.Hit(shape, Then(() => { PickNature(nature); UseNature(); }));
                }
            }
        });
    }

    private void Ready(TouchArt a, IReadOnlyList<ReadySet> sets)
    {
        var (p, t) = (a.P, DialTone.Current);
        var rows = new TouchRows(p.Left, p.Right, p.Top, p.Height, sets.Count, 48, i => (sets[i], i == _set), (b, i, y) =>
        {
            var (set, on, m) = (sets[i], i == _set, y + 22.5f);
            var shape = b.P.Bent(p.Left, p.Right - TouchList.ThumbRoom, y, y + 45);
            b.A.Plate(shape, on ? DialPlate.Gloss : set.Reachable ? DialPlate.Cold : DialPlate.Rest, shadow: on);
            var x = p.Left + b.P.E(m) + 14;
            b.A.Text(set.Type is null ? set.Name : $"Hidden Power {set.Name}", x, m - 7, on ? t.Ink : set.Reachable ? t.Rim : TouchArt.Soft, shade: on ? SaveDial.Under : t.Shade);
            var under = !set.Reachable ? "Out of reach from the ones it has" : set.DropsEVs ? "This game has none" : string.Join(" / ", set.Values);
            b.A.Text(ChipArt.Fit(under, p.Right - TouchList.ThumbRoom - p.Left - 26), x, m + 9, on ? t.Ink : TouchArt.Soft);
            if (set.Reachable) b.Hit(shape, Then(() => { if (_sets != sets) return; PickSet(i); UseSet(); }));
        });
        var first = _ready is null;
        _ready ??= new(Host.Dispatcher);
        if (first) _ready.Reveal(rows, _set);
        _ready.Paint(a, rows);
    }

    // ── The card ───────────────────────────────────────────────────────────

    private void Card(TouchArt a, TuneValues live)
    {
        var (p, t) = (a.P, DialTone.Current);
        var wheel = _typed is null;
        float L(float y, float k = 0) => p.Card + p.E(y) + k;
        float R(float y) => wheel ? p.Before(y, 14) : p.Width - 10;
        var (who, more, bad) = Told;
        if (_page == TunePage.Nature && _sets is null && Why is null) more = more.Length > 0 ? $"{who}, {more}" : who;
        if (_sets is not null && !who.Contains(" to ", StringComparison.Ordinal)) more = "";
        else if (_sets is not null) more = more.Length > 0 ? $"{who}, {more}" : who;
        var level = _page == TunePage.Level;
        var stats = _bench?.Stats(live);
        if (_typed is { } typed)
        {
            a.Layer("card", (typed, typed.Text), b =>
            {
                b.Panel(70, false);
                var word = level ? "Level" : $"{StatName(_stat)} {NameOf(_page).TrimEnd('s')}";
                var (name, size) = TouchArt.Sized(word, p.Width - 90 - L(30, 14));
                b.A.Text(name, L(30, 14), 30, TouchArt.Soft, size, shade: t.Shade);
                b.A.Text(typed.Text, p.Width - 18, 34, t.Rim, typed.Text.Length > 4 ? 36 : 48, SKTextAlign.Right, t.Shade);
            }, new(p.Card - 70, 0, p.Width + 1, p.Height + 1));
            typed.Paint(a, y => L(y, 10), _ => p.Width - 10, 78, p.Height - 54);
            a.Ends("Undo", () => { _typed = null; Redraw(); }, "Done", () =>
            {
                if (Busy || Closed || _typed != typed) return;
                _typed = null;
                var value = (int)Math.Clamp(typed.Value, 0, int.MaxValue);
                Give(level ? value : DialEditor.Ladder(_limits, _now, Part, _stat).MinBy(r => Math.Abs(r - value)));
            }, wheel: false);
            return;
        }
        var top = 112 * p.Height / 360;
        a.Layer("card", (live, _page, _stat, more, bad, _sets is null), b =>
        {
            MonCard.Stands(b, _card!, _target.Detail.Look, _target.Detail.Types ?? [], p.Card, top, 50, top - 26, _target.IsEgg, tags: false);
            var title = level ? "Level" : _page == TunePage.Nature ? "Nature" : StatName(_stat);
            b.A.Text(title, L(22, 22), 22, TouchArt.Soft, 24, shade: t.Shade);
            var big = level ? $"{live.Level}" : _page == TunePage.Nature ? NatureName(live.Nature) : stats is null ? $"{live.Of(Part)[_stat]}" : $"{stats[_stat]}";
            b.A.Text(big, L(68, 22), 68, t.Rim, _page == TunePage.Nature ? 24 : 48, shade: t.Shade);
            var y = top + 20;
            foreach (var line in TouchArt.Words(more.Length == 0 ? "" : char.ToUpperInvariant(more[0]) + more[1..], R(y) - L(y, 20), 2)) { b.A.Text(line, L(y, 14), y, bad ? TouchArt.DangerInk : TouchArt.Soft); y += 15; }
            y = top + 56;
            if (_page == TunePage.Training && _limits.Left(live) is { } left)
            {
                b.A.Text($"{left}", L(y, 14), y, left < 0 ? TouchArt.DangerInk : t.Rim, 24, shade: t.Shade);
                b.A.Text($"{TrainingName} left", L(y, 22) + ChipArt.Measure($"{left}", 24), y, t.ColdInk);
            }
            else if (_page == TunePage.IVs && _limits.ValuesKnown && !GameBoy && _limits.IvChoices is null)
            {
                b.A.Text("Potential", L(y, 14), y, t.Label);
                b.A.Stars(L(y, 24) + ChipArt.Measure("Potential"), y - 5, IvRank.Stars(live.IVs));
            }
            if (!Reels && _limits.ValuesKnown && stats is not null) MonCard.Bars(b, _sets is null ? stats : _bench!.Stats(Seen), p.Card, y + 14, p.Height - 78, MathF.Max(1, stats.Max()));
            if (!Filling || Power(live) is not { } power || !TypeFacts.IsValid(power)) return;
            y = p.Height - 66;
            b.A.Text("Hidden Power", L(y, 14), y, t.Label);
            b.A.TypeTag(power, R(y) - ChipArt.Measure(ChipArt.TypeName(power)) - 12, y - 7);
        }, new(p.Card - 70, 0, p.Width + 1, p.Height + 1));
        if (Reels)
        {
            var y0 = top + 72;
            var most = level ? 100 : _limits.Most(Part, _stat, _now);
            int[] quick = level ? [1, 50, 100] : _page == TunePage.Training && _limits.Kind == TrainingKind.EVs ? [0, 4, most] : [0, most];
            DialPoint[] Col(int from, int of, float y) => TouchPage.Band(v => L(v, 10) + (R(v) - L(v, 7)) * from / of, v => L(v, 7) + (R(v) - L(v, 7)) * (from + 1) / of, y, y + 42);
            for (var q = 0; q < quick.Length; q++)
            {
                var to = quick[q];
                a.Button(Col(q, quick.Length, y0), $"{to}", null, () =>
                {
                    if (Busy || Closed || !Reels) return;
                    var rungs = Rungs;
                    _drum?.Go(Array.IndexOf(rungs, rungs.MinBy(r => Math.Abs(r - to))));
                }, size: 24);
            }
            if (!level) a.Button(Col(0, 1, y0 + 45), "Ready-made", "px_range", Then(() => { MenuSounds.Play(MenuSound.Open); _ready = null; OpenSets(); }));
        }
        a.Ends("Undo", Differs || _drum is { Turning: true } ? () =>
        {
            if (Busy || Closed) return;
            _drum?.Owed();
            (_now, _nature, _strayGone) = (_entry, _entry.Nature, false);
            if (_sets is not null) CloseSets(0);
            Move(0);
            Redraw();
        } : null, "Done", Then(() => Run(DoneAsync)), wheel: true);
    }
}
