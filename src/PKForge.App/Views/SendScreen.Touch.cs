using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The same trip for two thumbs: who leaves on a larger disc at the left, what becomes of them on its slices, and
/// how and where they go under the right thumb.
/// </summary>
internal sealed partial class SendScreen
{
    // The disc's middle, its rim, half of the piece that is open, one game further, and where its slices begin and end.
    private const float DiscX = -14, DiscRim = 324, Half = 20.2f, Further = 42, SliceIn = 156, SliceOut = 512;

    private WheelBurst? _fire;
    private float _fireAt;
    private float _outer = SliceOut;
    // Left alone, the question's safe answer is the one that is lit.
    private bool _dare;

    private static DialWheel Disc(TouchPage p) => new(DiscX, p.Height / 2);
    /// <summary>At which angle the disc's rim meets the page's top and foot.</summary>
    private static float Corner(TouchPage p) => MathF.Asin(MathF.Min(1, p.Height / 2 / DiscRim)) * 180 / MathF.PI;
    private static float Spare(TouchPage p) => p.Width - TouchPage.Wide;

    /// <summary>What of a long shape is on the page.</summary>
    private static SKPath Seen(TouchPage p, SKPath whole)
    {
        using var page = new SKPath();
        page.AddRect(new SKRect(-8, -8, p.Width + 8, p.Height + 8));
        if (whole.Op(page, SKPathOp.Intersect) is not { } seen) return whole;
        whole.Dispose();
        return seen;
    }

    protected override void Swiped(int way)
    {
        if (_face == Face.Slot) TurnBox(way);
        else if (_face is Face.Trip or Face.Changes) TurnTo(way);
    }

    /// <summary>Another game under what is open.</summary>
    private void TurnTo(int way)
    {
        Turn(way);
        if (_face != Face.Trip) foreach (var name in new[] { "turn", "out", "light" }) Skip(name);
        _lines?.Set(0);
    }

    /// <summary>Opens one of the lists over the wheel.</summary>
    private void Over(Face face)
    {
        if (face == Face.Games && _sights.Length < 2) return;
        if (_face == Face.Trip) MenuSounds.Play(MenuSound.Open);
        (_face, _row) = (face, _at);
        _lines?.Set(0);
        if (face == Face.Games) _aim = true;
        Redraw();
    }

    /// <summary>The style of play changed: what only one of the two has is left.</summary>
    private void Restyle()
    {
        if (_face is Face.Ask or Face.Checks) _face = Face.Trip;
    }

    // ── The buttons, with a pad beside the fingers ─────────────────────────

    private void PressTouch(PadButton button)
    {
        switch (_face)
        {
            case Face.Slot: PressSlot(button); return;
            case Face.Games or Face.Changes: PressOver(button); return;
            case Face.Checks: if (button is PadButton.A or PadButton.B) Close(); return;
            case Face.Ask:
                if (button is PadButton.Left or PadButton.Right) { _dare = button == PadButton.Left; Redraw(); }
                else if (button == PadButton.A && _dare) Go();
                else if (button is PadButton.A or PadButton.B) Close();
                return;
        }
        switch (button)
        {
            case PadButton.A when Here.Barred: if (Takers() is { Count: > 0 } takers) Go(takers[Math.Min(_taker, takers.Count - 1)], 1); break;
            case PadButton.A: Off(); break;
            case PadButton.B: Leave(); break;
            case PadButton.X: OpenSlot(); break;
            case PadButton.Y when !Here.Barred: Swap(); break;
            case PadButton.L: Turn(-1); break;
            case PadButton.R: Turn(1); break;
            case PadButton.Up: Step(-1); break;
            case PadButton.Down: Step(1); break;
            case PadButton.Start: Over(Face.Changes); break;
            case PadButton.Select: Over(Face.Games); break;
        }
    }

    // ── What is lost, and the question ─────────────────────────────────────

    /// <summary>One thing that would be gone: what kind of thing, and which.</summary>
    private sealed record Loss(string Kind, string Name, int Type = -1, string? Item = null, bool Sentence = false);

    /// <summary>All one of them loses there: an item, a move and a form that is replaced are gone too.</summary>
    private List<Loss> Losses(Arrival one)
    {
        if (!one.Goes) return [];
        var form = _before[one.Index]?.FormName.Length > 0;
        return [.. Crossing.InOrder(one.Lines).OrderBy(line => line.Topic switch { CrossingTopic.Item => 0, CrossingTopic.Move => 1, CrossingTopic.Form => 2, _ => line.Sentence ? 4 : 3 })
            .Where(line => line.Kind == CrossingKind.Lost || line is { Kind: CrossingKind.Changed, Topic: CrossingTopic.Item or CrossingTopic.Move } || line is { Kind: CrossingKind.Changed, Topic: CrossingTopic.Form } && form)
            .Select(line => line.Sentence ? new Loss("", line.After, Sentence: true) : line.Topic switch
            {
                CrossingTopic.Item => new Loss("", line.Before, Item: line.Before),
                CrossingTopic.Move => new("", line.Before, line.TypeBefore),
                CrossingTopic.Form => new("Form", line.Before),
                CrossingTopic.Shiny => new("", "Its shiny color"),
                CrossingTopic.Met => new("Met", line.Before),
                CrossingTopic.Ball => new("", line.Before, Item: line.Before),
                CrossingTopic.Ability or CrossingTopic.Nature => new(line.Topic.ToString(), line.Before),
                _ => new("", line.Before),
            })];
    }

    /// <summary>Sent for good, some of them would come out with less than they left with.</summary>
    private bool Asks => !_copy && Here is { Barred: false, Read: { } read } && read.Going.Any(one => Losses(one).Count > 0);

    /// <summary>The page's main act: it goes, or what it would lose is asked about first.</summary>
    private void Off()
    {
        if (Here is not { Barred: false, Stale: false, Read.Going.Count: > 0 }) return;
        if (!Asks) { Go(); return; }
        (_face, _dare) = (Face.Ask, false);
        _lines?.Set(0);
        MenuSounds.Play(MenuSound.Warning);
        Redraw();
    }

    private void Go()
    {
        // This press was meant: the light under the pad's button has nothing to say here.
        _touched = true;
        Send();
    }

    // ── The page ───────────────────────────────────────────────────────────

    protected override bool PaintTouch(TouchArt a)
    {
        // What the box's painter waited for came in: the parts that show it are painted again.
        if (_boxes.HasArrived()) a.Board.Stir();
        a.Ground();
        _outer = SliceOut + Spare(a.P) * 0.4f;
        switch (_face)
        {
            case Face.Slot: TouchPlace(a); break;
            case Face.Games or Face.Changes or Face.Checks: TouchOver(a); break;
            default:
                TouchTrip(a);
                if (_face == Face.Ask) TouchAsk(a);
                break;
        }
        return true;
    }

    private void TouchTrip(TouchArt a)
    {
        var p = a.P;
        var open = DialShapes.Settle(At("open"));
        var turning = Playing("turn") && _past is not null;
        var opening = Playing("open");
        var turn = turning ? At("turn") : 1;
        var way = _past?.Way ?? 1;
        var shift = turning ? way * (1 - Overshoot((turn - 0.18f) / 0.82f)) : (1 - open) * 0.5f;
        // From where the disc leaves the page: a taller one shows more of what is behind it.
        var right = new SKRect(MathF.Max(0, DiscX + DiscRim * MathF.Cos(Corner(p) * MathF.PI / 180) - 6), 0, p.Width + 1, p.Height + 1);
        if (turning || opening) TouchSlices(a, shift, turning);
        else a.Layer("wheel", (_at, _stamp, Here.Version, string.Join(',', _sights.Select(s => s.Barred))), b => TouchSlices(b, 0, false), right);

        var plates = Plates();
        var old = turning && turn * Turning < 0.3f ? _past : null;
        var filled = Here.Barred && old is null ? 0 : One ? (old?.Plates ?? plates).Count : Math.Min(Count, MostSlices);
        TouchHub(a, 0, filled > 0);
        if (old is not null) TouchLines(a, old.Plates, old.Of, i => old.Of.Check is null ? 0 : 1 - DialShapes.Settle((turn * Turning - i * 0.02f) / 0.2f));
        else if (turning || opening || Playing("out")) TouchLines(a, plates, Here, i => Here.Check is null ? 0 : !Playing("out") ? 1 : DialShapes.Settle((At("out") * OutTime - i * 0.02f) / 0.2f));
        else a.Layer("rows", (_stamp, _face == Face.Ask), b => TouchLines(b, plates, Here, _ => Here.Check is null ? 0 : 1), new(100, 0, p.Width, p.Height));
        if (!One && Count > MostSlices && !Here.Barred)
            a.Grip(Disc(p).Slice(SliceIn, _outer, -Half, Half, 0), _roll ??= new(this));

        if (!turning && !Here.Barred && Now is { After: { } mon }) Arriving(a, mon);
        TouchWho(a, room: _face == Face.Ask ? 0 : 168);
        TouchThere(a);
        a.Back(() => Leave());
    }

    /// <summary>A plate that leans as the name's does.</summary>
    private static DialPoint[] Leaning(float left, float right, float top, float bottom) => DialArt.Lean(left, right, top, bottom, (bottom - top) * DialShapes.BannerLean, 2);

    /// <summary>The same against the page's right edge, which cuts it straight.</summary>
    private static DialPoint[] Docked(TouchPage p, float left, float top, float bottom) =>
        TouchPage.Band(y => left + (y - top) * DialShapes.BannerLean, _ => p.Width + 1, top, bottom);

    // ── The disc and what stands on it ─────────────────────────────────────

    /// <param name="aside">How far it stands from its place on the page of the trip.</param>
    private void TouchHub(TouchArt a, float aside, bool filled) => a.Layer("hub", (aside, filled), b =>
    {
        var (p, d) = (b.P, b.A);
        var wheel = Disc(p) with { X = DiscX + aside };
        var hero = Heart;
        using (var disc = Seen(p, wheel.Arc(DiscRim, -90, 180))) d.Plate(disc, new(T.Dark, T.Dark, T.Edge, 1.2f));
        void Part(DialPoint[] shape, DialPlate look)
        {
            using var path = Seen(p, DialArt.Path(shape));
            if (path.IsEmpty) return;
            d.Plate(path, look with { Line = null });
            if (hero is not null)
            {
                var wide = hero.Width * p.Height / hero.Height;
                SaveDial.Hero(d, path, hero, 150 + aside + (0.5f - PictureFocus.Of(hero, DiscRim / p.Height)) * wide, p.Height);
            }
            if (look.Line is { } line) d.Outline(path, line, look.Width);
        }
        var empty = new DialPlate(T.PlaceTop, T.Panel, T.Line, 1);
        for (var way = -1; way <= 1; way += 2)
        {
            var from = way < 0 || !filled ? -Half : Half;
            for (var j = 0; j < (filled ? 6 : 9); j++)
            {
                var (d0, d1) = (from + way * j * 13, from + way * (j + 1) * 13);
                Part(wheel.Slice(SliceIn, DiscRim - 5, MathF.Min(d0, d1) + 0.4f, MathF.Max(d0, d1) - 0.4f, 2), empty);
            }
        }
        Part(wheel.Slice(0, SliceIn - 5, -90, 90, 0), DialPlate.Flat(T.Panel));
    }, new(0, 0, DiscX + DiscRim + aside + 3, a.P.Height + 1));

    /// <summary>Who leaves, standing at the disc's foot, and where they are.</summary>
    /// <param name="foot">How far above the page's foot it stands.</param>
    /// <param name="asked">Over the question's dark: only who it is about.</param>
    /// <param name="room">How wide the name may be; 0 leaves it out.</param>
    private void TouchWho(TouchArt a, float foot = 26, bool aside = true, bool acts = true, bool asked = false, float room = 168)
    {
        var (p, d) = (a.P, a.A);
        if (Before is { } mon && Drawn(_r.Drawn(Who), mon) is { } body)
        {
            var step = Trips.Fit(a, body, One ? 180 : 164, p.Height * 0.52f + 6, 9);
            d.Body(body, new(MathF.Max(body.Drawn.Width * step / 6, 80), p.Height - foot), step);
        }
        var alone = One;
        if (room > 0)
        {
            var star = alone && Before is { IsShiny: true, IsEgg: false };
            var (name, size) = TouchArt.Sized(alone ? NameOf(0) : $"{Count} Pokémon", room - (star ? 16 : 0));
            var end = 56 + ChipArt.Measure(name, size) + 24 + (star ? 16 : 0);
            d.Plate(Leaning(56, end, 4, 38), DialPlate.Gloss, shadow: true);
            d.Text(name, 73, 22, T.Ink, size, shade: SaveDial.Under);
            if (star) d.Glyph(DialArt.Star, end - 14, 17, Pksm.ShinyGold);
        }
        var where = Count > MostSlices && aside ? $"{_r.Where}, {_who + 1} of {Count}" : _r.Where;
        where = ChipArt.Fit(where, 170);
        var x = _home is null ? 9f : 26;
        d.Plate(Leaning(-9, x + ChipArt.Measure(where) + 16, 44, 63), DialPlate.Flat(T.Dark));
        if (_home is { } icon) d.PictureAt(icon, new(15, 53.5f), 0, 13);
        d.Text(where, x, 54, T.Value, shade: T.Shade);
        if (asked || Before is not { } it) return;
        x = -4;
        if (it.Legal is { } legal)
        {
            Judging(a, Leaning(-9, 54, 67, 107), 28, 88, legal, acts ? () => Check(it, _r.From) : null);
            x = 57;
        }
        if (it.IsEgg) return;
        var level = $"Lv. {it.Level}";
        var wide = ChipArt.Measure(level) + 20;
        d.Plate(Leaning(x, x + wide, 67, 107), DialPlate.Flat(T.Dark));
        d.Text(level, x + 15, 88, T.Best, shade: T.Shade);
    }

    /// <summary>What the check says, on a plate that opens all of it.</summary>
    private static void Judging(TouchArt a, DialPoint[] shape, float x, float y, bool? legal, Action? act)
    {
        a.A.Plate(shape, legal switch { true => TouchArt.Fine, false => TouchArt.Danger, _ => DialPlate.Rest });
        a.A.Text(legal is { } known ? Verdict(known) : "...", x, y, legal switch { true => TouchArt.FineInk, false => TouchArt.DangerInk, _ => T.Faint }, align: SKTextAlign.Center, shade: T.Shade);
        if (act is not null && legal is not null) a.Hit(shape, act);
    }

    private void Arriving(TouchArt a, MonSummary mon)
    {
        if (Drawn(Here.Drawn, mon) is not { } body) return;
        var p = a.P;
        var foot = MathF.Min(p.Height / 2 + 78, p.Height - (Here.Place.Caution is null ? 98 : 118));
        var room = p.Width - 86 - _outer + 6;
        var step = Trips.Fit(a, body, room + (One ? 10 : 0), foot - 24, 9);
        a.A.Body(body, new(_outer - 4 + MathF.Max(room, body.Drawn.Width * step / 3) / 2, foot), step);
    }

    // ── The games around it ────────────────────────────────────────────────

    /// <param name="shift">How far from its place the game on screen still is, in games.</param>
    private void TouchSlices(TouchArt a, float shift, bool turning)
    {
        var (p, d) = (a.P, a.A);
        if (_fire is null || _fireAt != p.Height)
        {
            _fire?.Dispose();
            (_fire, _fireAt) = (new WheelBurst(Disc(p), p.Height), p.Height);
        }
        var (wheel, n) = (Disc(p), _sights.Length);
        var (first, last) = n == 1 ? (0, 0) : n == 2 && !turning ? (0, 1) : turning ? (-2, 2) : (-1, 1);
        for (var k = first; k <= last; k++)
        {
            if (n == 2 && Math.Abs(k) == 2) continue;
            var turned = (k + shift) * Further;
            // Of two games the other one waits below: above, it only leaves.
            if (n == 2 && turning && k == -1) turned *= 1 + MathF.Abs(turned) / Further * 0.6f;
            var away = MathF.Abs(turned);
            if (away > MathF.Max(64, Corner(p) + Half)) continue;
            var sight = _sights[((_at + k) % n + n) % n];
            var (from, to) = (turned - Half - 0.5f, turned + Half + 0.5f);
            // The games beside it have all the rest of a tall page.
            if (!turning && k < 0) from = MathF.Min(from, -Corner(p) - 4);
            if (!turning && k > 0) to = MathF.Max(to, Corner(p) + 4);
            using var shape = Seen(p, DialArt.Path(wheel.Slice(DiscRim + 5, p.Width + 320, from, to, 3)));
            var lit = sight.Barred ? 0 : Math.Clamp((Further * 0.97f - away) / (Further * 0.55f), 0, 1);
            if (lit < 1) d.Plate(shape, (sight.Barred ? DialShapes.Dark : DialPlate.Cold) with { Line = null });
            if (lit > 0)
            {
                d.Plate(shape, DialPlate.Flat(T.Panel), alpha: lit);
                _fire.Paint(d, shape, Types(sight), turned, lit);
            }
            else if (!sight.Barred && p.Height > 420) _fire.Paint(d, shape, Types(sight), turned, 0.3f);
            d.Outline(shape, PksmPaint.Mix(T.Edge, T.Rim, lit), 1 + lit);
            var named = away <= Further ? DialShapes.Ease(Math.Clamp((away - Further * 0.55f) / (Further * 0.45f), 0, 1)) : 1;
            if (named > 0 && n > 1) d.Inside(shape, () => TouchNext(d, wheel, sight, turned, 90 * (1 - named)));
        }
        for (var side = -1; side <= 1; side += 2)
            if (n > 2 || (n == 2 && side == 1))
            {
                var way = side;
                a.Hit(wheel.Slice(DiscRim + 2, DiscRim + 250, side * Further - Half, side * Further + Half, 0), () => Turn(way));
            }
    }

    /// <summary>The next game's chevrons, picture and name, at the edge of its slice.</summary>
    private static void TouchNext(ChipArt d, DialWheel wheel, Sight sight, float turned, float back)
    {
        var toward = turned < 0 ? -1 : 1;
        var degrees = turned - toward * (Further - Half - 5.4f);
        var at = wheel.At(DiscRim + 18 - back, degrees);
        TouchArt.Chevron(d, at.X, at.Y, toward * 2, T.Light ? T.ColdInk : SKColors.White, 6);
        var x = DiscRim + 42 - back;
        if (sight.Icon is { } icon) { Picture(d, icon, wheel.At(x, degrees), degrees, 26, sight.Barred); x += 19; }
        else x -= 8;
        var lines = Split(sight.Place.Name, 78);
        for (var i = 0; i < lines.Length; i++)
        {
            var angle = degrees + (i - (lines.Length - 1) * 0.5f) * 2 - toward * (lines.Length > 1 ? 0 : 1.4f);
            d.SayAt(lines[i], wheel.At(x, angle), angle, sight.Barred ? Quiet : T.ColdInk);
        }
    }

    // ── What becomes of them ───────────────────────────────────────────────

    private static (float From, float To) TouchSpan(int i, int n) => (-Half + i * 2 * Half / n + 0.3f, -Half + (i + 1) * 2 * Half / n - 0.3f);

    /// <param name="out">How far each one has come out on the other side, 0 to 1.</param>
    private void TouchLines(TouchArt a, IReadOnlyList<Plate> plates, Sight there, Func<int, float> @out)
    {
        var (d, wheel) = (a.A, Disc(a.P));
        if (there.Check is null) Waits(d, wheel, there);
        if (there.Barred) { TouchRefused(a, wheel); return; }
        if (!One) { TouchGroup(a, wheel, there, @out); return; }
        var n = plates.Count;
        for (var i = 0; i < n; i++)
        {
            var (plate, come, at) = (plates[i], @out(i), TouchSpan(i, n));
            if (plate.How == How.Kept && come > 0) continue;
            TouchStays(d, wheel, plate, at, come);
            if (come > 0) TouchBecomes(d, wheel, plate, at, come, n);
        }
        for (var i = 0; i < n; i++)
            if (plates[i].How == How.Kept && @out(i) is > 0 and var come) TouchRuns(d, wheel, plates[i], TouchSpan(i, n), come, n);
    }

    private static void Waits(ChipArt d, DialWheel wheel, Sight there) =>
        d.SayAt($"Reading {there.Place.Name}", wheel.At(DiscRim + 24, 0), 0, Soft, size: 24);

    private static DialPlate Rimless(DialPlate look) => look with { Line = null };

    private void TouchStays(ChipArt d, DialWheel wheel, Plate plate, (float From, float To) at, float come)
    {
        var lost = plate.How == How.Lost && come > 0;
        var middle = (at.From + at.To) / 2;
        var edge = DiscRim - 6 - (lost ? 10 * MathF.Min(1, come * 2) : 0);
        d.Plate(wheel.Slice(SliceIn, edge, at.From, at.To, 2), Rimless(lost ? TouchArt.Danger : DialPlate.Rest));
        var x = edge - 10;
        if (TypeFacts.IsValid(plate.Was) && !lost)
        {
            d.Plate(wheel.Slice(edge - 7, edge - 3, at.From + 0.7f, at.To - 0.7f, 1), DialPlate.Flat(Mark(plate.Was, false)));
            x -= 4;
        }
        if (plate.LeftItem is { } item && ChipItems.Of(item, Arrived) is { } art)
        {
            float wide = art.Drawn.Width;
            Item(d, art, wheel.At(x - wide / 2, middle), middle);
            x -= wide + 6;
        }
        var text = Short(plate.Left, x - SliceIn - 16, 12);
        d.SayAt(text, wheel.At(x, middle), middle, lost ? T.Ink : Soft, SKTextAlign.Right);
    }

    /// <summary>What slides out from under the rim is only seen past it.</summary>
    private void TouchBeyond(ChipArt d, DialWheel wheel, float come, Action paint)
    {
        if (come >= 1) { paint(); return; }
        using var past = DialArt.Path(wheel.Slice(DiscRim + 7, _outer + 20, -Half - 2, Half + 2, 0));
        d.Inside(past, paint);
    }

    private void TouchBecomes(ChipArt d, DialWheel wheel, Plate plate, (float From, float To) at, float come, int n)
    {
        var middle = (at.From + at.To) / 2;
        var back = (_outer - DiscRim - 10) * (1 - come);
        var gone = plate.How is How.Lost or How.Miss;
        TouchBeyond(d, wheel, come, () =>
        {
            var typed = TypeFacts.IsValid(plate.Now) && !gone;
            d.Plate(wheel.Slice(DiscRim + 10 - back, _outer - back, at.From, at.To, 2), typed ? Rimless(Typed(plate.Now)) : DialPlate.Flat(T.Dark));
            var x = DiscRim + 21 - back;
            if (typed)
            {
                d.Plate(wheel.Slice(DiscRim + 13 - back, DiscRim + 17 - back, at.From + 0.6f, at.To - 0.6f, 1), DialPlate.Flat(Mark(plate.Now, true)));
                x += 4;
            }
            if (plate.Place && !gone) { d.IconAt("map", wheel.At(x + 8, middle), middle, T.Ink); x += 24; }
            else if (plate.RightItem is { } item && ChipItems.Of(item, Arrived) is { } art) { Item(d, art, wheel.At(x + 11, middle), middle); x += 28; }
            var room = _outer - 4 - back - x;
            var (text, size) = TouchArt.Sized(Short(plate.Right, room, 12), room, n > 7 ? 16 : 24);
            d.SayAt(text, wheel.At(x, middle), middle, plate.How == How.Lost ? TouchArt.DangerInk : gone ? Soft : T.Ink, size: size);
        });
    }

    /// <summary>What it keeps: one plate that runs over the rim.</summary>
    private void TouchRuns(ChipArt d, DialWheel wheel, Plate plate, (float From, float To) at, float come, int n)
    {
        var middle = (at.From + at.To) / 2;
        var edge = DiscRim - 6 + (_outer - DiscRim + 6) * come;
        d.Plate(wheel.Slice(DiscRim - 14, DiscRim + 16, at.From - 0.4f, at.To + 0.4f, 0), DialPlate.Flat(T.Dark));
        d.Plate(wheel.Slice(SliceIn, edge, at.From, at.To, 2), Rimless(Typed(plate.Now)));
        if (TypeFacts.IsValid(plate.Now)) d.Plate(wheel.Slice(edge - 9, edge - 5, at.From + 0.6f, at.To - 0.6f, 1), DialPlate.Flat(Mark(plate.Now, true)));
        var art = plate.LeftItem is { } item ? ChipItems.Of(item, Arrived) : null;
        var beside = (art is { } known ? known.Drawn.Width + 8 : 0) + (plate.Label.Length > 0 ? ChipArt.Measure(plate.Label) + 9 : 0);
        var room = _outer - 14 - DiscRim + 58 - beside;
        var (text, size) = TouchArt.Sized(Short(plate.Left, room, 12), room, n > 7 || come <= 0.4f ? 12 : 24);
        var width = ChipArt.Measure(text, size) + beside;
        // Its words cross the rim with it; a short one stands where the others begin.
        var x = MathF.Max(DiscRim - 14 - width, DiscRim - 14 - width + (width - 44) * come);
        if (art is { } picture) { Item(d, picture, wheel.At(x + picture.Drawn.Width / 2f, middle), middle); x += picture.Drawn.Width + 8; }
        if (plate.Label.Length > 0) { d.SayAt(plate.Label, wheel.At(x, middle), middle, Soft); x += ChipArt.Measure(plate.Label) + 9; }
        d.SayAt(text, wheel.At(x, middle), middle, T.Ink, size: size);
    }

    // ── Several ────────────────────────────────────────────────────────────

    /// <summary>A finger that goes up or down over a long group moves it, one at a time.</summary>
    private sealed class GroupRoll(SendScreen screen) : ITouchGrip
    {
        private const float Row = 30;
        private int _from;
        private float _at;
        public bool Down(SKPoint at) => false;
        public bool Take(SKPoint from, SKPoint to)
        {
            if (MathF.Abs(to.X - from.X) > MathF.Abs(to.Y - from.Y)) return false;
            (_from, _at) = (screen._first, from.Y);
            return true;
        }
        public void Move(SKPoint to)
        {
            var first = Math.Clamp(_from - (int)MathF.Round((to.Y - _at) / Row), 0, screen.Count - MostSlices);
            if (first == screen._first) return;
            screen._first = first;
            screen._stamp++;
            screen.Redraw();
        }
        public void Let(SKPoint at, SKPoint speed, bool cut) { }
    }

    private GroupRoll? _roll;

    private void TouchGroup(TouchArt a, DialWheel wheel, Sight there, Func<int, float> @out)
    {
        var rows = InSight().Select(row => row with { From = Wider(row.From), To = Wider(row.To) }).ToList();
        static float Wider(float angle) => angle * Half / Open1;
        var fates = rows.Select(row => there.Read is { } read ? Fate(read.Each[_order[row.At]], there.Place.Name) : (How.New, [])).ToArray();
        // The one under the finger last, over its neighbours.
        foreach (var i in Enumerable.Range(0, rows.Count).OrderBy(i => rows[i].At == _who))
            TouchMember(a, wheel, rows[i], fates[i], @out(i), rows.Count);
        foreach (var row in rows.Where(row => row.Half))
        {
            var (at, past) = row.At == _first ? (-Half - 2.6f, row.At + 1) : (Half + 2.6f, Count - row.At);
            a.A.SayAt($"{past} more", wheel.At(DiscRim - 16, at), at, T.Value, SKTextAlign.Right);
        }
    }

    private void TouchMember(TouchArt a, DialWheel wheel, (int At, float From, float To, bool Half) row, (How How, IReadOnlyList<string> Says) fate, float come, int n)
    {
        var d = a.A;
        var (one, on) = (_order[row.At], row.At == _who);
        var middle = (row.From + row.To) / 2;
        var (lost, kept) = (fate.How == How.Lost && come > 0, fate.How == How.Kept && come > 0);
        var pulled = on ? 8 : 0;
        var edge = DiscRim - (lost ? 16 : 6);
        var back = (_outer - DiscRim - 10) * (1 - come);
        var look = on ? DialPlate.Gloss : DialPlate.Cold;
        if (kept) d.Plate(wheel.Slice(SliceIn, edge + (_outer + pulled - edge) * come, row.From, row.To, 2), look, shadow: on);
        else
        {
            d.Plate(wheel.Slice(SliceIn, edge, row.From, row.To, 2), lost ? TouchArt.Danger with { Line = on ? T.Rim : TouchArt.Danger.Line } : look, shadow: on);
            if (come > 0)
                TouchBeyond(d, wheel, come, () => d.Plate(wheel.Slice(DiscRim + 10 - back, _outer + pulled - back, row.From, row.To, 2),
                    fate.How is How.Lost or How.Miss ? DialPlate.Flat(T.Dark) with { Line = on ? T.Rim : T.Line, Width = 1 } : look, shadow: on));
        }
        a.Hit(wheel.Slice(SliceIn, _outer + pulled, row.From, row.To, 0), () => Choose(row.At));
        // Those past an end are counted, not one more name cut in two.
        if (row.Half) return;
        var x = DiscRim - (lost ? 22 : 12);
        if (Portrait(one) is { } body)
        {
            var step = Trips.Fit(a, body, 40, n > 5 ? 26 : 36, 4);
            var half = body.Drawn.Width * step / 6;
            d.Body(body, wheel.At(x - half, middle), step, standing: false);
            x -= half * 2 + 5;
        }
        d.SayAt(Short(KindOf(one), x - SliceIn - 14, 12), wheel.At(x, middle), middle, lost || fate.How != How.Miss ? T.Ink : Soft, SKTextAlign.Right);
        if (come <= 0.5f || fate.Says.Count == 0) return;
        var said = fate.How switch { How.Lost => TouchArt.DangerInk, How.Miss => Soft, How.New => T.Ink, _ => T.Value };
        var room = _outer - DiscRim - 34;
        if (n > 6 || fate.Says.Count == 1)
        {
            var (text, size) = TouchArt.Sized(fate.Says[0], room, n > 6 ? 12 : 16);
            d.SayAt(text, wheel.At(DiscRim + 24, middle), middle, said, size: size);
            return;
        }
        for (var j = 0; j < 2; j++)
        {
            var at = middle + (j == 0 ? -1.1f : 1.2f);
            d.SayAt(ChipArt.Fit(fate.Says[j], room), wheel.At(DiscRim + 24, at), at, j == 0 || on ? T.Ink : Soft);
        }
    }

    // ── A game that takes none ─────────────────────────────────────────────

    private void TouchRefused(TouchArt a, DialWheel wheel)
    {
        var (d, w) = (a.A, a.P.Width);
        var plate = Refusal(Here).Plate;
        var (from, to) = (-Half + 0.6f, -11.8f);
        var middle = (from + to) / 2;
        var (text, size) = TouchArt.Sized(plate, 300);
        d.Plate(wheel.Slice(DiscRim + 10, MathF.Max(_outer, DiscRim + 50 + ChipArt.Measure(text, size)), from, to, 2), TouchArt.Danger);
        d.SayAt(text, wheel.At(DiscRim + 24, middle), middle, T.Ink, size: size);

        var takers = Takers();
        if (takers.Count == 0)
        {
            var (none0, none1) = (-9.9f, -3.2f);
            var said = Unread ? "Reading your other games" : _sights.Length == 1 ? "There's no other game" : One ? "None of your games can take it" : "None of your games can take them";
            d.SayAt(said, wheel.At(DiscRim + 24, (none0 + none1) / 2), (none0 + none1) / 2, Soft, size: ChipArt.Measure(said, 24) < w - DiscRim - 60 ? 24 : 16);
            return;
        }
        d.SayAt(One ? "These can take it" : "These can take them", wheel.At(DiscRim + 18, -9.5f), -9.5f, T.Best);
        // Four in sight; more than that are with all the games.
        var shown = takers.Count > 4 ? 3 : takers.Count;
        const float first = -7.4f;
        var step = (Half - 0.4f - first) / 4;
        for (var i = 0; i < shown; i++) TouchTaker(a, wheel, takers[i], i, first + i * step + 0.25f, first + (i + 1) * step - 0.25f, w);
        if (shown == takers.Count) return;
        var (more0, more1) = (first + 3 * step + 0.25f, first + 4 * step - 0.25f);
        var shape = wheel.Slice(DiscRim + 10, w + 80, more0, more1, 2);
        d.Plate(shape, DialPlate.Cold);
        var turned = (more0 + more1) / 2;
        d.SayAt($"{takers.Count - 3} more", wheel.At(DiscRim + 58, turned), turned, T.ColdInk);
        a.Hit(shape, () => Over(Face.Games));
    }

    private void TouchTaker(TouchArt a, DialWheel wheel, int place, int i, float from, float to, float w)
    {
        var (d, sight) = (a.A, _sights[place]);
        var middle = (from + to) / 2;
        var shape = wheel.Slice(DiscRim + 10, w + 80, from, to, 2);
        d.Plate(shape, DialPlate.Cold);
        a.Hit(shape, () => Go(place, 1));
        if (sight.Icon is { } icon) d.PictureAt(icon, wheel.At(DiscRim + 34, middle), middle, 28);
        var going = sight.Read!.Going.Count;
        var (name, size) = TouchArt.Sized(Short(sight.Place.Name, 180, 12), 180);
        d.SayAt(name, wheel.At(DiscRim + 58, middle), middle, T.ColdInk, size: size);
        var who = going < Count ? $"Takes {going} of {Count}" : sight.Place.Who;
        var column = DiscRim + 70 + ChipArt.Measure(name, size);
        d.SayAt(ChipArt.Fit(who, w - 20 - column), wheel.At(column, middle), middle, Soft);
    }

    // ── Where they go, under the right thumb ───────────────────────────────

    private void TouchThere(TouchArt a)
    {
        var (p, d, w) = (a.P, a.A, a.P.Width);
        var place = Here.Place;
        var several = _sights.Length > 1;
        // Its name opens every game.
        var room = several ? 156f : 170;
        var (name, size) = TouchArt.Sized(Short(place.Name, room, 12), room);
        var left = w - ChipArt.Measure(name, size) - (several ? 90 : 62) - (Here.Icon is null ? -28 : 0);
        var head = Docked(p, left, 3, 45);
        d.Plate(head, Here.Barred ? DialPlate.Rest : DialPlate.Gloss, shadow: !Here.Barred);
        var x = left + 11;
        if (Here.Icon is { } icon) { Picture(d, icon, new(x + 14, 24), 0, 28, Here.Barred); x += 35; }
        else x += 7;
        d.Text(name, x, 25, T.Ink, size, shade: Here.Barred ? T.Shade : SaveDial.Under);
        if (several)
        {
            for (var i = 0; i < 9; i++) d.Rect(w - 32 + i % 3 * 7, 16 + i / 3 * 6, w - 27 + i % 3 * 7, 20 + i / 3 * 6, T.Light ? T.Ink : T.ColdInk);
            a.Hit(head, () => Over(Face.Games));
        }
        if (place.Who.Length > 0)
        {
            var who = ChipArt.Fit(place.Who, 190);
            d.Plate(Docked(p, w - ChipArt.Measure(who) - 26, 49, 66), DialPlate.Flat(T.Dark));
            d.Text(who, w - 8, 58, T.Value, align: SKTextAlign.Right, shade: T.Shade);
        }
        if (Here.Barred || Here.Check is null) return;

        var y = 70f;
        var now = Now;
        if (now is { After: { } after } && (after.Legal is not null || Here.Read is { Judged: false, Judges: true }))
        {
            Judging(a, Docked(p, w - 82, y, y + 42), w - 36, y + 21, after.Legal, () => Check(after, place.Name));
            y += 45;
        }
        if (now is not null)
        {
            var changes = now.Lines.Count(line => !line.Kept);
            a.Button(Docked(p, w - 82, y, y + 42), now.Goes ? changes switch { 0 => "All kept", 1 => "1 change", _ => $"{changes} changes" } : "Why not", null, () => Over(Face.Changes));
        }

        // How they go and where they land, then off they go.
        var (y0, y1) = (p.Height - 95, p.Height - 53);
        if (Here.Place.Caution is { } caution)
        {
            var told = ChipArt.Fit($"{caution}.", 270);
            d.Plate(Docked(p, w - ChipArt.Measure(told) - 26, y0 - 20, y0 - 3), DialPlate.Flat(T.Dark));
            d.Text(told, w - 8, y0 - 11, T.Best, align: SKTextAlign.Right, shade: T.Shade);
        }
        if (_r.MayCopy)
        {
            a.Button(Leaning(w - (_copy ? 288 : 212), w - (_copy ? 214 : 138), y0, y1), _copy ? "Send" : "Copy", null, Swap);
            a.Button(Leaning(w - (_copy ? 212 : 288), w - (_copy ? 138 : 214), y0, y1), _copy ? "Copy" : "Send", null, null, TouchLook.Lit);
        }
        if (PlaceText() is { } lands)
        {
            var shape = Docked(p, w - 134, y0, y1);
            d.Plate(shape, MayPlace ? DialPlate.Cold : DialPlate.Flat(T.Dark));
            SaveDial.Icon(d, "boxes", w - 104, y0 + 21, MayPlace ? T.ColdInk : Soft, 1);
            d.Text(lands.Box, w - 86, y0 + 14, T.Ink, shade: T.Shade);
            d.Text(lands.Slot, w - 86, y0 + 29, Soft, shade: T.Shade);
            if (MayPlace) a.Hit(shape, OpenSlot);
        }
        var ready = Here is { Stale: false, Read.Going.Count: > 0 };
        a.Button(Docked(p, w - 275, p.Height - 48, p.Height - 6), TouchGo(), _copy ? "px_copy" : "px_send", ready ? Off : null, ready ? TouchLook.Lit : TouchLook.Off, 24);
    }

    /// <summary>What the main plate says. A question follows when something would be lost: it needn't warn by itself.</summary>
    private string TouchGo()
    {
        if (!One || _copy) return GoText() ?? "";
        if (Anyway && !Asks) return "Send anyway";
        var whole = Here.Place.Backup ? "Send to the backup" : $"Send to {Here.Place.Name}";
        return ChipArt.Measure(whole, 24) > 226 ? "Send it" : whole;
    }

    // ── The question ───────────────────────────────────────────────────────

    /// <summary>What it takes away, asked past the disc's own rim: the safe answer lies where the thumb rests.</summary>
    private void TouchAsk(TouchArt a)
    {
        a.Cover(0.69f);
        var (p, d, w, h) = (a.P, a.A, a.P.Width, a.P.Height);
        var wheel = Disc(p);
        float X(float y, float more = 0) => DiscX + MathF.Sqrt(MathF.Max(0, (DiscRim + 3) * (DiscRim + 3) - (y - wheel.Y) * (y - wheel.Y))) + more;
        TouchWho(a, asked: true, room: MathF.Min(168, X(4) - 90));
        DialPoint[] Beside(float more, float right, float top, float bottom, float round = 0) => TouchPage.Band(y => X(y, more), _ => right, top, bottom, round);
        d.Plate(Beside(-9, w + 2, -2, h + 2), DialPlate.Flat(T.Shade));
        d.Plate(Beside(-2, w + 2, -2, h + 2), DialPlate.Flat(T.Rim));
        var ground = PksmPaint.Mix(T.Page, T.Panel, 0.35f);
        d.Plate(Beside(1, w + 2, -2, h + 2), DialPlate.Flat(ground));
        if (Here.Read is not { } read) return;

        // A taller page spreads it out.
        var more = MathF.Max(0, h - 360);
        var y = 34 + more * 0.12f;
        var going = read.Going;
        var name = One ? NameOf(0) : going.Count == Count ? Count == 2 ? "both" : $"all {Count}" : $"{going.Count} of {Count}";
        var (title, large) = TouchArt.Sized($"Send {name} to {(Here.Place.Backup ? $"the {Here.Place.Name} backup" : Here.Place.Name)}?", w - 14 - X(y, 34), 36);
        d.Text(title, X(y, 34), y, T.Rim, large, shade: T.Shade);
        var illegal = going.Count(one => one.After?.Legal == false && _before[one.Index]?.Legal != false);
        var under = illegal > 0 ? One ? "It won't be legal there." : illegal == going.Count ? "They won't be legal there." : $"{illegal} won't be legal there." : "";
        if (Count > going.Count) under = $"{Count - going.Count} can't go. {under}".Trim();
        y += 38;
        if (under.Length > 0)
        {
            var (words, size) = TouchArt.Sized(under, w - 14 - X(y, 24));
            d.Text(words, X(y, 24), y, T.Rim, size, shade: T.Shade);
        }
        var foot = h - 18;
        var may = _r.MayCopy;
        var top = under.Length > 0 ? y + 26 : y - 6;
        var bottom = foot - 92 - (may ? 50 : 8);
        d.Plate(Beside(1, w + 2, top, bottom), DialPlate.Flat(T.Dark));
        if (One) TouchLosses(a, X, $"{NameOf(0)} loses", Losses(going[0]), top, bottom);
        else TouchLosers(a, X, going, top, bottom);

        if (may)
        {
            var (y0, y1) = (foot - 92 - 46, foot - 92 - 4);
            var said = One ? $"Copy instead, and {NameOf(0)} stays in {_r.From} as it is." : $"Copy instead, and they stay in {_r.From} as they are.";
            var room = w - 20 - X((y0 + y1) / 2, 44);
            if (ChipArt.Measure(said) > room) said = "Copy instead";
            var shape = TouchPage.Band(v => X(v, 14), v => X(v, 14) + 46 + ChipArt.Measure(said), y0, y1);
            d.Plate(shape, DialPlate.Cold);
            var m = (y0 + y1) / 2;
            SaveDial.Icon(d, "px_copy", X(m, 30), m, T.Best, 1);
            d.Text(said, X(m, 44), m + 1, T.Best, shade: T.Shade);
            a.Hit(shape, () => { Close(); if (!_copy) Swap(); });
        }

        var (from, to) = (foot - 92, (float)foot);
        // Both answers keep the disc's slope at that height.
        float Between(float v) => X(v) - X(from) + 520 + (w - 800) * 0.5f;
        a.Button(TouchPage.Band(v => X(v, 14), Between, from, to), "Send anyway", "px_send", Go, _dare ? TouchLook.Lit : TouchLook.Cold, 24);
        a.Button(TouchPage.Band(v => Between(v) + 6, _ => w - 6, from, to), One && StayText() is { Length: < 26 } stay ? stay : One ? "Keep it" : StayText(), null, Close, _dare ? TouchLook.Cold : TouchLook.Lit, 24);
    }

    /// <summary>Everything one of them would lose, each on a plate of its own: large when they are few, all of them in any case.</summary>
    private void TouchLosses(TouchArt a, Func<float, float, float> x, string head, List<Loss> all, float top, float bottom)
    {
        var (d, w) = (a.A, a.P.Width);
        d.Text(head, x(top + 13, 18), top + 13, TouchArt.Soft, shade: T.Shade);
        var y = top + 24;
        var (plain, told) = (all.Where(loss => !loss.Sentence).ToList(), all.Where(loss => loss.Sentence).ToList());
        var room = bottom - y - 4;
        var lines = told.Sum(loss => TouchArt.Words(loss.Name, w - 40 - x(top + 60, 16), 3).Count);
        var forTold = told.Count == 0 ? 0 : lines * 14 + told.Count * 5;
        var across = plain.Count <= 4 ? 2 : plain.Count <= 9 ? 3 : 4;
        var rows = (plain.Count + across - 1) / across;
        var tall = rows == 0 ? 0 : MathF.Min((plain.Count <= 4 ? 44 : 32) + MathF.Max(0, a.P.Height - 360) * 0.06f, MathF.Floor((room - forTold) / rows) - 4);
        var large = tall >= 30;
        var edge = w - 12;
        for (var i = 0; i < plain.Count; i++)
        {
            var (loss, row, column) = (plain[i], i / across, i % across);
            var (y0, y1) = (y + row * (tall + 4), y + row * (tall + 4) + tall);
            var m = (y0 + y1) / 2;
            float Edge(int k) => x(m, 16) + (edge - x(m, 16) + 4) * k / across;
            var (l, r) = (Edge(column), Edge(column + 1) - 4);
            var typed = TypeFacts.IsValid(loss.Type);
            d.Plate(TouchPage.Band(v => column == 0 ? x(v, 16) : l, _ => r, y0, y1, 1), Rimless(typed ? Typed(loss.Type) : TouchArt.Danger));
            var at = l + (large ? 22 : 9);
            if (typed) { d.Rect(l + 5, y0 + 2, l + 9, y1 - 2, Mark(loss.Type, true)); at = l + (large ? 20 : 14); }
            else if (loss.Item is { } item && ChipItems.Of(item, a.Board.Arrived) is { } art)
            {
                var small = large ? 3f : 2;
                d.Picture(art.Image, art.Drawn, l + (large ? 22 : 15), m, small, standing: false);
                at = l + (large ? 44 : 29);
            }
            if (loss.Kind.Length > 0) { d.Text(loss.Kind, at, m + 1, TouchArt.DangerInk, shade: T.Shade); at += ChipArt.Measure(loss.Kind) + 8; }
            var (text, size) = TouchArt.Sized(loss.Name, r - 8 - at, large ? 24 : 12);
            d.Text(text, at, m + 1, T.Ink, size, shade: T.Shade);
        }
        y += rows * (tall + 4);
        foreach (var loss in told)
        {
            foreach (var line in TouchArt.Words(loss.Name, w - 40 - x(top + 60, 16), 3))
            {
                d.Text(line, x(y + 8, 18), y + 8, T.Ink, shade: T.Shade);
                y += 14;
            }
            y += 5;
        }
    }

    /// <summary>Of several: who loses something, and what.</summary>
    private void TouchLosers(TouchArt a, Func<float, float, float> x, IReadOnlyList<Arrival> going, float top, float bottom)
    {
        var (d, w) = (a.A, a.P.Width);
        var losers = going.Select(one => (one.Index, Losses: Losses(one))).Where(one => one.Losses.Count > 0).ToList();
        d.Text(losers.Count == going.Count ? going.Count == 2 ? "Both lose something" : "All of them lose something" : losers.Count == 1 ? "1 loses something" : $"{losers.Count} lose something",
            x(top + 13, 18), top + 13, TouchArt.Soft, shade: T.Shade);
        // Everything each one loses is told whole, on as many lines as that takes.
        var (left, right) = (DiscX + DiscRim + 3 + 14, w - 6);
        var room = right - TouchList.ThumbRoom - left - 122 - 14;
        var told = losers.Select(one => TouchArt.Words(string.Join(", ", one.Losses.Select(loss => loss.Kind.Length > 0 ? $"{loss.Kind} {loss.Name}" : loss.Name.TrimEnd('.'))), room, 6)).ToList();
        var edges = new List<float> { 0 };
        foreach (var lines in told) edges.Add(edges[^1] + Math.Max(24, lines.Count * 14 + 10) + 3);
        // The rim's bend here is the disc's: the list's own is close to it.
        var from = top + 24;
        (_lines ??= new(Host.Dispatcher)).Paint(a, new(left, right, from, bottom - 4, losers.Count, 27, i => (losers[i].Index, _at, _stamp), (b, i, y) =>
        {
            var tall = edges[i + 1] - edges[i] - 3;
            b.A.Plate(b.P.Bent(left, right - TouchList.ThumbRoom, y, y + tall, 1), Rimless(TouchArt.Danger));
            var line = y + tall / 2 - (told[i].Count - 1) * 7;
            var at = left + b.P.E(y + tall / 2) + 10;
            b.A.Text(ChipArt.Fit(NameOf(losers[i].Index), 108), at, y + tall / 2 + 1, T.Ink, shade: T.Shade);
            foreach (var words in told[i]) { b.A.Text(words, at + 116, line + 1, TouchArt.DangerInk, shade: T.Shade); line += 14; }
        }) { Edges = edges, Tail = 0 });
    }
}
