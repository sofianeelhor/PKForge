using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>The window, the blades packed on its rim and the plates that hang from it.</summary>
internal sealed partial class GameCard
{
    /// <summary>Where the window ends, at the height the rim bulges most.</summary>
    private const float Window = 260;

    private static DialTone T => DialTone.Current;
    private static bool Classic => ReferenceEquals(ColorTheme.Current, ColorThemes.Default);
    private static SKColor Mix(SKColor a, SKColor b, float q) => PksmPaint.Mix(a, b, q);

    /// <summary>A label over a value on a dark plate.</summary>
    private static SKColor Label => Mix(T.Label, T.Value, 0.3f);
    /// <summary>An icon on a plate that isn't chosen.</summary>
    private static SKColor Idle => Mix(T.ColdInk, T.Label, 0.4f);
    /// <summary>The shade the closed blades are in.</summary>
    private static SKColor Dim => Classic ? new(6, 28, 68) : T.Panel;
    private static SKColor Edge => Mix(T.Line, T.ColdInk, 0.25f);

    private static float Foot(ChipArt a) => 331 + a.Page.Spare;
    private static float Roof(ChipArt a) => -a.Page.Spare - 4;
    /// <summary>On a taller screen the head goes up by half of what there is to spare.</summary>
    private static float Up(ChipArt a) => -ChipArt.Round(MathF.Max(0, a.Page.Spare) * 0.5f);

    // ── The window ─────────────────────────────────────────────────────────

    private IReadOnlyList<int> _packed = [];
    private IReadOnlyList<float> _offsets = [];
    private RestoreShelfEntry? _packedOf;

    /// <summary>How wide the packed blades stand, growing as they are first listed.</summary>
    private float Pile()
    {
        if (!ReferenceEquals(_packedOf, _shelf))
        {
            _packedOf = _shelf;
            _packed = _shelf is null ? [] : RestoreBlades.Packed(_shelf.Points);
            _offsets = _shelf is null ? [] : RestoreBlades.Offsets(_shelf.Points, _packed, DateTimeOffset.Now.Offset);
        }
        return _offsets.Count == 0 ? 0 : ChipArt.Round((_offsets[^1] + 2) * DialShapes.Settle(At("pile")));
    }

    /// <summary>Where the plates hang.</summary>
    private float Rim => Window + Pile() + 5;

    private DetectedSave? _turned;
    private int _by;

    private void PaintWindow(ChipArt a)
    {
        var pile = Pile();
        var shut = Playing("turn") && _turned is not null ? DialShapes.Settle(At("turn")) : 1;
        Keep(a, "window", (_news, pile), art => PaintWindow(art, _save, pile), new SKRect(0, -a.Page.Spare, Window + pile + 6, Foot(a)));
        if (shut >= 1 || _turned is not { } before) return;
        // The next game's picture comes over the last one's as a blade does.
        var edge = _by > 0 ? DialShapes.Between(Window, -60, shut) : DialShapes.Between(-60, Window, shut);
        a.Inside(_by > 0 ? Dial.Arc(-60, edge, Roof(a), Foot(a)) : Dial.Arc(edge, Window, Roof(a), Foot(a)), () =>
        {
            PaintPicture(a, before, Window);
            if (!_plainWindow && LeadOf(before) is { } lead && Front(lead) is { } body) StandLead(a, body, 1);
        });
        RimLine(a, edge, T.Rim, 1.4f);
    }

    private void PaintWindow(ChipArt a, DetectedSave save, float pile)
    {
        a.Inside(Dial.Arc(-60, Window, Roof(a), Foot(a) + 1), () => PaintPicture(a, save, Window));
        PaintPile(a, Window, pile);
        RimLine(a, Window, T.Rim, 1.4f);
        // The lead stands before the rim: its tail may pass over it.
        if (!_plainWindow && LeadOf(save) is { } lead && Front(lead) is { } body) StandLead(a, body, 1);
    }

    // Set while painting: a window without a banner shows its Pokémon in the middle instead of at its foot.
    private bool _plainWindow;

    /// <summary>What fills the window: the game's banner, or for a game without one the colours of who leads there.</summary>
    private void PaintPicture(ChipArt a, DetectedSave save, float width)
    {
        a.Rect(-1, Roof(a), width + 1, Foot(a) + 1, T.Panel);
        var banner = CardPictures.Banner(CardGame.Of(save), a.Page.Width, Foot(a) + a.Page.Spare, Arrived, out var none);
        _plainWindow = none;
        if (banner is not null) { Lay(a, banner, 118, width); return; }
        if (!none) return;
        a.Beams(y => Dial.E(y) - 10, Roof(a), Foot(a), Spread(width + 10), ColoursOf(save), .6f, 0, 1);
        if (LeadOf(save) is { } lead && Front(lead) is { } body)
        {
            var step = body.Step(width - 44, 290, 10);
            a.Body(body, new SKPoint((width - 40) / 2, Foot(a)), step);
        }
        else if (LeadOf(save) is null)
        {
            if (CardPictures.Logo(CardGame.Of(save), 200, 150, Arrived, out var plain) is { } logo) logo.Middle(a, (width - 34) / 2, 150);
            else if (plain) CoverOf(a, save, 132, (width - 34) / 2, 160);
        }
    }

    /// <summary>A banner so that its subject stands at a place, never past its own ends.</summary>
    private static void Lay(ChipArt a, CardPicture banner, float at, float width) =>
        banner.Draw(a, Math.Clamp(at - banner.Width * banner.Focus, MathF.Min(0, width - banner.Width), 0), -a.Page.Spare - (banner.Height - Foot(a) - a.Page.Spare) / 2);

    private static (float X, float Width, float Height, int Type)[] Spread(float width)
    {
        var k = width / 200;
        return [(6 * k, 34 * k, 1.25f, 1), (48 * k, 9 * k, .95f, 1), (64 * k, 40 * k, 1.15f, 2), (112 * k, 9 * k, .85f, 2), (128 * k, 46 * k, 1.3f, 1), (184 * k, 10 * k, 1, 2), (200 * k, 40 * k, 1.2f, 1)];
    }

    /// <summary>The types of who leads a save, as colours; its console's when nobody does.</summary>
    private static SKColor[] ColoursOf(DetectedSave save)
    {
        if (LeadOf(save) is not { } lead) return [PlasticOf(save)];
        SKColor[] types = [.. HabitatCatalog.TypesFor(lead.Species, lead.Form).Where(type => type > 0).Distinct().Select(type => InfoKit.TypeColor(type - 1).ToSKColor())];
        return types.Length > 0 ? types : [PlasticOf(save)];
    }

    private static SpriteLook? LeadOf(DetectedSave save) => save.Lead;

    private static void StandLead(ChipArt a, DialBody body, float left)
    {
        var step = body.Step(244, 262, 7);
        a.Body(body, new SKPoint(left + body.Drawn.Width * step / 6, Foot(a)), step);
    }

    // ── The packed blades ──────────────────────────────────────────────────

    /// <summary>A line along a curve of the rim.</summary>
    private static void RimLine(ChipArt a, float k, SKColor ink, float width)
    {
        using var path = new SKPath();
        var (top, foot) = (Roof(a), Foot(a) + 1);
        for (var i = 0; i <= 40; i++)
        {
            var y = top + (foot - top) * i / 40;
            if (i == 0) path.MoveTo(k + Dial.E(y), y); else path.LineTo(k + Dial.E(y), y);
        }
        a.Outline(path, ink, width);
    }

    /// <summary>
    /// The game's past seen from its edge: a thin blade a point, each with its lit edge, the kept
    /// ones in ice, a dark gap between two days.
    /// </summary>
    private void PaintPile(ChipArt a, float k, float wide)
    {
        if (_offsets.Count == 0 || _shelf is null || wide <= 0) return;
        var (roof, foot) = ((int)MathF.Floor(Roof(a)), (int)Foot(a));
        var (lit0, lit1) = Classic ? ((SKColor)new(74, 132, 212), (SKColor)new(38, 84, 156)) : (Mix(T.ColdTop, T.ColdInk, .32f), T.ColdTop);
        var (deep0, deep1) = Classic ? ((SKColor)new(8, 30, 72), (SKColor)new(5, 18, 46)) : (Mix(T.ColdBottom, T.Dark, .6f), T.Dark);
        var gap = Classic ? new SKColor(3, 12, 32) : Mix(T.Dark, T.Shade, .5f);
        a.Canvas.Save();
        using (var clip = DialArt.Path(Dial.Arc(k, k + wide, roof, foot))) a.Canvas.ClipPathPx(clip);
        // Rows that stand at the same place are one rectangle; the light goes down in bands.
        for (var y = roof; y < foot;)
        {
            var at = ChipArt.Round(k + Dial.E(y));
            var next = y + 1;
            while (next < foot && ChipArt.Round(k + Dial.E(next)) == at && next / 14 == y / 14) next++;
            var v = Math.Clamp((float)y / foot, 0, 1);
            var (lit, deep) = (Mix(lit0, lit1, v), Mix(deep0, deep1, v));
            for (var i = 0; i < _packed.Count; i++)
            {
                var far = i / (float)Math.Max(1, _packed.Count - 1);
                var edge = Mix(lit, T.Panel, .1f + .5f * far);
                var x = at + _offsets[i];
                if (x > at + wide) break;
                var kept = _shelf.Points[_packed[i]].Pinned;
                // Soft ribs on the pixel grid: two hard ones a pixel apart would weave a chequer where the rim leans.
                a.Rect(x, y, x + 1, next, kept ? T.Best : Mix(deep, edge, PixelArt.On ? .62f : .2f));
                a.Rect(x + 1, y, x + 2, next, kept ? T.Best : edge);
                if (i > 0 && _offsets[i] - _offsets[i - 1] > 2) a.Rect(x - 1, y, x, next, gap);
            }
            y = next;
        }
        a.Canvas.Restore();
    }

    // ── Plates ─────────────────────────────────────────────────────────────

    /// <summary>A plate hung on the rim, its left end bent as the rim is.</summary>
    private static DialPoint[] Hung(ChipArt a, float k, float top, float bottom)
    {
        var right = a.Page.Width + 20;
        // A point every so often, so that a tall one is as round as the rim.
        var steps = Math.Max(2, (int)((bottom - top) / 24));
        return
        [
            new(k + Dial.E(bottom), bottom, 4),
            .. Enumerable.Range(1, steps - 1).Select(i => bottom + (top - bottom) * i / steps).Select(y => new DialPoint(k + Dial.E(y), y)),
            new(k + Dial.E(top), top, 4), new(right, top), new(right, bottom),
        ];
    }

    /// <summary>The icons drawn a pixel high in their square.</summary>
    private static void Icon(ChipArt a, string name, float x, float y, SKColor ink) =>
        a.Icon(name, x - 40 / 3f, y - 40 / 3f + (name is "history" or "padlock" ? 1 : 0), ink, 80 / 3f);

    /// <summary>One of the plates: its icon and its word at the left, its value at the right. Returns where its icon's place begins.</summary>
    private static void Row(ChipArt a, float k, float top, float bottom, string word, string? value, string icon, bool on, float size = 16, float come = 12)
    {
        var (y, left) = ((top + bottom) / 2, k - (on ? come : 0));
        a.Plate(Hung(a, left, top, bottom), on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        var x = left + Dial.E(y) + 10;
        var ink = on ? T.Ink : T.ColdInk;
        Icon(a, icon, x + 13, y, on ? T.Ink : Idle);
        var right = a.Page.Width - 14;
        var room = right - x - 40;
        if (value is { Length: > 0 })
        {
            var large = value.All(char.IsAsciiDigit) ? 20 : 12;
            size = DialShapes.SizeFor(word, room - ChipArt.Measure(value, large) - 12, size);
            value = ChipArt.Fit(value, MathF.Max(60, room - ChipArt.Measure(word, size) - 12), large);
            a.Say(value, right, y, on ? T.Ink : T.Best, SKTextAlign.Right, large);
            room -= ChipArt.Measure(value, large) + 12;
        }
        a.Say(ChipArt.Fit(word, MathF.Max(40, room), size), x + 32, y, ink, size: size, shade: on ? Under : null);
    }

    /// <summary>The shade of words on an iced plate.</summary>
    private static SKColor Under => Classic ? new(24, 60, 120) : T.Light ? T.Shade : Mix(T.GlossBottom, SKColors.Black, .35f);

    /// <summary>On or off, said on a small leaning plate.</summary>
    private static void Switch(ChipArt a, float left, float y, bool on, bool closed = false)
    {
        var look = on ? DialShapes.Good : new DialPlate(T.Dark, T.Dark, null, 0);
        a.Plate(DialArt.Lean(left, left + 38, y - 7, y + 7, 5, 0), look, alpha: closed ? .6f : 1);
        a.Say(on ? "On" : "Off", left + 22, y, on ? DialShapes.GoodInk : Label, SKTextAlign.Center);
    }

    /// <summary>A game's cover in the plastic the player chose, as Home's shelf shows it.</summary>
    private void Worn(ChipArt a, DetectedSave save, int side, float x, float y, float border = 2)
    {
        var c = PlasticOf(save);
        var h = side / 2f + border;
        a.Plate([new(x - h, y - h, 1.5f), new(x + h, y - h, 1.5f), new(x + h, y + h, 1.5f), new(x - h, y + h, 1.5f)], new(Mix(c, SKColors.White, .2f), Mix(c, new SKColor(6, 20, 50), .25f), null, 0));
        CoverOf(a, save, side, x, y);
    }

    private void CoverOf(ChipArt a, DetectedSave save, int side, float x, float y)
    {
        if (CardPictures.Cover(CardGame.Of(save), side, Arrived, out var none) is { } cover) cover.Middle(a, x, y);
        else if (none)
        {
            var size = side >= 80 ? 80 : 16f;
            a.Icon(IsHack(save) ? "patch" : "game", x - size / 2, y - size / 2, SKColors.White, size);
        }
    }

    /// <summary>
    /// The save's name with its cover, across the rim. Its end holds the games next door, as the box's bar does.
    /// </summary>
    private void PaintHead(ChipArt a, float k, string name, bool doors)
    {
        var up = Up(a);
        var (top, bottom, mid) = (5 + up, 40 + up, 22.5f + up);
        var width = a.Page.Width;
        float L(float y) => k - 10 + Dial.E(y);
        var next = doors ? Doors() : null;
        a.Plate([new(L(top), top, 4), new(width + 20, top), new(width + 20, bottom), new(L(bottom) + 4, bottom, 4)], DialPlate.Gloss, shadow: true);
        var x = L(mid) + 18;
        Worn(a, _save, 26, x + 14, mid);
        var room = (next is null ? width - 10 : width - 106) - x - 38;
        Named(a, name, x + 37, mid, room, 28, SKTextAlign.Left);
        if (next is not { } both) return;
        var xd = width - 104;
        a.Plate([new(xd, top), new(width + 20, top), new(width + 20, bottom), new(xd + 10, bottom)], DialPlate.Cold);
        using (var cut = new SKPath()) { cut.MoveTo(xd, top); cut.LineTo(xd + 10, bottom); a.Outline(cut, T.Rim, 1.5f); }
        a.Key("L", xd + 22, mid, T.Key);
        a.Key("R", xd + 88, mid, T.Key);
        Small(both.Before, xd + 44, -1);
        Small(both.After, xd + 66, 1);
        Tap(new SKRect(xd + 6, top - 5, xd + 55, bottom + 2), () => Door(-1));
        Tap(new SKRect(xd + 55, top - 5, width + 1, bottom + 2), () => Door(1));

        void Small(DetectedSave game, float at, int by)
        {
            if (CardPictures.Cover(CardGame.Of(game), 20, Arrived, out var none) is { } cover) cover.Middle(a, at, mid);
            else if (none) a.Icon(IsHack(game) ? "patch" : "game", at - 8, mid - 8, Idle);
        }
    }

    // ── The rim's sides ────────────────────────────────────────────────────

    /// <summary>The row a side's cursor is on.</summary>
    private int RowOf(GameCardFace face) => face switch
    {
        GameCardFace.Main => Math.Min(_row, 6),
        GameCardFace.Actions => _action,
        GameCardFace.Ask => _answer + 5,
        _ => 0,
    };

    private void PaintRim(ChipArt a)
    {
        PaintWindow(a);
        if (!Playing("swap")) { PaintPlates(a, Face, null); return; }
        // The plates of one side leave to the right and those of the next come back from there.
        var t = At("swap") * 2;
        if (t < 1) PaintPlates(a, _left, i => 420 * Squared(t * 1.4f - .07f * i));
        else PaintPlates(a, Face, i => 420 * Squared(1 - (t - 1) * 1.4f + .07f * i));
    }

    /// <param name="away">How far each plate has slid off to the right; null when they are in place.</param>
    private void PaintPlates(ChipArt a, GameCardFace face, Func<int, float>? away)
    {
        switch (face)
        {
            case GameCardFace.Actions: PaintActions(a, away); break;
            case GameCardFace.Name: PaintName(a, away); break;
            case GameCardFace.Ask: PaintAsk(a, away); break;
            case GameCardFace.Changed: PaintChanged(a, away); break;
            case GameCardFace.Details: PaintDetails(a, away); break;
            default: PaintMain(a, away); break;
        }
    }

    /// <summary>Paints something slid off by a distance; not at all once it is gone.</summary>
    private static void Slid(ChipArt a, float by, Action paint)
    {
        if (by <= 0) { paint(); return; }
        if (by > a.Page.Width - Window) return;
        a.Canvas.Save();
        a.Canvas.Translate(ChipArt.Round(by), 0);
        paint();
        a.Canvas.Restore();
    }
}
