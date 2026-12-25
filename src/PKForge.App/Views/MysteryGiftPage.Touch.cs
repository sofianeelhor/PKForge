using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>
/// Mystery Gift for two thumbs: the same ribbon, wider, without its key bar. The left thumb turns it (its rail at the
/// edge, or the turns themselves); what can be done stands at the foot of the gift's own ribbon, under the right one.
/// </summary>
internal sealed partial class MysteryGiftPage
{
    private bool _touch = TouchMode.On;
    // The last press was a pad's: its cursor shows.
    private bool _byPad;
    // What the plates do changed then: a touch meant for what was there before does nothing.
    private long _changedAt;
    private (long At, SKPoint Where, View Seen) _lastTap;

    private const float HeadWide = 52, NavV = 79, MainV = 379;

    /// <summary>How many turns more than on a phone lie over the chosen one: the plates above them go up as much.</summary>
    private int Rise(GiftCloth g) => (int)MathF.Floor((g.Down + 5) / Pitch);
    /// <summary>Where the plates over the ribbon lie; and at the foot of the gift's own.</summary>
    private float Nav(GiftCloth g) => NavV - Pitch * Rise(g);
    private static float Low(GiftCloth g, float v) => v + g.Down;
    /// <summary>What a screen wider than a phone's gives the ribbon.</summary>
    private static float Wider(GiftCloth g) => Math.Max(0, g.Extra - 160);
    private static float PlaceWide(GiftCloth g) => 50 + Wider(g) / 10;

    /// <summary>Every turn around the white one, the farthest first.</summary>
    private int[] TurnsAround(GiftCloth g) => [.. Enumerable.Range(-2 - Rise(g), 7 + Rise(g) + (int)MathF.Ceiling(g.Down / Pitch)).Where(j => j != 0).OrderByDescending(Math.Abs)];

    private void Restyle()
    {
        (_touch, _byPad, _aimed) = (TouchMode.On, false, null);
        _finger.Drop();
        _rows.Stop();
        Finish();
        Halt();
        // A turn does not carry as many gifts.
        foreach (var shelf in new[] { _own, _shelf }.Distinct())
        {
            shelf.Spool = new Spool(shelf.Spool.Page) { Loose = shelf.Spool.Loose };
            Aim(shelf, shelf.Index);
        }
        _wanted = _column;
        _canvas.InvalidateSurface();
    }

    // ── What a finger can touch ────────────────────────────────────────────

    /// <summary>A place that answers, on the screen or lying on the ribbon, where its sides lean as a plate's do.</summary>
    private readonly record struct Reach(SKRect Area, bool Lean, Action Act)
    {
        public bool Holds(GiftCloth g, SKPoint device)
        {
            if (!Lean) return Area.Contains(g.Flat(device));
            var at = g.Lean(device);
            return Area.Contains(at.X - (at.Y - Area.MidY) * GiftCloth.Slope, at.Y);
        }
    }

    private readonly List<Reach> _touches = [];
    // What was under the finger as it came down, whatever is there as it lifts.
    private Action? _aimed;
    // How far from the middle of the rail's thumb the finger took it.
    private float _grab;

    private Action? Under(SKPoint device)
    {
        for (var i = _touches.Count - 1; i >= 0; i--)
            if (_touches[i].Holds(_cloth, device)) return _touches[i].Act;
        return null;
    }

    private void Answer(SKRect area, Action? act, bool lean = true)
    {
        if (act is not null) _touches.Add(new(area, lean, act));
    }

    /// <summary>The finger is on this one, and lifting it there would act.</summary>
    private bool Pressed(GiftCloth g, SKRect area, bool lean = true) =>
        _motion is null && _aimed is not null && _finger.Pressed is { } at && new Reach(area, lean, _aimed).Holds(g, at);

    /// <summary>The ribbon under the finger: how many turns it has, which one is white, and whether it goes round.</summary>
    private (int Turns, int At, bool Endless) Ring => Seen switch
    {
        View.InSave => (KeptTurns, _kept / KeptPerTurn, KeptTurns > 1),
        View.Numbers => (NumberTurns, _number / NumbersPerTurn, false),
        _ => (_shelf.Spool.Turns.Count, _shelf.Spool.Turns.Count == 0 ? 0 : TurnOf(_shelf), _shelf.Spool.Endless),
    };

    private int KeptTurns => (_cards.Count + KeptPerTurn - 1) / KeptPerTurn;
    private int NumberTurns => (_flagged.Count + NumbersPerTurn - 1) / NumbersPerTurn;

    /// <summary>That turn is the white one.</summary>
    private void Lie(int turn)
    {
        switch (Seen)
        {
            case View.InSave: _kept = Math.Clamp((turn % KeptTurns + KeptTurns) % KeptTurns * KeptPerTurn + _kept % KeptPerTurn, 0, _cards.Count - 1); break;
            case View.Numbers: _number = Math.Clamp(turn * NumbersPerTurn + _number % NumbersPerTurn, 0, _flagged.Count - 1); break;
            default: Aim(_shelf, IndexAt(_shelf.Spool, turn, _wanted)); break;
        }
    }

    /// <summary>The cursor went <paramref name="by"/> turns away: the ribbon follows.</summary>
    private void RollBy(int by)
    {
        if (by == 0) return;
        var left = Spin + _pull;
        Halt();
        if (!MotionSetting.Any) return;
        _spun = Math.Clamp(left - by, -14, 14);
        _spunMs = Math.Abs(_spun) < 1.6f ? 260 : 560;
        _spunAt = Environment.TickCount64;
        Hurry();
    }

    private void Fingered(SKTouchEventArgs args)
    {
        if (_busy || _closed) { LetGo(); return; }
        var held = _finger.Pressed is not null || _finger.Moving;
        var result = _finger.Handle(_canvas, args);
        var rolls = Seen is View.Database or View.InSave or View.Numbers && _asking is null && Ring.Turns > 1;
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed is { } at && (!held || result == FingerResult.Cancelled))
        {
            (_byPad, _sideways, _aimed) = (false, null, null);
            _onThreads = rolls && _motion is null && OnRail(at);
            // A finger on a ribbon still running stops it: that touch chooses nothing.
            _caught = rolls && _motion is null && !_onThreads && _running && Spin != 0;
            if (_caught) Pull(0);
            else if (_onThreads) ToRail(at);
            else if (_motion is null) _aimed = Under(at);
            _canvas.InvalidateSurface();
            return;
        }
        var down = _finger.Pressed is not null || _finger.Moving;
        if (_onThreads)
        {
            if (rolls && down) ToRail(_finger.At);
            _onThreads = down;
            _canvas.InvalidateSurface();
            return;
        }
        switch (result)
        {
            case FingerResult.None when down: return;
            case FingerResult.Drag:
                if (_aimed is not null) _canvas.InvalidateSurface();
                _aimed = null;
                _sideways ??= Math.Abs(_finger.At.X - _finger.Start.X) > Math.Abs(_finger.At.Y - _finger.Start.Y);
                if (!rolls || (_sideways == true && !_caught)) return;
                // It follows at once, even while it still winds on.
                if (_motion is not null) Finish();
                Pull(-_finger.Delta.Y / _cloth.Unit / Pitch);
                return;
            case FingerResult.SwipeLeft or FingerResult.SwipeRight when _sideways == true && !_caught && _motion is null && _asking is null && Seen is View.Database or View.Card or View.InSave or View.Numbers:
                Do(result == FingerResult.SwipeLeft ? PadButton.R : PadButton.L);
                _canvas.InvalidateSurface();
                return;
        }
        if (down) return;
        if (_pull != 0) Unhand(result == FingerResult.Cancelled ? 0 : -_finger.Speed.Y / _cloth.Unit / Pitch);
        var act = _aimed;
        _aimed = null;
        if (result == FingerResult.Tap && !_caught) Touched(act);
        _canvas.InvalidateSurface();
    }

    /// <summary>For what writes, or lies where something else just was: only once it has been there to see.</summary>
    private Action Settled(Action act) => () => { if (Environment.TickCount64 - _changedAt > 420) act(); };

    private void Touched(Action? act)
    {
        // The second half of a double tap, on the page the first one opened, is no answer to it; going back twice is.
        var (last, now) = (_lastTap, (At: Environment.TickCount64, Where: _finger.Start, Seen));
        _lastTap = now;
        if (last.Seen != Seen && !BackPlate.Contains(_cloth.Flat(now.Where)) && now.At - last.At < 400 && SKPoint.Distance(last.Where, now.Where) < 30 * _cloth.Unit)
        {
            _lastTap = last;
            if (Seen != View.Reception || _motion is not null) Do(PadButton.R3);
            return;
        }
        if (_motion is not null)
        {
            // While the save is being written, or before what was received is shown, a tap only skips. A card's
            // plates come up right where it was touched, and one of them writes: a second tap there is no answer.
            var skips = Seen is View.Reception or View.Card;
            Do(PadButton.R3);
            if (skips || Seen == View.Card || _busy || _closed) return;
            _cloth.Lay(g => { _touches.Clear(); Still(g); });
            act = Under(_finger.Start);
        }
        if (act is not null) act();
        else if (Seen == View.Reception) Do(PadButton.A);
    }

    /// <summary>The rest of the touch does nothing.</summary>
    private void LetGo()
    {
        _finger.Drop();
        (_aimed, _onThreads) = (null, false);
        if (_pull != 0) Unhand(0);
    }

    /// <summary>The phone's own Back is no key: no cursor comes with it.</summary>
    public bool OnSystemBack()
    {
        if (!_touch) return OnPadButton(PadButton.B);
        LetGo();
        return Do(PadButton.B);
    }

    // ── The rail ───────────────────────────────────────────────────────────

    private float RailTop(GiftCloth g) => Nav(g) + 21;
    private static float RailFoot(GiftCloth g) => Low(g, 326);

    private bool OnRail(SKPoint device)
    {
        if (_threads.Turns < 2) return false;
        var at = _cloth.Lean(device);
        if (at.X > 44 || at.Y < RailTop(_cloth) - 27 || at.Y > RailFoot(_cloth) + 27) return false;
        // Taken where it was touched, or brought there at once.
        var (turns, here, _) = Ring;
        var thumb = RailTop(_cloth) + (here + 0.5f) * (RailFoot(_cloth) - RailTop(_cloth)) / turns;
        _grab = Math.Abs(at.Y - thumb) <= 25 ? at.Y - thumb : 0;
        return true;
    }

    private void ToRail(SKPoint device)
    {
        var (turns, here, _) = Ring;
        var (top, foot) = (RailTop(_cloth), RailFoot(_cloth));
        var to = (int)Math.Clamp(MathF.Floor((_cloth.Lean(device).Y - _grab - top) / (foot - top) * turns), 0, turns - 1);
        if (to == here) return;
        if (Seen == View.Database) { GoTo(to, 0); return; }
        _told = null;
        Lie(to);
        RollBy(to - here);
    }

    /// <summary>The whole ribbon at the left edge, a thread a turn; the white one is held by the thumb.</summary>
    private void Rail(GiftCloth g, int turns, int at, Func<int, SKColor> dye)
    {
        g.On(GiftPlane.Lean);
        _threads = (default, turns);
        if (turns < 2) return;
        var (top, foot) = (RailTop(g), RailFoot(g));
        var step = (foot - top) / turns;
        var gap = step >= 6 ? 2 : step >= 3 ? 1 : 0;
        g.Rect(11, top - 4, 35, foot + 4, Dark.WithAlpha(170));
        for (var i = 0; i < turns; i++) g.Rect(14, top + i * step, 32, top + (i + 1) * step - gap, Mix(dye(i), White, Math.Abs(i - at) < 4 ? 0.4f : 0.12f));
        var y = MathF.Round(top + (at + 0.5f) * step);
        g.Rect(11, y - 25, 35, y + 25, Dark);
        g.Rect(12, y - 23, 34, y + 23, White);
        g.Rect(13, y - 22, 33, y + 22, _onThreads ? White : GiftPlate.Lit.Foot);
        foreach (var q in new[] { -5, 0, 5 }) g.Rect(17, y + q, 29, y + q + 1, Level);
    }

    // ── Plates ─────────────────────────────────────────────────────────────

    /// <summary>A plate on the ribbon's slope, and what a touch on it does.</summary>
    private void Plate(GiftCloth g, float x, float wide, float v, float tall, GiftPlate look, Action? act)
    {
        var area = new SKRect(x, v - tall / 2, x + wide, v + tall / 2);
        g.Plate(area.Left, area.Right, area.Top, area.Bottom, look);
        if (act is null) return;
        if (Pressed(g, area))
        {
            var k = tall * GiftCloth.Slope / 2;
            g.Poly(Mix(look.Top, White, 0.5f).WithAlpha(0x60), P(area.Left - k, area.Top), P(area.Right - k, area.Top), P(area.Right + k, area.Bottom), P(area.Left + k, area.Bottom));
        }
        // Never less than a finger, nor over its neighbour.
        area.Inflate(1.5f, Math.Max(1.5f, (45 - tall) / 2));
        Answer(area, act);
    }

    /// <summary>A plate with its picture and its word.</summary>
    private void Tool(GiftCloth g, float x, float wide, float v, string icon, string word, Action? act, GiftPlate? look = null, float tall = 42)
    {
        look ??= act is null && _asking is null ? GiftPlate.Off : GiftPlate.Cold;
        Plate(g, x, wide, v, tall, look, act);
        word = GiftCloth.Cut(word, wide - 33);
        var at = x + (wide - GiftCloth.Wide(word) - 23) / 2;
        g.Symbol(icon, at + 8, v, look.Tint);
        g.Text(at + 23, v, word, look.Ink);
    }

    /// <summary>The page's main act, at the foot of the gift's own ribbon: white, with where it leads under it.</summary>
    private void Main(GiftCloth g, string? icon, string word, string under, Action? act)
    {
        var v = Low(g, MainV);
        var x = Cross(g, v) + 12;
        const float wide = 184;
        var look = act is null ? GiftPlate.Off : GiftPlate.Lit;
        Plate(g, x, wide, v, 48, look, act);
        var line = under.Length > 0 ? v - 6 : v;
        var size = GiftCloth.Wide(word, 6) + (icon is null ? 0 : 26) <= wide - 16 ? 6 : 3;
        var at = x + (wide - GiftCloth.Wide(word, size) - (icon is null ? 0 : 26)) / 2;
        if (icon is not null)
        {
            g.Symbol(icon, at + 8, line - 1, look.Tint);
            at += 26;
        }
        g.Text(at, line, word, look.Ink, size);
        g.Text(x + wide / 2 + 1, v + 14, GiftCloth.Cut(under, wide - 16), act is null ? look.Ink : Level, align: SKTextAlign.Center);
    }

    private void Chevrons(GiftCloth g, float x, float v, int way, Action act)
    {
        Plate(g, x, 44, v, 42, GiftPlate.Cold, act);
        foreach (var j in new[] { -4, 5 })
            g.Stitches(White, path =>
            {
                for (var q = -7; q <= 7; q++) path.AddRect(SKRect.Create(MathF.Round(x + 22 + way * (3.5f - Math.Abs(q)) + j - 2), v + q, 3, 1));
            });
    }

    /// <summary>On or off, as everywhere in the app, in the page's pink; <paramref name="right"/> is where it ends.</summary>
    private static void Switch(GiftCloth g, float right, float v, bool on)
    {
        var x = right - 40;
        var look = on ? new GiftPlate(new(186, 40, 108), new(150, 28, 86), new(255, 150, 196), White, White) : new GiftPlate(new(26, 10, 36), new(26, 10, 36), new(112, 92, 124), new(170, 148, 184), White);
        g.Slab(look, [P(x - 2, v - 8), P(x + 36, v - 8), P(x + 40, v + 8), P(x + 2, v + 8)], [P(x - 0.7f, v - 7), P(x + 35.2f, v - 7), P(x + 38.7f, v + 7), P(x + 2.8f, v + 7)]);
        g.Text(x + 19.5f, v, on ? "On" : "Off", look.Ink, align: SKTextAlign.Center);
    }

    private static readonly SKRect BackPlate = new(0, 0, 54, 42);

    /// <summary>The way back in the corner, in the page's own colours, and its name.</summary>
    private void TouchTitle(GiftCloth g)
    {
        g.On(GiftPlane.Flat);
        g.Slab(Pressed(g, BackPlate, lean: false) ? GiftPlate.Cold with { Top = Mix(GiftPlate.Cold.Top, White, 0.3f), Foot = Mix(GiftPlate.Cold.Foot, White, 0.3f) } : GiftPlate.Cold,
            [P(0, 0), P(50, 0), P(44, 38), P(0, 38)], [P(1, 1), P(48.8f, 1), P(43.2f, 37), P(1, 37)]);
        g.Poly(White, P(12, 19), P(22, 9), P(22, 15), P(34, 15), P(34, 23), P(22, 23), P(22, 29));
        Answer(BackPlate, () => Do(PadButton.B), lean: false);
        g.Text(62, 12, "WONDER CARDS", Soft);
        g.Text(62, 30, "Mystery Gift", White, 6);
    }

    /// <summary>What the page is about, beside its title; or what just happened, in its place.</summary>
    private void About(GiftCloth g, string name, string first = "", string second = "", float room = 220)
    {
        g.On(GiftPlane.Flat);
        const float x = 226;
        if (_told is { } told)
        {
            var (one, two) = GiftCloth.Two(told, room);
            g.Text(x, two.Length > 0 ? 14 : 21, one, Pink);
            g.Text(x, 28, two, Pink);
            return;
        }
        var notes = Math.Max(GiftCloth.Wide(first), GiftCloth.Wide(second));
        var size = GiftCloth.Wide(name, 6) + 9 + notes <= room ? 6 : 3;
        var end = g.Text(x, 21, GiftCloth.Cut(name, room - 9 - notes, size), White, size);
        g.Text(end + 9, second.Length > 0 ? 14 : 23, first, White);
        g.Text(end + 9, 28, second, Soft);
    }

    // ── The ribbon ─────────────────────────────────────────────────────────

    private void TouchScene(GiftCloth g, Spool s, float at, Look o)
    {
        Ground(g, _groundNow);
        if (s.Turns.Count == 0)
        {
            _threads = default;
            OwnRibbon(g, [Mix(Dyes[0], Dark, 0.35f)], o.Own);
            TouchTurn(g, null, 0, Sel, ChosenTall, 1, Dyes[0], o, false, false, o.Dx(0), 1, o.Front ?? ((c, v) =>
                c.Text(62, v, _shelf.Kind == ShelfKind.Received && _shelf.Query.Search.Length == 0 ? "Nothing received yet." : "No gift matches.", GiftInk.Ink, 6)));
        }
        else
        {
            var here = (int)MathF.Round(at);
            var shift = at - here;
            var still = Math.Abs(shift) < 0.06f;
            var (up, down) = (2 + Rise(g), 4 + (int)MathF.Ceiling(g.Down / Pitch));
            if (o.Dx(1) < 1) FarSide(g, s, here, shift, up, down);
            // What turns up past the plates slides under their edge.
            var over = TurnAt(-up) - TurnTall / 2;
            var turns = Enumerable.Range(-up - 1, up + down + 3).Where(j => j != 0 && j - shift > -up - 1).OrderByDescending(j => Math.Abs(j - shift)).ToArray();
            g.On(GiftPlane.Lean);
            if (still) Array.ForEach(turns, One);
            else g.Clip(new SKRect(-40, over, g.W + 40, Below(g) + 60), () => Array.ForEach(turns, One));
            var gift = o.Gift ?? s.Page.Items[still && s == _shelf.Spool ? _shelf.Index : IndexAt(s, here, _wanted)];
            if (o.Own > 0) OwnRibbon(g, Colours(gift), o.Own);
            Portrait(g, gift, PortraitX(g), PortraitFeet(g, gift), alpha: o.Mon * Math.Clamp(1 - Math.Abs(shift) * 1.6f, 0, 1));
            One(0);
            if (still && o.Facts && o.Own >= 1)
            {
                NameOn(g, gift);
                TouchUnder(g, gift, o.Open);
            }
            Rail(g, s.Turns.Count, s.Around(here), i => DyeOf(s, i));

            void One(int j)
            {
                var turn = here + j;
                var q = j - shift;
                var lit = Math.Clamp(1 - Math.Abs(q), 0, 1);
                var back = j == 0 ? o.Front : o.Back?.Invoke(j);
                if (!s.Endless && (turn < 0 || turn >= s.Turns.Count))
                {
                    // The card's facts need their turns, even where a short ribbon has none.
                    if (back is not null) TouchTurn(g, null, 0, TurnAt(q), TurnTall, 0, DyeOf(s, here), o, false, false, o.Dx(j), o.Flip(j), back);
                    return;
                }
                var pass = s.Turns[s.Around(turn)];
                var dx = o.Dx(j);
                if (dx > g.W) return;
                TouchTurn(g, s, turn, TurnAt(q), TurnTall + (ChosenTall - TurnTall) * lit, lit, DyeOf(s, turn), o,
                    cutEnd: j != 0 && back is null && (pass.Last || (!s.Endless && turn == s.Turns.Count - 1)),
                    chosen: j == 0 && still && o.Front is null && o.Live, dx, o.Flip(j), back);
            }
        }
        g.On(GiftPlane.Lean);
        o.Around?.Invoke(g);
        TouchTitle(g);
    }

    /// <summary>The far side of the ribbon; what comes in over the first turn comes in slowly.</summary>
    private void FarSide(GiftCloth g, Spool s, int at, float shift, int up, int down)
    {
        g.On(GiftPlane.Lean);
        for (var j = -up - 2; j <= down + 1; j++)
        {
            if (!s.Endless && (at + j < 0 || at + j >= s.Turns.Count - 1)) continue;
            var seen = Math.Clamp(j - shift + up + 2, 0, 1);
            if (seen <= 0) continue;
            var (a, b) = (TurnAt(j - shift), TurnAt(j + 1 - shift));
            g.Poly(Mix(DyeOf(s, at + j), Dark, 0.66f).WithAlpha((byte)(255 * seen)), P(g.W + 6, a - 19), P(g.W + 6, a + 19), P(Edge + 2, b + 15), P(Edge + 2, b - 15));
        }
    }

    /// <summary>One turn of the ribbon and the gifts on it, or what is written on its back.</summary>
    private void TouchTurn(GiftCloth g, Spool? s, int turn, float v, float tall, float lit, SKColor dye, Look o, bool cutEnd, bool chosen, float dx, float flip, Back? back)
    {
        var pass = s?.Turns[s.Around(turn)];
        if (g.Pixel) v = MathF.Round(v);
        g.On(GiftPlane.Lean, dx);
        var cloth = Mix(dye, Cloth, MathF.Pow(lit, 1.4f));
        if (back is not null && lit == 0) cloth = Mix(dye, Dark, 0.3f);
        var (wide, first) = (PlaceWide(g), Edge + (pass?.Head == true ? HeadWide : 0));
        Band(g, Edge, cutEnd ? first + wide * (pass?.Count ?? 0) + 14 : g.W + 6, v, tall * Math.Max(0.06f, flip), cloth, Mix(Mix(dye, White, 0.3f), Seam, lit), cutEnd: cutEnd);
        if (flip <= 0.9f) return;
        if (back is not null) { back(g, v); return; }
        if (s is null || pass is null) return;
        if (pass.Head) HeadOf(g, v, tall, lit, dye, s.TitleOf(pass.Group), Number(s.CountOf(pass.Group)));
        for (var i = 0; i < pass.Count; i++)
        {
            var e = s.Page.Items[pass.Start + i];
            var x = first + wide * (i + 0.5f);
            if (Got(e)) g.Symbol("art_legal", x + 19, v + 8, lit > 0.5f ? Hot : White);
            if (Lacks(e)) Gem(g, x - 17, v - tall / 2 + 10 + 3 * lit);
        }
        if (chosen) Corners(g, first + wide * (_shelf.Index - pass.Start + 0.5f), v, wide - 2, ChosenTall - 6, Hot);
        if (o.Live)
            for (var i = 0; i < pass.Count; i++)
            {
                var index = pass.Start + i;
                Answer(new SKRect(first + wide * i, v - Pitch / 2, first + wide * (i + 1), v + Pitch / 2), () => TapGift(index, turn));
            }
        g.On(GiftPlane.Flat);
        for (var i = 0; i < pass.Count; i++)
        {
            var x = first + wide * (i + 0.5f);
            Mini(g, s.Page.Items[pass.Start + i], x - dx, g.Y(x, v) - 1, bare: lit > 0.5f ? Level : null);
        }
    }

    /// <summary>Said in two short words, which a turn's start has room for.</summary>
    private static string Dated(string group) => group == "Undated" ? "No date" : group;

    /// <summary>The dark start of a turn: its group's name, on two lines if it must, and how many it has.</summary>
    private void HeadOf(GiftCloth g, float v, float tall, float lit, SKColor dye, string title, string count)
    {
        g.Rect(Edge, v - tall / 2, Edge + HeadWide, v + tall / 2, lit < 0.5f ? Mix(Mix(dye, Dark, 0.45f), GiftInk.Ink, lit) : GiftInk.Ink);
        var x = Edge + HeadWide / 2;
        const float room = 48;
        title = Dated(title);
        var (one, two) = GiftCloth.Two(GiftCloth.Wide(title) > room ? GiftArt.Initials(title) : title, room);
        var three = two.Length > 0 && count.Length > 0;
        var line = tall > 50 ? 15 : 13;
        g.Text(x, three ? v - line : count.Length > 0 || two.Length > 0 ? v - 7 : v, one, White, align: SKTextAlign.Center);
        g.Text(x, three ? v : v + 8, two, White, align: SKTextAlign.Center);
        g.Text(x, three ? v + line : v + 8, count, Soft, align: SKTextAlign.Center);
    }

    /// <summary>A touch on a gift opens its card; the ribbon brings its turn meanwhile.</summary>
    private void TouchGift(int index, int turn)
    {
        var to = _shelf.Spool.Around(turn);
        if (to == TurnOf(_shelf)) Select(index);
        else GoTo(to, Math.Sign(turn - TurnOf(_shelf)), index);
        _wanted = _column;
        OpenCard(View.Database);
    }

    /// <summary>What the card fixes, on the gift's own ribbon, over the plates at its foot.</summary>
    private void TouchUnder(GiftCloth g, WonderCardEntry e, bool open)
    {
        g.On(GiftPlane.Lean);
        var d = e.Gift.Details ?? new EventGiftDetails();
        var colours = Colours(e);
        SKColor Shade(int side) => Mix(colours[Math.Min(side, colours.Count - 1)], Dark, 0.65f);
        var v = Sel + ChosenTall / 2 + (open ? 15 : 13);
        if (e.Gift.Kind == EventGiftKind.Item)
        {
            if (open) { g.Text(Cross(g, v) + 12, v, GiftCloth.Cut(Printed(e), CrossWide - 24), White, shade: Shade(0)); TouchGames(g, e); return; }
            foreach (var item in d.Items.Take(5))
            {
                var x = Cross(g, v);
                g.Rect(x + 10, v - 7, x + CrossWide - 10, v + 7, Dark.WithAlpha(150));
                var many = $"×{item.Quantity}";
                g.Text(x + 14, v, GiftCloth.Cut(item.Name, CrossWide - 36 - GiftCloth.Wide(many)), White);
                g.Text(x + CrossWide - 14, v, many, White, align: SKTextAlign.Right);
                v += 15;
            }
            if (_shelf.Kind == ShelfKind.Received && Seen != View.InSave && _history.ReceivedAnywhereOn(e.Gift) is { } got) g.Text(Cross(g, v + 3) + 12, v + 3, "Received " + Day(got), White, shade: Shade(0));
            return;
        }
        if (!open)
        {
            var (one, two) = GiftCloth.Two(e.Title, CrossWide - 26);
            foreach (var title in new[] { one, two })
                if (title.Length > 0)
                {
                    g.Text(Cross(g, v) + 12, v, title, White, shade: Shade(0));
                    v += 14;
                }
            v += 2;
        }
        // Among the received ones, the day it came is the news.
        var came = _shelf.Kind == ShelfKind.Received && Seen == View.Database && _history.ReceivedAnywhereOn(e.Gift) is { } on ? "Received " + Day(on) : "";
        var date = open && Rise(g) > 0 ? "" : Given(e);
        var facts = new (string Icon, string Text)[]
        {
            ("px_ball", d.BallName), ("px_ability", d.FixedAbility), ("px_nature", d.FixedNature), ("px_calendar", came.Length > 0 ? "" : date),
            ("px_item", d.HeldItemName), ("art_stats", d.PerfectIvs == 0 ? "" : d.PerfectIvs == 1 ? "1 max IV" : $"{d.PerfectIvs} max IVs"),
        }.Where(f => f.Text.Length > 0).Take(open ? 6 : came.Length > 0 ? 2 : 4).ToArray();
        if (came.Length > 0) facts = [("art_gift", came), .. facts];
        var line = open ? facts.Length > 4 ? 16 : 20 : 17;
        // The second column gives way to a long name in the first, or takes what the first leaves it.
        float Split(IEnumerable<string> left, IEnumerable<string> right, float mark)
        {
            var (a, b) = (left.Select(t => GiftCloth.Wide(t)).DefaultIfEmpty().Max() + mark, right.Select(t => GiftCloth.Wide(t)).DefaultIfEmpty().Max() + mark);
            const float all = CrossWide - 14;
            return b > all - 98 ? Math.Clamp(all - b, Math.Min(98, a + 5), 98) : Math.Clamp(a + 7, 98, all - b);
        }
        var lone = came.Length > 0 ? 1 : 0;
        var second = Split(facts.Skip(lone).Where((_, i) => i % 2 == 0 && i + lone < facts.Length - 1).Select(f => f.Text), facts.Skip(lone).Where((_, i) => i % 2 == 1).Select(f => f.Text), 21);
        for (int i = 0, column = 0; i < facts.Length; i++)
        {
            var x = Cross(g, v) + 12 + column * second;
            var alone = column == 0 && (i == facts.Length - 1 || i == 0 && came.Length > 0);
            g.Symbol(facts[i].Icon, x + 8, v, Pale);
            g.Text(x + 21, v, GiftCloth.Cut(facts[i].Text, alone ? 170 : column == 0 ? second - 26 : CrossWide - 35 - second), White, shade: Shade(column));
            column = alone ? 0 : 1 - column;
            if (column == 0 || i == facts.Length - 1) v += line;
        }
        if (open) { TouchGames(g, e); return; }
        var moves = d.Moves.Take(4).ToArray();
        second = Split(moves.Where((_, i) => i % 2 == 0 && (i != moves.Length - 1)), moves.Where((_, i) => i % 2 == 1), 13);
        for (var i = 0; i < moves.Length; i++)
        {
            var x = Cross(g, v) + 14 + i % 2 * second;
            var room = i % 2 == 1 ? CrossWide - 27 - second : i == moves.Length - 1 ? 170 : second - 16;
            // A move that was searched for is the reason this gift was found.
            if (Searched(moves[i])) g.Rect(x - 4, v - 7, x + 14 + Math.Min(room, GiftCloth.Wide(moves[i])), v + 7, Hot);
            MoveLine(g, x, v, moves[i], TypeOfMove(d, i), Shade(i % 2), room);
            if (i % 2 == 1) v += 15;
        }
    }

    private void TouchGames(GiftCloth g, WonderCardEntry e) => Games(g, e, Low(g, MainV - 52), 30);
}
