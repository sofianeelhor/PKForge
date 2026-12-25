using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The wheel, the window of the evolved one, the six numbers, and how they turn.</summary>
internal sealed partial class EvolutionWheel
{
    private static readonly DialWheel Hub = new(126, 166);

    // From the middle: the dark ring of what a way takes, the rim, the window's edge, how far the chosen
    // slice comes out, and where the window's rows begin.
    private const float Ring = 139, Rim = 162, WindowEdge = 175, Out = 186, RowEdge = 192;
    private const float WindowFoot = 212, StatsTop = 217, Half = 23;
    private const float OpenTime = 0.65f, TurnTime = 0.55f, CloseTime = 0.28f, NearTime = 0.45f;

    private int Places => Math.Max(8, _ways.Count);
    private float SliceAngle => 360f / Places;
    /// <summary>How large the middle is: the fewer the ways, the more room the Pokémon has.</summary>
    private float Deep => _ways.Count switch { 1 => 124, 2 => 96, _ => 64 };

    // The turn under way: from which way, how many places, and which of the two kept windows is the new one.
    private int _from, _steps, _side;

    // ── Inks ───────────────────────────────────────────────────────────────

    private static SKColor Mix(SKColor a, SKColor b, float t) => PksmPaint.Mix(a, b, t);

    /// <summary>A type's colour; Dark's is lit, or a way that can be taken would look switched off.</summary>
    private static SKColor TypeInk(int type) => type == 16 ? new(158, 106, 84) : SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(type));

    private static SKColor InkOf(IReadOnlyList<int> types) => TypeInk(types.Count > 0 ? types[0] : 0);

    private static SKColor[] Beams(IReadOnlyList<int> types) => [.. types.Select(type => SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(type)))];

    private static SKColor Soft => Mix(DialTone.Current.Label, DialTone.Current.Value, 0.7f);

    /// <summary>White on a coloured plate; in a light theme the page's own ink when it reads better there.</summary>
    private static SKColor On(SKColor plate) =>
        DialTone.Current.Light && ChipTone.Contrast(DialTone.Current.Ink, plate) > ChipTone.Contrast(SKColors.White, plate) ? DialTone.Current.Ink : SKColors.White;

    private static SKColor ShadeOn(SKColor plate) => On(plate) == SKColors.White ? Mix(plate, SKColors.Black, 0.55f) : DialTone.Current.Shade;

    /// <summary>A plate in a colour, sunk toward the panel: how far at its top and at its foot.</summary>
    private static DialPlate Tinted(SKColor c, float top, float bottom, float line)
    {
        var t = DialTone.Current;
        return new(Mix(c, t.Panel, top), Mix(c, t.Panel, bottom), Mix(c, t.Light ? SKColors.Black : SKColors.White, line), 1);
    }

    /// <summary>The page's line at the right of a circle, at a height.</summary>
    private static float Edge(DialWheel wheel, float radius, float y)
    {
        var dy = MathF.Max(y, -8) - wheel.Y;
        return wheel.X + MathF.Sqrt(MathF.Max(0, radius * radius - dy * dy));
    }

    // ── The page ───────────────────────────────────────────────────────────


    protected override void Paint(ChipArt a)
    {
        if (_lesson is not null || Playing("near")) { PaintLesson(a); return; }
        var way = _ways[_cursor];
        if (Playing("turn")) PaintTurn(a, At("turn"));
        else if (Playing("open")) PaintSpread(a, way, At("open"));
        else if (_leaving) PaintSpread(a, way, 0.62f * (1 - At("close")));
        else
        {
            Keep(a, "win" + _side, _cursor, art => PaintWindow(art, way), Right(a));
            Keep(a, "wheel", _cursor, art =>
            {
                PaintHub(art);
                PaintSlices(art, _cursor, 1);
                PaintTaken(art, way.Best, 0, 1);
            }, Left(a));
            Keep(a, "stats", _cursor, art => PaintStats(art, way.Best, 1), Below(a));
            Keep(a, "me", 0, PaintMe, Left(a));
            PaintAfter(a, way, 0);
        }
        if (_leaving) return;
        // The chosen slice evolves it, the others turn to it.
        for (var i = 0; i < _ways.Count; i++)
        {
            var place = i;
            var angle = Wrap((i - _cursor) * SliceAngle);
            if (i == _cursor) Tap(Hub.Slice(MathF.Min(Deep, 88), Out, -Half, Half, 0), Evolve);
            else Tap(Hub.Slice(Deep, Rim, angle - SliceAngle / 2, angle + SliceAngle / 2, 0), () => TurnTo(place));
        }
    }

    private static SKRect Left(ChipArt a) => new(0, -a.Page.Spare, Hub.X + Out + 4, 331 + a.Page.Spare);
    private static SKRect Right(ChipArt a) => new(Hub.X, -a.Page.Spare, a.Page.Width + 1, WindowFoot + 3);
    private static SKRect Below(ChipArt a) => new(Hub.X + 90, StatsTop - 5, a.Page.Width + 1, 331 + a.Page.Spare);

    // ── The wheel ──────────────────────────────────────────────────────────

    private static readonly (float, float, float, int)[] HubBeams = [(-58, 22, 1.2f, 1), (-30, 5, .9f, 2), (-18, 30, 1.2f, 2), (18, 6, 1, 1), (30, 26, 1.2f, 1)];

    private void PaintHub(ChipArt a)
    {
        var t = DialTone.Current;
        var r = Deep - 5;
        using var disc = new SKPath();
        disc.AddCircle(Hub.X, Hub.Y, r);
        a.Plate(disc, DialPlate.Flat(t.Panel));
        a.Inside(disc, () => a.Beams(y => Hub.X + Dial.E(y), Hub.Y - r, Hub.Y + r, HubBeams, Beams(_plan.Types), 0.6f, 0, r / 59));
    }

    /// <summary>The Pokémon itself, and its plate.</summary>
    private void PaintMe(ChipArt a)
    {
        var t = DialTone.Current;
        var large = Deep > 90;
        var room = large ? 186 : 2 * Deep * 0.92f;
        if (Front(_plan.Look(_plan.Species, _plan.Form)) is { } body)
            a.Body(body, new(Hub.X - (large ? 18 : 1), Hub.Y - (large ? 8 : 9)), body.Step(room, room, large ? 9 : 7), standing: false);

        var (size, most) = large ? (20f, 180f) : (12f, 118f);
        var level = $"Lv. {_plan.Level}";
        var name = _plan.Called;
        var more = _plan.Nicknamed ? $"{_plan.SpeciesName}  {level}" : level;
        var x = Hub.X - (large ? 14 : 0);
        var (y0, y1) = large ? (Hub.Y + 80, Hub.Y + 102) : (Hub.Y + 48, Hub.Y + 64);
        var gap = large ? 10 : 7;
        if (ChipArt.Measure(name, size) + ChipArt.Measure(more) + gap <= most) Plate(name, more);
        else
        {
            if (!large) (y0, y1) = (y0 - 8, y1 - 8);
            Plate(name, null);
            (y0, y1, size) = (y1 + 1, y1 + 17, 12);
            Plate(null, more);
        }

        void Plate(string? first, string? second)
        {
            var one = first is null ? 0 : ChipArt.Measure(first, size);
            var wide = one + (second is null ? 0 : ChipArt.Measure(second)) + (first is null || second is null ? 0 : gap);
            var slant = (y1 - y0) * DialShapes.BannerLean;
            var left = x - (wide + 16 + slant) / 2;
            // The other of two ways may stand just below: the plate leaves it its place.
            if (_ways.Count == 2) left = MathF.Min(left, Hub.X + 44 - wide - 16 - slant);
            a.Plate(DialArt.Lean(left, left + wide + 16, y0, y1, slant, 2.5f), DialPlate.Cold);
            var middle = (y0 + y1) / 2;
            if (first is not null) a.Say(first, left + 8 + slant / 2, middle, t.Ink, size: size);
            if (second is not null) a.Say(second, left + wide + 8 + slant / 2, middle + (large && first is not null ? 1 : 0), t.Best, SKTextAlign.Right);
        }
    }

    /// <summary>Every place but the chosen one, turned by so many places.</summary>
    /// <param name="rise">How far the slices have come out of the middle, 0 to 1.</param>
    /// <param name="bare">A way whose picture has not come back yet, by how large it is (0 to 3).</param>
    private void PaintSlices(ChipArt a, float turned, float rise, (int Way, int Step)? bare = null, (int Way, int Step)? other = null, bool all = false)
    {
        for (var i = 0; i < Places; i++)
            if (all || i != _cursor) PaintSlice(a, i < _ways.Count ? _ways[i].Best : null, Wrap((i - turned) * SliceAngle), rise);
        if (rise < 0.8f) return;
        for (var i = 0; i < _ways.Count; i++)
        {
            if (!all && i == _cursor) continue;
            var most = _ways.Count > 8 ? 2 : 3;
            if (bare is { } first && first.Way == i) most = Math.Min(most, first.Step);
            if (other is { } second && second.Way == i) most = Math.Min(most, second.Step);
            if (most > 0) PaintSmall(a, _ways[i].Best, Wrap((i - turned) * SliceAngle), most);
        }
    }

    /// <summary>One way at rest: its colour, and the ring of its price unless nothing is missing. One that can't be taken is dark and falls short of the rim.</summary>
    private void PaintSlice(ChipArt a, EvolutionOption? way, float angle, float rise)
    {
        var t = DialTone.Current;
        var (from, to) = (angle - SliceAngle / 2 + 0.7f, angle + SliceAngle / 2 - 0.7f);
        float Risen(float radius) => Deep + (radius - Deep) * rise;
        if (way is null)
        {
            var hint = InkOf(Chosen.Types);
            a.Plate(Hub.Slice(MathF.Max(Deep, Risen(130)), MathF.Max(Deep + 2, Risen(Rim)), from, to, 3.5f), new(Mix(hint, t.PlaceTop, 0.72f), Mix(hint, t.Panel, 0.8f), Mix(hint, t.Line, 0.6f), 1));
            return;
        }
        if (!way.CanGo) { a.Plate(Hub.Slice(Deep, Risen(Rim - 8), from, to, 3.5f), DialShapes.Dark); return; }
        var c = InkOf(way.Types);
        var look = Tinted(c, 0.22f, 0.5f, 0.3f);
        a.Plate(Hub.Slice(Deep, Risen(Rim), from, to, 3.5f), look);
        if (way.Readiness == EvolutionReadiness.MeetFirst && rise > 0.8f)
            a.Plate(Hub.Slice(Ring, Risen(Rim), from, to, 3.5f), new(Mix(c, t.Dark, 0.7f), Mix(c, t.Dark, 0.84f), look.Line, 1));
    }

    /// <summary>Two ways to one species are told by their forms.</summary>
    private string NameOf(EvolutionOption way) =>
        _ways.Count(other => other.Best.Species == way.Species) > 1 && way.FormName is { Length: > 0 } form ? form : way.SpeciesName;

    /// <summary>What stands on a slice: the evolved one, its name along the rim, and what the way takes.</summary>
    private void PaintSmall(ChipArt a, EvolutionOption way, float angle, int step)
    {
        var t = DialTone.Current;
        var blocked = !way.CanGo;
        // The place gone round to the far side has its rim off the screen: its name stands under it.
        var far = MathF.Abs(angle) > 157;
        var at = Hub.At(far ? 97 : blocked ? 98 : Deep > 90 ? 110 : MathF.Abs(angle) % 90 > 1 ? 105 : 101, angle);
        if (Front(_plan.Look(way.Species, way.Form)) is { } body)
        {
            var size = body.Step(74, 70, step);
            at.X = MathF.Max(at.X, body.Drawn.Width * size / 6 + 2);
            a.Body(body, new(at.X, at.Y - (far ? Lines(NameOf(way), 12, 2 * (at.X - 2)).Length > 1 ? 11 : 8 : 0)), size, standing: false);
        }
        var item = way.Readiness == EvolutionReadiness.MeetFirst ? PictureOf(way.Ask) : null;
        var c = InkOf(way.Types);
        var ground = blocked ? t.Dark : far || way.Readiness != EvolutionReadiness.MeetFirst ? Mix(c, t.Panel, 0.3f) : Mix(c, t.Dark, 0.76f);
        var (ink, shade) = blocked ? (Soft, t.Shade) : (On(ground), ShadeOn(ground));
        if (far)
        {
            var under = Lines(NameOf(way), 12, 2 * (at.X - 2));
            for (var i = 0; i < under.Length; i++)
            {
                var part = ChipArt.Fit(under[i], 2 * (at.X - 2));
                a.Say(part, MathF.Max(at.X - 3, ChipArt.Measure(part) / 2 + 3), at.Y + (under.Length > 1 ? 18 : 24) + i * 11, ink, SKTextAlign.Center, shade: shade);
            }
            if (item is { } pictured) a.Picture(pictured.Image, pictured.Drawn, 11, at.Y - 41, ItemStep(pictured.Drawn, 2, 18), false);
            else if (way.Readiness == EvolutionReadiness.MeetFirst && !HasPicture(way.Ask)) a.IconAt(IconOf(way.Ask.Kind), new(11, at.Y - 41), 0, ink);
            return;
        }
        var radius = (Ring + Rim) / 2 + 0.5f - (blocked ? 9 : Deep > 90 ? -3 : 0);
        var tilt = angle <= 0 ? angle + 90 : angle - 90;
        var degree = 180 / MathF.PI / radius;
        var side = angle <= 0 ? 1 : -1;
        var end = MathF.Abs(angle) > 100 ? 1 : -1;
        // What PKForge does without an item is told by an icon.
        var does = item is null && way.Readiness == EvolutionReadiness.MeetFirst && !HasPicture(way.Ask);
        var width = item is { } drawn ? drawn.Drawn.Width * ItemStep(drawn.Drawn, 2, 18) / 3 : 16;
        var wide = item is null && !does ? 0 : width + 4;
        var name = ChipArt.Fit(NameOf(way), radius * SliceAngle * MathF.PI / 180 - 12 - wide);
        // Near the screen's edge a name gives way to it.
        var middle = angle - end * side * degree * wide / 2 + (MathF.Abs(angle) < 112 ? 0 : angle > 0 ? -6 : 5);
        a.SayAt(name, Hub.At(radius, middle), tilt, ink, SKTextAlign.Center, shade: shade);
        if (wide == 0) return;
        var spot = Hub.At(radius, middle + end * side * degree * (ChipArt.Measure(name) / 2 + 3 + width / 2));
        if (item is { } stone) a.Around(spot, tilt, () => a.Picture(stone.Image, stone.Drawn, 0, 0, ItemStep(stone.Drawn, 2, 18), false));
        else a.IconAt(IconOf(way.Ask.Kind), spot, tilt, ink);
    }

    /// <summary>The chosen slice, iced, between the two of them: what the way takes. One that can't be taken is red and does not reach the window.</summary>
    /// <param name="angle">Where it is; 0 once it has turned to the window.</param>
    /// <param name="come">How far it has come out, 0 to 1, a little over as it settles.</param>
    private void PaintTaken(ChipArt a, EvolutionOption way, float angle, float come)
    {
        var t = DialTone.Current;
        var blocked = !way.CanGo;
        var lit = Math.Clamp(come, 0, 1);
        var half = DialShapes.Between(SliceAngle / 2, Half, lit);
        var reach = DialShapes.Between(Rim, blocked ? Rim + 1 : Out, come);
        var look = blocked ? DialShapes.Bad with { Line = t.Rim, Width = 1.5f } : DialPlate.Gloss;
        if (lit < 1 && !blocked)
        {
            var rest = Tinted(InkOf(way.Types), 0.22f, 0.5f, 0.3f);
            look = new(Mix(rest.Top!.Value, look.Top!.Value, lit), Mix(rest.Bottom!.Value, look.Bottom!.Value, lit), Mix(rest.Line!.Value, look.Line!.Value, lit), 1.5f);
        }
        a.Plate(Hub.Slice(MathF.Min(Deep, 88), reach, angle - half, angle + half, 5), look, shadow: true);
        if (lit < 0.45f) return;

        var never = blocked && EvolutionWords.Never(way);
        var headline = !blocked ? way.Ask.Headline : never ? "It can't" : "Not yet";
        // The words stand in the middle of what the slice has between the Pokémon and its own end.
        var inner = MathF.Min(Deep, 88);
        var outer = blocked ? Rim + 1 : Out;
        var (x, y) = (Hub.X + (inner + outer) / 2 + (blocked ? 2 : inner < 80 ? 6 : 3), Hub.Y + 25);
        var room = MathF.Min(94, outer - inner - 11);
        var ink = blocked ? On(look.Top!.Value) : t.Ink;
        var shade = blocked ? ShadeOn(look.Top!.Value) : t.Shade;
        var big = Lines(headline, 16, room);
        var small = blocked || way.Ask.Detail.Length == 0 ? [] : Lines(way.Ask.Detail, 12, 84);
        var size = big.Length == 1 && !blocked && ChipArt.Measure(headline, 20) < room ? 20 : big.All(line => ChipArt.Measure(line, 16) <= room) ? 16 : 12;
        var up = (small.Length > 0 ? 5 : 0) + (big.Length > 1 ? 5 : 0) + (small.Length > 1 ? 6 : 0);
        y -= (small.Length > 0 ? 8 : 0) + (big.Length > 1 ? 6 : 0) + (small.Length > 1 ? 7 : 0);
        var top = Hub.Y - 13 - up;
        if (!blocked && PictureOf(way.Ask) is { } item)
            a.Picture(item.Image, item.Drawn, x - 4, top, ItemStep(item.Drawn, lit < 0.8f ? 4 : 6, 52), false);
        else if (blocked || !HasPicture(way.Ask))
            a.IconAt(blocked ? "padlock" : IconOf(way.Ask.Kind), new(x - (blocked || inner > 80 ? 0 : 4), top), 0, ink, blocked ? 32 : 48);
        foreach (var line in big)
        {
            a.Say(ChipArt.Fit(line, room, size), x, y, ink, SKTextAlign.Center, size, shade);
            y += 15;
        }
        y += big.Length > 1 ? 2 : 2 + (size - 16) / 2f;
        foreach (var line in small)
        {
            // Under the middle the slice leans away: the words follow it.
            a.Say(ChipArt.Fit(line, 92), x + (inner < 80 ? 3 : 0) + MathF.Max(0, (y - Hub.Y - 33) * 0.6f), y, Mix(ink, t.Panel, 0.1f), SKTextAlign.Center, shade: shade);
            y += 12;
        }
    }

    /// <summary>On one line if it fits, else cut at the space nearest its middle.</summary>
    private static string[] Lines(string text, float size, float room)
    {
        if (ChipArt.Measure(text, size) <= room || !text.Contains(' ')) return [text];
        var cut = Enumerable.Range(0, text.Length).Where(i => text[i] == ' ').MinBy(i => MathF.Abs(i - text.Length / 2f));
        return [text[..cut], text[(cut + 1)..]];
    }

    // ── What a way takes, pictured ─────────────────────────────────────────

    private static string IconOf(EvolutionAskKind kind) => kind switch
    {
        EvolutionAskKind.Trade => "reverse",
        EvolutionAskKind.Item => "item",
        EvolutionAskKind.Move => "moves",
        EvolutionAskKind.Battle => "battle",
        EvolutionAskKind.Other => "evolve",
        _ => "level",
    };

    /// <summary>It has a picture of its own, loaded or not.</summary>
    private static bool HasPicture(EvolutionAsk ask) => ask is { Name: { } name, Kind: not EvolutionAskKind.Move } && !EvolutionPictures.None(ask.ItemId, name);

    /// <summary>Whole steps of its pixels, up to so many, that keep it in a room; the larger pictures of the newest items are fitted.</summary>
    private static float ItemStep(SKRectI drawn, float most, float room)
    {
        var fit = room * 3 / Math.Max(1, Math.Max(drawn.Width, drawn.Height));
        return fit < 1 ? fit : MathF.Min(most, MathF.Floor(fit));
    }

    private (SKImage Image, SKRectI Drawn)? PictureOf(EvolutionAsk ask) =>
        ask is { Name: { } name, Kind: not EvolutionAskKind.Move } ? EvolutionPictures.Of(ask.ItemId, name, Arrived) : null;

    // ── The window ─────────────────────────────────────────────────────────

    private static readonly (float, float, float, int)[] WindowBeams =
        [(-176, 34, 1.1f, 1), (-124, 8, .9f, 2), (-104, 44, 1.15f, 2), (-28, 8, .8f, 1), (0, 50, 1.2f, 1), (62, 8, .9f, 1), (96, 9, 1, 2), (116, 72, 1.25f, 1), (200, 9, 1, 2), (240, 60, 1.2f, 1), (316, 9, .9f, 1), (340, 60, 1.1f, 2)];

    /// <summary>The window's shape: cut on a wheel's own curve.</summary>
    private static SKPath WindowPath(ChipArt a, DialWheel wheel, float radius)
    {
        var path = new SKPath();
        path.MoveTo(Edge(wheel, radius, WindowFoot), WindowFoot);
        for (var y = WindowFoot - 4; y >= -8; y -= 4) path.LineTo(Edge(wheel, radius, y), y);
        path.LineTo(Edge(wheel, radius, -8), -9 - a.Page.Spare);
        path.LineTo(a.Page.Width + 12, -9 - a.Page.Spare);
        path.LineTo(a.Page.Width + 12, WindowFoot);
        path.Close();
        return path;
    }

    private void PaintWindow(ChipArt a, EvolutionWay way)
    {
        PaintPane(a, way.Best, Hub, WindowEdge);
        PaintWords(a, way);
    }

    /// <summary>The window itself, lit in the evolved one's types.</summary>
    private static void PaintPane(ChipArt a, EvolutionOption way, DialWheel wheel, float radius)
    {
        var t = DialTone.Current;
        using var pane = WindowPath(a, wheel, radius);
        a.Plate(pane, DialPlate.Flat(t.Panel));
        a.Inside(pane, () => a.Beams(y => Edge(wheel, radius, y) + 60, -a.Page.Spare, WindowFoot + 40, WindowBeams, Beams(way.Types), way.CanGo ? 0.52f : 0.24f, 0, MathF.Max(1, a.Page.Width / 640)));
        a.Outline(pane, way.CanGo ? t.Edge : t.Line, 1.2f);
    }

    /// <summary>Where the window's rows end when nothing in them is long: before the evolved one.</summary>
    private static float LineEnd(ChipArt a) => 430 + MathF.Round(a.Page.Extra * 0.4f);

    /// <summary>Where a way's rows end: a long value, or what it lacks, takes some of the evolved one's room.</summary>
    private float RowsEnd(ChipArt a, EvolutionWay choice)
    {
        var way = choice.Best;
        if (way.CanGo) return LineEnd(a) + Math.Clamp(Facts(choice).Take(5).Select(fact => MathF.Max(46, ChipArt.Measure(fact.Label) + 7) + ChipArt.Measure(fact.Value)).Append(0).Max() - 113, 0, 22);
        return LineEnd(a) + Math.Clamp(way.Needs.Where(need => !need.Met).Select(need => MathF.Max(ChipArt.Measure(need.Title), ChipArt.Measure(need.Detail) - 3)).Append(0).Max() - 84, 22, 44);
    }

    /// <summary>A row of the window: its left end is cut on the wheel's curve, its right one leans like every bar.</summary>
    private static float Row(ChipArt a, DialWheel wheel, float radius, float y0, float y1, float right, DialPlate look)
    {
        var middle = (y0 + y1) / 2;
        float X(float y) => Edge(wheel, radius, y) + (y > wheel.Y ? 3 : 0);
        a.Plate([new(X(y1), y1, 2.5f), new(X(middle), middle), new(X(y0), y0, 2.5f), new(right, y0, 2.5f), new(right + (y1 - y0) * DialShapes.BannerLean, y1, 2.5f)], look);
        return Edge(wheel, radius, middle);
    }

    private static void Header(ChipArt a, DialWheel wheel, float radius, float y, float right, string text)
    {
        var x = Row(a, wheel, radius, y + 1, y + 16, right, DialPlate.Flat(DialTone.Current.Page));
        a.Say($"-- {text} --", (x + right) / 2 + 3, y + 9, DialTone.Current.Rim, SKTextAlign.Center);
    }

    /// <summary>Who it becomes, and what that changes.</summary>
    private void PaintWords(ChipArt a, EvolutionWay choice)
    {
        var (t, way) = (DialTone.Current, choice.Best);
        a.Banner(way.SpeciesName, Edge(Hub, RowEdge, 26) - 12, 7, 41, way.CanGo ? DialPlate.Gloss : DialPlate.Cold, 28, room: 150);
        var x = Edge(Hub, RowEdge, 56) + 6;
        foreach (var type in way.Types) x = a.TypeTag(type, x, 48) + 4;

        var missing = way.Needs.Where(need => !need.Met).ToArray();
        var hax = way.Readiness == EvolutionReadiness.Hax;
        var (y, end) = (69f, RowsEnd(a, choice));
        // What it lacks is never cut; then room is kept for one move at least.
        var kept = !way.CanGo ? 19 + missing.Length * 33 : (hax ? 19 + missing.Length * 20 : 0) + (way.Moves.Count > 0 ? 38 : 18);
        var facts = Facts(choice).Take(Math.Max(1, (int)((WindowFoot - 3 - y - kept) / 20))).ToArray();
        var column = facts.Select(fact => ChipArt.Measure(fact.Label) + 7).Append(46).Max();
        foreach (var (label, value, changes) in facts)
        {
            x = Row(a, Hub, RowEdge, y, y + 18, end, DialShapes.Dark) + 8;
            a.Say(label, x, y + 9, t.Label);
            // A value too long for the column starts right after its own label.
            var at = x + (x + column + ChipArt.Measure(value) <= end ? column : ChipArt.Measure(label) + 7);
            a.Say(ChipArt.Fit(value, end + 2 - at), at, y + 9, changes ? t.Rim : Soft);
            y += 20;
        }
        if (missing.Length > 0 && !way.CanGo)
        {
            Header(a, Hub, RowEdge, y, end, "Missing");
            y += 19;
            foreach (var need in missing)
            {
                var look = DialShapes.Bad;
                x = Row(a, Hub, RowEdge, y, y + 30, end, look);
                a.IconAt(IconOf(need), new(x + 16, y + 15), 0, On(look.Top!.Value), 64 / 3f);
                a.Say(ChipArt.Fit(need.Title, end + 4 - x - 30), x + 30, y + 9, On(look.Top!.Value));
                a.Say(ChipArt.Fit(need.Detail, end + 7 - x - 30), x + 30, y + 22, DialShapes.BadInk);
                y += 33;
            }
            return;
        }
        if (hax)
        {
            Header(a, Hub, RowEdge, y, end, "HaX skips");
            y += 19;
            foreach (var need in missing)
            {
                x = Row(a, Hub, RowEdge, y, y + 18, end, DialPlate.Cold);
                a.Say(ChipArt.Fit(need.Title, end - x - 10), x + 10, y + 9, t.Ink);
                y += 20;
            }
        }
        if (way.Moves.Count == 0)
        {
            x = Row(a, Hub, RowEdge, y, y + 18, end, DialPlate.Flat(t.Page));
            a.Say("No new moves", (x + end) / 2 + 3, y + 9, Soft, SKTextAlign.Center);
            return;
        }
        Header(a, Hub, RowEdge, y, end, "Can learn");
        y += 19;
        var fit = Math.Max(1, (int)((WindowFoot - 1 - y) / 19));
        var shown = way.Moves.Count <= fit ? way.Moves.Count : fit - 1;
        foreach (var move in way.Moves.Take(shown))
        {
            var look = Tinted(TypeInk(move.Fact?.Type ?? 0), 0.4f, 0.65f, 0.2f);
            x = Row(a, Hub, RowEdge, y, y + 16, end, look);
            a.Say(ChipArt.Fit(move.Name, end - x - 10), x + 10, y + 8, On(look.Top!.Value), shade: ShadeOn(look.Top!.Value));
            y += 19;
        }
        if (shown == way.Moves.Count) return;
        x = Row(a, Hub, RowEdge, y, y + 16, end, DialPlate.Rest);
        a.Say($"and {way.Moves.Count - shown} more", x + 10, y + 8, Soft);
    }

    /// <summary>What changes besides its numbers, and what stays though it might not have; the most telling first.</summary>
    private IEnumerable<(string Label, string Value, bool Changes)> Facts(EvolutionWay choice)
    {
        var way = choice.Best;
        if (way.Ability is { } ability) yield return ("Ability", ability.Name, ability.Name != _plan.Ability?.Name);
        if (!way.CanGo)
            foreach (var need in way.Needs.Where(need => need.Met)) yield return (need.Title, need.Detail, true);
        foreach (var step in way.Steps)
        {
            if (step is { Kind: EvolutionStepKind.Teach, InPlaceOf: { } forgotten }) yield return ("Forgets", forgotten, true);
            if (step.Kind == EvolutionStepKind.Level) yield return ("Level", $"Goes to {step.Value}", true);
        }
        if (way.ItemBack is { } back) yield return ("Keeps", back, true);
        else if (way.CanGo && way is { ConsumedItem: not null, Trigger: not EvolutionTrigger.UseItem }) yield return ("Item", "Used up", true);
        if (_plan.Nicknamed) yield return ChipArt.Measure($"Stays {_plan.Nickname}") > 80 ? ("Stays", _plan.Nickname, true) : ("Name", $"Stays {_plan.Nickname}", true);
        if (way.Trainer is { } partner) yield return ("Trainer", partner, true);
        else if (way.HandlerNote is not null) yield return ("Trainer", "No change", false);
        if (way.FormName is { Length: > 0 } form) yield return ("Form", form, true);
        foreach (var other in choice.Others.Take(1)) yield return ("Or", other.Ask.Detail.Length > 0 && other.Ask.Kind != EvolutionAskKind.Item ? other.Ask.Detail : other.Ask.Headline, false);
    }

    private static string IconOf(EvolutionNeed need) => need.Kind switch
    {
        EvolutionNeedKind.Level => "level",
        EvolutionNeedKind.Friendship or EvolutionNeedKind.Affection => "heart",
        EvolutionNeedKind.Item or EvolutionNeedKind.Everstone => "item",
        EvolutionNeedKind.Move => "moves",
        EvolutionNeedKind.Gender => need.Title == "A male" ? "male" : "female",
        EvolutionNeedKind.Stats or EvolutionNeedKind.Beauty => "stats",
        EvolutionNeedKind.Nature => "nature",
        EvolutionNeedKind.Time => "calendar",
        EvolutionNeedKind.Battle => "battle",
        EvolutionNeedKind.Place => "map",
        EvolutionNeedKind.Birth => "evolve",
        EvolutionNeedKind.Party => "community",
        _ => "padlock",
    };

    /// <summary>The evolved one, its feet on the window's sill.</summary>
    private void PaintAfter(ChipArt a, EvolutionWay choice, float aside)
    {
        var way = choice.Best;
        if (Front(_plan.Look(way.Species, way.Form)) is not { } body) return;
        var step = body.Step(MathF.Min(208 + a.Page.Extra * 0.6f, a.Page.Width + 6 - RowsEnd(a, choice)), 205);
        a.Body(body, new(a.Page.Width - 4 - body.Drawn.Width * step / 6 + aside, WindowFoot), step);
    }

    // ── The six numbers ────────────────────────────────────────────────────

    private sealed record Number(string Label, SKColor Ink, int Index);

    /// <summary>The six stats; the first games have one Special.</summary>
    private IReadOnlyList<Number> Numbers()
    {
        string[] names = ["HP", "Attack", "Defense", _plan.Generation == 1 ? "Special" : "Sp. Atk", "Sp. Def", "Speed"];
        return [.. Enumerable.Range(0, 6).Where(i => _plan.Generation != 1 || i != 4).Select(i => new Number(names[i], DialShapes.StatInks[i], i))];
    }

    private float StatPitch(ChipArt a) => MathF.Min(24, (331 + a.Page.Spare - StatsTop) / Numbers().Count) - 0.1f;

    /// <summary>The one that grows most; -1 when none does.</summary>
    private int Most(EvolutionOption way)
    {
        var gains = Numbers().Select(number => way.StatsAfter[number.Index] - way.StatsBefore[number.Index]).ToArray();
        return way.CanGo && gains.Max() is > 0 and var most ? Array.IndexOf(gains, most) : -1;
    }

    private void PaintStats(ChipArt a, EvolutionOption way, float grown)
    {
        var numbers = Numbers();
        var (pitch, most) = (StatPitch(a), Most(way));
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < numbers.Count; i++)
            {
                if ((i == most) != (pass == 1)) continue;
                StatPlate(a, StatsTop + i * pitch, pitch - 2.4f, i == most);
                StatWords(a, StatsTop + i * pitch, pitch - 2.4f, numbers[i], way.StatsBefore[numbers[i].Index],
                    way.StatsBefore[numbers[i].Index] + (way.StatsAfter[numbers[i].Index] - way.StatsBefore[numbers[i].Index]) * grown, Top(way), i == most, !way.CanGo);
            }
    }

    /// <summary>What a full bar is worth.</summary>
    private static float Top(EvolutionOption way) => MathF.Max(70, MathF.Max(way.StatsBefore.Max(), way.StatsAfter.Max()));

    private static void StatPlate(ChipArt a, float y, float height, bool most)
    {
        var (y0, y1, inset) = most ? (y - 1.5f, y + height + 1.5f, 5f) : (y, y + height, 0f);
        var middle = (y0 + y1) / 2;
        a.Plate([new(Edge(Hub, RowEdge, y1) - inset, y1, 3), new(Edge(Hub, RowEdge, middle) - inset, middle), new(Edge(Hub, RowEdge, y0) - inset, y0, 3),
            new(a.Page.Width + 12, y0), new(a.Page.Width + 12, y1)], most ? DialPlate.Gloss : DialPlate.Rest, shadow: most);
    }

    private static void StatWords(ChipArt a, float y, float height, Number number, int before, float after, float top, bool most, bool blocked)
    {
        var t = DialTone.Current;
        var middle = y + height / 2;
        var left = Edge(Hub, RowEdge, middle);
        var inset = most ? 5 : 0;
        var now = (int)MathF.Round(after);
        Chip(a, left + 9 - inset, middle, height - 5, number.Ink);
        a.Say(number.Label, left + 15 - inset, middle, most ? t.Ink : now != before ? t.Rim : Soft);
        var room = a.Page.Width - 640 + 633;
        Bar(a, left + 62, middle, 5, (196 + a.Page.Extra * 0.4f) / top, before, after, number.Ink, blocked);
        a.Say(before.ToString(), left + 69, middle, t.Light ? t.Ink : SKColors.White);
        var gain = now - before;
        a.Say(gain == 0 ? "=" : $"{gain:+0;-0}", room - ChipArt.Measure("000", 16) - 7, middle, most ? t.Ink : gain > 0 ? t.Best : gain < 0 ? DialShapes.BadInk : Soft, SKTextAlign.Right);
        a.Say(now.ToString(), room, middle, most ? t.Ink : blocked ? Soft : t.Rim, SKTextAlign.Right, 16);
    }

    /// <summary>A stat's own colour, the little bar it has everywhere.</summary>
    private static void Chip(ChipArt a, float x, float y, float height, SKColor ink) =>
        a.Plate(DialArt.Lean(x - 2, x + 2, y - height / 2, y + height / 2, 0, 1), new(Mix(ink, SKColors.White, 0.25f), Mix(ink, SKColors.Black, 0.12f), null, 0));

    /// <summary>What it has, dimmed, then what it gains, bright and ringed; a gain that can't be had is hollow, a loss is dark.</summary>
    private static void Bar(ChipArt a, float x, float y, float half, float unit, float before, float after, SKColor ink, bool blocked)
    {
        var t = DialTone.Current;
        var slant = half * 0.6f;
        void Piece(float from, float to, DialPlate look)
        {
            if ((to - from) * unit < 0.5f) return;
            a.Plate(DialArt.Lean(x + from * unit, x + to * unit, y - half, y + half, slant, 0), look);
        }
        Piece(0, MathF.Min(before, after), new(Mix(ink, t.Panel, 0.42f), Mix(ink, t.Panel, 0.6f), null, 0));
        Piece(before, after, blocked ? new(t.Dark, t.Dark, Mix(ink, t.Panel, 0.3f), 1) : new(Mix(ink, SKColors.White, 0.35f), ink, t.Rim, 1));
        Piece(after, before, new(t.Dark, t.Dark, Mix(ink, t.Panel, 0.4f), 1));
    }

    // ── Movement ───────────────────────────────────────────────────────────

    /// <summary>
    /// From one way to another: the slice goes back in, the wheel turns, the next one comes out and lights
    /// the window, the numbers slide to their new place, and the one that stood there leaves by the right.
    /// </summary>
    private void PaintTurn(ChipArt a, float p)
    {
        var (before, after) = (_ways[_from], _ways[_cursor]);
        var turned = p > 0.16f ? DialShapes.Spring((p - 0.16f) / 0.42f) : 0;
        var gone = 1 - DialShapes.Ease(p / 0.2f);
        var come = p > 0.56f ? DialShapes.Spring((p - 0.56f) / 0.24f) : 0;
        // The next window is made as the turn starts, under the one it will replace: nothing waits for it later.
        if (p <= 0.56f) Keep(a, "win" + _side, _cursor, art => PaintWindow(art, after), Right(a));
        Keep(a, "win" + (1 - _side), _from, art => PaintWindow(art, before), Right(a));
        Opening(a, DialShapes.Ease((p - 0.56f) / 0.4f));
        Keep(a, "hub", 0, PaintHub, Left(a));
        // A slice's picture shrinks as the slice comes out for what it takes, and is back once it has gone in.
        int Back(float at) => at < 0.13f ? 0 : at < 0.19f ? 1 : at < 0.25f ? 2 : 3;
        var (back, leaves) = (Back(p), p > 0.66f ? 0 : p > 0.61f ? 1 : p > 0.55f ? 2 : 3);
        Keep(a, "turning", (_from, _cursor, turned, back, leaves), art => PaintSlices(art, _from + _steps * turned, 1, (_from, back), (_cursor, leaves), all: true), Left(a));
        if (gone > 0.02f) PaintTaken(a, before.Best, 0, gone);
        if (come > 0.02f) PaintTaken(a, after.Best, _steps * SliceAngle * (1 - turned), come);

        // The iced plate goes from the number that grew most to the one that does now.
        var numbers = Numbers();
        var q = DialShapes.Ease((p - 0.5f) / 0.42f);
        var (pitch, from, to) = (StatPitch(a), Most(before.Best), Most(after.Best));
        // One that has none of them loses it, or gets it, halfway.
        var iced = from >= 0 && to >= 0 ? DialShapes.Between(from, to, q) : (q < 0.5f ? from : to) is >= 0 and var one ? one : -9;
        Keep(a, "plates", 0, art => { for (var i = 0; i < numbers.Count; i++) StatPlate(art, StatsTop + i * pitch, pitch - 2.4f, false); }, Below(a));
        if (iced >= 0) StatPlate(a, StatsTop + iced * pitch, pitch - 2.4f, true);
        for (var i = 0; i < numbers.Count; i++)
        {
            var at = numbers[i].Index;
            StatWords(a, StatsTop + i * pitch, pitch - 2.4f, numbers[i], before.Best.StatsBefore[at], DialShapes.Between(before.Best.StatsAfter[at], after.Best.StatsAfter[at], q),
                DialShapes.Between(Top(before.Best), Top(after.Best), q), MathF.Abs(iced - i) < 0.5f, !(q < 0.5f ? before : after).Best.CanGo);
        }
        var out_ = DialShapes.Ease((p - 0.34f) / 0.26f);
        if (out_ < 1) PaintAfter(a, before, 253 * out_);
        if (p > 0.66f) PaintAfter(a, after, 253 * (1 - DialShapes.Spring((p - 0.66f) / 0.34f)));
        Keep(a, "me", 0, PaintMe, Left(a));
    }

    /// <summary>The window of the chosen way, lit from the wheel outward.</summary>
    private void Opening(ChipArt a, float open)
    {
        if (open <= 0) return;
        var radius = WindowEdge + 2 + (a.Page.Width - 200) * open;
        using var disc = new SKPath();
        disc.AddCircle(Hub.X, Hub.Y, radius);
        a.Inside(disc, () => Keep(a, "win" + _side, _cursor, art => PaintWindow(art, _ways[_cursor]), Right(a)));
        if (open >= 1) return;
        using var sill = new SKPath();
        sill.AddRect(new SKRect(Hub.X, -a.Page.Spare, a.Page.Width + 1, WindowFoot));
        using var edge = Hub.Arc(radius, -80, 100);
        a.Inside(sill, () => a.Outline(edge, DialTone.Current.Edge, 2));
    }

    /// <summary>The wheel opens out of the Pokémon as the menu comes, and closes on it as it evolves.</summary>
    private void PaintSpread(ChipArt a, EvolutionWay way, float p)
    {
        var rise = DialShapes.Settle(p / 0.5f);
        var come = p > 0.45f ? DialShapes.Spring((p - 0.45f) / 0.3f) : 0;
        Opening(a, DialShapes.Ease((p - 0.35f) / 0.5f));
        Keep(a, "hub", 0, PaintHub, Left(a));
        if (rise > 0.02f) PaintSlices(a, _cursor + (1 - rise) * 1.5f, rise, (_cursor, 0), all: true);
        if (come > 0.02f) PaintTaken(a, way.Best, 0, come);
        a.Canvas.Save();
        a.Canvas.Translate(MathF.Round((1 - DialShapes.Settle((p - 0.2f) / 0.45f)) * (a.Page.Width - Hub.X - 60)), 0);
        PaintStats(a, way.Best, _leaving ? 1 : DialShapes.Ease((p - 0.6f) / 0.4f));
        a.Canvas.Restore();
        if (p > 0.45f) PaintAfter(a, way, 253 * (1 - DialShapes.Settle((p - 0.45f) / 0.4f)));
        Keep(a, "me", 0, PaintMe, Left(a));
    }
}
