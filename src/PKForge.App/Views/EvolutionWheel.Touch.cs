using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The evolution menu for two thumbs: the whole wheel at the left, turned by a finger or chosen by a tap, and
/// what the chosen way gives at the right, over the plate that evolves it.
/// </summary>
internal sealed partial class EvolutionWheel
{
    private const float WheelX = 178, RimOut = 172, RingIn = 147, PaneIn = 190, TakenIn = 90, TakenOut = 205, RowsIn = 20;

    // All the ways in one list, or what hits the only one.
    private bool _all;
    private TouchList? _rows;
    // How far a finger holds the wheel from the chosen way, in ways, and what is left of it as the wheel settles.
    private float _loose;
    private bool _spun;
    private Spin? _spin;

    private float Wide => _ways.Count switch { 1 => 128, 2 => 100, _ => 70 };

    private static DialWheel Wheel(TouchPage p) => new(WheelX, p.Height / 2);

    /// <summary>The curve the window and its rows are cut on: the wheel's own, wider on a taller page.</summary>
    private static (DialWheel At, float Radius) Pane(TouchPage p)
    {
        var radius = PaneIn + (p.Height - TouchPage.Tall) * 0.8f;
        return (new(WheelX + PaneIn - radius, p.Height / 2), radius);
    }

    private static float PitchOf(TouchPage p) => MathF.Min(26, 19 + (p.Height - TouchPage.Tall) / 12);
    private float Sill(TouchPage p) => p.Height - 54 - PitchOf(p) * Numbers().Count;

    protected override void Swiped(int way)
    {
        if (_lesson is null && !_leaving && !_all && _ways.Count > 1) Turn(way);
    }

    protected override void Closing() => _rows?.Free();

    private void Meant(Action act)
    {
        if (!_leaving) act();
    }

    private void ShowAll(bool all)
    {
        MenuSounds.Play(all ? MenuSound.Open : MenuSound.Close);
        _all = all;
        Redraw();
    }

    /// <summary>The buttons, while the list of every way is open.</summary>
    private void PressAll(PadButton button)
    {
        switch (button)
        {
            case PadButton.A or PadButton.B: ShowAll(false); break;
            case PadButton.L or PadButton.Left or PadButton.Up when _ways.Count > 1: Turn(-1); break;
            case PadButton.R or PadButton.Right or PadButton.Down when _ways.Count > 1: Turn(1); break;
        }
    }

    // ── The page ───────────────────────────────────────────────────────────

    protected override bool PaintTouch(TouchArt a)
    {
        a.Ground();
        if (_lesson is not null) { TouchLesson(a); return true; }
        if (_all) { TouchAll(a); return true; }
        var p = a.P;
        var (turning, opening) = (Playing("turn"), Playing("open"));
        var way = _ways[_cursor];

        a.Layer("window", _cursor, b => TouchWindow(b, way), new(WheelX, 0, p.Width + 1, Sill(p) + 2));
        a.Layer("numbers", _cursor, b => TouchNumbers(b, way.Best), new(WheelX, Sill(p), p.Width + 1, p.Height - 49));
        TouchAfter(a, way);

        if (_spun || turning || opening || _leaving)
        {
            var q = turning ? DialShapes.Settle(MathF.Min(1, At("turn") / 0.7f)) : 1;
            var turned = _spun ? _cursor + _loose : turning ? _from + _steps * q + _loose * (1 - q) : _cursor;
            var rise = opening ? DialShapes.Settle(At("open") / 0.5f) : _leaving ? 1 - DialShapes.Settle(At("close")) : 1;
            var come = _spun ? 0 : turning ? DialShapes.Settle((At("turn") - 0.6f) / 0.4f) : opening ? DialShapes.Settle((At("open") - 0.45f) / 0.4f) : rise;
            TouchHubOf(a);
            TouchWays(a, turned, rise, come > 0);
            if (come > 0) TouchTaken(a, way.Best, Wrap((_cursor - turned) * SliceAngle), come);
        }
        else
            a.Layer("ways", _cursor, b =>
            {
                TouchHubOf(b);
                TouchWays(b, _cursor, 1, true);
                TouchTaken(b, way.Best, 0, 1);
            }, new(0, 0, WheelX + TakenOut + 5, p.Height + 1));
        TouchMe(a);
        a.Back(() => Meant(() => Leave()));
        if (_leaving) return true;

        // A slice comes to the window; a finger that goes round takes the wheel with it.
        var wheel = Wheel(p);
        for (var i = 0; i < _ways.Count; i++)
        {
            if (i == _cursor) continue;
            var (place, angle) = (i, Wrap((i - _cursor) * SliceAngle));
            var (from, to) = (MathF.Max(angle - SliceAngle / 2, angle > 0 ? Half : -400), MathF.Min(angle + SliceAngle / 2, angle < 0 ? -Half : 400));
            a.Hit(wheel.Slice(Wide, RimOut + 2, from, to, 0), () => Meant(() => { _loose = 0; TurnTo(place); }));
        }
        if (_ways.Count > 1) a.Grip(wheel.Slice(0, TakenOut, -179.9f, 180, 0), _spin ??= new(this));

        var (y0, y1) = (p.Height - 48, p.Height - 6);
        static float Lean(float x, float y, float top) => x - (y - top) * 0.17f;
        var split = 575 + MathF.Round(a.P.Width - TouchPage.Wide) * 0.5f;
        a.Button(TouchPage.Band(y => Lean(352, y, y0), y => Lean(split - 2, y, y0), y0, y1), _ways.Count > 1 ? $"All {_ways.Count} ways" : "What hits it", _ways.Count > 1 ? "art_stats" : "art_battleprep", () => Meant(() => ShowAll(true)), size: 24);
        var can = way.Best.CanGo;
        a.Button(TouchPage.Band(y => Lean(split + 3, y, y0), _ => p.Width + 1, y0, y1), "Evolve", "px_evolve", can ? () => Meant(Evolve) : null, can ? TouchLook.Lit : TouchLook.Off, 24);
        return true;
    }

    /// <summary>The wheel under a finger: it goes round with it, and settles on the way that is nearest when let go.</summary>
    private sealed class Spin(EvolutionWheel page) : ITouchGrip
    {
        private float _last;
        private SKPoint _start;
        private DialWheel Hub => new(WheelX, (page.Board?.Page?.Height ?? TouchPage.Tall) / 2);
        public bool Down(SKPoint at) => false;
        public bool Take(SKPoint from, SKPoint to)
        {
            if (page._leaving) return false;
            page.Skip("open");
            page.Skip("turn");
            _start = from;
            (page._spun, page._loose, _last) = (true, 0, Hub.Of(_start).Degrees);
            Move(to);
            return true;
        }
        public void Move(SKPoint to)
        {
            // Close to the middle an angle means nothing.
            if (Hub.Of(to) is not { Radius: > 24 } at) return;
            page._loose -= Wrap(at.Degrees - _last) / page.SliceAngle;
            _last = at.Degrees;
            page.Redraw();
        }
        public void Let(SKPoint at, SKPoint speed, bool cut)
        {
            if (!page._spun) return;
            page._spun = false;
            var places = page.Places;
            page._loose -= places * MathF.Round(page._loose / places);
            var to = cut ? page._cursor : Enumerable.Range(0, page._ways.Count).MinBy(i => MathF.Abs(Wrap((i - page._cursor - page._loose) * page.SliceAngle)));
            if (to == page._cursor)
            {
                (page._from, page._steps) = (to, 0);
                page.Play("turn", TurnTime);
                page.Redraw();
            }
            else page.TurnTo(to, page._loose > 0 ? 1 : -1);
        }
    }

    // ── The wheel ──────────────────────────────────────────────────────────

    private void TouchHubOf(TouchArt a)
    {
        var (d, wheel, r) = (a.A, Wheel(a.P), Wide - 5);
        using var disc = new SKPath();
        disc.AddCircle(wheel.X, wheel.Y, r);
        d.Plate(disc, DialPlate.Flat(DialTone.Current.Panel));
        d.Inside(disc, () => d.Beams(y => wheel.X + a.P.E(y), wheel.Y - r, wheel.Y + r, HubBeams, Beams(_plan.Types), 0.6f, 0, r / 59));
    }

    private void TouchMe(TouchArt a)
    {
        var (t, d, wheel, large) = (DialTone.Current, a.A, Wheel(a.P), Wide > 90);
        var x = wheel.X - (large ? 26 : 1);
        if (Front(_plan.Look(_plan.Species, _plan.Form)) is { } body)
            d.Body(body, new(x, wheel.Y + (large ? 66 : 47)), Trips.Fit(a, body, large ? 170 : 116, large ? 170 : 108, large ? 9 : 7));
        var level = $"Lv. {_plan.Level}";
        var (name, size) = TouchArt.Sized(_plan.Called, large ? 150 : 120 - ChipArt.Measure(level) - 6, large ? 24 : 12);
        var y0 = wheel.Y + (large ? 66 : 46);
        var y1 = y0 + (size > 12 ? 26 : 17);
        void Bar(string first, float tall, string second, float from, float to)
        {
            var one = first.Length == 0 ? 0 : ChipArt.Measure(first, tall) + 7;
            var wide = one + ChipArt.Measure(second) + 16;
            var left = x - wide / 2 - 2;
            d.Plate(DialArt.Lean(left, left + wide + 3, from, to, (to - from) * DialShapes.BannerLean, 1), DialPlate.Flat(t.Dark));
            if (first.Length > 0) d.Text(first, left + 10, (from + to) / 2, t.Rim, tall, shade: t.Shade);
            d.Text(second, left + 10 + one, (from + to) / 2, t.Best, shade: t.Shade);
        }
        Bar(name, size, level, y0, y1);
        if (_plan.Nicknamed) Bar("", 12, _plan.SpeciesName, y1 + 1, y1 + 17);
    }

    /// <param name="turned">Which way faces the window, in ways: between two while it turns.</param>
    /// <param name="open">The chosen one has come out: it is painted by itself.</param>
    private void TouchWays(TouchArt a, float turned, float rise, bool open)
    {
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < Places; i++)
            {
                if (open && i == _cursor || pass == 1 && (i >= _ways.Count || rise < 0.8f)) continue;
                var angle = Wrap((i - turned) * SliceAngle);
                if (pass == 0) TouchSlice(a, i < _ways.Count ? _ways[i].Best : null, angle, rise);
                else TouchOn(a, _ways[i].Best, angle);
            }
    }

    private void TouchSlice(TouchArt a, EvolutionOption? way, float angle, float rise)
    {
        var (t, d, wheel, inner) = (DialTone.Current, a.A, Wheel(a.P), Wide);
        var (from, to) = (angle - SliceAngle / 2 + 0.7f, angle + SliceAngle / 2 - 0.7f);
        float Risen(float radius) => MathF.Max(inner + 1, inner + (radius - inner) * rise);
        if (way is null)
        {
            d.Plate(wheel.Slice(MathF.Max(inner, Risen(RingIn)), MathF.Max(inner + 2, Risen(RimOut)), from, to, 2), new(t.PlaceTop, t.Panel, t.Line, 1));
            return;
        }
        if (!way.CanGo) { d.Plate(wheel.Slice(inner, Risen(RimOut - 8), from, to, 2), DialPlate.Flat(t.Dark)); return; }
        var c = InkOf(way.Types);
        var look = Tinted(c, 0.22f, 0.5f, 0.3f);
        d.Plate(wheel.Slice(inner, Risen(RimOut), from, to, 2), look);
        // The dark ring: something is still needed, and the wheel gives it. Where the slice lies flat its name needs that room.
        if (way.Readiness == EvolutionReadiness.MeetFirst && rise > 0.8f && !Flat(angle))
            d.Plate(wheel.Slice(RingIn, Risen(RimOut), from, to, 2), new(Mix(c, t.Dark, 0.7f), Mix(c, t.Dark, 0.84f), look.Line, 1));
    }

    private static bool Flat(float angle) => MathF.Abs(angle) > 157;

    /// <summary>Who stands on a slice, its name along the rim and what it takes beside it.</summary>
    private void TouchOn(TouchArt a, EvolutionOption way, float angle)
    {
        var (t, d, wheel, blocked) = (DialTone.Current, a.A, Wheel(a.P), !way.CanGo);
        var c = InkOf(way.Types);
        var ring = way.Readiness == EvolutionReadiness.MeetFirst;
        var ground = blocked ? t.Dark : ring && !Flat(angle) ? Mix(c, t.Dark, 0.76f) : Mix(c, t.Panel, 0.3f);
        var (ink, shade) = blocked ? (Soft, t.Shade) : (On(ground), ShadeOn(ground));
        var item = ring ? PictureOf(way.Ask) : null;
        var does = item is null && ring && !HasPicture(way.Ask);
        var width = item is { } drawn ? drawn.Drawn.Width * ItemStep(drawn.Drawn, 2, 18) / 3 : 16;
        var wide = item is null && !does ? 0 : width + 5;
        var body = Front(_plan.Look(way.Species, way.Form));
        // Two ways only: the middle takes some of a slice's room.
        var radius = (Wide + RingIn) / 2 - (Flat(angle) ? 0 : 3);
        // So many ways leave each a narrow slice.
        var room = MathF.Min(66, 2 * radius * MathF.Sin(SliceAngle * MathF.PI / 360) + 6);
        void Takes(SKPoint at, float tilt)
        {
            if (item is { } stone) d.Around(at, tilt, () => d.Picture(stone.Image, stone.Drawn, 0, 0, ItemStep(stone.Drawn, 2, 18), false));
            else if (does) d.IconAt(IconOf(way.Ask.Kind), at, tilt, ink);
        }
        if (Flat(angle))
        {
            // The slice that lies flat keeps its name upright, over its Pokémon.
            var x = wheel.X - (Wide + RimOut) / 2;
            var name = ChipArt.Fit(NameOf(way), RimOut - Wide - 8 - wide);
            var left = x - (ChipArt.Measure(name) + wide) / 2;
            var y = wheel.At(radius, angle).Y;
            if (body is not null) d.Body(body, new(x, y + 11), Trips.Fit(a, body, 70, 48, 3), standing: false);
            d.Text(name, left + wide, y - 24, ink, shade: shade);
            if (wide > 0) Takes(new(left + width / 2, y - 25), 0);
            return;
        }
        if (body is not null) d.Body(body, wheel.At(radius, angle), Trips.Fit(a, body, room, 56, 3), standing: false);
        var r = RimOut - 13 - (blocked ? 9 : 0);
        var degree = 180 / MathF.PI / r;
        var tilt = angle <= 0 ? angle + 90 : angle - 90;
        // Which way along the rim its words are read.
        var reads = angle <= 0 ? 1 : -1;
        var word = ChipArt.Fit(NameOf(way), r * SliceAngle * MathF.PI / 180 - 10 - wide);
        var middle = angle + reads * degree * wide / 2;
        d.SayAt(word, wheel.At(r, middle), tilt, ink, SKTextAlign.Center, shade: shade);
        if (wide > 0) Takes(wheel.At(r, middle - reads * degree * (ChipArt.Measure(word) / 2 + 4 + width / 2)), tilt);
    }

    /// <summary>The chosen slice, iced: what the way takes. One that can't be taken is red and keeps off the window.</summary>
    private void TouchTaken(TouchArt a, EvolutionOption way, float angle, float come)
    {
        var (t, d, wheel, blocked) = (DialTone.Current, a.A, Wheel(a.P), !way.CanGo);
        var half = DialShapes.Between(SliceAngle / 2, Half, come);
        var outer = DialShapes.Between(RimOut, blocked ? RimOut + 2 : TakenOut, come);
        var look = blocked ? TouchArt.Danger with { Line = t.Rim, Width = 2 } : DialPlate.Gloss;
        d.Plate(wheel.Slice(TakenIn, outer, angle - half, angle + half, 3), look, shadow: true);
        if (come < 0.6f) return;
        var never = blocked && EvolutionWords.Never(way);
        var headline = !blocked ? way.Ask.Headline : never ? "It can't" : "Not yet";
        var (x, room) = (wheel.X + (TakenIn + outer) / 2 + 1, outer - TakenIn - 14);
        var (ink, shade) = blocked ? (On(look.Top!.Value), ShadeOn(look.Top!.Value)) : (t.Ink, SaveDial.Under);
        var big = Lines(headline, 24, room);
        var size = big.All(line => ChipArt.Measure(line, 24) <= room) ? 24 : big.All(line => ChipArt.Measure(line, 16) <= room) ? 16 : 12;
        var small = blocked || way.Ask.Detail.Length == 0 ? [] : Lines(way.Ask.Detail, 12, 84);
        var (pitch, told) = (size + 1, small.Length * 13);
        // Picture, name and note stand in the middle of the slice together.
        var tall = 38 + big.Length * pitch + told;
        var y = wheel.Y - tall / 2 + 17;
        if (!blocked && PictureOf(way.Ask) is { } item) d.Picture(item.Image, item.Drawn, x + 3, y, ItemStep(item.Drawn, 5, 42), false);
        else if (blocked || !HasPicture(way.Ask)) d.IconAt(blocked ? "padlock" : IconOf(way.Ask.Kind), new(x + 3, y), 0, ink, 32);
        y += 21 + pitch / 2;
        foreach (var line in big)
        {
            d.Text(ChipArt.Fit(line, room, size), x, y, ink, size, SKTextAlign.Center, shade);
            y += pitch;
        }
        y += 6 - pitch / 2;
        foreach (var line in small)
        {
            // Under the middle the slice leans away: the words follow it.
            d.Text(ChipArt.Fit(line, 96), x + MathF.Max(0, (y - wheel.Y - 18) * 0.5f), y, Mix(ink, t.Panel, 0.1f), align: SKTextAlign.Center, shade: shade);
            y += 13;
        }
    }

    // ── What it becomes ────────────────────────────────────────────────────

    private float TouchRowsEnd(TouchPage p, EvolutionWay choice)
    {
        var way = choice.Best;
        var end = 588 + (p.Width - TouchPage.Wide) * 0.4f;
        var first = WheelX + PaneIn + RowsIn + 14;
        var most = way.CanGo
            ? Facts(choice).Take(5).Select(fact => MathF.Max(46, ChipArt.Measure(fact.Label) + 7) + ChipArt.Measure(fact.Value)).Append(0).Max()
            : way.Needs.Where(need => !need.Met).Select(need => 30 + MathF.Max(ChipArt.Measure(need.Title), ChipArt.Measure(need.Detail))).Append(0).Max();
        return Math.Clamp(first + most + 8, end, end + 60);
    }

    private void TouchAfter(TouchArt a, EvolutionWay choice)
    {
        var (p, way) = (a.P, choice.Best);
        if (Front(_plan.Look(way.Species, way.Form)) is not { } body) return;
        var sill = Sill(p);
        var room = p.Width - 6 - TouchRowsEnd(p, choice) + 14;
        var step = Trips.Fit(a, body, room, sill - 6, 11);
        a.A.Body(body, new(p.Width - 8 - body.Drawn.Width * step / 6, sill), step);
    }

    private void TouchWindow(TouchArt a, EvolutionWay choice)
    {
        var (t, d, p, way) = (DialTone.Current, a.A, a.P, choice.Best);
        var (at, radius) = Pane(p);
        var sill = Sill(p);
        float X(float y) => Edge(at, radius, y);
        using (var pane = DialArt.Path(TouchPage.Band(X, _ => p.Width + 4, -4, sill)))
        {
            d.Plate(pane, DialPlate.Flat(t.Panel));
            d.Inside(pane, () => d.Beams(y => X(y) + 60, 0, sill + 40, WindowBeams, Beams(way.Types), way.CanGo ? 0.52f : 0.24f, 0, MathF.Max(1, p.Width / 700)));
            d.Outline(pane, way.CanGo ? t.Edge : t.Line, 1);
        }
        float R(float y) => X(y) + RowsIn;
        var end = TouchRowsEnd(p, choice);
        // It may take the evolved one's own sky, short of its head.
        var (name, size) = TouchArt.Sized(way.SpeciesName, p.Width - R(24) - 196, 36);
        var x = R(24) - 4;
        d.Plate(DialArt.Lean(x, x + ChipArt.Measure(name, size) + 38, 4, 46, 42 * DialShapes.BannerLean), way.CanGo ? DialPlate.Gloss : DialPlate.Cold, shadow: true);
        d.Text(name, x + 19, 25, t.Ink, size, shade: way.CanGo ? SaveDial.Under : t.Shade);
        x = R(58) + 6;
        foreach (var type in way.Types) x = d.TypeTag(type, x, 52) + 4;

        float Strip(float y, float tall, DialPlate look, float inset = 0)
        {
            d.Plate(TouchPage.Band(v => R(v) + inset, v => end + (v - y) * DialShapes.BannerLean, y, y + tall), look);
            return R(y + tall / 2) + inset + 10;
        }
        var dark = DialPlate.Flat(t.Dark);
        void Header(float y, string text) => d.Text(text, Strip(y, 17, DialPlate.Flat(Mix(t.Page, t.Panel, 0.3f))), y + 9, t.Rim, shade: t.Shade);

        var missing = way.Needs.Where(need => !need.Met).ToArray();
        var hax = way.Readiness == EvolutionReadiness.Hax;
        var (y, foot) = (72f, sill - 2);
        // What it lacks is never cut; then room is kept for one move at least.
        var kept = !way.CanGo ? 20 + missing.Length * 33 : (hax ? 20 + missing.Length * 20 : 0) + (way.Moves.Count > 0 ? 41 : 20);
        var facts = Facts(choice).Take(Math.Max(1, (int)((foot - y - kept) / 22))).ToArray();
        var column = facts.Select(fact => ChipArt.Measure(fact.Label) + 8).Append(48).Max();
        foreach (var (label, value, changes) in facts)
        {
            x = Strip(y, 19, dark);
            d.Text(label, x, y + 10, t.Label, shade: t.Shade);
            // A value too long for the column starts right after its own label.
            var from = x + (x + column + ChipArt.Measure(value) <= end ? column : ChipArt.Measure(label) + 7);
            d.Text(ChipArt.Fit(value, end + 2 - from), from, y + 10, changes ? t.Rim : Soft, shade: t.Shade);
            y += 22;
        }
        if (missing.Length > 0 && !way.CanGo)
        {
            Header(y, "Missing");
            y += 20;
            foreach (var need in missing)
            {
                x = Strip(y, 30, TouchArt.Danger with { Line = null });
                d.IconAt(IconOf(need), new(x + 8, y + 15), 0, On(TouchArt.Danger.Top!.Value), 64 / 3f);
                d.Text(ChipArt.Fit(need.Title, end - x - 22), x + 24, y + 9, t.Rim, shade: t.Shade);
                d.Text(ChipArt.Fit(need.Detail, end + 3 - x - 22), x + 24, y + 22, TouchArt.DangerInk, shade: t.Shade);
                y += 33;
            }
            return;
        }
        if (hax)
        {
            Header(y, "HaX skips");
            y += 20;
            foreach (var need in missing)
            {
                x = Strip(y, 18, dark);
                d.Text(ChipArt.Fit(need.Title, end - x - 6), x, y + 9, t.Rim, shade: t.Shade);
                y += 20;
            }
        }
        if (way.Moves.Count == 0)
        {
            d.Text("No new moves", Strip(y, 18, dark), y + 9, Soft, shade: t.Shade);
            return;
        }
        Header(y, "Can learn");
        y += 20;
        var fit = Math.Max(1, (int)((foot + 3 - y) / 21));
        var shown = way.Moves.Count <= fit ? way.Moves.Count : fit - 1;
        foreach (var move in way.Moves.Take(shown))
        {
            var look = Tinted(TypeInk(move.Fact?.Type ?? 0), 0.4f, 0.65f, 0.2f) with { Line = null };
            x = Strip(y, 18, look);
            d.Text(ChipArt.Fit(move.Name, end - x - 6), x, y + 10, On(look.Top!.Value), shade: ShadeOn(look.Top!.Value));
            y += 21;
        }
        if (shown < way.Moves.Count) d.Text($"and {way.Moves.Count - shown} more", Strip(y, 18, dark), y + 10, Soft, shade: t.Shade);
    }

    private void TouchNumbers(TouchArt a, EvolutionOption way)
    {
        var (t, d, p) = (DialTone.Current, a.A, a.P);
        var (at, radius) = Pane(p);
        float R(float y) => Edge(at, radius, y) + RowsIn;
        var (numbers, pitch, top) = (Numbers(), PitchOf(p), Sill(p) + 4);
        var bar = 456 + (p.Width - TouchPage.Wide) * 0.2f;
        var unit = (p.Width - 96 - bar) / Top(way);
        for (var i = 0; i < numbers.Count; i++)
        {
            var (number, y0) = (numbers[i], top + i * pitch);
            var y1 = y0 + pitch - 2;
            var y = (y0 + y1) / 2;
            var (before, after) = (way.StatsBefore[number.Index], way.StatsAfter[number.Index]);
            var changes = before != after;
            d.Plate(TouchPage.Band(R, _ => p.Width + 1, y0, y1), DialPlate.Flat(i % 2 == 0 ? t.Dark : t.Panel));
            var x = R(y) + 7;
            d.Rect(x, y0 + 3, x + 4, y1 - 2, changes ? number.Ink : Mix(number.Ink, t.Panel, 0.5f));
            d.Text(number.Label, x + 9, y + 1, changes ? t.Rim : t.Faint, shade: t.Shade);
            Bar(d, bar, y, 5, unit, before, after, number.Ink, !way.CanGo);
            d.Text($"{before}", bar + 6, y + 1, t.Light ? t.Ink : changes ? SKColors.White : Soft, shade: t.Shade);
            d.Text(changes ? $"{after - before:+0;-0}" : "=", p.Width - 42, y + 1, after > before ? t.Best : changes ? TouchArt.DangerInk : t.Faint, align: SKTextAlign.Right, shade: t.Shade);
            d.Text($"{after}", p.Width - 8, y + 1, changes && way.CanGo ? t.Rim : t.Faint, align: SKTextAlign.Right, shade: t.Shade);
        }
    }

    // ── Every way, one under the other ─────────────────────────────────────

    private void TouchAll(TouchArt a)
    {
        var (t, d, p) = (DialTone.Current, a.A, a.P);
        a.Back(() => ShowAll(false));
        if (_ways.Count == 1)
        {
            a.Layer("hits", _cursor, b =>
            {
                b.A.Canvas.Save();
                b.A.Canvas.Translate(0, MathF.Round((p.Height - TouchPage.Tall) / 2));
                PaintHits(b.A, 66);
                b.A.Canvas.Restore();
            });
            return;
        }
        a.Title($"{_ways.Count} ways", 66, 130);
        var numbers = Numbers();
        var (left, right) = (70f, p.Width - 6);
        var last = right - TouchList.ThumbRoom - 28;
        const float wide = 56;
        float Column(int i) => last - (numbers.Count - 1 - i) * wide;
        // Its own numbers now, over the columns.
        d.Text(_plan.Called, Column(0) - 40 + p.E(34), 34, t.Best, align: SKTextAlign.Right, shade: t.Shade);
        for (var i = 0; i < numbers.Count; i++)
        {
            d.Text(numbers[i].Label, Column(i) + p.E(14), 14, Soft, align: SKTextAlign.Center, shade: t.Shade);
            d.Text($"{_ways[0].Best.StatsBefore[numbers[i].Index]}", Column(i) + p.E(34), 34, t.Best, 16, SKTextAlign.Center, t.Shade);
        }
        // Asked for here, a stone that comes in later has its row painted again.
        foreach (var way in _ways)
            if (way.Best.Ask is { Name: { } name, Kind: not EvolutionAskKind.Move } ask) _ = EvolutionPictures.Of(ask.ItemId, name, a.Board.Arrived);
        (_rows ??= new(Host.Dispatcher)).Paint(a, new(left, right, p.Top, p.Height, _ways.Count, 45, i => (i, i == _cursor), (b, i, y) =>
        {
            var (way, on, m) = (_ways[i].Best, i == _cursor, y + 21);
            var bend = b.P.E(m);
            var shape = b.P.Bent(left, right - TouchList.ThumbRoom, y, y + 42);
            var look = on ? DialPlate.Gloss : way.CanGo ? Tinted(InkOf(way.Types), 0.4f, 0.65f, 0.2f) : DialPlate.Flat(t.Dark);
            b.A.Plate(shape, look, shadow: on);
            if (Trips.Icon(b, Sprites, _plan.Look(way.Species, way.Form)) is { } body) b.A.Body(body, new(left + bend + 36, m), Trips.Fit(b, body, 52, 40, 3), standing: false);
            var ink = on ? t.Ink : way.CanGo ? On(look.Top!.Value) : Soft;
            var shade = on ? SaveDial.Under : way.CanGo ? ShadeOn(look.Top!.Value) : t.Shade;
            var x = left + bend + 68;
            var room = Column(0) - 24 - left - 74;
            var (name, size) = TouchArt.Sized(NameOf(way), room, 16);
            b.A.Text(name, x, y + 12, ink, size, shade: shade);
            var never = !way.CanGo && EvolutionWords.Never(way);
            var asks = way.CanGo ? way.Ask.Headline : never ? "It can't" : "Not yet";
            var item = way.CanGo ? PictureOf(way.Ask) : null;
            if (item is null && HasPicture(way.Ask)) _ = b.Board.Arrived;
            if (item is { } stone)
            {
                var step = ItemStep(stone.Drawn, 2, 16);
                b.A.Picture(stone.Image, stone.Drawn, x + 8, y + 30, step, false);
            }
            else b.A.IconAt(way.CanGo ? IconOf(way.Ask.Kind) : "padlock", new(x + 8, y + 32), 0, ink);
            b.A.Text(ChipArt.Fit(asks, room - 20), x + 20, y + 32, ink, shade: shade);
            for (var j = 0; j < numbers.Count; j++)
            {
                var index = numbers[j].Index;
                var value = way.StatsAfter[index];
                // The best of them all is lit; where they are all the same there is none.
                var best = value == _ways.Max(other => other.Best.StatsAfter[index]) && _ways.Any(other => other.Best.StatsAfter[index] != value);
                var c = numbers[j].Ink;
                // The columns bend with the rows, so a number stays in its own.
                var at = Column(j) + bend;
                if (best) b.A.Plate(DialArt.Lean(at - 22, at + 22, y + 9, y + 33, 5, 2), new(Mix(c, SKColors.White, 0.2f), Mix(c, SKColors.Black, 0.15f), on ? t.Rim : Mix(c, SKColors.White, 0.45f), 1));
                b.A.Text($"{value}", at, m + 1, best ? On(c) : ink, 16, SKTextAlign.Center, best ? Mix(c, SKColors.Black, 0.6f) : shade);
            }
            b.Hit(shape, () => { _loose = 0; TurnTo(i); Skip("turn"); ShowAll(false); });
        }));
    }

    // ── The moves it can learn ─────────────────────────────────────────────

    /// <summary>A move it knows, the free place or none is chosen by a tap; the plate at the foot is what settles it.</summary>
    private void TouchLesson(TouchArt a)
    {
        if (_lesson is not { Asked: { } offer } lesson) return;
        var (p, d) = (a.P, a.A);
        var key = (lesson.Choices.Count, offer.Move, _place, Given(lesson));
        a.Layer("asked", key, b =>
        {
            PaintPane(b.A, Chosen, Near, NearEdge);
            PaintOffer(b.A, offer, lesson.Next);
        }, NearRight(d));
        PaintAfter(d, _ways[_cursor], 0);
        a.Layer("places", key, b =>
        {
            PaintCompared(b.A, offer, p.Height - 52);
            PaintPlaces(b.A, lesson, 6 + (int)MathF.Ceiling((p.Height - TouchPage.Tall) / 60));
        });
        for (var i = 0; i < 5; i++)
        {
            var place = i;
            var angle = (i - Without) * NearSlice;
            if (i != _place && CanStand(i)) a.Hit(Near.Slice(60, NearRim, angle - NearSlice / 2, angle + NearSlice / 2, 0), () => Meant(() => Stand(place)));
        }
        a.Back(() => Meant(Undo));
        var (y0, y1) = (p.Height - 48, p.Height - 6);
        var word = _place == Without ? lesson.Full ? "Keep all four" : "Go without it" : Under is { } known ? $"Forget {known.Name}" : $"Learn {offer.Name}";
        var left = Edge(Near, NearRows, MathF.Min(y0, 331)) + 12;
        var (_, size) = TouchArt.Sized(word, p.Width - left - 60);
        a.Button(TouchPage.Band(y => left - (y - y0) * 0.35f, _ => p.Width - 5, y0, y1), word, null, () => Meant(Settle), TouchLook.Lit, size);
    }
}
