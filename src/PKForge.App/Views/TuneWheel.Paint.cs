using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

internal sealed partial class TuneWheel
{
    // The wheel, in art units: its middle is under the page; the hub is where the tubes begin, the rim the gauge over them.
    private const float Hub = 328, Rim = 530, Longest = 474, Head = 46;
    // In degrees: half of the room the Pokémon stands in, one tube, half of the fan, and the level's way along the rim.
    private const float Gap = 8.9f, Wide = 9.45f, Span = Gap + 3 * Wide, LevelSpan = 34.9f;
    // The table of the natures, and the ready-made sets' rail under the rim.
    private const float TableIn = 366, TableOut = 484, RailIn = Rim - 25;

    private DialWheel _wheel = new(320, 562);

    // ── Where everything stands ────────────────────────────────────────────

    /// <summary>The wheel at one moment; a movement is the way from one to the next.</summary>
    private sealed record Fan(float Scale, float[] Best, float[] Now, float[] Less, float[] Base, float[] Focus, float[] Values,
        float RimFrom, float RimTo, float Count, float Tab, float Table, float Ready, float Rail)
    {
        public float R(float value) => Hub + MathF.Max(24, value * Scale);

        public static Fan Between(Fan a, Fan b, float t)
        {
            float Of(float x, float y) => x + (y - x) * t;
            float[] All(float[] x, float[] y) => [.. x.Select((v, i) => Of(v, y[i]))];
            return new(Of(a.Scale, b.Scale), All(a.Best, b.Best), All(a.Now, b.Now), All(a.Less, b.Less), All(a.Base, b.Base), All(a.Focus, b.Focus), All(a.Values, b.Values),
                Of(a.RimFrom, b.RimFrom), Of(a.RimTo, b.RimTo), Of(a.Count, b.Count), Of(a.Tab, b.Tab), Of(a.Table, b.Table), Of(a.Ready, b.Ready), Of(a.Rail, b.Rail));
        }
    }

    private Fan _shown, _next;
    private TunePage _turnedFrom;

    /// <summary>Between two pages, before the numbers flip.</summary>
    private bool Flipping => _turning && Playing("move") && At("move") < 0.5f;
    private bool _turning;
    private TunePage Page => Flipping ? _turnedFrom : _page;

    /// <summary>Everything goes to where the numbers now put it, at once or in so many seconds.</summary>
    private void Move(float seconds)
    {
        _shown = Moment();
        _turning = _next.Tab != TabAt(_page);
        _next = Figure();
        if (seconds > 0) Play("move", seconds);
        else { Skip("move"); _shown = _next; }
        Redraw();
    }

    private Fan Moment()
    {
        if (!Playing("move") || At("move") is not (< 1 and var t)) return _next;
        var fan = Fan.Between(_shown, _next, DialShapes.Settle(t));
        // From one page to another the numbers don't count, they flip.
        var side = t < 0.5f ? _shown : _next;
        return _turning ? fan with { Values = side.Values, Count = side.Count } : fan;
    }

    private float TabAt(TunePage page)
    {
        for (var i = 0; i < _pages.Count; i++) if (_pages[i] == page) return i;
        return 0;
    }

    private Fan Figure()
    {
        var seen = Seen;
        float[] best = new float[6], now = new float[6], less = new float[6], low = new float[6], focus = new float[6];
        var values = Filling && _limits.ValuesKnown ? seen.Of(Part) : [0, 0, 0, 0, 0, 0];
        float scale;
        if (_bench is { } bench)
        {
            var shares = TuneMath.Shares(bench, seen, Part);
            var tops = TuneMath.Best(bench, seen);
            var stats = bench.Stats(seen);
            for (var i = 0; i < 6; i++)
            {
                (now[i], best[i]) = (stats[i], Math.Max(tops[i], stats[i]));
                var bare = shares[TunePart.Level][i] + shares[TunePart.Nature][i];
                if (_page == TunePage.Level) (less[i], low[i]) = (Math.Min(_before[i], stats[i]), Math.Min(bare, _before[i]));
                else (less[i], low[i]) = (stats[i] - shares[Part][i], bare);
                low[i] = MathF.Min(low[i], less[i]);
            }
            var longest = _page == TunePage.Level ? TuneMath.Best(bench, seen with { Level = 100 }).Max() : (int)best.Max();
            scale = ((_sets is null ? Longest : RailIn - Head - 3) - Hub) / Math.Max(1, longest);
        }
        else
        {
            // The stats can't be told: a tube is then the number itself, against the most it can be.
            for (var i = 0; i < 6; i++) (now[i], best[i]) = (values[i], Filling ? Math.Max(values[i], _limits.Most(Part, i, seen)) : 1);
            scale = ((_sets is null ? Longest : RailIn - Head - 3) - Hub) / Math.Max(1, best.Max());
        }
        if (_sets is null && Filling && Turns(_stat)) focus[_stat] = 1;
        if (GameBoy && focus[3] > 0) focus[4] = 1;
        if (_page == TunePage.Nature && Why is null && NatureFacts.Raised(_nature) is { } up) focus[up] = 1;
        var (from, to, count) = Gauge(seen);
        return new(scale, best, now, less, low, focus, [.. values.Select(v => (float)v)], from, to, count, TabAt(_page), _page == TunePage.Nature ? 1 : 0, _sets is null ? 0 : 1, _sets is null ? 0 : RailFor(_set));
    }

    /// <summary>What part of the rim shines, and the number under it.</summary>
    private (float From, float To, float Count) Gauge(TuneValues seen)
    {
        switch (_page)
        {
            case TunePage.Nature: return (0, 0, 0);
            case TunePage.Level: return (-90, KnobAt(seen.Level), seen.Level);
        }
        if (!_limits.ValuesKnown) return (0, 0, 0);
        if (Part == TunePart.Training && _limits.Left(seen) is { } left)
        {
            var part = left < 0 ? 1 : left / (float)Math.Max(1, _limits.TrainingTotal ?? 1);
            return (-Span * part, Span * part, left);
        }
        var sum = seen.Of(Part).Sum();
        var whole = MathF.Min(1, sum / (float)Math.Max(1, _limits.Whole(Part, seen)));
        return (-Span * whole, Span * whole, sum);
    }

    private static float KnobAt(int level) => -LevelSpan + 2 * LevelSpan * (level - 1) / 99;

    // ── Places on the wheel ────────────────────────────────────────────────

    private float Angle(int stat)
    {
        if (OneSpecial && stat is 3 or 4) return -90 + Gap + Wide;
        return -90 + (stat < 3 ? -(Gap + Wide * (2.5f - stat)) : Gap + Wide * (stat - 2.5f));
    }

    private float Half(int stat) => OneSpecial && stat is 3 or 4 ? Wide : Wide / 2;

    private IEnumerable<int> Tubes => OneSpecial ? [0, 1, 2, 3, 5] : [0, 1, 2, 3, 4, 5];

    /// <summary>A place on a tube: how far from the wheel's middle, and how far beside the tube's own.</summary>
    private SKPoint On(float radius, float degrees, float beside)
    {
        var (p, q) = (_wheel.At(radius, degrees), (degrees + 90) * MathF.PI / 180);
        return new(p.X + beside * MathF.Cos(q), p.Y + beside * MathF.Sin(q));
    }

    private void Words(ChipArt a, string text, float radius, float degrees, float beside, SKColor ink, float size = 12, SKColor? shade = null) =>
        a.SayAt(text, On(radius, degrees, beside), degrees + 90, ink, SKTextAlign.Center, size, shade);

    private DialPoint[] Slice(ChipArt a, float inner, float outer, float from, float to, float corner, DialPlate look, bool shadow = false)
    {
        var shape = _wheel.Slice(inner, outer, from, to, corner);
        if (outer > inner) a.Plate(shape, look, shadow);
        return shape;
    }

    private void Line(ChipArt a, float radius, float from, float to, SKColor ink, float width = 1)
    {
        using var arc = _wheel.Arc(radius, from, to);
        a.Outline(arc, ink, width);
    }

    /// <summary>What a layer covers: a slice of the wheel and a little around it.</summary>
    private SKRect Around(float inner, float outer, float from, float to, float more)
    {
        using var path = DialArt.Path(_wheel.Slice(inner, outer, from, to, 0));
        var b = path.Bounds;
        b.Inflate(more, more);
        return b;
    }

    // ── Colours ────────────────────────────────────────────────────────────

    private static DialTone T => DialTone.Current;
    private static readonly SKColor Rises = new(255, 128, 124), Falls = new(110, 176, 255);
    private static SKColor RiseInk => Pksm.Signal(Rises, new(0xB4, 0x28, 0x30));
    private static SKColor DropInk => Pksm.Signal(Falls, new(0x1C, 0x56, 0xB0));
    private static SKColor Quiet => PksmPaint.Mix(T.Label, T.Value, 0.45f);
    /// <summary>The shade of words on an iced plate.</summary>
    private static SKColor IceShade => T.Light ? T.Shade : PksmPaint.Mix(T.GlossBottom, T.Dark, 0.4f);
    private static SKColor InkOf(int stat) => DialShapes.StatInks[stat];

    /// <summary>A tube under the cursor.</summary>
    private static DialPlate Lit => ReferenceEquals(ColorTheme.Current, ColorThemes.Default)
        ? new(new(86, 138, 212), new(34, 84, 158), T.Rim, 1)
        : new(PksmPaint.Mix(T.ColdTop, T.GlossTop, 0.6f), PksmPaint.Mix(T.ColdBottom, T.GlossBottom, 0.4f), T.Rim, 1);

    /// <summary>A stat's colour for what is not being changed: sunk into the tube.</summary>
    private static DialPlate Sunk(SKColor ink, bool hot = false)
    {
        var into = T.Light ? T.ColdBottom : new SKColor(4, 16, 60);
        return new(PksmPaint.Mix(ink, into, hot ? 0.36f : 0.5f), PksmPaint.Mix(ink, into, hot ? 0.46f : 0.6f), null, 0);
    }

    private static DialPlate Bright(SKColor ink) => new(PksmPaint.Mix(ink, SKColors.White, 0.15f), PksmPaint.Mix(ink, SKColors.Black, 0.15f), null, 0);

    // ── The page ───────────────────────────────────────────────────────────

    protected override void Paint(ChipArt a)
    {
        _wheel = new(MathF.Round(a.Page.Width / 2), 562 + a.Page.Spare);
        var foot = 331 + a.Page.Spare;
        var fan = Moment();
        Keep(a, "room", string.Join(',', _target.Detail.Types ?? []), Room);
        Gauge(a, fan);

        var told = _bench is not null || Filling || _page == TunePage.Nature;
        if (told)
        {
            foreach (var i in Tubes) Tube(a, fan, i);
            // Leaving, the names go when the numbers flip.
            if (fan.Table > 0 && (Page == TunePage.Nature || _page == TunePage.Nature)) Natures(a, fan, false);
            foreach (var i in Tubes) if (i is not (2 or 3)) Number(a, fan, i);
        }
        Stand(a, foot);
        if (told)
        {
            if (fan.Table >= 1) Natures(a, fan, true);
            foreach (var i in Tubes) if (i is 2 or 3) Number(a, fan, i);
            foreach (var i in Tubes.OrderBy(i => fan.Focus[i])) Plate(a, fan, i);
            if (fan.Table <= 0 && _sets is null) Box(a, fan);
        }
        if (fan.Ready > 0) Rail(a, fan);
        Dial(a, fan);
        var aside = Playing("in") ? MathF.Round((1 - DialShapes.Settle(At("in") * 1.6f)) * 190) : 0;
        NamePlate(a, -aside);
        NaturePlate(a, aside);
        Parts(a, -aside);
        Worth(a, aside);
        Tabs(a, fan);
    }

    private static readonly (float X, float Width, float Height, int Type)[] Colours =
        [(0, 60, 1, 1), (70, 10, .8f, 1), (88, 46, 1.1f, 2), (142, 9, .8f, 2), (160, 60, 1.05f, 1), (228, 10, .8f, 1), (246, 60, 1, 2)];

    /// <summary>The Pokémon's room: the shape the tubes leave, in its types' colours.</summary>
    private void Room(ChipArt a)
    {
        const float floor = Hub - 3;
        var points = new List<DialPoint>();
        void Along(float radius, float from, float to, int steps)
        {
            for (var i = 0; i <= steps; i++)
            {
                var p = _wheel.At(radius, -90 + from + (to - from) * i / steps);
                points.Add(new(p.X, p.Y));
            }
        }
        Along(Rim - 2, -Gap + 0.5f, Gap - 0.5f, 6);
        Along(floor, Gap - 0.5f, Span, 14);
        Along(250, Span, -Span, 1);
        Along(floor, -Span, -Gap + 0.5f, 14);
        using var room = DialArt.Path([.. points]);
        a.Plate(room, DialPlate.Flat(T.Panel));
        var dx = _wheel.X - 320;
        a.Inside(room, () => a.Beams(y => 170 + dx + PKForge.App.Views.Dial.E(y - a.Page.Spare), 20 + a.Page.Spare, 331 + a.Page.Spare, Colours,
            [.. (_target.Detail.Types ?? []).Select(type => SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(type)))], 0.6f, 0, 1));
        a.Outline(room, T.Edge, 1.2f);
    }

    private void Stand(ChipArt a, float foot)
    {
        var up = Playing("in") ? (1 - DialShapes.Settle(At("in") * 1.8f)) * 40 : 0;
        if (_target.IsEgg)
        {
            EggSprite.Draw(a.Canvas, SKRect.Create(_wheel.X - 48, foot - 118 + up, 96, 112));
            return;
        }
        var look = _target.Detail.Look;
        // The DVs of the Game Boy games also say what it looks like.
        if (GameBoy && _bench?.Side(Seen) is { } side) look = look with { Shiny = side.Shiny, Form = side.Form };
        if (Front(look) is { } body) a.Body(body, new(_wheel.X, foot + 2 + up), body.Step(200, 182, 9));
    }

    /// <summary>The tubes rise one after the other when the page opens, the middle ones first.</summary>
    private float Rise(int stat) => !Playing("in") ? 1 : DialShapes.Settle(At("in") * 1.5f - (stat < 3 ? 2 - stat : stat - 3) * 0.16f);

    private float R(Fan fan, float value, int stat) => Hub + (fan.R(value) - Hub) * Rise(stat);

    // ── A tube ─────────────────────────────────────────────────────────────

    /// <summary>
    /// The stat filled from the hub: its level in blue, what else makes it in its own colour, then what
    /// this page changes, bright. In the dark above it, the way to its best.
    /// </summary>
    private void Tube(ChipArt a, Fan fan, int i)
    {
        var (from, to) = (Angle(i) - Half(i) + 0.35f, Angle(i) + Half(i) - 0.35f);
        var hot = fan.Focus[i] > 0.5f && fan.Table < 0.5f;
        var was = _bench is null || fan.Table > 0 ? fan.Now[i] : _before[i];
        var lit = _page != TunePage.Nature || fan.Table < 1;
        var key = (fan.Scale, fan.Best[i], fan.Now[i], fan.Less[i], fan.Base[i], hot, was, fan.Table, Rise(i), Page);
        Keep(a, "tube" + i, key, art =>
        {
            float At(float value) => R(fan, value, i);
            var (best, now, less, low) = (At(MathF.Max(fan.Best[i], was)), At(fan.Now[i]), At(fan.Less[i]), At(fan.Base[i]));
            if (fan.Table > 0)
            {
                // Where the table's names come, the tube is only its colour's foot.
                var end = HeadAt(fan, i);
                Slice(art, Hub, end + 6, from, to, 3, DialPlate.Flat(T.Dark));
                (now, less, low) = (Between(now, TableIn - 1.5f - 8, fan.Table), Between(less, Hub, fan.Table), Between(low, Hub, fan.Table));
            }
            else
            {
                var whole = Slice(art, Hub, best + Head, from, to, 4, new(T.Dark, T.Dark, hot ? T.Edge : T.Line, 1));
                Tap(whole, () => Touch(i));
                Rings(art, fan, i, now, best, from, to, PksmPaint.Mix(T.Dark, T.Line, 0.55f));
            }
            var plain = fan.Table > 0.5f && i == 0;
            Slice(art, Hub, now + 8, from, to, 2, plain ? DialPlate.Rest : hot ? Lit : DialPlate.Cold);
            if (plain) return;
            var (l, r) = (from + 0.3f, to - 0.3f);
            if (fan.Table >= 1) Slice(art, Hub + 0.6f, TableIn - 2.2f, l, r, 0, Sunk(InkOf(i)));
            else
            {
                if (less - low > 1) Slice(art, low, less + 1, l, r, 0, Sunk(InkOf(i), hot));
                if (now > less) Slice(art, less, now + 6, l, r, 0, fan.Table > 0.5f ? Sunk(InkOf(i)) : Bright(InkOf(i)));
                Rings(art, fan, i, Hub, MathF.Min(less, now), l, r, hot ? PksmPaint.Mix(T.ColdTop, SKColors.White, 0.5f) : T.Light ? PksmPaint.Mix(T.ColdTop, T.Edge, 0.35f) : PksmPaint.Mix(T.ColdTop, new(110, 170, 250), 0.25f));
            }
            // A tube is round: lighter on one side, darker on the other, over all it holds.
            var top = fan.Table >= 1 ? TableIn - 3 : now + 6;
            if (top - Hub > 4)
            {
                Slice(art, Hub + 1, top, from + 0.22f, from + 1.7f, 0, DialPlate.Flat(new SKColor(150, 195, 255, (byte)(hot ? 50 : 26))));
                Slice(art, Hub + 1, top, to - 2.3f, to - 0.22f, 0, DialPlate.Flat(new SKColor(2, 14, 44, (byte)(T.Light ? 34 : 70))));
            }
            if (fan.Table > 0 || _bench is null) return;
            // Where it stood when the page opened: under the plate that went up, over the one that came down.
            var (before, change) = (At(was), (int)MathF.Round(fan.Now[i]) - (int)was);
            if (change > 1) Line(art, before, from + 0.35f, to - 0.35f, T.Rim, 1.6f);
            if (change < -1)
            {
                Line(art, before + Head, from + 0.35f, to - 0.35f, T.Rim, 1.6f);
                var gap = before - now;
                // The plate under the cursor says it itself.
                if (!hot || gap > 17) Words(art, change.ToString(), gap > 17 ? (before + now) / 2 + Head : before + Head + 9, Angle(i), 0, DropInk, gap > 21 ? 16 : 12);
            }
        }, Around(Hub, Rim, from, to, 8));
    }

    private static float Between(float from, float to, float t) => DialShapes.Between(from, to, t);

    /// <summary>Faint lines across a tube, one every so many points.</summary>
    private void Rings(ChipArt a, Fan fan, int i, float from, float to, float l, float r, SKColor ink)
    {
        var step = _bench is not null ? 50 : fan.Best[i] <= 40 ? 10 : 50;
        if (Rise(i) < 1) return;
        for (var v = step; v < fan.Best[i]; v += step)
            if (fan.R(v) is var at && at >= MathF.Max(from, Hub + 24) && at < to - 1) Line(a, at, l, r, ink);
    }

    // ── Its number ─────────────────────────────────────────────────────────

    /// <summary>What the number under a plate stands clear of: the line that says where the stat was.</summary>
    private (float Less, float Now, float? Cut) Room(Fan fan, int i)
    {
        var cut = _bench is not null && MathF.Abs(_before[i] - fan.Now[i]) > 1 ? R(fan, _before[i], i) : (float?)null;
        return (_bench is null ? R(fan, fan.Now[i], i) : R(fan, fan.Less[i], i), R(fan, fan.Now[i], i), cut);
    }

    /// <summary>What the number gives, on its colour, then the number itself. The one under the cursor has its box instead.</summary>
    private void Number(ChipArt a, Fan fan, int i)
    {
        if (fan.Table > 0) return;
        var hot = fan.Focus[i] > 0.5f;
        var page = Page;
        var (value, gain, small) = ((int)MathF.Round(fan.Values[i]), _turning && Playing("move") ? 0 : (int)MathF.Round(fan.Now[i] - fan.Less[i]), Small());
        var counted = page is TunePage.Training or TunePage.IVs && !(_bench is null) && !(hot && _sets is null);
        var known = _limits.ValuesKnown;
        Keep(a, "number" + i, (fan.Scale, fan.Now[i], fan.Less[i], value, gain, hot, small, counted, Rise(i), page), art =>
        {
            var (less, now, cut) = Room(fan, i);
            var (p, q) = (less, now);
            if (cut is { } line && line > p + 2 && line < q) (p, q) = line - p > q - line ? (p, line - 1) : (line + 1, q);
            var ink = InkOf(i);
            if (_bench is not null && gain > 0 && !hot && q - p >= (counted ? 13 : 10))
                Words(art, $"+{gain}", (p + q) / 2, Angle(i), 0, SKColors.White, q - p >= 17 ? 16 : 12, PksmPaint.Mix(ink, SKColors.Black, 0.55f));
            if (!counted) return;
            var r = less - 11.5f;
            // Under the line, never through it.
            if (cut is { } at && at > r - 9 && at < r + 9) r = at - 11.5f;
            var trained = page == TunePage.IVs && _limits.Trained[i];
            Words(art, known ? Many(value) : "?", r, Angle(i), trained ? -5 : 0, value > 0 ? T.Value : PksmPaint.Mix(T.Faint, T.ColdInk, 0.25f), small ? 12 : value > 9999 ? 12 : 20);
            if (trained) Mark(art, DialArt.Tick, On(r, Angle(i), ChipArt.Measure(value.ToString(), 20) / 2 + 3), Angle(i) + 90, T.Best, 1);
        }, Around(Hub - 12, Longest + 30, Angle(i) - Half(i), Angle(i) + Half(i), 8));
    }

    private bool Small() => _turning && Playing("move") && MathF.Abs(At("move") - 0.5f) < 0.2f;

    /// <summary>The number under the cursor, in its box with the way it can go.</summary>
    private void Box(ChipArt a, Fan fan)
    {
        if (!Filling || !Turns(_stat)) return;
        var both = GameBoy && _stat == 3 && !OneSpecial;
        var angle = both ? -90 + Gap + Wide : Angle(_stat);
        // The box follows the cursor from tube to tube.
        if (Playing("move") && fan.Focus[_stat] < 0.5f) return;
        var part = Part;
        var value = (int)MathF.Round(fan.Values[_stat]);
        var (up, down) = (TuneMath.Step(_limits, _now, part, _stat, 1) != _now.Of(part)[_stat], TuneMath.Step(_limits, _now, part, _stat, -1) != _now.Of(part)[_stat]);
        var (less, now, _) = Room(fan, _stat);
        if (both) less = MathF.Min(less, Room(fan, 4).Less);
        if (_bench is null)
        {
            // The plate is the number itself.
            var plate = now + 17;
            Keep(a, "box", (now, angle, up, down), art =>
            {
                Mark(art, DialArt.Up, On(plate + 4.7f, angle, 28), angle + 90, up ? T.Rim : T.Line, 4 / 3f);
                Mark(art, DialArt.Down, On(plate - 4.7f, angle, 28), angle + 90, down ? T.Rim : T.Line, 4 / 3f);
            }, Around(now, now + Head, angle - 8, angle + 8, 12));
            Arrows(plate, angle);
            return;
        }
        var trained = part == TunePart.IVs && _limits.Trained[_stat];
        Keep(a, "box", (less, now, angle, value, up, down, trained, Small()), art =>
        {
            var r = less - 12.5f;
            var text = Many(value);
            // The box stays on its tube: long numbers are written smaller.
            var size = DialShapes.SizeFor(text, OneSpecial && _stat == 3 ? 90 : 44, Small() ? 16 : 24);
            var wide = MathF.Max(31, ChipArt.Measure(text, size) / 2 + 13 + (trained ? 7 : 0));
            var turn = wide / r * 180 / MathF.PI;
            var shape = Slice(art, r - 14, r + 14, angle - turn, angle + turn, 3, new(T.Dark, T.Dark, T.Rim, 1.6f));
            Words(art, text, r + 0.6f, angle, trained ? -10.5f : -5.5f, T.Ink, size, SKColors.Transparent);
            if (trained) Mark(art, DialArt.Tick, On(r + 1, angle, ChipArt.Measure(text, size) / 2 - 4), angle + 90, T.Best, 1);
            var beside = wide - 8.5f;
            Mark(art, DialArt.Up, On(r + 4.7f, angle, beside), angle + 90, up ? T.Rim : T.Line, 4 / 3f);
            Mark(art, DialArt.Down, On(r - 4.7f, angle, beside), angle + 90, down ? T.Rim : T.Line, 4 / 3f);
        }, Around(less - 30, less + 6, angle - 8, angle + 8, 12));
        // Larger than they look: a finger is.
        var (at, side) = (less - 12.5f, 31f);
        Tap(_wheel.Slice(at - 16, at + 24, angle - side / at * 57.3f, angle + side / at * 57.3f, 0), () => Run(TypeAsync));
        Arrows(at, angle);
    }

    /// <summary>Where a finger steps the number: over the two arrows, and well around them.</summary>
    private void Arrows(float radius, float angle)
    {
        var (from, wide) = (angle + 11 / radius * 57.3f, 27 / radius * 57.3f);
        Tap(_wheel.Slice(radius, radius + 24, from, from + wide, 0), () => Step(1, false));
        Tap(_wheel.Slice(radius - 24, radius, from, from + wide, 0), () => Step(-1, false));
    }

    // ── Its plate ──────────────────────────────────────────────────────────

    private float HeadAt(Fan fan, int i) => Between(R(fan, fan.Now[i], i), TableOut + 2, fan.Table);

    /// <summary>The stat on its plate, riding the end of its tube; under the cursor, with what it won or lost.</summary>
    private void Plate(ChipArt a, Fan fan, int i)
    {
        var focus = fan.Focus[i];
        var table = fan.Table > 0.5f;
        var hot = focus > 0.5f;
        var falls = table && Why is null && NatureFacts.Lowered(_nature) == i;
        var stat = (int)MathF.Round(fan.Now[i]);
        var change = _bench is null ? 0 : stat - _before[i];
        var tall = Between(Head + 4 * focus, 43 - 2 + (hot ? 3 : 0), fan.Table);
        var known = _bench is not null || _limits.ValuesKnown;
        // On Level, a rise too small to be written on the tube is told on its plate. A loss is told over it.
        var thin = Page == TunePage.Level && !table && change > 0 && R(fan, fan.Now[i], i) - R(fan, _before[i], i) < 10;
        Keep(a, "plate" + i, (HeadAt(fan, i), focus, table, falls, stat, change, tall, known, _sets is null, thin), art =>
        {
            var (r, angle) = (HeadAt(fan, i), Angle(i));
            var wider = Between(-0.35f + 1.35f * focus, hot ? 0.5f : -0.35f, fan.Table);
            var look = hot ? DialPlate.Gloss : falls ? DialPlate.Rest : DialPlate.Cold;
            var shape = Slice(art, r, r + tall, angle - Half(i) - wider, angle + Half(i) + wider, 4, look, shadow: true);
            Tap(shape, () => Touch(i));
            var shade = hot ? IceShade : (SKColor?)null;
            var ink = hot ? T.Ink : falls ? Quiet : T.ColdInk;
            if (_bench is null && table) { Words(art, StatName(i), r + tall / 2, angle, 0, ink, 12, shade); return; }
            Words(art, StatName(i), r + tall - 8, angle, 0, ink, 12, shade);
            var (text, size) = (known ? stat.ToString() : "?", table || thin ? 24f : hot ? 32f : 28f);
            var delta = change != 0 && (table || hot && _sets is null || thin) ? change.ToString("+0;-0") : "";
            var (wide, more) = (ChipArt.Measure(text, size), delta.Length > 0 ? ChipArt.Measure(delta) + 3 : 0);
            Words(art, text, r + (table ? 13.5f : 16 + focus), angle, -more / 2, falls ? T.ColdInk : T.Ink, size, shade);
            if (more > 0) Words(art, delta, r + (table ? 12 : 14.5f + focus), angle, wide / 2 + 3 - more / 2 + (more - 3) / 2, hot ? T.Ink : change > 0 ? RiseInk : DropInk, 12, shade);
        }, Around(Hub, Rim + 8, Angle(i) - Half(i) - 1, Angle(i) + Half(i) + 1, 8));
    }

    /// <summary>A finger on a tube or its plate: takes it, and types into the one already taken.</summary>
    private void Touch(int stat)
    {
        if (_sets is not null || !Filling) return;
        if (GameBoy && stat == 4) stat = 3;
        if (!Turns(stat)) return;
        if (stat == _stat) Run(TypeAsync); else Pick(stat);
    }

    private static readonly Dictionary<string[], SKPath> Marks = [];

    /// <summary>A small drawing turned with the tube it is on, its middle on the point.</summary>
    private static void Mark(ChipArt a, string[] rows, SKPoint at, float degrees, SKColor ink, float cell)
    {
        if (!Marks.TryGetValue(rows, out var path))
        {
            using var region = new SKRegion();
            for (var y = 0; y < rows.Length; y++)
                for (var x = 0; x < rows[y].Length; x++)
                    if (rows[y][x] == '#') region.Op(new SKRectI(x, y, x + 1, y + 1), SKRegionOperation.Union);
            Marks[rows] = path = region.GetBoundaryPath();
        }
        a.Around(at, degrees, () =>
        {
            a.Canvas.Scale(cell);
            a.Canvas.Translate(-rows[0].Length / 2f, -rows.Length / 2f);
            using var paint = new SKPaint { Color = ink, IsAntialias = true };
            a.Canvas.DrawPathPx(path, paint);
        });
    }

    // ── The rim and its number ─────────────────────────────────────────────

    private void Gauge(ChipArt a, Fan fan)
    {
        // As far as the page's edges, whatever its width.
        var end = MathF.Min(80, MathF.Asin(MathF.Min(1, (a.Page.Width / 2 + 24) / Rim)) * 180 / MathF.PI);
        var over = _page == TunePage.Training && fan.Count < 0 && _limits.TrainingTotal is not null;
        var (from, to) = (MathF.Max(-end, fan.RimFrom), fan.RimTo);
        var level = _page == TunePage.Level;
        Keep(a, "rim", (from, to, over, end), art =>
        {
            Slice(art, Rim, Rim + 5, -90 - end, -90 + end, 0, DialShapes.Dark);
            var lit = over ? new DialPlate(DialShapes.BadInk, PksmPaint.Mix(DialShapes.BadInk, SKColors.Black, 0.2f), null, 0) : new DialPlate(T.Rim, T.Best, null, 0);
            if (to - from > 0.05f) Slice(art, Rim, Rim + 5, -90 + from, -90 + to, 0, lit);
        }, Around(Rim, Rim + 6, -90 - end, -90 + end, 6));
        if (!level) return;
        var met = _limits.MetLevel > _now.Level ? _limits.MetLevel : 0;
        var knob = _turning ? to : KnobAt(0) + (fan.RimTo - KnobAt(0));
        Keep(a, "knob", (knob, met), art =>
        {
            void Notch(int at, SKColor ink) => Slice(art, Rim - 4, Rim + 9, -90 + KnobAt(at) - 0.28f, -90 + KnobAt(at) + 0.28f, 0, DialPlate.Flat(ink));
            Notch(_entry.Level, T.Rim);
            if (met > 0) Notch(met, DialShapes.BadInk);
            Slice(art, Rim - 6, Rim + 12, -91 + knob, -89 + knob, 2.5f, DialPlate.Gloss, shadow: true);
        }, Around(Rim - 6, Rim + 12, -90 - end, -90 + end, 6));
    }

    /// <summary>The plate that hangs from the rim over the Pokémon.</summary>
    private void Dial(ChipArt a, Fan fan)
    {
        var page = Page;
        var level = page == TunePage.Level;
        var nature = page == TunePage.Nature;
        var top = Between(Rim - 4, RailIn - 4, fan.Ready);
        var deep = Between(Between(62, 76, fan.Table), 56, fan.Ready);
        var count = (int)MathF.Round(fan.Count);
        var (text, label) = page switch
        {
            TunePage.Level => (count.ToString(), _now.Level == _entry.Level ? "Level" : $"was {_entry.Level}"),
            TunePage.Nature => (NatureName(_nature), ""),
            _ when !_limits.ValuesKnown => ("?", IvOrTraining(page)),
            TunePage.IVs => (Many(count), $"of {Many(_limits.Whole(TunePart.IVs, Seen))}"),
            _ when _limits.TrainingTotal is not null => count < 0 ? ((-count).ToString(), "too many") : (count.ToString(), "EVs left"),
            _ when _limits.Kind == TrainingKind.StatExp => (Many(count), "Stat Exp in all"),
            _ => (Many(count), $"of {Many(_limits.Whole(TunePart.Training, Seen))}"),
        };
        var over = page == TunePage.Training && count < 0;
        var live = level && Why is null;
        var mint = nature && _bench?.Mint is not null;
        var shape = _wheel.Slice(top - deep, top, -90 - Gap + 1.4f, -90 + Gap - 1.4f, 4);
        Keep(a, "dial", (top, deep, text, label, over, live, Small(), nature ? _nature : -1, _now.Level is 1 or 100 ? _now.Level : 0), art =>
        {
            var x = _wheel.X;
            float Y(float radius) => _wheel.Y - radius;
            art.Plate(shape, live ? Lit with { Width = 1.6f } : DialPlate.Cold);
            if (nature)
            {
                art.Say(text, x, Y(506), T.Ink, SKTextAlign.Center, DialShapes.SizeFor(text, 116, 24, 16));
                var (up, down) = (NatureFacts.Raised(_nature), NatureFacts.Lowered(_nature));
                if (mint || up is null)
                {
                    art.Say(mint ? "Its mint decides" : "Changes nothing", x, Y(476), T.ColdInk, SKTextAlign.Center);
                    return;
                }
                Pull(art, Long[up.Value], true, x, Y(483));
                Pull(art, Long[down!.Value], false, x, Y(468));
                return;
            }
            var size = Small() ? 32 : DialShapes.SizeFor(text, 112, Between(40, 36, fan.Ready) > 38 ? 40 : 36, 24);
            var ink = over ? DialShapes.BadInk : T.Ink;
            art.Say(text, x, Y(Between(501, 481, fan.Ready)), ink, SKTextAlign.Center, size, live ? IceShade : null);
            art.Say(label, x, Y(Between(474, 456, fan.Ready)), over ? DialShapes.BadInk : level ? T.Ink : T.Best, SKTextAlign.Center);
            if (!live) return;
            var beside = ChipArt.Measure(text, size) / 2 + 10;
            Mark(art, DialArt.Up, new(x + beside, Y(506)), 0, _now.Level < 100 ? T.Rim : T.Line, 5 / 3f);
            Mark(art, DialArt.Down, new(x + beside, Y(496)), 0, _now.Level > 1 ? T.Rim : T.Line, 5 / 3f);
        }, Around(top - deep, top, -90 - Gap, -90 + Gap, 6));
        if (!live || Playing("move") && _turning) return;
        Tap(shape, () => Run(TypeAsync));
        var (cx, cy) = (_wheel.X + ChipArt.Measure(text, 40) / 2 - 3, _wheel.Y - 501);
        Tap(new SKRect(cx, cy - 24, cx + 30, cy), () => SetLevel(_now.Level + 1));
        Tap(new SKRect(cx, cy, cx + 30, cy + 22), () => SetLevel(_now.Level - 1));
    }

    private string IvOrTraining(TunePage page) => page == TunePage.IVs ? IvName : TrainingName;

    /// <summary>A stat a nature raises or lowers, its arrow before it, centred.</summary>
    private static void Pull(ChipArt a, string stat, bool up, float x, float y)
    {
        var ink = up ? RiseInk : DropInk;
        var left = x - (ChipArt.Measure(stat) + 9) / 2;
        a.Say(stat, left + 9, y, ink);
        a.Glyph(up ? DialArt.Up : DialArt.Down, left, y - 2, ink);
    }

    // ── The corners ────────────────────────────────────────────────────────

    /// <summary>Where the last tube passes at a height: the corners' plates stop there.</summary>
    private float Edge(float y, bool right)
    {
        var d = (_wheel.Y - y) * MathF.Tan((Span + 0.35f) * MathF.PI / 180) + 6;
        return right ? _wheel.X + d : _wheel.X - d;
    }

    private void Corner(ChipArt a, bool right, float top, float bottom, DialPlate look)
    {
        var end = right ? a.Page.Width + 12 : -12;
        a.Plate([new(end, top), new(Edge(top, right), top, 3), new(Edge(bottom, right), bottom, 3), new(end, bottom)], look);
    }

    /// <summary>Whether an outer tube is under the cursor and so short that its plate reaches over the corner.</summary>
    private bool Low(int stat) => Filling && _sets is null && _stat == stat && _next.R(_next.Now[stat]) < Hub + 62;

    private const float RowHigh = 16.5f, RowStep = 18, LastRow = 311;

    /// <summary>What the stat under the cursor is made of, or all six where the page is about all of them.</summary>
    private void Parts(ChipArt a, float aside)
    {
        var (seen, page) = (Seen, Page);
        var part = PartOf(page);
        var stat = page == TunePage.Nature && Why is null && NatureFacts.Raised(_nature) is { } up ? up : page == TunePage.Nature ? -1 : _stat;
        var all = page == TunePage.Level || _sets is not null || stat < 0;
        var foot = a.Page.Spare;
        Keep(a, "parts", (seen.Level, seen.Nature, string.Join(',', seen.IVs), string.Join(',', seen.Training), stat, all, part, aside, Low(0)), art =>
        {
            art.Canvas.Translate(aside, 0);
            if (_bench is not { } bench)
            {
                if (page is not (TunePage.Training or TunePage.IVs) || !_limits.ValuesKnown) return;
                Row(art, LastRow + foot, NameOf(page), "", $"{Many(seen.Of(part)[stat])} of {Many(_limits.Most(part, stat, seen))}", true, false);
                Title(art, LastRow - RowStep + foot, StatName(stat), InkOf(stat));
                return;
            }
            var shares = TuneMath.Shares(bench, seen, part);
            int Share(TunePart of) => all ? (OneSpecial ? shares[of].Sum() - shares[of][4] : shares[of].Sum()) : shares[of][stat];
            string Amount(IReadOnlyList<int> values) => Many(all ? values.Sum() : values[stat]);
            static string Signed(int v) => v == 0 ? "0" : v.ToString("+#,0;-#,0", CultureInfo.InvariantCulture);
            var rows = new List<(TunePart Part, string Label, string Amount, string Value)>
            {
                (TunePart.Level, "Lv.", seen.Level.ToString(CultureInfo.InvariantCulture), Many(Share(TunePart.Level))),
                (TunePart.IVs, IvName, Amount(seen.IVs), Signed(Share(TunePart.IVs))),
                (TunePart.Training, TrainingName, Amount(seen.Training), Signed(Share(TunePart.Training))),
            };
            if (_limits.HasNature) rows.Add((TunePart.Nature, NatureName(bench.Mint ?? seen.Nature), "", Signed(Share(TunePart.Nature))));
            var y = LastRow - RowStep * (rows.Count - 1) + foot;
            Title(art, y - RowStep, all ? "All six" : StatName(stat), all ? T.Best : InkOf(stat));
            foreach (var row in rows)
            {
                Row(art, y, row.Label, row.Amount, row.Value, row.Part == part, all);
                y += RowStep;
            }
        }, new SKRect(-2, 230 + foot, 260, 331 + foot));
    }

    private void Title(ChipArt a, float y, string text, SKColor ink)
    {
        Corner(a, false, y, y + 16, DialPlate.Cold);
        a.Rect(7, y + 3, 11, y + 13, ink);
        a.Say(text, 15, y + 8.5f, T.Ink);
    }

    private void Row(ChipArt a, float y, string label, string amount, string value, bool lit, bool small)
    {
        Corner(a, false, y, y + RowHigh, lit ? DialPlate.Rest : DialShapes.Dark);
        var m = y + RowHigh / 2;
        var end = Edge(m, false) - 5;
        if (Low(0)) end -= 9;
        var wide = ChipArt.Measure(value, small ? 12 : 16);
        label = ChipArt.Fit(label, end - wide - 7);
        a.Say(label, 6, m + 0.5f, lit ? T.Ink : Quiet);
        var x = 9 + ChipArt.Measure(label);
        // Four figures beside "Lv. 100": the two numbers must not read as one.
        if (end - wide - x - ChipArt.Measure(amount) < 5) x -= 2.5f;
        if (amount.Length > 0 && x + ChipArt.Measure(amount) < end - wide - 2) a.Say(amount, x, m + 0.5f, T.Best);
        a.Say(value, end, m + (small ? 0.5f : 0), T.Ink, SKTextAlign.Right, small ? 12 : 16);
    }

    /// <summary>What the Pokémon is worth: its six stats together, its stars, its Hidden Power.</summary>
    private void Worth(ChipArt a, float aside)
    {
        var seen = Seen;
        var total = _bench?.Stats(seen) is { } stats ? stats.Sum() - (OneSpecial ? stats[4] : 0) : (int?)null;
        var stars = _limits.ValuesKnown && !GameBoy && _limits.IvChoices is null ? IvRank.Stars(seen.IVs) : 0;
        var power = Power(seen);
        var before = power == _powerBefore ? null : _powerBefore;
        var foot = a.Page.Spare;
        var beside = Low(5) ? 7 : 0;
        Keep(a, "worth", (total, stars, power, before, aside, beside), art =>
        {
            art.Canvas.Translate(aside, 0);
            var (w, y) = (art.Page.Width, LastRow + foot);
            if (power is { } type)
            {
                Corner(art, true, y - RowStep, y + RowHigh, DialShapes.Dark);
                art.Say("Hidden Power", w - 5, y - RowStep + 9, Quiet, SKTextAlign.Right);
                var x = w - 5 - Tag(type);
                art.TypeTag(type, x, y - 1);
                if (before is { } old)
                {
                    art.TypeTag(old, x - 12 - Tag(old), y - 1);
                    Mark(art, DialArt.Up, new(x - 6, y + 6.5f), 90, T.Rim, 1);
                }
                if (Filling) Tap(new SKRect(w - 140, y - RowStep, w + 1, y + RowHigh + 3), OpenPowers);
                y -= 2 * RowStep;
            }
            if (stars > 0)
            {
                Corner(art, true, y, y + RowHigh, DialShapes.Dark);
                art.Say("Potential", MathF.Min(Edge(y + RowHigh / 2, true) + 3 + beside, w - 6 - 9 * stars - ChipArt.Measure("Potential")), y + RowHigh / 2 + 0.5f, Quiet);
                for (var i = 0; i < stars; i++) art.Glyph(DialArt.Star, w - 12 - 9 * i, y + 4, Pksm.ShinyGold);
                y -= RowStep;
            }
            if (total is not { } sum) return;
            Corner(art, true, y, y + RowHigh, DialShapes.Dark);
            art.Say("Total", Edge(y + RowHigh / 2, true) + 7 + beside, y + RowHigh / 2 + 0.5f, Quiet);
            art.Say(Many(sum), w - 5, y + RowHigh / 2 + 0.5f, T.Ink, SKTextAlign.Right);
        }, new SKRect(a.Page.Width - 260, 230 + foot, a.Page.Width + 1, 331 + foot));
    }

    private static float Tag(int type) => ChipArt.Round(ChipArt.Measure(ChipArt.TypeName(type))) + 12;

    /// <summary>The Hidden Power plate: the types, one tap away from the numbers page too.</summary>
    private void OpenPowers()
    {
        if (_sets is not null || _limits.IvWhy is not null) return;
        GoTo(TunePage.IVs);
        MenuSounds.Play(MenuSound.Open);
        OpenSets();
        if (_sets is { } sets && Power(_now) is { } type) PickSet(Math.Max(0, sets.ToList().FindIndex(set => set.Type == type)));
    }

    // ── The names ──────────────────────────────────────────────────────────

    private void NamePlate(ChipArt a, float aside)
    {
        var shiny = !_target.IsEgg && (GameBoy && _bench?.Side(Seen) is { } side ? side.Shiny : _target.Detail.IsShiny);
        Keep(a, "name", (_now.Level, shiny, aside), art =>
        {
            art.Canvas.Translate(aside, 0);
            var level = $"Lv. {_now.Level}";
            var wide = ChipArt.Measure(level) + 26;
            art.Plate(DialArt.Lean(-14, wide - 4, 61, 77, 16 * DialShapes.BannerLean, 2.5f), DialShapes.Dark);
            art.Banner(Name, -9, 26, 59, DialPlate.Gloss, 24, room: 140, star: shiny);
            art.Say(level, 8, 69, T.Best);
        }, new SKRect(-2, 20, 230, 82));
    }

    private void NaturePlate(ChipArt a, float aside)
    {
        if (!_limits.HasNature) return;
        var by = _bench?.Mint ?? _now.Nature;
        var taken = Playing("taken") ? 1 - DialShapes.Settle(At("taken")) : 0;
        Keep(a, "nature", (_now.Nature, by, taken, aside), art =>
        {
            art.Canvas.Translate(aside, 0);
            var w = art.Page.Width;
            var (up, down) = (NatureFacts.Raised(by), NatureFacts.Lowered(by));
            if (up is { } raised && down is { } lowered)
            {
                var wide = MathF.Max(ChipArt.Measure(Long[raised]), ChipArt.Measure(Long[lowered])) + 30;
                art.Plate(DialArt.Lean(w - wide, w + 14, 61, 91, 30 * DialShapes.BannerLean, 2.5f), DialShapes.Dark);
                foreach (var (stat, rises, y) in new[] { (raised, true, 69.5f), (lowered, false, 82.5f) })
                {
                    art.Say(Long[stat], w - 8, y, rises ? RiseInk : DropInk, SKTextAlign.Right);
                    art.Glyph(rises ? DialArt.Up : DialArt.Down, w - 18 - ChipArt.Measure(Long[stat]), y - 2, rises ? RiseInk : DropInk);
                }
            }
            // The one just taken lands on its plate.
            art.Banner(NatureName(_now.Nature), w + 15, 26, 59, taken > 0.3f ? DialPlate.Gloss : DialPlate.Cold, 24, SKTextAlign.Right, 120);
        }, new SKRect(a.Page.Width - 210, 20, a.Page.Width + 1, 98));
    }

    // ── The tabs ───────────────────────────────────────────────────────────

    /// <summary>The pages, as on every wheel; between two of them the iced plate slides along the strip.</summary>
    private void Tabs(ChipArt a, Fan fan)
    {
        if (_sets is not null)
        {
            Keep(a, "title", 0, art =>
            {
                var wide = ChipArt.Measure("Ready-made", 16) + 26;
                art.Plate(DialArt.Lean(_wheel.X - wide / 2 - 3, _wheel.X + wide / 2 - 3, 2, 22, 20 * DialShapes.BannerLean, 2.5f), DialPlate.Cold);
                art.Say("Ready-made", _wheel.X, 12, T.Ink, SKTextAlign.Center, 16);
            }, new SKRect(_wheel.X - 90, -2, _wheel.X + 90, 28));
            return;
        }
        Keep(a, "tabs", fan.Tab, art =>
        {
            string[] names = [.. _pages.Select(NameOf)];
            var whole = fan.Tab == MathF.Floor(fan.Tab);
            art.Strip(names, whole ? (int)fan.Tab : -1, _wheel.X, (i, shape) =>
            {
                if (_limits.Why(PartOf(_pages[i])) is not null && i != (int)MathF.Round(fan.Tab)) art.Plate(shape, DialPlate.Flat(T.Page.WithAlpha(120)));
                Tap(shape, () => GoTo(_pages[i]));
            }, 2, 22);
            if (whole) return;
            var widths = names.Select(n => ChipArt.Round(ChipArt.Measure(n)) + 16).ToArray();
            var first = ChipArt.Round(_wheel.X - widths.Sum() / 2 - 3);
            var (at, t) = ((int)fan.Tab, fan.Tab - MathF.Floor(fan.Tab));
            var x = first + widths.Take(at).Sum() + widths[at] * t;
            var wide = Between(widths[at], widths[at + 1], t);
            art.Plate(DialArt.Lean(x, x + wide, 0, 24, 24 * DialShapes.BannerLean, 2.5f), DialPlate.Gloss, shadow: true);
            art.Say(names[(int)MathF.Round(fan.Tab)], x + wide / 2 + 3, 12, T.Ink, SKTextAlign.Center);
        }, new SKRect(_wheel.X - 200, -4, _wheel.X + 200, 30));
        var half = _pages.Sum(page => ChipArt.Round(ChipArt.Measure(NameOf(page))) + 16) / 2;
        Tap(new SKRect(_wheel.X - half - 46, -8, _wheel.X - half - 2, 30), () => Turn(-1));
        Tap(new SKRect(_wheel.X + half + 2, -8, _wheel.X + half + 46, 30), () => Turn(1));
    }

    // ── The natures ────────────────────────────────────────────────────────

    /// <summary>
    /// The tubes turned into the table of the 25: a name stands on the tube it raises, on the ring that
    /// says what it lowers. HP, which no nature touches, carries the rings' names.
    /// </summary>
    private void Natures(ChipArt a, Fan fan, bool chosen)
    {
        var still = fan.Table >= 1;
        var (column, ring) = CellOf(_nature);
        if (chosen)
        {
            if (Why is null) Keep(a, "cell", (_nature, _now.Nature), art => Cell(art, column + 1, ring, column, ring, true), Around(TableIn - 4, TableOut + 4, Angle(column + 1) - 6, Angle(column + 1) + 6, 8));
            return;
        }
        Keep(a, "table", (Why is null ? _nature : -1, _now.Nature, still ? 1 : MathF.Floor(fan.Table * 60)), art =>
        {
            for (var i = 0; i < 6; i++)
                for (var j = 0; j < 5; j++)
                {
                    var under = TableOut - j * CellHigh;
                    // The plates climb and uncover the names under them.
                    if (!still && under > HeadAt(fan, i) + 4 || still && Why is null && (i - 1, j) == (column, ring)) continue;
                    Cell(art, i, j, Why is null ? column : -1, Why is null ? ring : -1, false);
                }
        });
    }

    private const float CellHigh = (TableOut - TableIn) / 5;

    private void Cell(ChipArt a, int i, int j, int column, int ring, bool chosen)
    {
        var angle = Angle(i);
        var r1 = TableOut - j * CellHigh;
        var r0 = r1 - CellHigh + 1.4f;
        var m = (r0 + r1) / 2 + 0.5f;
        var wider = chosen ? 0.15f : -0.35f;
        var up = chosen ? 2 : 0;
        var (row, tall) = (j == ring, i - 1 == column);
        if (i == 0)
        {
            Slice(a, r0, r1, angle - Wide / 2 - wider, angle + Wide / 2 + wider, 2, row ? DialPlate.Cold : DialShapes.Dark);
            var name = Long[j + 1];
            Words(a, name, m, angle, 5, row ? T.Ink : Quiet);
            Mark(a, DialArt.Down, On(m, angle, -ChipArt.Measure(name) / 2 - 3), angle + 90, row ? T.Rim : DropInk, 1);
            return;
        }
        var nature = NatureAt[i - 1, j];
        var now = nature == _now.Nature;
        var look = chosen ? DialPlate.Gloss : now ? Lit : row || tall ? DialPlate.Cold : DialPlate.Rest;
        var shape = Slice(a, r0 - up, r1 + up, angle - Wide / 2 - wider, angle + Wide / 2 + wider, 2 + up / 2f, look, chosen);
        if (Why is null) Tap(shape, () => { if (_nature == nature) UseNature(); else PickNature(nature); });
        var size = chosen && ChipArt.Measure(NatureName(nature), 16) < 66 ? 16 : 12;
        Words(a, ChipArt.Fit(NatureName(nature), 66, size), m, angle, 0, chosen || now ? T.Ink : row || tall ? T.ColdInk : i - 1 == j ? T.Faint : Quiet, size, chosen ? IceShade : null);
    }

    // ── The ready-made sets ────────────────────────────────────────────────

    private float[] _railWidths = [], _railAt = [];

    /// <summary>Each plate's place along the rail, in degrees from its left end.</summary>
    private void LayRail()
    {
        var turn = 180 / MathF.PI / (RailIn + 11);
        var words = _sets!.Select(set => (ChipArt.Measure(set.Name) + (set.Type is null ? 0 : 11)) * turn).ToArray();
        var pad = _sets!.Count <= 4 ? 34 * turn : _sets.Count <= 8 ? MathF.Max(0, (2 * Span - words.Sum()) / _sets.Count) : 20 * turn;
        _railWidths = [.. words.Select(w => w + pad)];
        _railAt = new float[_railWidths.Length];
        for (var i = 1; i < _railAt.Length; i++) _railAt[i] = _railAt[i - 1] + _railWidths[i - 1];
    }

    /// <summary>How far the rail is turned so that a plate shows, in degrees: centred as far as its ends allow.</summary>
    private float RailFor(int set)
    {
        LayRail();
        var whole = _railWidths.Sum();
        return whole <= 2 * Span + 0.1f ? whole / 2 : Math.Clamp(_railAt[set] + _railWidths[set] / 2, Span, whole - Span);
    }

    private void TurnRail(float by)
    {
        var whole = _railWidths.Sum();
        if (whole <= 2 * Span + 0.1f) return;
        _next = _next with { Rail = Math.Clamp(_gripFrom + by, Span, whole - Span) };
        Skip("move");
        Redraw();
    }

    /// <summary>Let go: the plate nearest the middle is the one looked at.</summary>
    private void SettleRail()
    {
        var middle = _next.Rail;
        var near = 0;
        for (var i = 1; i < _railAt.Length; i++)
            if (MathF.Abs(_railAt[i] + _railWidths[i] / 2 - middle) < MathF.Abs(_railAt[near] + _railWidths[near] / 2 - middle)) near = i;
        if (_railWidths.Sum() > 2 * Span + 0.1f) _set = near;
        Move(0.2f);
    }

    /// <summary>The sets ride a rail under the rim; the tubes already stand where the one looked at would put them.</summary>
    private void Rail(ChipArt a, Fan fan)
    {
        if (_sets is not { } sets) return;
        var open = fan.Ready;
        Keep(a, "rail", (fan.Rail, _set, open), art =>
        {
            var reach = MathF.Min(Span, _railWidths.Sum() / 2) * open + 0.3f;
            Slice(art, RailIn - 1.5f, Rim - 1, -90 - reach, -90 + reach, 0, DialPlate.Flat(T.Dark));
            art.Inside(_wheel.Slice(RailIn - 5, Rim + 6, -90 - reach - 0.2f, -90 + reach + 0.2f, 0), () =>
            {
                for (var pass = 0; pass < 2; pass++)
                    for (var i = 0; i < sets.Count; i++)
                        if ((i == _set) == (pass == 1)) Ready(art, sets[i], i, fan.Rail, open);
            });
        }, Around(RailIn - 5, Rim + 6, -91 - Span, -89 + Span, 6));
    }

    private void Ready(ChipArt a, ReadySet set, int i, float turned, float open)
    {
        // The rail opens like the fan, from the middle.
        var angle = -90 + (_railAt[i] + _railWidths[i] / 2 - turned) * open;
        if (MathF.Abs(angle + 90) > Span + _railWidths[i] / 2) return;
        var on = i == _set;
        var half = _railWidths[i] / 2 - (on ? 0.02f : 0.12f);
        var shape = Slice(a, RailIn - (on ? 3 : 0), Rim - 2 + (on ? 5 : 0), angle - half, angle + half, 3, on ? DialPlate.Gloss : DialPlate.Cold, on);
        Tap(shape, () => { if (_set == i) UseSet(); else PickSet(i); });
        var m = (RailIn + Rim - 2) / 2 + (on ? 1 : 0);
        var ink = !set.Reachable ? T.Faint : on ? T.Ink : T.ColdInk;
        if (set.Type is { } type)
        {
            var c = SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(type));
            var at = On(m, angle, -ChipArt.Measure(set.Name) / 2 - 5);
            a.Around(at, angle + 90, () =>
            {
                using var bar = DialArt.Path([new(-2, -5.5f, 1), new(2, -5.5f, 1), new(2, 5.5f, 1), new(-2, 5.5f, 1)]);
                a.Plate(bar, DialPlate.Flat(set.Reachable ? c : PksmPaint.Mix(c, T.ColdBottom, 0.6f)));
            });
        }
        Words(a, set.Name, m, angle, set.Type is null ? 0 : 3, ink, 12, on ? IceShade : null);
    }
}
