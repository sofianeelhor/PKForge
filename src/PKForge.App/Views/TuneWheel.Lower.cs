using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Domain.Strategy;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The lower screen: the tube under the cursor close up, everyone often seen in battles standing in it at
/// their own height while your plate goes up past them; on the other pages, the six stats and what they become.
/// </summary>
internal sealed partial class TuneWheel
{
    // The tube close up: your plate stays in the middle of the screen, a stat point is this many units.
    private const float PlateIn = 806, PlateOut = 850, Point = 2.72f, LowHalf = 8.7f;

    private DialWheel _low = new(206.5f, 1010);

    // ── Everyone often seen ────────────────────────────────────────────────

    private readonly Dictionary<(int Stat, int Level), StatField?> _fields = [];
    private StatField? _field;
    private bool _looking;

    // Where each of them stands across the tube, from -1 to 1, once their pictures are there; those without room are left out.
    private Dictionary<StatFieldMon, float>? _places;
    private long _placesAsked;

    /// <summary>Gathers who is often seen with the stat under the cursor, off the main thread; what was gathered once is kept.</summary>
    private async void LookAround()
    {
        if (!Filling || _bench is null || _target.IsEgg || !Turns(_stat)) { (_field, _looking) = (null, false); return; }
        var key = (Stat: _stat, _now.Level);
        var last = _field;
        if (_fields.TryGetValue(key, out _field))
        {
            _looking = false;
            if (!ReferenceEquals(last, _field)) (_places, _placesAsked) = (null, Environment.TickCount64);
            return;
        }
        _looking = true;
        var (session, self) = (_target.Session, new SpeciesForm(_target.Detail.Species, _target.Detail.Form));
        StatField? found = null;
        try { found = await Task.Run(() => StrategyService.FieldOf(session, self, key.Stat, key.Level)); }
        catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Warn("tune", $"No field for the lower screen: {error.Message}"); }
        if (Closed) return;
        _fields[key] = found;
        if (key != (_stat, _now.Level) || !Filling) return;
        (_field, _looking, _places, _placesAsked) = (found, false, null, Environment.TickCount64);
        Redraw();
    }

    private static SpriteLook LookOf(StatFieldMon mon) => new(mon.Mon.Species, mon.Mon.Form, false);

    private const float CrowdStep = 4;

    /// <summary>How one of them stands on its line: above your plate on its feet, below it hanging from its head, its number beside it.</summary>
    private static (SKRect Body, SKRect Number) Stands(DialBody body, int value, bool above)
    {
        var (wide, high, number) = (body.Drawn.Width * CrowdStep / 3, body.Drawn.Height * CrowdStep / 3, ChipArt.Measure(value.ToString()));
        var left = -(wide + 3 + number) / 2;
        return (SKRect.Create(left, above ? -high : 3, wide, high), SKRect.Create(left + wide + 3, above ? -17 : 6, number, 12));
    }

    /// <summary>A place across the tube, at the line of a value.</summary>
    private SKPoint LineAt(float radius, float across, float half)
    {
        var room = radius * MathF.Sin(LowHalf * MathF.PI / 180) - half - 5;
        var x = _low.X + room * across;
        return new(x, _low.Y - MathF.Sqrt(radius * radius - (x - _low.X) * (x - _low.X)));
    }

    /// <summary>
    /// Gives each its place, the most used first, so that none covers another. They move together as the stat
    /// does, so a place found once stays good, whether they stand above your plate or hang below it.
    /// </summary>
    private Dictionary<StatFieldMon, float>? Places(StatField field)
    {
        if (_places is { } known) return known;
        var bodies = field.Mons.Select(mon => (Mon: mon, Body: Small(LookOf(mon)))).ToArray();
        // All of them at once; a picture that never comes doesn't keep the others waiting.
        if (bodies.Any(b => b.Body is null) && Environment.TickCount64 - _placesAsked < 1500) return null;
        var taken = new List<(SKRect Body, SKRect Number)>[] { [], [] };
        var places = new Dictionary<StatFieldMon, float>();
        var turn = 0;
        foreach (var (mon, picture) in bodies.OrderByDescending(b => b.Mon.Usage))
        {
            if (picture is not { } body) continue;
            (float Across, float Room, (SKRect, SKRect)[] Shapes)? best = null;
            turn += 5;
            for (var i = 0; i < 17; i++)
            {
                var across = -1 + (i + turn) % 17 / 8f;
                var shapes = new (SKRect Body, SKRect Number)[2];
                var room = float.MaxValue;
                for (var above = 0; above < 2; above++)
                {
                    var (b, n) = Stands(body, mon.Value, above == 1);
                    var at = LineAt(PlateOut, across, (n.Right - b.Left) / 2);
                    b.Offset(at.X, at.Y - mon.Value * Point);
                    n.Offset(at.X, at.Y - mon.Value * Point);
                    shapes[above] = (b, n);
                    foreach (var (other, number) in taken[above])
                        room = new[] { room, Apart(b, other), Apart(b, number), Apart(n, other), Apart(n, number) }.Min();
                }
                if (room >= 1 && (best is not { } so || MathF.Min(room, 14) > so.Room)) best = (across, MathF.Min(room, 14), shapes);
            }
            if (best is not { } found) continue;
            places[mon] = found.Across;
            for (var above = 0; above < 2; above++) taken[above].Add(found.Shapes[above]);
        }
        return _places = places;
    }

    /// <summary>The gap between two boxes; below zero when they touch.</summary>
    private static float Apart(SKRect a, SKRect b) =>
        MathF.Max(MathF.Max(a.Left - b.Right, b.Left - a.Right), MathF.Max(a.Top - b.Bottom, b.Top - a.Bottom));

    // ── The page ───────────────────────────────────────────────────────────

    protected override void PaintLower(ChipArt a)
    {
        _low = new(MathF.Round(a.Page.Width / 2), 1010);
        var fan = Moment();
        if (_page is TunePage.Training or TunePage.IVs && _sets is null && _bench is not null && (_field is not null || _looking)) CloseUp(a, fan);
        else Six(a, fan);
    }

    private DialPoint[] LowSlice(ChipArt a, float inner, float outer, float from, float to, float corner, DialPlate look, bool shadow = false)
    {
        var shape = _low.Slice(inner, outer, -90 + from, -90 + to, corner);
        if (outer > inner) a.Plate(shape, look, shadow);
        return shape;
    }

    private void LowLine(ChipArt a, float radius, float from, float to, SKColor ink, float width = 1)
    {
        using var arc = _low.Arc(radius, -90 + from, -90 + to);
        a.Outline(arc, ink, width);
    }

    private SKPoint LowOn(float radius, float degrees, float beside)
    {
        var (p, q) = (_low.At(radius, degrees), (degrees + 90) * MathF.PI / 180);
        return new(p.X + beside * MathF.Cos(q), p.Y + beside * MathF.Sin(q));
    }

    /// <summary>Where a value of the stat is, seen from your own: above the plate or under it.</summary>
    private static float HeightOf(float value, float now) => value >= now ? PlateOut + (value - now) * Point : PlateIn - (now - value) * Point;

    // ── The tube close up ──────────────────────────────────────────────────

    private void CloseUp(ChipArt a, Fan fan)
    {
        var (w, top, foot) = (a.Page.Width, -a.Page.Spare, 360 + a.Page.Spare);
        var stat = _stat;
        var (now, was, ink) = (fan.Now[stat], _before[stat], InkOf(stat));
        var (before, high) = (HeightOf(was, now), _low.Y - top + 12);
        var shown = (int)MathF.Round(now);

        LowSlice(a, PlateOut - 10, high, -LowHalf, LowHalf, 0, new(T.Dark, T.Dark, T.Edge, 1.2f));
        LowSlice(a, 560, PlateIn + 10, -LowHalf, LowHalf, 0, DialPlate.Cold with { Width = 1.2f });
        var blue = MathF.Min(before, PlateIn);
        LowSlice(a, 560, blue, -LowHalf + 0.15f, -LowHalf + 1.1f, 0, DialPlate.Flat(new SKColor(170, 205, 255, 34)));
        LowSlice(a, 560, blue, LowHalf - 1.5f, LowHalf - 0.15f, 0, DialPlate.Flat(new SKColor(2, 14, 44, (byte)(T.Light ? 34 : 70))));
        // What was won since the page opened, in the stat's colour.
        if (shown > was) LowSlice(a, before, PlateIn + 8, -LowHalf + 0.1f, LowHalf - 0.1f, 0, new(PksmPaint.Mix(ink, T.Panel, 0.2f), PksmPaint.Mix(ink, T.Panel, 0.5f), null, 0));

        Costs(a, now, shown);
        if (shown != was)
        {
            LowLine(a, before, -LowHalf + 0.3f, LowHalf - 0.3f, T.Rim, 2);
            if (_low.At(before + 8, -90 - LowHalf - 0.6f) is var at && at.Y > 46 && at.Y < foot - 34)
            {
                LowLine(a, before, -LowHalf - 9, -LowHalf - 0.3f, T.Rim);
                a.Say($"Was {was}", at.X - 2, at.Y, T.Ink, SKTextAlign.Right);
            }
        }
        if (_field is { } field && Places(field) is { } places) foreach (var (mon, across) in places) Crowd(a, mon, across, now, was, foot);

        Own(a, fan, shown);
        a.Banner(StatName(stat), -9, 8, 34, DialPlate.Gloss, 24, room: 140);
        if (_field is not { } all) return;
        var fast = stat == 5;
        int Above(int value) => all.Mons.Count(m => m.Value > value);
        int Under(int value) => all.Mons.Count(m => m.Value < value);
        a.Say(Above(shown).ToString(), w - 29, 28, T.Ink, SKTextAlign.Center, 36);
        a.Say(fast ? "faster" : "higher", w - 29, 50, T.Best, SKTextAlign.Center);
        a.Say(Under(shown).ToString(), w - 41, 296, T.Ink, SKTextAlign.Center, 36);
        a.Say(fast ? "slower" : "lower", w - 41, 318, T.Best, SKTextAlign.Center);
        var more = Under(shown) - Under(was);
        if (more != 0) a.Say($"{Math.Abs(more)} {(more > 0 ? "more" : "fewer")} now", w - 41, 332, more > 0 ? PksmPaint.Mix(ink, T.Ink, 0.35f) : DropInk, SKTextAlign.Center);
        a.Say("Often seen", 12, 332, Quiet);
        a.Say("in battles", 12, 346, Quiet);
    }

    /// <summary>One of the often seen, at its own height.</summary>
    private void Crowd(ChipArt a, StatFieldMon mon, float across, float now, int was, float foot)
    {
        var above = mon.Value >= now;
        var radius = HeightOf(mon.Value, now);
        if (radius > _low.Y + a.Page.Spare + 6 || radius < _low.Y - foot || Small(LookOf(mon)) is not { } picture) return;
        var (body, number) = Stands(picture, mon.Value, above);
        var at = LineAt(radius, across, (number.Right - body.Left) / 2);
        body.Offset(at);
        number.Offset(at);
        // The stat's name keeps its corner.
        if (body.Top < 38 && body.Left < 100) return;
        a.Body(picture, new(body.MidX, body.Bottom), CrowdStep);
        a.Say(mon.Value.ToString(), number.Left, number.MidY, mon.Value >= was ? T.Ink : T.ColdInk);
        body.Union(number);
        body.Inflate(3, 3);
        Tap(body, () => Pass(mon.Value));
    }

    /// <summary>What it takes to stand above the next ones, from what is left to give.</summary>
    private void Costs(ChipArt a, float now, int shown)
    {
        if (_field is not { } field || _bench is not { } bench || Playing("move")) return;
        var part = Part;
        var reach = TuneMath.Reach(_limits, _now, part, _stat);
        var held = _now.Of(part)[_stat];
        var name = part == TunePart.IVs ? IvName : _limits.Kind == TrainingKind.StatExp ? "Exp" : TrainingName;
        var (last, shownLines) = (PlateOut - 9, 0);
        foreach (var value in field.Mons.Select(m => m.Value).Where(v => v > shown).Distinct().Order())
        {
            var radius = HeightOf(value, now);
            var at = _low.At(radius + 8, -90 - LowHalf - 0.5f);
            if (at.Y < 48) return;
            // Where it stood keeps its own words.
            if (radius - last < 15 || shown != _before[_stat] && MathF.Abs(radius - HeightOf(_before[_stat], now)) < 15) continue;
            var need = TuneMath.Need(bench, _now, part, _stat, value);
            if (need is { } much && shownLines == 2) continue;
            var (text, reached) = need is { } points ? ($"{Many(points - held)} {name}", points <= reach) : (_stat == 5 ? "Too fast" : "Too high", false);
            LowLine(a, radius, -LowHalf - 9, LowHalf, reached ? PksmPaint.Mix(T.Line, T.Edge, 0.25f) : T.Line);
            a.Say(text, at.X - 2, at.Y, reached ? T.Ink : Quiet, SKTextAlign.Right);
            if (need is null) return;
            (last, shownLines) = (radius, shownLines + 1);
        }
    }

    /// <summary>Your own plate: the stat, and the number it is changed with.</summary>
    private void Own(ChipArt a, Fan fan, int shown)
    {
        LowSlice(a, PlateIn, PlateOut, -LowHalf - 0.9f, LowHalf + 0.9f, 5, DialPlate.Gloss, shadow: true);
        if (Small(_target.Detail.Look) is { } body) a.Body(body, new(_low.X - 98, _low.Y - PlateIn - 15), body.Step(58, 46, 5), standing: false);
        var y = _low.Y - PlateIn - 22;
        a.Say(shown.ToString(), _low.X - 16, y, T.Ink, SKTextAlign.Center, 40, IceShade);
        if (!Turns(_stat)) return;
        var part = Part;
        var held = (int)MathF.Round(fan.Values[_stat]);
        a.SayAt(part == TunePart.IVs ? IvName : _limits.Kind == TrainingKind.StatExp ? "Exp" : TrainingName, _low.At(PlateIn + 22.5f, -87.8f), 2.2f, T.Ink, SKTextAlign.Center, 12, IceShade);
        var box = LowSlice(a, PlateIn + 9, PlateIn + 35, 3.8f, 8.2f, 4, new(T.Dark, T.Dark, T.Rim, 1.6f));
        var text = Many(held);
        a.SayAt(text, LowOn(PlateIn + 21.7f, -84, -5), 6, T.Ink, SKTextAlign.Center, DialShapes.SizeFor(text, 42, 24), SKColors.Transparent);
        foreach (var up in new[] { true, false })
        {
            var can = TuneMath.Step(_limits, _now, part, _stat, up ? 1 : -1) != _now.Of(part)[_stat];
            Mark(a, up ? DialArt.Up : DialArt.Down, LowOn(PlateIn + (up ? 27 : 17), -84, 23.5f), 6, can ? T.Rim : T.Line, 5 / 3f);
        }
        Tap(box, () => Run(TypeAsync));
        Tap(_low.Slice(PlateIn + 22, PlateOut + 14, -90 + 6.7f, -90 + 10, 0), () => Step(1, false));
        Tap(_low.Slice(PlateIn - 14, PlateIn + 22, -90 + 6.7f, -90 + 10, 0), () => Step(-1, false));
    }

    /// <summary>The fewest points that stand above a value, when what is left allows it; nothing is taken from another stat.</summary>
    private void Pass(int value)
    {
        if (_bench is not { } bench || !Turns(_stat)) return;
        var part = Part;
        var bare = _now.With(part, [.. _now.Of(part).Select((v, i) => i == _stat ? 0 : v)]);
        var name = part == TunePart.IVs ? IvName : TrainingName;
        if (TuneMath.Need(bench, bare, part, _stat, value) is not { } need) { Tell(_stat == 5 ? "Too fast for it" : "Too high for it"); return; }
        var (held, reach) = (_now.Of(part)[_stat], TuneMath.Reach(_limits, _now, part, _stat));
        if (need > reach) { Tell($"It takes {Many(need - held)} more {name}, {Many(reach - held)} left"); return; }
        Set(_stat, need, 0.25f);
    }

    private float? _lowGrip;

    protected override bool DragLow(SKPoint from, SKPoint to, bool ended)
    {
        if (_lowGrip is null && !ended)
        {
            var (radius, degrees) = _low.Of(from);
            if (_field is null && !_looking || !Turns(_stat) || radius is < PlateIn - 6 or > PlateOut + 6 || MathF.Abs(degrees + 90) > LowHalf + 1.5f) return false;
            _lowGrip = _next.Now[_stat];
        }
        if (_lowGrip is not { } start) return false;
        PourTo(start + (from.Y - to.Y) / Point);
        return true;
    }

    // ── The six, before and after ──────────────────────────────────────────

    private const float BandOut = 966, BandStep = 48, BandHigh = 45;

    /// <summary>The six stats lying down: how long each is, what it was, what it becomes.</summary>
    private void Six(ChipArt a, Fan fan)
    {
        var (w, tubes) = (a.Page.Width, Tubes.ToArray());
        var (seen, page) = (Seen, _page);
        var (title, note, more) = page switch
        {
            _ when _sets is { } sets => (sets[_set].Name, "", ""),
            TunePage.Level => ($"Level {_now.Level}", LevelInfo(_now.Level) is not { } info ? "" : _now.Level >= 100 ? "" : Many(_now.Level == _entry.Level ? info.ExpLeft : info.ExpToNext), "Exp to go"),
            TunePage.Nature => (NatureName(Why is null ? _nature : _now.Nature), "", ""),
            _ => (NameOf(page), "", ""),
        };
        a.Banner(title, -9, 8, 34, DialPlate.Gloss, 24, room: 190);
        if (note.Length > 0)
        {
            a.Say(note, w - 12, 16, T.Ink, SKTextAlign.Right, 20);
            a.Say(more, w - 12, 33, T.Best, SKTextAlign.Right);
        }
        var known = _bench is not null || Filling && _limits.ValuesKnown;
        var whole = Between(Longest, RailIn - Head - 3, fan.Ready) - Hub;
        for (var row = 0; row < tubes.Length; row++)
        {
            var (i, outer) = (tubes[row], BandOut - row * BandStep);
            var (inner, mid) = (outer - BandHigh, outer - BandHigh / 2);
            var hot = _sets is null && fan.Focus[i] > 0.5f;
            // Belts from one edge of the screen to the other.
            var side = MathF.Asin((w / 2 + 10) / inner) * 57.3f;
            var edge = (w / 2 - 12) / mid * 57.3f;
            // The bars stop short of the numbers.
            var reach = edge - 74 / mid * 57.3f;
            var shape = LowSlice(a, inner, outer, -side, side, 0, DialPlate.Flat(T.Dark));
            if (Filling && _sets is null) Tap(shape, () => Touch(i));
            // Longer than the words at their left, whatever the stat.
            var start = -edge + (_sets is null ? 72 : 118) / mid * 57.3f;
            float Way(float value) => start + (reach - start) * Math.Clamp(value * fan.Scale / whole, 0, 1);
            var (now, was) = (fan.Now[i], _bench is null ? fan.Now[i] : _before[i]);
            if (known)
            {
                LowSlice(a, inner, outer, -side, Way(MathF.Min(now, was)), 0, hot ? Lit with { Line = null } : DialPlate.Cold with { Line = null });
                if (now - was >= 1) LowSlice(a, inner, outer, Way(was), Way(now), 0, Bright(InkOf(i)));
                if (was - now >= 1) LowSlice(a, inner, outer, Way(now), Way(was), 0, Sunk(InkOf(i)));
                LowSlice(a, inner, inner + 7, -side, Way(MathF.Max(now, was)), 0, DialPlate.Flat(new SKColor(2, 14, 44, (byte)(T.Light ? 34 : 70))));
                if (MathF.Abs(now - was) >= 1)
                {
                    using var line = new SKPath();
                    line.MoveTo(_low.At(inner, -90 + Way(was)));
                    line.LineTo(_low.At(outer, -90 + Way(was)));
                    a.Outline(line, T.Rim, 1.6f);
                }
            }
            LowSlice(a, inner, outer, -side, side, 0, new(null, null, hot ? T.Rim : T.Edge, hot ? 1.6f : 1));
            void Put(string text, float degrees, SKColor ink, SKTextAlign align, float size) => a.SayAt(text, _low.At(mid, -90 + degrees), degrees, ink, align, size);
            var chip = -edge + 0.3f;
            a.Around(_low.At(mid, -90 + chip), chip, () => a.Rect(-2, -8, 2, 8, InkOf(i)));
            Put(StatName(i), chip + 0.6f, T.Ink, SKTextAlign.Left, 16);
            if (!known) { Put("?", edge, T.Ink, SKTextAlign.Right, 28); continue; }
            var shown = (int)MathF.Round(now);
            var size = 28f;
            Put(shown.ToString(), edge, T.Ink, SKTextAlign.Right, size);
            var change = _bench is null ? 0 : shown - (int)was;
            if (change != 0)
            {
                var text = change.ToString("+0;-0");
                var wide = (ChipArt.Measure(text, 16) + 10) / mid * 57.3f;
                var (from, to) = (Way(MathF.Min(now, was)), Way(MathF.Max(now, was)));
                // On its colour as on the tubes, else just after it.
                if (to - from >= wide) a.SayAt(text, _low.At(mid, -90 + (from + to) / 2), (from + to) / 2, SKColors.White, SKTextAlign.Center, 16, PksmPaint.Mix(InkOf(i), SKColors.Black, 0.55f));
                else if (to + wide < edge - (ChipArt.Measure(shown.ToString(), size) + 4) / mid * 57.3f) Put(text, to + 5 / mid * 57.3f, change > 0 ? T.Ink : DropInk, SKTextAlign.Left, 16);
                else Put(text, from - 5 / mid * 57.3f, T.Ink, SKTextAlign.Right, 16);
            }
            if (_sets is not null) Put(Many((long)MathF.Round(fan.Values[i])), -edge + 112 / mid * 57.3f, T.Best, SKTextAlign.Right, 20);
        }
    }
}
