using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// The fan on the upper screen: the cards, the ring of their values, the hub, and who is chosen.
internal sealed partial class CompareFan
{
    private const float Hub = 155, Ring = 204, BroadRing = 213, Longest = 333, Shortest = 272;
    private const float First = -175, Last = -5;
    private static readonly string[] LongStats = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed", MonComparison.Total];

    // Each beam of a card: where it starts and how wide it is, as parts of the card, and which of the types it has.
    private static readonly (float From, float Width, int Type)[] Rays = [(.03f, .26f, 0), (.34f, .05f, 1), (.44f, .30f, 1), (.80f, .05f, 0), (.89f, .08f, 1)];

    /// <summary>Where one card stands.</summary>
    private readonly record struct Card(int Mon, float From, float To, float Inner, float Outer, float Open, float Out)
    {
        public float Middle => (From + To) / 2;
    }

    protected override void Paint(ChipArt a)
    {
        var pose = Now();
        var still = At("move") >= 1;
        var stage = Stage();
        if (stage < 1)
        {
            if (still && stage <= 0) Keep(a, "fan", (_page, _chosen, Row, string.Join(',', _order), string.Join(',', _kept.Order()), _model), art => Wheel(art, pose));
            else Wheel(a, pose with { Sunk = MathF.Max(pose.Sunk, stage * stage) });
        }
        if (stage > 0) Ask(a, stage);
    }

    private void Wheel(ChipArt a, Pose pose)
    {
        var (w, foot) = (a.Page.Width, 331 + a.Page.Spare);
        var wheel = new DialWheel(ChipArt.Round(w / 2), foot + 31 + pose.Sunk * (Longest + a.Page.Spare));
        var ring = DialShapes.Between(Ring, BroadRing, pose.Broad);
        var cards = Cards(a, pose, ring);
        // Those further from the top lie under the others, the chosen one over all of them.
        var top = (Count - 1) / 2;
        var layers = cards.OrderBy(c => c.Open).ThenByDescending(c => MathF.Abs(pose.Seat[c.Mon] - top)).ToArray();
        foreach (var card in layers) Window(a, wheel, card, foot);
        foreach (var card in layers) Value(a, wheel, card, ring, pose.Fold);
        if (pose.Fold < 0.03f)
            foreach (var card in layers) if (card.Open < 0.5f) Name(a, wheel, card, ring);
        Middle(a, wheel, pose);

        // The plates in the corners go and come back with the next one's words.
        var q = _motion == Motion.Choose ? At("move") : 1;
        var (mon, away) = q >= 1 ? (_chosen, 0f) : q < 0.5f ? (_wasChosen, 4 * q * q) : (_chosen, 4 * (1 - q) * (1 - q));
        away = MathF.Max(away, pose.Sunk);
        Who(a, mon, away);
        Aside(a, mon, away);
        var pages = _model.Pages;
        a.Strip([.. pages.Select(p => _model[p].Title)], pages.ToList().IndexOf(_page), w / 2, (i, shape) => Tap(shape, () => Turn(pages[i])), 3 - 40 * pose.Sunk, 24 - 40 * pose.Sunk);
    }

    private Card[] Cards(ChipArt a, Pose pose, float ring)
    {
        const float all = Last - First;
        var wide = Count switch { 6 => 54f, 5 => 58f, 4 => 64f, _ => 76f };
        float[] widths = [.. pose.Open.Select(o => DialShapes.Between((all - wide) / (Count - 1), wide, o))];
        var cards = new Card[Count];
        for (var i = 0; i < Count; i++)
        {
            var from = First;
            for (var k = 0; k < Count; k++)
                if (k != i) from += widths[k] * Math.Clamp(pose.Seat[i] - pose.Seat[k] + 0.5f, 0, 1);
            from = DialShapes.Between(from, -90 - widths[i] / 2, Math.Clamp(pose.Fold, 0, 1));
            var to = from + widths[i];
            var outward = 8 * pose.Out[i];
            var least = Shortest + 26 * pose.Broad;
            var length = DialShapes.Between(least, Longest, pose.Length[i]) + a.Page.Spare * 0.8f;
            // The lowest ones stop at the screen's edge.
            var lean = Math.Clamp(MathF.Min(from + 180, -to), 0, 60) * MathF.PI / 180;
            length = MathF.Min(length, (a.Page.Width / 2 - 8) / MathF.Cos(lean) - outward);
            // Pulled out on top, it stops under the pages.
            var above = MathF.Max(0, MathF.Max(from + 90, -90 - to)) * MathF.PI / 180;
            if (above < 1) length = MathF.Min(length, (335 + a.Page.Spare) / MathF.Cos(above) - outward);
            cards[i] = new(i, from, to, ring - 6 + outward, length + outward, pose.Open[i], outward);
        }
        return cards;
    }

    /// <summary>The key bar's top, as the wheel sees it: it takes its words down with it.</summary>
    private static float FootOf(DialWheel wheel) => wheel.Y - 31;

    /// <summary>How far left and right a circle around the wheel's middle goes at a height.</summary>
    private static float Half(DialWheel wheel, float radius, float y) => MathF.Sqrt(MathF.Max(0, radius * radius - (wheel.Y - y) * (wheel.Y - y)));

    // ── The cards ──────────────────────────────────────────────────────────

    private DialBody? BodyOf(int mon)
    {
        if (!_model.Mons[mon].IsEgg) return Front(_model.Mons[mon].Look);
        return EggSprite.Get() is { } egg ? new DialBody(egg, new SKRectI(0, 0, egg.Width, egg.Height)) : null;
    }

    /// <summary>Its face, as a part of the picture.</summary>
    private FrontFace FaceOf(int mon, DialBody body)
    {
        if (_model.Mons[mon].IsEgg) return new(0.5f, 0.45f);
        var face = FrontFocus.Of(_model.Mons[mon].Look, body.Drawn.Width, body.Drawn.Height);
        return face with { X = Math.Clamp(face.X / body.Drawn.Width, 0, 1), Y = Math.Clamp(face.Y / body.Drawn.Height, 0, 1) };
    }

    /// <summary>The colours behind it; an egg doesn't tell its types.</summary>
    private static SKColor[] TypesOf(MonSummary mon) => mon.IsEgg || mon.Types.Count == 0 ? [Quiet, DialTone.Current.Edge] : [.. mon.Types.Select(t => InfoKit.TypeColor(t).ToSKColor())];

    /// <summary>One Pokémon's window. The chosen one steps out of it, except over the edge it stands on.</summary>
    private void Window(ChipArt a, DialWheel wheel, Card card, float foot)
    {
        var t = DialTone.Current;
        var on = card.Open > 0.5f;
        var pad = 0.75f - 0.35f * card.Open;
        var (from, to) = (card.From + pad, card.To - pad);
        using var shape = DialArt.Path(wheel.Slice(card.Inner, card.Outer, from, to, 4));
        a.Plate(shape, DialPlate.Flat(t.Panel), shadow: on);
        var types = TypesOf(_model.Mons[card.Mon]);
        a.Inside(shape, () => Beams(a, wheel, types, from, to, card.Inner, card.Outer, 0.66f + 0.16f * card.Open, 3.6f + 0.8f * card.Open, foot));
        if (on) a.Outline(shape, t.Rim, 1.8f);
        if (BodyOf(card.Mon) is { } body)
        {
            var (at, step) = Placed(a, wheel, card, body);
            void Draw(SKImage image, SKRectI part) =>
                a.Picture(image, part, at.X + body.Drawn.Width * step / 6, at.Y + body.Drawn.Height * step / 3, step, standing: true);
            a.Inside(shape, () => Draw(body.Image, body.Drawn));
            if (on) Outside(a, wheel, card, body, at, step, from, to, foot, Draw);
        }
        if (!on) a.Outline(shape, t.Edge, 1);
        var mon = card.Mon;
        Tap(wheel.Slice(Hub + 3 + card.Out, card.Outer, card.From, card.To, 0), () => { if (mon == _chosen) Summary(); else Choose(mon); });
    }

    /// <summary>
    /// Where a Pokémon's top left corner goes, and at which step: its face near the card's outer edge,
    /// the chosen one larger, its whole face above the ring.
    /// </summary>
    private (SKPoint At, float Step) Placed(ChipArt a, DialWheel wheel, Card card, DialBody body)
    {
        var face = FaceOf(card.Mon, body);
        var open = card.Open;
        var middle = card.Middle;
        var side = MathF.Abs(middle + 90);
        // On top of three there is room for more.
        var larger = Count == 3 && open > 0.5f && side < 30;
        var most = Math.Max(body.Drawn.Width, body.Drawn.Height);
        float step;
        if (body.Large) step = (540 + 270 * open + (larger ? 240 : 0)) / most;
        else
        {
            var (small, more) = most > 60 ? (6, 3) : most > 30 ? (8, 4) : (15, 9);
            step = small + MathF.Round(more * open) + (larger ? 3 : 0);
            // Up to its chin.
            var room = wheel.Y - card.Inner - 26 + a.Page.Spare;
            while (open > 0.5f && step > small + 1 && body.Drawn.Height * step / 3 * (face.Y + 0.15f) > room) step--;
            step = Whole(a, step);
        }
        var (w, h) = (body.Drawn.Width * step / 3, body.Drawn.Height * step / 3);
        var deep = MathF.Min(face.Y < 0.3f ? 34 : 44, card.Outer - card.Inner > 112 ? 99 : (card.Outer - card.Inner) * 0.31f);
        var at = wheel.At(card.Outer - deep - 24 * open, middle);
        if (side > 62) at.Y -= 9 * (1 - open);
        // Far to a side it moves out until the ring no longer covers its face.
        if (side > 40) at.X += (middle > -90 ? 1 : -1) * MathF.Max(0, Half(wheel, card.Inner + 5, at.Y) + 0.2f * w - MathF.Abs(at.X - wheel.X)) * open;
        var (left, top) = (at.X - w * (face.X + 0.06f * open), at.Y - h * face.Y);
        if (open > 0.5f) top = MathF.Max(top, face.Y > 0.3f ? 22 : 29);
        return (new(left, top), step);
    }

    /// <summary>A sprite's step, moved to the nearest that gives each of its pixels whole ones on this screen.</summary>
    private static float Whole(ChipArt a, float step) => MathF.Max(1, MathF.Round(step * a.Page.Unit / 3)) * 3 / a.Page.Unit;

    /// <summary>
    /// The chosen one beyond its window: never over the ring, nor over the edge it stands on, and only
    /// what still holds to its body once the wheel has cut it.
    /// </summary>
    private static void Outside(ChipArt a, DialWheel wheel, Card card, DialBody body, SKPoint at, float step, float from, float to, float foot, Action<SKImage, SKRectI> draw)
    {
        var middle = card.Middle;
        var ring = card.Inner + 1;
        var (left, right) = (wheel.At(card.Inner + 2, from), wheel.At(card.Inner + 2, to));
        var stands = middle < -104 ? from : middle > -76 ? to : (float?)null;
        bool Seen(float x, float y)
        {
            var (radius, degrees) = wheel.Of(new(x, y));
            if (radius < ring || y > foot) return false;
            if (degrees > 90) degrees -= 360;
            if (stands is { } edge) return middle < -90 ? degrees > edge && degrees < 90 : degrees < edge;
            return (degrees > from && degrees < to) || y < (x < wheel.X ? left.Y : right.Y) + 8;
        }
        if (Held(body, at, step, Seen, wheel, card) is not { } held) return;
        using var region = new SKPath();
        if (stands is { } standing)
        {
            region.MoveTo(wheel.X, wheel.Y);
            region.LineTo(wheel.At(1400, standing));
            if (middle < -90) { region.LineTo(-1400, -1400); region.LineTo(wheel.X + 1400, -1400); region.LineTo(wheel.X + 1400, wheel.Y); }
            else { region.LineTo(wheel.X + 1400, -1400); region.LineTo(-1400, -1400); region.LineTo(-1400, wheel.Y); }
        }
        else
            region.AddPoly([new(-20, -400), new(a.Page.Width + 20, -400), new(a.Page.Width + 20, right.Y + 8), new(right.X, right.Y + 8), new(wheel.X, wheel.Y), new(left.X, left.Y + 8), new(-20, left.Y + 8)]);
        region.Close();
        using var disc = new SKPath();
        disc.AddCircle(wheel.X, wheel.Y, ring);
        // No further than its picture goes.
        using var picture = new SKPath();
        picture.AddRect(SKRect.Create(at.X - 1, at.Y - 1, body.Drawn.Width * step / 3 + 2, body.Drawn.Height * step / 3 + 2));
        using var near = region.Op(picture, SKPathOp.Intersect);
        using var seen = near.Op(disc, SKPathOp.Difference);
        a.Inside(seen, () => draw(held, new SKRectI(0, 0, held.Width, held.Height)));
        held.Dispose();
    }

    /// <summary>A picture of the pixels that can be seen and hold to its face, one to the next; null when all of it is in its window.</summary>
    private static SKImage? Held(DialBody body, SKPoint at, float step, Func<float, float, bool> seen, DialWheel wheel, Card card)
    {
        var (w, h) = (body.Drawn.Width, body.Drawn.Height);
        var pixels = PixelsOf(body);
        var open = new bool[w * h];
        var near = -1;
        var best = float.MaxValue;
        var heart = wheel.At((card.Inner + card.Outer) / 2, card.Middle);
        for (var i = 0; i < open.Length; i++)
        {
            if (pixels[i].Alpha < 40) continue;
            var (x, y) = (at.X + (i % w + 0.5f) * step / 3, at.Y + (i / w + 0.5f) * step / 3);
            if (!seen(x, y)) continue;
            open[i] = true;
            var d = (x - heart.X) * (x - heart.X) + (y - heart.Y) * (y - heart.Y);
            if (d < best) (near, best) = (i, d);
        }
        if (near < 0) return null;
        var held = new SKColor[w * h];
        var next = new Stack<int>();
        next.Push(near);
        open[near] = false;
        while (next.TryPop(out var i))
        {
            held[i] = pixels[i];
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var (x, y) = (i % w + dx, i / w + dy);
                    if (x < 0 || y < 0 || x >= w || y >= h || !open[y * w + x]) continue;
                    open[y * w + x] = false;
                    next.Push(y * w + x);
                }
        }
        using var bitmap = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul) { Pixels = held };
        return SKImage.FromBitmap(bitmap);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SKImage, SKColor[]> Read = [];

    private static SKColor[] PixelsOf(DialBody body)
    {
        if (Read.TryGetValue(body.Image, out var known)) return known;
        using var whole = SKBitmap.FromImage(body.Image);
        using var part = new SKBitmap(body.Drawn.Width, body.Drawn.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(part)) canvas.DrawBitmap(whole, body.Drawn, new SKRect(0, 0, part.Width, part.Height));
        known = part.Pixels;
        Read.AddOrUpdate(body.Image, known);
        return known;
    }

    /// <summary>Its types' colours running out along the card: woven in the Pixel look, plain light in the Smooth one.</summary>
    private static void Beams(ChipArt a, DialWheel wheel, SKColor[] types, float from, float to, float inner, float outer, float most, float reach, float foot)
    {
        var ground = DialTone.Current.Panel;
        SKColor[][] levels = [.. new[] { types[0], types[^1] }.Select(c => new[] { ground, DialArt.Strength(c, 0.22f), DialArt.Strength(c, 0.22f + (most - 0.22f) * 0.5f), DialArt.Strength(c, most) })];
        if (!PixelArt.On)
        {
            foreach (var (start, width, type) in Rays)
            {
                float Part(float t) => (inner + (outer - inner) * (1 - t / reach)) / outer;
                using var paint = new SKPaint
                {
                    IsAntialias = true,
                    Shader = SKShader.CreateRadialGradient(new(wheel.X, wheel.Y), outer, [levels[type][3], levels[type][3], PksmPaint.Mix(levels[type][1], levels[type][3], 0.53f), levels[type][1].WithAlpha(0)],
                        [0, Part(3), Part(1.6f), 1], SKShaderTileMode.Clamp),
                };
                using var ray = DialArt.Path(wheel.Slice(inner, outer, from + (to - from) * start, from + (to - from) * MathF.Min(1, start + width), 0));
                a.Canvas.DrawPath(ray, paint);
                paint.Shader.Dispose();
            }
            return;
        }
        // Cells of two art pixels, as every weave of the page.
        using var edge = DialArt.Path(wheel.Slice(inner, outer, from, to, 0));
        var box = edge.Bounds;
        var (x0, y0) = ((int)MathF.Floor(MathF.Max(0, box.Left) / 2), (int)MathF.Floor(MathF.Max(-a.Page.Spare, box.Top) / 2));
        var (columns, rows) = ((int)MathF.Ceiling(MathF.Min(a.Page.Width + 2, box.Right) / 2) - x0 + 1, (int)MathF.Ceiling(MathF.Min(foot + 2, box.Bottom) / 2) - y0 + 1);
        if (columns <= 0 || rows <= 0) return;
        var pixels = new SKColor[columns * rows];
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var (dx, dy) = ((x0 + column) * 2 + 1 - wheel.X, (y0 + row) * 2 + 1 - wheel.Y);
                var radius = MathF.Sqrt(dx * dx + dy * dy);
                if (radius < inner - 3 || radius > outer + 3) continue;
                var degrees = MathF.Atan2(dy, dx) * 180 / MathF.PI;
                if (degrees > 90) degrees -= 360;
                var part = (degrees - from) / (to - from);
                foreach (var (start, width, type) in Rays)
                    if (part >= start && part < start + width)
                    {
                        pixels[row * columns + column] = ChipBeams.Weave(x0 + column, y0 + row, (1 - (radius - inner) / (outer - inner)) * reach, levels[type]);
                        break;
                    }
            }
        using var bitmap = new SKBitmap(columns, rows, SKColorType.Rgba8888, SKAlphaType.Premul) { Pixels = pixels };
        using var image = SKImage.FromBitmap(bitmap);
        a.Canvas.DrawImage(image, SKRect.Create(x0 * 2, y0 * 2, columns * 2, rows * 2), ChipArt.Nearest);
    }

    /// <summary>One's name on its card's foot, always clear of the ring.</summary>
    private void Name(ChipArt a, DialWheel wheel, Card card, float ring)
    {
        var t = DialTone.Current;
        var foot = FootOf(wheel);
        var mon = _model.Mons[card.Mon];
        var (side, middle) = (MathF.Abs(card.Middle + 90), card.Middle);
        var star = mon.IsShiny ? 12 : 0;
        var chord = 2 * ring * MathF.Sin((card.To - card.From) / 2 * MathF.PI / 180);
        var name = ChipArt.Fit(MonComparison.NameOf(mon), chord + 20 - star);
        var width = ChipArt.Round(ChipArt.Measure(name)) + 12 + star;
        var clear = ring + card.Out;
        bool Clear(SKPoint p) => MathF.Sqrt(MathF.Pow(MathF.Max(0, MathF.Abs(p.X - wheel.X) - width / 2 - 1), 2) + MathF.Pow(MathF.Max(0, wheel.Y - p.Y - 8), 2)) > clear + 2;
        var distance = clear;
        while (!Clear(wheel.At(distance, middle)) && distance < clear + 90) distance += 0.5f;
        var at = wheel.At(distance, middle + (OnNumbers || middle is <= -75 or >= -28 ? 0 : middle > -50 ? 6 : 2.5f));
        at.Y = MathF.Min(DialShapes.Between(at.Y, foot - 9, Math.Clamp((side - 56) / 6, 0, 1)), foot - 9);
        for (var i = 0; i < 200 && !Clear(at); i++) at.X += middle > -90 ? 0.5f : -0.5f;
        var left = ChipArt.Round(at.X - width / 2);
        a.Plate(DialArt.Lean(left - 2, left + width - 2, at.Y - 8, at.Y + 8, 16 * DialShapes.BannerLean, 2.5f), _kept.Contains(card.Mon) ? DialShapes.Good : DialShapes.Dark);
        a.Say(name, left + 6, at.Y, t.Rim);
        if (mon.IsShiny) a.Glyph(DialArt.Star, left + width - 14, at.Y - 5, Pksm.ShinyGold);
    }

    // ── The ring of values ─────────────────────────────────────────────────

    private void Value(ChipArt a, DialWheel wheel, Card card, float ring, float fold)
    {
        var t = DialTone.Current;
        var face = _motion == Motion.Fold && At("move") <= 0.45f ? _wereFaces[card.Mon] : _faces[card.Mon];
        var me = card.Open > 0.5f;
        var look = face.Won ? DialPlate.Gloss
            : me ? new(PksmPaint.Mix(t.ColdTop, t.GlossTop, 0.35f), PksmPaint.Mix(t.ColdBottom, t.GlossBottom, 0.6f), t.Rim, 1.5f)
            : OnNumbers || face.Alike ? DialPlate.Cold : DialPlate.Rest;
        var (from, to) = (card.From + 0.5f, card.To - 0.5f);
        var (inner, outer) = (Hub + 3 + card.Out, ring + card.Out);
        a.Plate(wheel.Slice(inner, outer, from, to, 3.5f), look, shadow: face.Won);
        // The cards behind say nothing while the fan is shut.
        if (fold > 0.06f && !me) return;
        var middle = (from + to) / 2;
        var off = MathF.Abs(middle + 90);
        var at = wheel.At((inner + outer) / 2 + 1, middle);
        at.Y = MathF.Min(at.Y, FootOf(wheel) - 17);
        var (near, far) = (Half(wheel, inner, at.Y), Half(wheel, outer, at.Y));
        if (off > 62) at.X = wheel.X + (middle > -90 ? 1 : -1) * (near + far) / 2;
        var room = off > 45 ? far - near - 3 : 2 * (inner + outer) / 2 * MathF.Sin((to - from) / 2 * MathF.PI / 180) - 8;
        var ink = face.Won || me || face.Alike ? t.Rim : Quiet;
        if (OnNumbers || _page == ComparePage.Moves)
        {
            // The experience of the oldest games goes up to 393210; the lower screen has it all.
            var text = face.Text.Length > 5 ? face.Text[..^3] + "k" : face.Text;
            var size = text.Length > 2 && off > 34 ? me || face.Won ? 24 : 20 : me || (face.Won && off <= 34) ? 28 : 24;
            a.Say(text, at.X, at.Y, ink, SKTextAlign.Center, DialShapes.SizeFor(text, room, size));
            return;
        }
        var lines = NarrowLines.Of(face.Text, static l => ChipArt.Measure(l), room, 60);
        if (me && off < 45 && lines.All(l => ChipArt.Measure(l, 20) < 100 && ChipArt.Measure(l, 20) <= room))
        {
            if (ChipArt.Measure(face.Text, 20) <= room) lines = [face.Text];
            for (var i = 0; i < lines.Count; i++) a.Say(lines[i], at.X, at.Y + (i - (lines.Count - 1) / 2f) * 20, ink, SKTextAlign.Center, 20);
            return;
        }
        // Three lines still end above the key bar.
        if (lines.Count > 2) at.Y = MathF.Min(at.Y, FootOf(wheel) - 23);
        for (var i = 0; i < lines.Count; i++) a.Say(ChipArt.Fit(lines[i], room), at.X, at.Y + (i - (lines.Count - 1) / 2f) * 13, ink, SKTextAlign.Center);
    }

    // ── The hub ────────────────────────────────────────────────────────────

    /// <summary>The chosen one's own rows, the chosen row taller and iced; a tap on another ranks everybody on it.</summary>
    private void Middle(ChipArt a, DialWheel wheel, Pose pose)
    {
        var t = DialTone.Current;
        a.Plate(wheel.Slice(0, Hub, -180, 0, 0), new(t.Dark, t.Dark, t.Edge, 1.2f));
        var top = wheel.Y - Hub + (OnNumbers ? 10 : 7);
        var (rows, lit) = (Rows, Math.Clamp(pose.Row, 0, Rows - 1));
        var shares = new float[rows];
        for (var i = 0; i < rows; i++) shares[i] = 1 + 0.46f * MathF.Max(0, 1 - MathF.Abs(lit - i));
        var unit = (wheel.Y - 33 - top) / shares.Sum();
        var edges = new float[rows + 1];
        edges[0] = top;
        for (var i = 0; i < rows; i++) edges[i + 1] = edges[i] + unit * shares[i];
        (float From, float To) Place(float row)
        {
            var i = Math.Min((int)row, rows - 1);
            var q = row - i;
            return (edges[i] + (edges[i + 1] - edges[i]) * q + 0.8f, edges[i + 1] + (q > 0 ? (edges[i + 2] - edges[i + 1]) * q : 0) - 0.8f);
        }
        for (var i = 0; i < rows; i++)
        {
            var (from, to) = Place(i);
            var shape = Band(wheel, from, to, Hub - 3);
            a.Plate(shape, RowLook(i));
            var row = i;
            Tap(shape, () => Rank(row));
        }
        var (y0, y1) = Place(lit);
        a.Plate(Band(wheel, y0, y1, Hub + 4), DialPlate.Gloss, shadow: true);
        for (var i = 0; i < rows; i++)
        {
            var (from, to) = Place(i);
            var on = MathF.Abs(lit - i) < 0.5f;
            if (OnNumbers) Number(a, wheel, pose, i, from, to, on);
            else if (_page == ComparePage.Moves) MoveRow(a, wheel, i, from, to, on);
            else Word(a, wheel, i, from, to, on);
        }
    }

    /// <summary>A row across the hub, its ends on a circle.</summary>
    private static DialPoint[] Band(DialWheel wheel, float from, float to, float radius)
    {
        const int n = 8;
        var points = new DialPoint[(n + 1) * 2];
        for (var i = 0; i <= n; i++)
        {
            var round = i is 0 or n ? 3 : 0;
            var y = to + (from - to) * i / n;
            points[i] = new(wheel.X - Half(wheel, radius, y), y, round);
            y = from + (to - from) * i / n;
            points[n + 1 + i] = new(wheel.X + Half(wheel, radius, y), y, round);
        }
        return points;
    }

    private DialPlate RowLook(int row)
    {
        var t = DialTone.Current;
        if (OnNumbers) return _model[_page].Numbers[row].Places[_chosen] == 1 ? DialPlate.Cold : DialPlate.Rest;
        if (_page != ComparePage.Moves || MoveAt(row) is not { } move || !TypeFacts.IsValid(move.Type)) return DialPlate.Rest;
        var c = InfoKit.TypeColor(move.Type).ToSKColor();
        return new(PksmPaint.Mix(c, t.Dark, 0.45f), PksmPaint.Mix(c, t.Dark, 0.62f), PksmPaint.Mix(c, t.Dark, 0.1f), 1);
    }

    /// <summary>How far from the hub's middle a row's words end: the low rows would send them far apart.</summary>
    private static float Reach(DialWheel wheel, float y) => Half(wheel, Hub - 3, y) is var w && w > 100 ? 100 + 0.45f * (w - 100) : w;

    /// <summary>One stat of the chosen one: its value, how full it is, and a mark where the best one is; on the lit row, its place among all.</summary>
    private void Number(ChipArt a, DialWheel wheel, Pose pose, int row, float from, float to, bool on)
    {
        var t = DialTone.Current;
        var numbers = _model[_page].Numbers[row];
        var top = numbers.Places[_chosen] == 1;
        var ink = on || top ? t.Rim : Quiet;
        var color = numbers.IsTotal ? t.Best : DialShapes.StatInks[row];
        var y = (from + to) / 2;
        var reach = Reach(wheel, from + (row == 0 ? 5 : 4));
        Chip(a, wheel.X - reach + 5, y, color, to - from - 5);
        a.Say(LongStats[row], wheel.X - reach + 11, y, ink);
        var long_ = numbers.Values.Any(v => v > 9999);
        var (left, right) = (wheel.X - 33, wheel.X + (long_ ? 13 : 27));
        var line = ChipArt.Round(y);
        a.Rect(left, line - 2, right, line + 3, t.Light ? PksmPaint.Mix(t.Dark, t.Ink, 0.3f) : new SKColor(1, 10, 30));
        if (numbers.Values[_chosen] is not null)
        {
            var end = left + MathF.Max(1, (right - left) * pose.Bars[row]);
            a.Rect(left, line - 2, end, line + 3, color);
            a.Rect(left, line - 2, end, line - 1, PksmPaint.Mix(color, SKColors.White, 0.35f));
            if (!top && numbers.Top(_chosen) is { } best)
            {
                var mark = left + (right - left) * best;
                a.Rect(mark - 1, line - 4, mark + 1, line + 5, t.Light ? t.Ink : new SKColor(232, 242, 255));
            }
        }
        var x = wheel.X + reach - (row == 0 ? 7 : 4);
        if (on && numbers.Rank(_chosen) is { } rank) a.Say(rank, x, y, t.Rim, SKTextAlign.Right, 16);
        else a.Say(numbers.Values[_chosen] is null ? MonComparison.Missing : MonComparison.Said((int)MathF.Round(pose.Values[row])), x, y, ink, SKTextAlign.Right);
    }

    /// <summary>A stat's own colour, the little bar of the Stats page.</summary>
    private static void Chip(ChipArt a, float x, float y, SKColor color, float height, float width = 3.5f) =>
        a.Plate([new(x - width / 2, y - height / 2, 1.2f), new(x + width / 2, y - height / 2, 1.2f), new(x + width / 2, y + height / 2, 1.2f), new(x - width / 2, y + height / 2, 1.2f)],
            new(PksmPaint.Mix(color, SKColors.White, 0.25f), PksmPaint.Mix(color, SKColors.Black, 0.12f), null, 0));

    private void Word(ChipArt a, DialWheel wheel, int row, float from, float to, bool on)
    {
        var t = DialTone.Current;
        var words = _model[_page].Words[row];
        var y = (from + to) / 2;
        var reach = Reach(wheel, row == 0 ? y - 3 : from + 6);
        a.Say(words.Label, wheel.X - reach + 6, y, on ? t.Rim : Quiet);
        var right = wheel.X + reach - 5;
        if (on && words.Label == "Nature" && Mon.StatNatureUp is { } up && Mon.StatNatureDown is { } down && up != down) { Leans(a, up, down, right, y); return; }
        var value = words.Values[_chosen];
        a.Say(ChipArt.Fit(value, 2 * reach - 19 - ChipArt.Measure(words.Label)), right, y,
            words.Label == "Legality" && Mon.Legal == false ? DialShapes.BadInk : t.Rim, SKTextAlign.Right);
    }

    private void MoveRow(ChipArt a, DialWheel wheel, int row, float from, float to, bool on)
    {
        var t = DialTone.Current;
        var y = (from + to) / 2;
        if (MoveAt(row) is not { } move) { a.Say(MonComparison.Missing, wheel.X, y, t.Label, SKTextAlign.Center); return; }
        var room = 2 * Half(wheel, Hub - 3, from + 3) - 24;
        var size = DialShapes.SizeFor(move.Name, room, on && row > 0 ? 20 : 16);
        a.Say(ChipArt.Fit(move.Name, room, size), wheel.X, y, t.Rim, SKTextAlign.Center, size);
        if (on && TypeFacts.IsValid(move.Type)) Chip(a, wheel.X - ChipArt.Measure(move.Name, size) / 2 - 9, y, InfoKit.TypeColor(move.Type).ToSKColor(), 16, 4);
    }

    // ── The corners ────────────────────────────────────────────────────────

    /// <summary>Who is chosen, where every page has its title.</summary>
    private void Who(ChipArt a, int chosen, float away)
    {
        var t = DialTone.Current;
        var mon = _model.Mons[chosen];
        var off = -190 * away;
        var level = mon.IsEgg ? "" : $"Lv. {mon.Level}";
        var place = ChipArt.Fit(Where(chosen), 150);
        var x = 8 + off + (level.Length > 0 ? ChipArt.Round(ChipArt.Measure(level)) + 8 : 0);
        a.Plate(DialArt.Lean(-14 + off, x + ChipArt.Measure(place) + 8, 58, 74, 16 * DialShapes.BannerLean, 2.5f), DialShapes.Dark);
        a.Banner(MonComparison.NameOf(mon), -9 + off, 29, 56, DialPlate.Gloss, 24, SKTextAlign.Left, 156, mon.IsShiny);
        a.Say(level, 8 + off, 66, t.Best);
        a.Say(place, x, 66, t.ColdInk);
        float y = 78;
        if (!mon.IsEgg)
        {
            var types = mon.Types.Distinct().ToList();
            var stacked = types.Sum(type => ChipArt.Measure(ChipArt.TypeName(type)) + 12) > 95;
            var left = 7 + off;
            foreach (var type in types)
            {
                var end = a.TypeTag(type, left, y);
                if (stacked) y += 17; else left = end + 3;
            }
            if (!stacked) y += 17;
        }
        if (!_kept.Contains(chosen)) return;
        a.Plate(DialArt.Lean(5 + off, 49 + off, y + 2, y + 18, 16 * DialShapes.BannerLean, 2.5f), DialShapes.Good);
        a.Say("Keep", 12 + off, y + 10, t.Rim);
    }

    /// <summary>What the wheel can't say about the chosen one: its nature next to the numbers, the IVs next to the words, the move itself.</summary>
    private void Aside(ChipArt a, int chosen, float away)
    {
        var t = DialTone.Current;
        var mon = _model.Mons[chosen];
        var right = a.Page.Width - 6 + 180 * away;
        void Plate(float left) => a.Plate(DialArt.Lean(left - 16, a.Page.Width + 20 + 180 * away, 34, 55, 21 * DialShapes.BannerLean, 3), DialPlate.Rest);
        if (_page == ComparePage.Moves)
        {
            if (mon.AllMoves.ElementAtOrDefault(Row) is not { } move || !TypeFacts.IsValid(move.Type)) return;
            List<(string Text, SKColor Ink, float After)> words = [];
            if (move.Power > 1) words.AddRange([("Power", t.Label, 5), (InfoKit.Power(move.Power), t.Rim, 11)]);
            words.AddRange([("PP", t.Label, 5), (MonComparison.Said(move.MaxPP), t.Rim, 0)]);
            var x = right - 2 - words.Sum(word => ChipArt.Round(ChipArt.Measure(word.Text)) + word.After);
            var tag = ChipArt.Round(ChipArt.Measure(ChipArt.TypeName(move.Type))) + 12;
            Plate(x - tag - 8);
            a.TypeTag(move.Type, x - tag - 10, 37);
            foreach (var (text, ink, after) in words)
            {
                a.Say(text, x, 44, ink);
                x += ChipArt.Round(ChipArt.Measure(text)) + after;
            }
            return;
        }
        if (!OnNumbers)
        {
            if (mon.IVs.Count != 6) return;
            var (label, total) = (mon.ClassicTraining ? "DVs" : "IVs", MonComparison.Said(mon.IvTotal));
            var x = right - ChipArt.Measure(total, 16) - 6 - ChipArt.Measure(label);
            Plate(x);
            a.Say(label, x, 44, t.Label);
            a.Say(total, right, 44, t.Rim, SKTextAlign.Right, 16);
            return;
        }
        if (mon.StatNatureName is not { Length: > 0 } nature) return;
        var leans = mon.StatNatureUp is { } up && mon.StatNatureDown is { } down && up != down ? (up, down) : ((int Up, int Down)?)null;
        var from = right - ChipArt.Measure(nature, 16) - (leans is { } both ? LeansWidth(both.Up, both.Down) + 9 : 0);
        Plate(from);
        a.Say(nature, from, 44, t.Rim, size: 16);
        if (leans is { } marks) Leans(a, marks.Up, marks.Down, right, 44);
    }

    private static float LeansWidth(int up, int down) => ChipArt.Round(ChipArt.Measure(MonComparison.StatLabels[up])) + ChipArt.Round(ChipArt.Measure(MonComparison.StatLabels[down])) + 28;

    /// <summary>The stat a nature raises and the one it lowers, up to a right end.</summary>
    private static void Leans(ChipArt a, int up, int down, float right, float y)
    {
        var x = ChipArt.Round(right - ChipArt.Measure(MonComparison.StatLabels[down]));
        a.Say(MonComparison.StatLabels[down], x, y, Lowered);
        a.Glyph(DialArt.Down, x - 8, y - 2, Lowered);
        x -= 20 + ChipArt.Round(ChipArt.Measure(MonComparison.StatLabels[up]));
        a.Say(MonComparison.StatLabels[up], x, y, Raised);
        a.Glyph(DialArt.Up, x - 8, y - 2, Raised);
    }

    private static SKColor Raised => Pksm.Signal(new(255, 128, 124), new(0xB0, 0x2E, 0x3C));
    private static SKColor Lowered => Pksm.Signal(new(110, 176, 255), new(0x1E, 0x5A, 0xAA));

    /// <summary>The ink of the values that aren't the best ones.</summary>
    private static SKColor Quiet => ReferenceEquals(ColorTheme.Current, ColorThemes.Default) ? new(160, 192, 242) : DialTone.Current.ColdInk;
}
