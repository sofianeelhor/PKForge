using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// For two thumbs: who it is, its level, its six stats and its moves.
internal sealed partial class DialEditor
{
    // ── Info ───────────────────────────────────────────────────────────────

    private LevelInfo? _points;

    private void ReadInfo()
    {
        _points = Ask(() => InfoPickers.Info?.GetLevelInfo(Session, _box, _slot, _detail.Level));
        _power = PowerOf(Session.GetTuneLimits(_box, _slot));
    }

    private (int, int)? PowerOf(TuneLimits limits)
    {
        var classic = limits.GameBoy;
        var hidden = Ask(() => limits.ValuesKnown && InfoPickers.Info?.GetHiddenPowerType(Session, _detail.IVs) is { } type ? (object)type : null) as int?;
        return !limits.ValuesKnown || (hidden is null && classic) ? null : (hidden ?? -1, classic ? -1 : IvRank.Stars(_detail.IVs));
    }

    private void InfoMiddle(TouchArt a, EditScene s) => a.Layer("middle", (s, _num), b =>
    {
        // The rows this game has, sharing the height.
        var pairs = new[] { "ability", "item", "ball", "language" }.Where(k => Of(s, k) is not null).ToList();
        var rows = new List<(float Tall, Action<float, float> Paint)>
        {
            (45, (y0, y1) => { FieldOf(b, s, "species", Mid1(0, 0.5f, y0, y1)); FieldOf(b, s, "name", Mid1(0.5f, 1, y0, y1)); }),
            (51, (y0, y1) => LevelRow(b, s, Mid1(0, 1, y0, y1))),
        };
        if (Of(s, "nature") is { } nature) rows.Add((51, (y0, y1) => NatureRow(b, nature, Mid1(0, 1, y0, y1))));
        for (var i = 0; i < pairs.Count; i += 2)
        {
            var (one, two) = (pairs[i], i + 1 < pairs.Count ? pairs[i + 1] : null);
            rows.Add((48, (y0, y1) => { FieldOf(b, s, one, Mid1(0, two is null ? 1 : 0.5f, y0, y1)); if (two is not null) FieldOf(b, s, two, Mid1(0.5f, 1, y0, y1)); }));
        }
        if (Of(s, "gender") is not null)
            rows.Add((49, (y0, y1) =>
            {
                Genders(b, 0, 0.5f, y0, y1, _detail.Gender, 3, g => { if (g != _detail.Gender) Apply(new EntityEdit(Gender: g)); }, "gender");
                FieldOf(b, s, "friendship", Mid1(0.5f, 1, y0, y1));
            }));
        var gaps = (rows.Count - 1) * TouchPage.Gap;
        var k = MathF.Min(1.5f, (307 - gaps) / rows.Sum(r => r.Tall));
        var y = 46f;
        foreach (var (tall, paint) in rows) { paint(y, y + tall * k); y += tall * k + TouchPage.Gap; }
    }, MidArea);

    /// <summary>One plate a gender: one touch takes one.</summary>
    private void Genders(TouchArt a, float from, float to, float top, float bottom, int now, int count, Action<int> pick, string key, bool card = false)
    {
        for (var i = 0; i < count; i++)
        {
            var (g, q0, q1) = (i, from + (to - from) * i / count, from + (to - from) * (i + 1) / count);
            a.Button(card ? Col(q0, q1, top, bottom) : Mid1(q0, q1, top, bottom), "", GenderIcons[i], Doing(() => pick(g)), g == now ? TouchLook.Lit : TouchLook.Cold);
        }
    }

    private static readonly string[] GenderIcons = ["art_male", "art_female", "art_genderless"];

    private void LevelRow(TouchArt a, EditScene s, DialPoint[] shape)
    {
        var t = DialTone.Current;
        var look = Look("level");
        var on = look == TouchLook.Lit;
        a.A.Plate(shape, TouchArt.PlateOf(look), shadow: on);
        var (top, bottom) = Span(shape);
        var m = (top + bottom) / 2;
        var soft = on ? t.Ink : TouchArt.Soft;
        a.A.Text("Level", X(_p.Left + 12, m), m, soft);
        a.A.Text($"{_detail.Level}", X(_p.Left + 52, m), m, t.Rim, 36, shade: t.Shade);
        if (_points is { } points)
        {
            var (l, r) = (X(_p.Left + 116, m), X(_p.Right - 14, m));
            a.A.Text(string.Create(CultureInfo.InvariantCulture, $"{points.ExpNow:N0} Exp"), l, m - 10, t.Rim);
            if (_detail.Level < 100) a.A.Text(string.Create(CultureInfo.InvariantCulture, $"{points.ExpLeft:N0} to go"), r, m - 10, soft, align: SKTextAlign.Right);
            SaveDial.Meter(a.A, l, r, m + 5, 6, _detail.Level >= 100 ? 1 : (points.ExpNow - points.ExpAtLevel) / (float)Math.Max(1, points.ExpToNext), t.Best);
        }
        a.Hit(shape, _stops["level"].Turn is null ? Choose("level") : Seeing(() => { Aim("level"); (_sight, _num, _level) = (Sight.Level, "level", null); }));
    }

    private void NatureRow(TouchArt a, EditCell cell, DialPoint[] shape)
    {
        var t = DialTone.Current;
        var look = Look("nature");
        a.A.Plate(shape, TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
        var (top, bottom) = Span(shape);
        var m = (top + bottom) / 2;
        a.A.Text("Nature", X(_p.Left + 12, m - 12), m - 12, look == TouchLook.Lit ? t.Ink : TouchArt.Soft);
        var (word, size) = TouchArt.Sized(cell.Value, _p.Right - _p.Left - 184);
        a.A.Text(word, X(_p.Left + 12, m + 9), m + 9, t.Rim, size, shade: t.Shade);
        for (var i = 0; i < 5; i++)
        {
            var (x, up) = (X(_p.Right - 166 + i * 32, m), cell.Numbers[i]);
            a.A.Plate([new(x, m - 16, 1), new(x + 29, m - 16, 1), new(x + 29, m + 16, 1), new(x, m + 16, 1)], up > 0 ? TouchArt.Fine : up < 0 ? TouchArt.Danger : DialPlate.Flat(t.Dark));
            var ink = up > 0 ? TouchArt.FineInk : up < 0 ? TouchArt.DangerInk : t.Value;
            a.A.Text(StatShort[i + 1], x + 14.5f, m - 6, ink, align: SKTextAlign.Center);
            a.A.Text(up > 0 ? "+10" : up < 0 ? "-10" : "0", x + 14.5f, m + 8, ink, align: SKTextAlign.Center);
        }
        a.Hit(shape, Press1("nature"));
    }

    private async Task PickNatureAsync()
    {
        if (Session.GetTuneLimits(_box, _slot).NatureWhy is { } why) { await EditorMenu.ShowAsync(_host, "Nature", why, "OK"); return; }
        var preview = NaturePicker.Service?.PreviewSlot(Session, _box, _slot);
        if (await NaturePicker.ShowAsync(_host, _data.NatureNames, _detail.Nature, preview) is { } pick && pick.Id != _detail.Nature) Apply(new EntityEdit(Nature: pick.Id));
    }

    private void InfoCard(TouchArt a, EditScene s) => a.Layer("card", (s, "info"), b =>
    {
        var t = DialTone.Current;
        var top = C(146);
        Stands(b, s, top, (L(top) + R(top)) / 2 + 22, top - 4, 130, top - 16, tags: true);
        if (_detail.Stats is not { Count: 6 } stats) return;
        var m = C(160);
        b.A.Text("Stats", L(m, 14), m, t.Rim);
        var end = R(m) - 46;
        if (s.Power is { Stars: >= 0 } rank) b.A.Stars(R(m) - 42, m - 5, rank.Stars); else end = R(m);
        b.A.Text($"{stats.Sum()}", end, m, t.Rim, align: SKTextAlign.Right);
        MonCard.Bars(b, stats, _p.Card, C(170), C(284), MathF.Max(1, stats.Max()));
        if (s.Power is not { } power || !TypeFacts.IsValid(power.Type)) return;
        m = C(295);
        b.A.Text("Hidden Power", L(m, 14), m, t.Label);
        var wide = ChipArt.Measure(ChipArt.TypeName(power.Type)) + 12;
        b.A.TypeTag(power.Type, R(m) - wide, m - 7);
    }, CardArea);

    // ── The level ──────────────────────────────────────────────────────────

    private IStatBench? _bench;
    private readonly Dictionary<int, (LevelInfo? Info, IReadOnlyList<int>? Stats)> _levels = [];

    private void ReadLevel()
    {
        _bench = Ask(() => NaturePicker.Service?.BenchFor(Session, _box, _slot));
        _levels.Clear();
    }

    private void LevelMiddle(TouchArt a, EditScene s)
    {
        var t = DialTone.Current;
        var (h, level, was) = (_p.Height, _live ?? _level ?? _detail.Level, _detail.Level);
        if (!_levels.TryGetValue(level, out var at))
            _levels[level] = at = (Ask(() => InfoPickers.Info?.GetLevelInfo(Session, _box, _slot, level)), _bench is { } bench ? bench.Stats(bench.Stored with { Level = level }) : null);
        var (k, top) = (h / 360, h - 134);
        a.Layer("level", s, b =>
        {
            Stands(b, s, top, _p.Before(_p.Cy, 135), top - 3, 190, top - 56, bare: true);
            b.A.Plate(TouchPage.Band(y => X(_p.Left + 5, y), y => _p.Before(y, 6), top, h + 6), new(t.Panel, t.Panel, t.Edge, 1));
            b.A.Text("Level", X(_p.Left + 29, 84 * k), 84 * k, TouchArt.Soft, 24, shade: t.Shade);
            for (var i = 0; i < 3; i++)
            {
                var to = i switch { 0 => 1, 1 => 50, _ => 100 };
                var from = _p.Left + 19 + i * 63;
                b.Button(_p.Bent(from, from + 60, h - 48, h - 6), $"{to}", null, Go(to), size: 24);
            }
        });
        if (_writing is null) Kept(a);
        var y0 = 136 * k;
        a.A.Text($"{level}", X(_p.Left + 29, y0), y0, t.Rim, 48, shade: t.Shade);
        var end = X(_p.Left + 29, y0) + ChipArt.Measure($"{level}", 48);
        a.Hit(new SKRect(end - ChipArt.Measure($"{level}", 48) - 8, y0 - 28, end + 8, y0 + 28), WriteNumber("Level"));
        if (level != was) a.A.Text($"was {was}", end + 14, y0 + 6, TouchArt.Soft, shade: t.Shade);
        y0 = 190 * k;
        if (at.Info is { } info)
            a.A.Text(string.Create(CultureInfo.InvariantCulture, $"Exp. {(level == was ? info.ExpNow : info.ExpAtLevel):N0}") + (level < info.MetLevel ? $", it was met at level {info.MetLevel}" : ""), X(_p.Left + 29, y0), y0, level < info.MetLevel ? TouchArt.DangerInk : TouchArt.Soft, shade: t.Shade);
        if ((at.Stats ?? (level == was ? _detail.Stats : null)) is not { Count: 6 } stats) return;
        var (l, r) = (X(_p.Left + 34, top + 42), _p.Before(top + 42, 30));
        for (var i = 0; i < 6; i++)
        {
            var x = l + (r - l) * (i + 0.5f) / 6;
            a.A.Text(StatShort[i], x, top + 17, t.Label, align: SKTextAlign.Center);
            a.A.Text($"{stats[i]}", x, top + 42, t.Rim, 24, SKTextAlign.Center, t.Shade);
            if (_detail.Stats is { Count: 6 } before) Plus(a, x, top + 65, stats[i] - before[i], align: SKTextAlign.Center);
        }
    }

    // ── Stats ──────────────────────────────────────────────────────────────

    /// <summary>What the numbers of the page are, and what the game says of them.</summary>
    private sealed record Tuned(TuneLimits Limits, TuneValues Now, string Iv, string Ev, bool Tiers);
    private Tuned? _tune;

    private void ReadStats()
    {
        var limits = Session.GetTuneLimits(_box, _slot);
        _tune = new(limits, TuneValues.Of(Session, _box, _slot, _detail, limits.Kind), limits.GameBoy ? "DV" : "IV",
            limits.Kind switch { TrainingKind.StatExp => "Exp", TrainingKind.Awakening => "AV", TrainingKind.Grit => "Grit", _ => "EV" },
            limits is { Kind: TrainingKind.EVs, TrainingWhy: null } && Ask(() => StrategyService.GameOf(Session)) is not null);
        _bench = Ask(() => NaturePicker.Service?.BenchFor(Session, _box, _slot));
        bool Turns(string key) => _stops.GetValueOrDefault(key)?.Turn is not null;
        if (Turns(_num)) return;
        _num = new[] { _spot }.Concat(Enumerable.Range(0, 6).Select(i => $"ev{5 - i}")).Concat(Enumerable.Range(0, 6).Select(i => $"iv{5 - i}")).FirstOrDefault(Turns) ?? "";
    }

    private int StatOn => _num.Length == 3 ? _num[2] - '0' : 5;

    /// <summary>The page's numbers with the one under the thumb where it stands now.</summary>
    private TuneValues Lively => _tune is not { } tune ? throw new InvalidOperationException() : _live is not { } live || _num.Length != 3 ? tune.Now : TuneMath.Set(tune.Limits, tune.Now, PartOf(_num), StatOn, live);

    private void StatsMiddle(TouchArt a, EditScene s)
    {
        if (_tune is null) return;
        var t = DialTone.Current;
        a.Layer("middle", (s, _num), b =>
        {
            var y = 49f;
            b.A.Text(_tune.Iv, X(_p.Left + 146, y), y, TouchArt.Soft, align: SKTextAlign.Center);
            b.A.Text(_tune.Ev, X(_p.Left + 207, y), y, TouchArt.Soft, align: SKTextAlign.Center);
            b.A.Text($"Lv. {_detail.Level}", X(_p.Right - 12, y), y, TouchArt.Soft, align: SKTextAlign.Right);
            for (var i = 0; i < 6; i++) if (i != StatOn || _num.Length == 0) StatRow(b, s, i, _tune.Now, false);
        }, MidArea);
        if (_num.Length > 0) a.Layer("row", (s, _num, _live), b => StatRow(b, s, StatOn, Lively, true), MidArea);
    }

    private void StatRow(TouchArt a, EditScene s, int i, TuneValues now, bool on)
    {
        if (Of(s, $"stat{i}") is not { } cell || _tune is not { } tune) return;
        var t = DialTone.Current;
        var (y0, y1) = (V(60 + i * 49), V(60 + i * 49 + 49) - 3);
        var m = (y0 + y1) / 2;
        var shape = _p.Bent(_p.Left, _p.Right, y0, y1);
        a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Rest, shadow: on);
        a.A.Plate(_p.Bent(_p.Left + 8, _p.Left + 13, y0 + 7, y1 - 7, 0), DialPlate.Flat(SaveDial.StatInks[i]));
        var (name, size) = TouchArt.Sized(cell.Label, 98 - (cell.Numbers[6] != 0 ? 10 : 0));
        a.A.Text(name, X(_p.Left + 20, m), m, on ? t.Ink : t.ColdInk, size, shade: on ? SaveDial.Under : t.Shade);
        if (cell.Numbers[6] is not 0 and var mood) a.A.Glyph(mood > 0 ? DialArt.Up : DialArt.Down, X(_p.Left + 24, m) + ChipArt.Measure(name, size), m - 3, mood > 0 ? Pksm.Legal : TouchArt.DangerInk);
        Number($"iv{i}", 123, 171, now.IVs[i], tune.Limits.IvMax);
        Number($"ev{i}", 174, 241, now.Training[i], tune.Limits.Kind == TrainingKind.Grit ? GritMath.Top : tune.Limits.TrainingMax);
        var value = on && _live is not null && _bench is { } bench ? bench.Stats(now)[i] : _detail.Stats is { Count: 6 } stats ? stats[i] : -1;
        a.A.Text(value < 0 ? "?" : $"{value}", X(_p.Right - 13, m), m, on ? t.Ink : t.Best, 24, SKTextAlign.Right, on ? SaveDial.Under : t.Shade);

        void Number(string key, float from, float to, int number, int most)
        {
            var plate = _p.Bent(_p.Left + from, _p.Left + to, y0 + 2, y1 - 2);
            var held = key == _num;
            var turns = _stops.GetValueOrDefault(key) is { Turn: not null };
            a.A.Plate(plate, held ? new(t.Dark, t.Dark, t.Rim, 2) : turns ? DialPlate.Cold : DialPlate.Flat(t.Dark));
            var known = tune.Limits.ValuesKnown;
            var word = known ? number.ToString(CultureInfo.InvariantCulture) : "?";
            a.A.Text(word, X(_p.Left + (from + to) / 2, m - 3), m - 3, held || number > 0 && turns ? t.Rim : TouchArt.Soft, ChipArt.Measure(word, 24) > to - from - 6 ? 12 : 24, SKTextAlign.Center, t.Shade);
            SaveDial.Meter(a.A, X(_p.Left + from + 9, y1 - 10), X(_p.Left + to - 9, y1 - 10), y1 - 11, 4, known ? number / (float)Math.Max(1, most) : 0, SaveDial.StatInks[i]);
            // The finger's plate goes on over the ground between two rows.
            a.Hit(_p.Bent(_p.Left + from - 1, _p.Left + to + 1, y0 - 1, y1 + 1), held ? WriteNumber(NumberName(s)) : Choose(key));
        }
    }

    private void StatsCard(TouchArt a, EditScene s)
    {
        if (_tune is not { } tune) return;
        var t = DialTone.Current;
        var (i, top, ivs) = (StatOn, C(112), _num.StartsWith("iv", StringComparison.Ordinal));
        a.Layer("card", (s, _num, "stats"), b =>
        {
            Stands(b, s, top, (L(top) + R(top)) / 2 + 58, top - 4, 100, top - 26);
            b.A.Text(StatNames[i], L(22, 22), 22, TouchArt.Soft, 24, shade: t.Shade);
            if (_num.Length > 0)
            {
                var most = tune.Limits.Most(PartOf(_num), i, tune.Now);
                int[] quick = !ivs && tune.Limits.Kind == TrainingKind.EVs ? [0, 4, most] : [0, most];
                for (var q = 0; q < quick.Length; q++) b.Button(Col(q / (float)quick.Length, (q + 1) / (float)quick.Length, 165, 207), $"{quick[q]}", null, Go(quick[q]), size: 24);
            }
            var plates = new List<(string Word, string Icon, Action? Act)>();
            if (_num.Length > 0) plates.Add((ivs ? "Sets" : "Spreads", "px_range", Doing(ReadyAsync)));
            if (tune.Tiers) plates.Add(("Outspeed", "px_battle", Doing(OutspeedAsync)));
            foreach (var (deed, at) in _deeds.Select((d, at) => (d.Shown, at)))
                if (deed.Icon is "ivs" or "px_clear") plates.Add((deed.Name.Replace("Clear the", "Clear", StringComparison.Ordinal), deed.Icon, deed.Off ? null : DealtAt(at)));
            for (var q = 0; q < plates.Count; q++)
            {
                var (row, column) = (q / 2, q % 2);
                var alone = column == 0 && q == plates.Count - 1;
                b.Button(Col(column / 2f, alone ? 1 : (column + 1) / 2f, 211 + row * 46, 254 + row * 46), plates[q].Word, plates[q].Icon, plates[q].Act, plates[q].Act is null ? TouchLook.Off : TouchLook.Cold);
            }
        }, CardArea);
        var now = Lively;
        if (_num.Length > 0 && (_bench?.Stats(now) ?? _detail.Stats) is { Count: 6 } stats)
        {
            var y = C(66);
            Big(a, $"{stats[i]}", y, NumberName(s), 22);
            // What this number brings to the stat.
            if (_bench is { } bench) Plus(a, L(y, 30) + ChipArt.Measure($"{stats[i]}", 48), y + 9, stats[i] - bench.Stats(TuneMath.Set(tune.Limits, now, PartOf(_num), i, 0))[i], stats[i] > 99 ? 12 : 24);
        }
        if (!tune.Limits.ValuesKnown) return;
        var (values, whole) = ivs ? (now.IVs, tune.Limits.Whole(TunePart.IVs, now)) : (now.Training, tune.Limits.Whole(TunePart.Training, now));
        var left = ivs ? null : tune.Limits.Left(now);
        var (shown, m) = (left ?? values.Sum(), C(133));
        var big = Math.Abs(shown) > 9999 ? 24f : 36f;
        a.A.Text(shown.ToString("N0", CultureInfo.InvariantCulture), L(m, 14), m, shown < 0 ? TouchArt.DangerInk : t.Rim, big, shade: t.Shade);
        a.A.Text(left is not null ? $"{tune.Ev}s left" : ivs ? $"{tune.Iv}s of {whole}" : tune.Limits.Kind == TrainingKind.StatExp ? "Exp in all" : $"{tune.Ev} of {whole}", L(m, 22) + ChipArt.Measure(shown.ToString("N0", CultureInfo.InvariantCulture), big), m + 5, TouchArt.Soft);
        var (x0, x1, y2) = (L(C(154), 14), R(C(154)), C(154));
        SaveDial.Meter(a.A, x0, x1, y2, 6, 0, t.Dark);
        var x = x0;
        for (var q = 0; q < 6; q++)
        {
            var next = MathF.Min(x1, x + (x1 - x0) * values[q] / Math.Max(1, whole));
            if (next - x >= 0.5f) a.A.Rect(x, y2, next, y2 + 6, SaveDial.StatInks[q]);
            x = next;
        }
    }

    /// <summary>Six values at once: the spreads most played, or the IVs worth having with the Hidden Power they give.</summary>
    private async Task ReadyAsync()
    {
        var part = PartOf(_num);
        var limits = Session.GetTuneLimits(_box, _slot);
        var now = TuneValues.Of(Session, _box, _slot, Session.ReadEntity(_box, _slot), limits.Kind);
        Func<int, IReadOnlyList<int>?>? power = limits.IvChoices is null && InfoPickers.Info is { } info && info.GetHiddenPowerType(Session, now.IVs) is not null ? type => info.GetIVsForHiddenPower(Session, now.IVs, type) : null;
        var sets = part == TunePart.Training ? ReadySets.Training(limits, now) : ReadySets.IVs(limits, now, power);
        string Told(ReadySet set) => !set.Reachable ? "Out of reach from the ones it has" : set.DropsEVs ? "This game has none"
            : part == TunePart.IVs ? string.Join(" / ", set.Values)
            : set.Values.All(v => v == 0) ? "" : string.Join(", ", set.Values.Select((v, i) => (v, i)).Where(x => x.v > 0).OrderByDescending(x => x.v).Select(x => $"{x.v} {StatNames[x.i]}"));
        var items = sets.Select((set, i) => new PickItem(i, set.Type is null ? set.Name : $"Hidden Power {set.Name}", null, Told(set)) { TypeId = set.Type, Muted = !set.Reachable }).ToList();
        var current = sets.ToList().FindIndex(set => set.Type is null && !set.DropsEVs && set.Values.SequenceEqual(now.Of(part)));
        if (await PickerMenu.ShowAsync(_host, part == TunePart.IVs ? "Ready-made IVs" : "Spreads", items, current < 0 ? null : current) is not { } pick || !sets[pick.Id].Reachable) return;
        var chosen = sets[pick.Id];
        Apply(TuneChange.Between(limits, now, chosen.DropsEVs ? now : TuneMath.Follow(limits, now.With(part, chosen.Values)), chosen.DropsEVs));
    }

    /// <summary>The speed tiers on the Pokémon as it stands here: the EVs go on the open copy, saving stays the editor's.</summary>
    private async Task OutspeedAsync()
    {
        var window = new SpeedWindow(_host, _sprites, Session, _box, _slot, true, (plan, _) =>
        {
            var done = StrategyService.ApplyOutspeed(Session, _box, _slot, plan);
            Edited(done);
            return Task.FromResult(done);
        });
        await window.Completion;
    }

    // ── Moves ──────────────────────────────────────────────────────────────

    // The move that is chosen, and what can go in its place.
    private int _slot0;
    private bool _allMoves, _learning;
    private MoveDetails? _pps;
    private sealed record Learnt((int, int, int) Key, IReadOnlyList<(int Id, string Name, int Type, string Tag, bool Legal)> Moves, bool Told);
    private Learnt? _learnt;

    private void ReadMoves()
    {
        _pps = Ask(() => Session.GetMoveDetails(_box, _slot));
        if (_learning || _learnt?.Key == (_detail.Species, _detail.Form, _detail.Level)) return;
        _learning = true;
        MainThread.BeginInvokeOnMainThread(LearnAsync);
    }

    private async void LearnAsync()
    {
        _learning = false;
        // Whatever holds the save now lays the page out again once it is done, and this is asked again.
        if (_closed || _busy || _page != 2 || !ByTouch) return;
        // Nothing else is at the save while it is read.
        _busy = true;
        try
        {
            var (session, d) = (Session, _detail);
            var choices = InfoPickers.Info is { } info ? await Task.Run(() => info.GetMoveChoices(session, _box, _slot, null, null)) : [];
            var names = _data.MoveNames;
            var told = choices.Any(c => c.Learn.IsLegal);
            List<(int, string, int, string, bool)> moves = [(0, "No move", -1, "", true)];
            if (choices.Count == 0)
                moves.AddRange(Enumerable.Range(1, Math.Max(0, names.Count - 1)).Where(i => names[i].Length > 0 && session.StoresMove(i)).Select(i => (i, names[i], -1, "", true)));
            else
                foreach (var c in MoveChoiceOrder.Sort(choices.Where(c => (uint)c.Id < (uint)names.Count && names[c.Id].Length > 0), id => names[id]))
                    moves.Add((c.Id, names[c.Id], c.Type, c.Learn.IsLegal || c.Learn.IsLegalIfHatched ? c.Learn.Label : told ? "Illegal" : "", c.Learn.IsLegal || !told));
            _learnt = new((d.Species, d.Form, d.Level), moves, told);
            if (HaXMode.IsOn) _allMoves = true;
        }
        catch (Exception error)
        {
            AppLog.Warn("editor", $"Its moves can't be listed: {error.Message}");
            _learnt = new((_detail.Species, _detail.Form, _detail.Level), [], false);
        }
        finally { _busy = false; }
        if (!_closed) Build();
    }

    private void MovesMiddle(TouchArt a, EditScene s) => a.Layer("middle", (s, _slot0), b =>
    {
        var again = Of(s, "relearn0") is not null;
        var k = again ? 1 : 307 / 229f;
        var y = 46f;
        for (var i = 0; i < 4; i++)
        {
            var on = i == _slot0;
            var tall = (on ? 82 : 46) * k;
            if (Of(s, $"move{i}") is { } cell) MoveRow(b, cell, i, on, V(y), V(y + tall + TouchPage.Gap) - TouchPage.Gap);
            y += tall + TouchPage.Gap;
        }
        if (!again) return;
        var m = V(284);
        b.A.Text("It can relearn", X(_p.Left + 6, m), m, TouchArt.Soft);
        for (var i = 0; i < 4; i++)
            if (Of(s, $"relearn{i}") is { } cell) SmallMove(b, cell, Mid1(i / 4f, (i + 1) / 4f, 293, 353), Press1($"relearn{i}"), Padded($"relearn{i}"));
    }, MidArea);

    private static DialPlate Typed(int type, bool on, bool deep = false)
    {
        var t = DialTone.Current;
        if (!TypeFacts.IsValid(type)) return new(t.Dark, t.Dark, on ? t.Rim : t.Edge, on ? 1.5f : 1);
        var c = InfoKit.TypeColor(type).ToSKColor();
        var under = t.Light ? SKColors.White : t.Dark;
        return new(PksmPaint.Mix(c, under, deep ? 0.55f : 0.42f), PksmPaint.Mix(c, under, 0.72f), on ? t.Rim : c, on ? 1.5f : 1);
    }

    private void MoveRow(TouchArt a, EditCell cell, int slot, bool on, float y0, float y1)
    {
        var t = DialTone.Current;
        var shape = _p.Bent(_p.Left, _p.Right, y0, y1);
        a.A.Plate(shape, Typed(cell.Type, on), shadow: on);
        a.Hit(shape, on ? null : Seeing(() => { Aim($"move{slot}"); _slot0 = slot; }));
        var ink = t.Light ? t.Ink : SKColors.White;
        if (cell.Value.Length == 0) { a.A.Text("No move", X(_p.Left + 12, (y0 + y1) / 2), (y0 + y1) / 2, on ? ink : t.Faint, on ? 24 : 12, shade: t.Shade); return; }
        var tall = y1 - y0;
        var (name, size) = TouchArt.Sized(cell.Value, _p.Right - _p.Left - 108, on || tall > 58 ? 24 : 12);
        var y = y0 + (on ? 25 : tall * 0.3f);
        a.A.Text(name, X(_p.Left + 12, y), y, ink, size, shade: t.Shade);
        if (cell.Wrong) a.A.Glyph(DialArt.Cross, X(_p.Left + 18, y) + ChipArt.Measure(name, size), y - 2, TouchArt.DangerInk);
        y = on ? y0 + 50 : y0 + tall * 0.7f;
        var x = X(_p.Left + 12, y);
        if (cell.Type >= 0) x = a.A.TypeTag(cell.Type, x, y - 7) + 10;
        void Fact(string word, string value)
        {
            a.A.Text(word, x, y, TouchArt.Soft, shade: t.Shade);
            x += ChipArt.Measure(word) + 4;
            a.A.Text(value, x, y, ink, shade: t.Shade);
            x += ChipArt.Measure(value) + 10;
        }
        if (cell.Facts is { Power: > 1 } power) Fact("Power", $"{power.Power}");
        if (cell.Facts is { Accuracy: > 0 and <= 100 } hits) Fact("Hits", $"{hits.Accuracy}%");
        if (on && _stops[$"move{slot}"].More is { Length: > 0 } more)
        {
            y = y0 + 70;
            var lines = TouchArt.Words(more, _p.Right - _p.Left - 26, tall > 104 ? 3 : 1);
            foreach (var line in lines) { a.A.Text(line, X(_p.Left + 12, y), y, cell.Wrong ? TouchArt.DangerInk : ink, shade: t.Shade); y += 15; }
        }
        if (_pps is not { } pps || slot >= pps.Moves.Count) return;
        var pp = pps.Moves[slot];
        var plate = _p.Bent(_p.Right - 82, _p.Right - 3, y0 + 2, MathF.Min(y1 - 2, y0 + 46));
        var middle = (y0 + 2 + MathF.Min(y1 - 2, y0 + 46)) / 2;
        a.A.Plate(plate, DialPlate.Cold with { Top = PksmPaint.Mix(t.ColdTop, t.Dark, 0.3f), Bottom = PksmPaint.Mix(t.ColdBottom, t.Dark, 0.3f) });
        a.A.Text("PP", X(_p.Right - 72, middle - 5), middle - 5, TouchArt.Soft);
        a.A.Text($"{pp.PP}/{pp.MaxPP}", X(_p.Right - 12, middle - 5), middle - 5, t.Rim, align: SKTextAlign.Right);
        for (var i = 0; i < 3; i++) a.A.Rect(X(_p.Right - 70 + i * 20, middle + 10), middle + 9, X(_p.Right - 53 + i * 20, middle + 10), middle + 12, i < pp.PPUps ? t.Rim : t.Dark);
        a.Hit(plate, Doing(() => { _slot0 = slot; return Editor((host, session, box, at) => MoveDetailsEditor.EditMoveAsync(host, session, box, at, slot)); }));
    }

    /// <summary>A move by its name alone, on its type's colour.</summary>
    private void SmallMove(TouchArt a, EditCell cell, DialPoint[] shape, Action act, bool on, bool tagged = false)
    {
        var t = DialTone.Current;
        a.A.Plate(shape, cell.Value.Length == 0 ? new(t.Dark, t.Dark, t.Edge, on ? 1.5f : 1) : Typed(cell.Type, on));
        var (top, bottom) = Span(shape);
        var m = (top + bottom) / 2 - (tagged && cell.Type >= 0 ? 9 : 0);
        var (l, r) = TouchArt.Across(shape, m);
        var lines = TouchArt.Words(cell.Value.Length == 0 ? "Empty" : cell.Value, r - l - 8, 2);
        for (var i = 0; i < lines.Count; i++)
        {
            var y = m + (i - (lines.Count - 1) / 2f) * 14;
            (l, r) = TouchArt.Across(shape, y);
            a.A.Text(lines[i], (l + r) / 2, y, cell.Value.Length == 0 ? TouchArt.Soft : t.Light ? t.Ink : SKColors.White, align: SKTextAlign.Center, shade: t.Shade);
        }
        if (tagged && cell.Type >= 0)
        {
            (l, r) = TouchArt.Across(shape, m + 20);
            a.A.TypeTag(cell.Type, (l + r - ChipArt.Measure(ChipArt.TypeName(cell.Type)) - 12) / 2, m + 13);
        }
        a.Hit(shape, act);
    }

    /// <summary>What a list on the card is given: between the middle and the right wheel.</summary>
    private float CardRight => _p.Before(_p.Cy, 8);

    private void MovesCard(TouchArt a, EditScene s)
    {
        var told = _learnt?.Told == true;
        a.Layer("card", (s, _slot0, _allMoves, told, "moves"), b =>
        {
            b.Panel(C(47));
            var slot = _slot0;
            Tops(b, [("Search", "art_search", false, Press1($"move{slot}")), .. told ? new (string, string?, bool, Action)[] { ("Can learn", null, !_allMoves, Seeing(() => _allMoves = false)), ("All", null, _allMoves, Seeing(() => _allMoves = true)) } : []]);
        }, CardArea);
        if (_learnt is not { } learnt) return;
        var now = _slot0 switch { 0 => _detail.Move1, 1 => _detail.Move2, 2 => _detail.Move3, _ => _detail.Move4 };
        var moves = _shownMoves.Of == (learnt, _allMoves, now) ? _shownMoves.List : (_shownMoves = ((learnt, _allMoves, now), [.. learnt.Moves.Where(m => _allMoves || m.Legal || m.Id == now)])).List;
        var on = moves.FindIndex(m => m.Id == now);
        Pick(a, "moves", (learnt, _allMoves, _slot0), moves.Count, on, i => moves[i].Id, (b, i, shape) =>
        {
            var (_, name, type, tag, legal) = moves[i];
            var t = DialTone.Current;
            var lit = i == on;
            var (y0, y1) = Span(shape);
            var m = (y0 + y1) / 2;
            var (l, r) = TouchArt.Across(shape, m);
            if (type >= 0) b.A.Plate(_p.Bent(_p.Card + 18, _p.Card + 24, y0 + 5, y1 - 5, 0), DialPlate.Flat(InfoKit.TypeColor(type).ToSKColor()));
            b.A.Text(ChipArt.Fit(name, r - l - 40 - ChipArt.Measure(tag)), l + 20, m, lit ? t.Ink : legal ? t.ColdInk : TouchArt.Soft, shade: lit ? SaveDial.Under : t.Shade);
            b.A.Text(tag, r - 10, m, lit ? t.Ink : legal ? Pksm.Legal : TouchArt.DangerInk, align: SKTextAlign.Right, shade: lit ? SaveDial.Under : t.Shade);
        }, id =>
        {
            var which = _slot0;
            Run(() =>
            {
                int[] has = [_detail.Move1, _detail.Move2, _detail.Move3, _detail.Move4];
                if (has[which] != id) Apply(which switch { 0 => new(Move1: id), 1 => new(Move2: id), 2 => new(Move3: id), _ => new EntityEdit(Move4: id) });
                return Task.CompletedTask;
            });
        });
    }

    private ((Learnt?, bool, int) Of, List<(int Id, string Name, int Type, string Tag, bool Legal)> List) _shownMoves;

    /// <summary>What stands over the card: a few plates side by side, the first as wide as what the others leave.</summary>
    private void Tops(TouchArt a, IReadOnlyList<(string Word, string? Icon, bool On, Action Act)> plates)
    {
        var asks = plates.Select(q => ChipArt.Measure(q.Word) + (q.Icon is null ? 32 : 54)).ToList();
        var (from, until) = (_p.Card - 34, _p.Width - 104);
        var k = (until - from + TouchPage.Gap) / asks.Sum(w => MathF.Max(w, 60));
        var x = from;
        for (var i = 0; i < plates.Count; i++)
        {
            var wide = MathF.Max(asks[i], 60) * k;
            var (word, icon, on, act) = plates[i];
            a.Button([new(x, 2, 2), new(x + wide - TouchPage.Gap, 2, 2), new(x + wide - TouchPage.Gap, 44, 2), new(x, 44, 2)], word, icon, on ? null : act, on ? TouchLook.Lit : TouchLook.Cold);
            x += wide;
        }
    }

    private object? _listed;

    /// <summary>A list on the card whose one touch takes the thing: the one it has is iced and in sight.</summary>
    private void Pick(TouchArt a, string name, object about, int count, int on, Func<int, int> id, Action<TouchArt, int, DialPoint[]> face, Action<int> take)
    {
        var list = List(name);
        var rows = new TouchRows(_p.Card + 10, CardRight, C(51), C(306), count, 45, i => (id(i), i == on, about), (b, i, y) =>
        {
            var shape = _p.Bent(_p.Card + 10, CardRight - TouchList.ThumbRoom, y, y + 42);
            b.A.Plate(shape, i == on ? DialPlate.Gloss : DialPlate.Cold, shadow: i == on);
            face(b, i, shape);
            var picked = id(i);
            if (i != on) b.Hit(shape, () => Safely(() => { KeepNumber(); take(picked); }));
        });
        if (!about.Equals(_listed)) { list.Set(0); if (on >= 0) { list.Reveal(rows, Math.Min(count - 1, on + 2)); list.Reveal(rows, on); } _listed = about; }
        list.Paint(a, rows);
    }
}
