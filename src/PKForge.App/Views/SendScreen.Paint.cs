using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>The wheel: who leaves in its middle, what becomes of them on its slices, the games around it.</summary>
internal sealed partial class SendScreen
{
    private static readonly DialWheel Wheel = new(-18, 166);
    private readonly WheelBurst _burst = new(Wheel);
    private SKImage? _home;

    // The rim; the piece of the wheel that is open; one game further; where a slice begins, and how far it comes out.
    private const float Rim = 300, Open0 = -19.5f, Open1 = 19.5f, Notch = 40.6f, Inner = 150, Outer = 456;

    private static DialTone T => DialTone.Current;
    private static SKColor Soft => PksmPaint.Mix(T.ColdInk, T.ColdTop, T.Light ? 0.2f : 0.3f);
    private static SKColor Quiet => PksmPaint.Mix(T.Faint, T.ColdInk, T.Light ? 0 : 0.2f);

    private static SKColor Of(int type) => InfoKit.TypeColor(type).ToSKColor();

    /// <summary>A move's plate, in its type's colour.</summary>
    private static DialPlate Typed(int type)
    {
        if (!TypeFacts.IsValid(type)) return DialPlate.Cold;
        var c = Of(type);
        return new(PksmPaint.Mix(c, T.Panel, 0.4f), PksmPaint.Mix(c, T.Panel, 0.62f), PksmPaint.Mix(c, T.Light ? SKColors.Black : SKColors.White, 0.15f), 1);
    }

    private static SKColor Mark(int type, bool lit) => PksmPaint.Mix(Of(type), lit ? T.Light ? SKColors.Black : SKColors.White : T.Panel, lit ? 0.3f : 0.45f);


    /// <summary>One slice of <paramref name="n"/>: where it begins and ends.</summary>
    private static (float From, float To) Span(int i, int n)
    {
        var step = (Open1 - Open0 - 1) / n;
        return (Open0 + 0.5f + i * step + 0.28f, Open0 + 0.5f + (i + 1) * step - 0.28f);
    }

    protected override void Paint(ChipArt a)
    {
        if (_face == Face.Slot) { PaintSlot(a); return; }
        var open = DialShapes.Settle(At("open"));
        var turning = Playing("turn") && _past is not null;
        var opening = Playing("open");
        var turn = turning ? At("turn") : 1;
        var way = _past?.Way ?? 1;
        // The plates are back under the rim before the wheel really moves; it goes a little past its place.
        var shift = turning ? way * (1 - Overshoot((turn - 0.18f) / 0.82f)) : (1 - open) * 0.7f;
        if (_face != Face.Trip)
        {
            Middle(a, 0);
            PaintOver(a);
            PaintLeft(a);
            return;
        }

        if (turning || opening) Slices(a, shift, turning);
        else Keep(a, "wheel", (_at, _stamp, Here.Version, string.Join(',', _sights.Select(s => s.Barred))), art => Slices(art, 0, false));

        a.Canvas.Save();
        a.Canvas.Translate((open - 1) * 330, 0);
        var plates = Plates();
        var old = turning && turn * Turning < 0.3f ? _past : null;
        var filled = Here.Barred && old is null ? 0 : One ? (old?.Plates ?? plates).Count : Math.Min(Count, MostSlices);
        if (opening) Sliding(a, filled);
        else Middle(a, filled);

        if (old is not null) Rows(a, old.Plates, old.Of, i => old.Of.Check is null ? 0 : 1 - DialShapes.Settle((turn * Turning - i * 0.02f) / 0.2f));
        else if (turning || opening || Playing("out")) Rows(a, plates, Here, i => Here.Check is null ? 0 : !Playing("out") ? 1 : DialShapes.Settle((At("out") * OutTime - i * 0.02f) / 0.2f));
        else Keep(a, "rows", _stamp, art => Rows(art, plates, Here, _ => Here.Check is null ? 0 : 1));
        PaintLeft(a);
        a.Canvas.Restore();

        if (turning && _past is { After: { } gone } past) PaintRight(a, past.Of, gone, -way * (1 - MathF.Abs(shift)) * Notch);
        if (Now is { After: { } mon } && !Here.Barred) PaintRight(a, Here, mon, shift * Notch);

        var aside = (1 - open) * 260;
        if (!turning) Words(a, Here, aside);
        else if (turn < 0.5f) Words(a, _past!.Of, 260 * MathF.Pow(turn * 2, 2));
        else Words(a, Here, 260 * MathF.Pow(2 - turn * 2, 2));
        Choice(a, open);
    }

    /// <summary>Slows down, passes its place by a hair and comes back to it.</summary>
    private static float Overshoot(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.86f ? DialShapes.Ease(t / 0.86f) * 1.03f : DialShapes.Between(1.03f, 1, DialShapes.Ease((t - 0.86f) / 0.14f));
    }

    // ── The games around the wheel ─────────────────────────────────────────

    private IReadOnlyList<SKColor> Types(Sight sight)
    {
        var mon = sight.Read?.Each[Who].After ?? Before;
        return mon is null || mon.IsEgg ? [T.GlossBottom] : [.. mon.Types.Where(TypeFacts.IsValid).Select(Of)];
    }

    /// <summary>What of a long shape is on the page: in the Pixel look every row of it costs, seen or not.</summary>
    private static SKPath OnPage(ChipArt a, SKPath whole)
    {
        using var page = new SKPath();
        page.AddRect(new SKRect(-8, -a.Page.Spare - 8, a.Page.Width + 8, 368 + a.Page.Spare));
        if (whole.Op(page, SKPathOp.Intersect) is not { } seen) return whole;
        whole.Dispose();
        return seen;
    }

    /// <param name="shift">How far from its place the game on screen still is, in games.</param>
    private void Slices(ChipArt a, float shift, bool turning)
    {
        var n = _sights.Length;
        var (first, last) = n == 1 ? (0, 0) : n == 2 && !turning ? (0, 1) : turning ? (-2, 2) : (-1, 1);
        for (var k = first; k <= last; k++)
        {
            if (n == 2 && Math.Abs(k) == 2) continue;
            var turned = (k + shift) * Notch;
            // Of two games the other one waits below: above, it only leaves.
            if (n == 2 && turning && k == -1) turned *= 1 + MathF.Abs(turned) / Notch * 0.6f;
            var away = MathF.Abs(turned);
            if (away > 62) continue;
            var sight = _sights[((_at + k) % n + n) % n];
            using var shape = OnPage(a, DialArt.Path(Wheel.Slice(Rim + 5, a.Page.Width + 280, Open0 + turned, Open1 + turned, 4)));
            var lit = sight.Barred ? 0 : Math.Clamp((Notch * 0.97f - away) / (Notch * 0.55f), 0, 1);
            if (lit < 1) a.Plate(shape, (sight.Barred ? DialShapes.Dark : DialPlate.Cold) with { Line = null });
            if (lit > 0)
            {
                a.Plate(shape, DialPlate.Flat(T.Panel), alpha: lit);
                _burst.Paint(a, shape, Types(sight), turned, lit);
            }
            a.Outline(shape, PksmPaint.Mix(sight.Barred ? T.Line : T.Edge, T.Rim, lit), 1 + 0.5f * lit);
            var named = away <= Notch ? DialShapes.Ease(Math.Clamp((away - Notch * 0.55f) / (Notch * 0.45f), 0, 1)) : 1;
            if (named > 0 && n > 1) a.Inside(shape, () => Neighbour(a, sight, turned, 90 * (1 - named)));
            if (shift == 0 && k != 0) a.Key(k < 0 ? "L" : "R", 272, k < 0 ? 13 : 316, T.Key);
        }
        // Where they stand once it's still: a finger doesn't wait for the wheel.
        for (var side = -1; side <= 1; side += 2)
            if (n > 2 || (n == 2 && side == 1))
            {
                var way = side;
                Tap(Wheel.Slice(Rim - 46, 520, Open0 + side * Notch, Open1 + side * Notch, 0), () => Turn(way));
            }
    }

    /// <summary>A game's picture and name in its slice, on the side of the one that is open.</summary>
    private static void Neighbour(ChipArt a, Sight sight, float turned, float back)
    {
        var toward = turned < 0 ? -1 : 1;
        var degrees = turned - toward * 17;
        if (sight.Icon is { } icon) Picture(a, icon, Wheel.At(323 - back, degrees - toward * 0.2f), degrees, 22, sight.Barred);
        var lines = Split(sight.Place.Name, 60);
        for (var i = 0; i < lines.Length; i++)
        {
            // Below, the second of two lines would go under the key bar.
            var at = degrees + (i - (lines.Length - 1) * (toward > 0 ? 0.85f : 0.5f)) * 2;
            a.SayAt(lines[i], Wheel.At(340 - back, at), at, sight.Barred ? Quiet : T.ColdInk);
        }
    }

    /// <summary>A name in one line, or in two when that keeps it whole.</summary>
    private static string[] Split(string name, float room)
    {
        if (ChipArt.Measure(name) <= room) return [name];
        for (var i = name.Length - 2; i > 0; i--)
            if (name[i] is ' ' or '-' && name[..(i + 1)].TrimEnd() is var first && name[(i + 1)..] is var second && ChipArt.Measure(first) <= room && ChipArt.Measure(second) <= room)
                return [first, second];
        return [Short(name, room, 12)];
    }

    /// <summary>A game's picture, dimmed when it takes nobody.</summary>
    private static void Picture(ChipArt a, SKImage icon, SKPoint at, float degrees, float side, bool dim)
    {
        using var night = dim ? new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(T.Dark.WithAlpha(140), SKBlendMode.SrcATop) } : null;
        a.PictureAt(icon, at, degrees, side, night);
    }

    /// <summary>A name too long for its place gives up what stands in brackets, then its last words.</summary>
    private static string Short(string name, float room, float size)
    {
        if (ChipArt.Measure(name, size) <= room) return name;
        name = name.Split(" (")[0];
        while (ChipArt.Measure(name, size) > room && name.LastIndexOf(' ') is > 0 and var last) name = name[..last];
        return ChipArt.Fit(name, room, size);
    }

    // ── Its middle ─────────────────────────────────────────────────────────

    private void Middle(ChipArt a, int filled) =>
        Keep(a, "hub", filled, art => Hub(art, filled), new SKRect(-1, -a.Page.Spare, Rim + 2, 331 + a.Page.Spare));

    // The middle as one picture while it slides in: painting it in every frame is too slow.
    private readonly ChipLayer _sliding = new();
    private SKImage? Heart => _hero ?? DialPictures.Hero(_r.Art, Arrived);

    private void Sliding(ChipArt a, int filled)
    {
        var (u, spare) = (a.Page.Unit, a.Page.Spare);
        var info = new SKImageInfo((int)MathF.Round(a.Page.Width * u), (int)MathF.Round((360 + spare * 2) * u));
        a.Canvas.Save();
        a.Canvas.Translate(0, -spare);
        a.Canvas.Scale(1 / u);
        _sliding.Draw(a.Canvas, info, a.Page, new(0, 0, (int)MathF.Ceiling((Rim + 2) * u), info.Height), (filled, Heart), art => Hub(art, filled));
        a.Canvas.Restore();
    }

    /// <summary>The wheel's own slices: those nothing is written on are drawn empty.</summary>
    private void Hub(ChipArt a, int filled)
    {
        var spare = a.Page.Spare;
        var hero = Heart;
        using (var disc = OnPage(a, Wheel.Arc(Rim, -90, 180))) a.Plate(disc, new(T.Dark, T.Dark, T.Edge, 1.2f));
        void Part(DialPoint[] shape, DialPlate look)
        {
            using var path = OnPage(a, DialArt.Path(shape));
            if (path.IsEmpty) return;
            a.Plate(path, look with { Line = null });
            if (hero is not null) Hero(a, path, hero, 331);
            if (look.Line is { } line) a.Outline(path, line, look.Width);
        }
        var empty = new DialPlate(T.PlaceTop, T.Panel, T.Line, 1);
        for (var way = -1; way <= 1; way += 2)
        {
            var from = way < 0 || filled == 0 ? Open0 : Open1;
            for (var j = 0; j < (filled == 0 ? 9 : spare > 0 ? 6 : 4); j++)
            {
                var (d0, d1) = (from + way * j * 13, from + way * (j + 1) * 13);
                Part(Wheel.Slice(Inner, Rim - 5, MathF.Min(d0, d1) + 0.5f, MathF.Max(d0, d1) - 0.5f), empty);
            }
        }
        Part(Wheel.Slice(0, Inner - 4, -90, 90, 0), DialPlate.Flat(T.Panel));
    }

    /// <summary>The game's picture, what it shows in the middle of the disc.</summary>
    private static void Hero(ChipArt a, SKPath inside, SKImage hero, float foot)
    {
        var wide = hero.Width * (foot + a.Page.Spare * 2) / hero.Height;
        SaveDial.Hero(a, inside, hero, 150 + (0.5f - PictureFocus.Of(hero, Rim / 331)) * wide, foot);
    }

    // ── What becomes of them ───────────────────────────────────────────────

    /// <summary>The slices of the one on screen, for the game on screen.</summary>
    private List<Plate> Plates()
    {
        if (!One) return [];
        var lines = Now is { Goes: true } now ? now.Lines : Before is { } mon ? Crossing.Of(mon, mon) : [];
        return [.. Crossing.Front(lines).Select(Written)];
    }

    private Plate Written(CrossingLine line)
    {
        var how = line.Kind switch { CrossingKind.Kept => How.Kept, CrossingKind.Lost => _copy ? How.Miss : How.Lost, _ => How.New };
        var right = how == How.Miss ? "Not on the copy" : line.After;
        return line.Topic switch
        {
            CrossingTopic.Item => new(how, line.Before, right, LeftItem: line.Before, RightItem: how == How.New ? line.After : null),
            CrossingTopic.Move => new(how, line.Before, right, line.TypeBefore, line.TypeAfter),
            CrossingTopic.Met => new(how, line.Before, right, Place: true),
            CrossingTopic.Ability or CrossingTopic.Nature => new(how, line.Before, right, Label: line.Topic.ToString()),
            CrossingTopic.Trainer when line.Kept => new(how, line.Before, right, Label: "Trainer"),
            _ => new(how, line.Before, right),
        };
    }

    /// <param name="out">How far each one has come out on the other side, 0 to 1.</param>
    private void Rows(ChipArt a, IReadOnlyList<Plate> plates, Sight there, Func<int, float> @out)
    {
        if (there.Barred) { Refused(a); return; }
        if (!One) { Group(a, there, @out); return; }
        var n = plates.Count;
        for (var i = 0; i < n; i++)
        {
            var come = @out(i);
            if (plates[i].How == How.Kept && come > 0) continue;
            Stays(a, plates[i], Span(i, n), come);
            if (come > 0) Becomes(a, plates[i], Span(i, n), come, n);
        }
        // Between two that both run over the rim, the rim itself is out of sight.
        for (var i = 0; i + 1 < n; i++)
            if (plates[i].How == How.Kept && plates[i + 1].How == How.Kept && MathF.Min(@out(i), @out(i + 1)) > 0.2f) Seal(a, i, n);
        for (var i = 0; i < n; i++)
            if (plates[i].How == How.Kept && @out(i) is > 0 and var come) Runs(a, plates[i], Span(i, n), come, n);
    }

    private static void Seal(ChipArt a, int i, int n)
    {
        var at = Open0 + 0.5f + (i + 1) * (Open1 - Open0 - 1) / n;
        a.Plate(Wheel.Slice(Rim - 12, Rim + 12, at - 0.5f, at + 0.5f, 0), DialPlate.Flat(T.Dark));
    }

    /// <summary>What it had, on this side of the rim.</summary>
    private void Stays(ChipArt a, Plate plate, (float From, float To) at, float come)
    {
        var lost = plate.How == How.Lost && come > 0;
        var middle = (at.From + at.To) / 2;
        var edge = Rim - 5 - (lost ? 9 * MathF.Min(1, come * 2) : 0);
        a.Plate(Wheel.Slice(Inner, edge, at.From, at.To, 4), lost ? DialShapes.Bad : DialPlate.Rest);
        // Drawn back from the rim, a long name would go under the Pokémon.
        var x = edge - (lost && plate.LeftItem is null ? 5 : 10);
        if (TypeFacts.IsValid(plate.Was) && !lost)
        {
            a.Plate(Wheel.Slice(edge - 7, edge - 3, at.From + 0.5f, at.To - 0.5f, 1), DialPlate.Flat(Mark(plate.Was, false)));
            x -= 3;
        }
        if (plate.LeftItem is { } item && ChipItems.Of(item, Arrived) is { } art)
        {
            float wide = art.Drawn.Width;
            Item(a, art, Wheel.At(x - wide / 2, middle), middle);
            x -= wide + 6;
        }
        var text = Short(plate.Left, x - 172, 12);
        a.SayAt(text, Wheel.At(x, middle), middle, lost ? T.Ink : Soft, SKTextAlign.Right, DialShapes.SizeFor(text, x - 184, 16));
    }

    /// <summary>What slides out from under the rim is only seen past it.</summary>
    private static void Beyond(ChipArt a, float come, Action paint)
    {
        if (come >= 1) { paint(); return; }
        using var past = DialArt.Path(Wheel.Slice(Rim + 5, Outer + 20, Open0 - 2, Open1 + 2, 0));
        a.Inside(past, paint);
    }

    /// <summary>What it has over there instead, sliding out from under the rim.</summary>
    private void Becomes(ChipArt a, Plate plate, (float From, float To) at, float come, int n)
    {
        var middle = (at.From + at.To) / 2;
        var back = (Outer - Rim - 8) * (1 - come);
        var gone = plate.How is How.Lost or How.Miss;
        Beyond(a, come, () =>
        {
            a.Plate(Wheel.Slice(Rim + 8 - back, Outer - back, at.From, at.To, 4), gone ? DialShapes.Dark : Typed(plate.Now));
            var x = Rim + 18 - back;
            if (TypeFacts.IsValid(plate.Now) && !gone)
            {
                a.Plate(Wheel.Slice(Rim + 11 - back, Rim + 15 - back, at.From + 0.5f, at.To - 0.5f, 1), DialPlate.Flat(Mark(plate.Now, true)));
                x += 4;
            }
            if (plate.Place && !gone) { a.IconAt("map", Wheel.At(x + 11, middle), middle, T.Ink, n < 8 ? 26 : 16); x += 26; }
            else if (plate.RightItem is { } item && ChipItems.Of(item, Arrived) is { } art) { Item(a, art, Wheel.At(x + 11, middle), middle); x += 26; }
            var room = Outer - (gone ? 9 : 14) - back - x;
            var text = Short(plate.Right, Outer - 8 - back - x, 12);
            a.SayAt(text, Wheel.At(x, middle), middle, plate.How == How.Lost ? DialShapes.BadInk : gone ? Soft : T.Ink, size: DialShapes.SizeFor(text, room, gone ? 16 : 20));
        });
    }

    /// <summary>What it keeps: one plate that runs over the rim.</summary>
    private void Runs(ChipArt a, Plate plate, (float From, float To) at, float come, int n)
    {
        var middle = (at.From + at.To) / 2;
        var edge = Rim - 5 + (Outer - Rim + 5) * come;
        a.Plate(Wheel.Slice(Inner, edge, at.From, at.To, 4), Typed(plate.Now));
        if (TypeFacts.IsValid(plate.Now)) a.Plate(Wheel.Slice(edge - 7, edge - 3, at.From + 0.5f, at.To - 0.5f, 1), DialPlate.Flat(Mark(plate.Now, true)));
        var most = n < 8 && come > 0.4f ? 20f : 16f;
        var art = plate.LeftItem is { } item ? ChipItems.Of(item, Arrived) : null;
        var beside = (art is { } known ? known.Drawn.Width + 6 : 0) + (plate.Label.Length > 0 ? ChipArt.Measure(plate.Label) + 8 : 0);
        var text = Short(plate.Left, 232 - beside, 12);
        var size = DialShapes.SizeFor(text, 210 - beside, most);
        var width = ChipArt.Measure(text, size) + beside;
        var x = Rim - 12 - width + (width / 2 + 22) * come;
        if (art is { } picture) { Item(a, picture, Wheel.At(x + picture.Drawn.Width / 2f, middle), middle); x += picture.Drawn.Width + 6; }
        if (plate.Label.Length > 0) { a.SayAt(plate.Label, Wheel.At(x, middle), middle, Soft); x += ChipArt.Measure(plate.Label) + 8; }
        a.SayAt(text, Wheel.At(x, middle), middle, T.Ink, size: size);
    }

    private static readonly Dictionary<SKImage, SKImage> Large = [];

    /// <summary>An item's picture that leans with its plate, each of its pixels one art unit and still sharp.</summary>
    private static void Item(ChipArt a, (SKImage Image, SKRectI Drawn) art, SKPoint at, float degrees)
    {
        if (!Large.TryGetValue(art.Image, out var large))
        {
            // Turned as it is, a small picture breaks into steps: it is turned eight times larger.
            var info = new SKImageInfo(art.Drawn.Width * 8, art.Drawn.Height * 8);
            using var surface = SKSurface.Create(info);
            surface.Canvas.DrawImage(art.Image, SKRect.Create(art.Drawn.Left, art.Drawn.Top, art.Drawn.Width, art.Drawn.Height), SKRect.Create(info.Width, info.Height), ChipArt.Nearest);
            Large[art.Image] = large = surface.Snapshot();
        }
        a.PictureAt(large, at, degrees, art.Drawn.Width);
    }

    // ── Who leaves, who arrives ────────────────────────────────────────────

    // Asked for and still on their way since: after a moment the usual picture stands in.
    private readonly Dictionary<(VersionSprites.Game Game, SpriteLook Look), long> _awaited = [];

    private DialBody? Drawn(VersionSprites.Game? game, MonSummary mon)
    {
        if (mon.IsEgg) return EggSprite.Get() is { } egg ? new DialBody(egg, new SKRectI(0, 0, egg.Width, egg.Height)) : null;
        if (game is null) return Front(mon.Look);
        if (Front(game, mon.Look) is { } own) return own;
        var key = (game, mon.Look);
        if (!_awaited.TryGetValue(key, out var since))
        {
            _awaited[key] = Environment.TickCount64;
            _ = Task.Delay(700).ContinueWith(_ => Arrived(), TaskScheduler.Default);
            return null;
        }
        return Environment.TickCount64 - since < 650 ? null : Front(mon.Look);
    }

    // The names of a group begin closer to it.
    private float StepOf(DialBody body) => body.Step(One ? 192 : 172, 196, 9);

    private void PaintLeft(ChipArt a)
    {
        if (Before is { } mon && Drawn(_r.Drawn(Who), mon) is { } body)
        {
            var step = StepOf(body);
            var half = body.Drawn.Width * step / 6;
            a.Body(body, new(MathF.Max(-4 + half, 80), 288), step);
        }
        Whose(a);
    }

    private void PaintRight(ChipArt a, Sight sight, MonSummary mon, float turned)
    {
        if (MathF.Abs(turned) > 39 || Drawn(sight.Drawn, mon) is not { } body) return;
        var step = StepOf(body);
        var (half, tall) = (body.Drawn.Width * step / 6, body.Drawn.Height * step / 3);
        var at = new SKPoint(MathF.Min(a.Page.Width - 2 - half, a.Page.Width - 640 + 550), 288 - tall / 2);
        if (turned != 0)
        {
            // Carried around the wheel with its game, upright.
            var (radius, degrees) = Wheel.Of(at);
            at = Wheel.At(radius, degrees + turned);
        }
        a.Body(body, at, step, standing: false);
    }

    // ── The names ──────────────────────────────────────────────────────────

    private static DialPoint[] Bar(float left, float right, float top, float bottom, float radius = 3) =>
        DialArt.Lean(left, right, top, bottom, (bottom - top) * DialShapes.BannerLean, radius);

    /// <summary>Who leaves, and where they are.</summary>
    private void Whose(ChipArt a)
    {
        var alone = One;
        var name = alone ? NameOf(0) : $"{Count} Pokémon";
        a.Banner(name, -9, 8, 36, DialPlate.Gloss, room: 170, star: alone && Before is { IsShiny: true, IsEgg: false });
        var where = _r.Where;
        if (Count > MostSlices) where = $"{where}, {_who + 1} of {Count}";
        where = ChipArt.Fit(where, 150);
        var x = _home is null ? 8 : 26;
        a.Plate(Bar(-9, ChipArt.Measure(where) + x + 11, 39, 57), DialPlate.Cold);
        if (_home is { } icon) a.PictureAt(icon, new(15, 48), 0, 12);
        a.Say(where, x, 48.5f, T.Value);
        if (!alone || Before is not { } mon) return;
        x = 8;
        if (mon.Legal is { } legal)
        {
            var wide = ChipArt.Measure(Verdict(legal)) + 14;
            a.Plate(Bar(-9, wide - 2, 62, 78, 2.5f), legal ? DialShapes.Good : DialShapes.Bad);
            a.Say(Verdict(legal), 8, 70.5f, T.Ink);
            x += (int)wide;
        }
        if (!mon.IsEgg) a.Say($"Lv. {mon.Level}", x, 70.5f, T.Best);
    }

    private static string Verdict(bool legal) => legal ? "Legal" : "Illegal";

    /// <summary>The game on screen, whose it is, and what it thinks of who arrives.</summary>
    private void Words(ChipArt a, Sight sight, float aside)
    {
        var w = a.Page.Width;
        var (name, who) = (sight.Place.Name, sight.Place.Who);
        var size = DialShapes.SizeFor(name, 150, 24);
        name = Short(name, 156, size);
        var left = w - ChipArt.Measure(name, size) - 42 + aside;
        a.Plate(Bar(left, w + 32, 8, 36, 4), sight.Barred ? DialPlate.Rest : DialPlate.Gloss, shadow: true);
        if (sight.Icon is { } icon) a.PictureAt(icon, new(left + 20, 22), 0, 22);
        a.Say(name, left + 35, 22, T.Ink, size: size);
        if (who.Length > 0)
        {
            who = ChipArt.Fit(who, 190);
            a.Plate(Bar(w - ChipArt.Measure(who) - 20 + aside, w + 32, 39, 57), DialPlate.Cold);
            a.Say(who, w - 7 + aside, 48.5f, T.Value, SKTextAlign.Right);
        }
        if (sight.Barred || sight.Read?.Each[Who].After?.Legal is not { } legal) return;
        var (word, off) = (Verdict(legal), aside * 0.5f);
        a.Plate(Bar(w - ChipArt.Measure(word) - 14 + off, w + 15, 62, 78, 2.5f), legal ? DialShapes.Good : DialShapes.Bad);
        a.Say(word, w - 7 + off, 70.5f, T.Ink, SKTextAlign.Right);
    }

    // ── The last word ──────────────────────────────────────────────────────

    private string StayText()
    {
        if (_copy) return "Don't copy";
        if (!One) return Count == 2 ? "Keep both" : $"Keep all {Count}";
        var whole = $"Keep it in {_r.From}";
        return ChipArt.Measure(whole, 20) > 192 ? "Keep it" : whole;
    }

    private string? GoText()
    {
        if (Here.Barred) return null;
        var read = Here.Read;
        if (!One)
        {
            var (word, going) = (_copy ? "Copy" : "Send", read?.Going.Count ?? Count);
            return going == Count ? Count == 2 ? $"{word} both" : $"{word} all {Count}" : $"{word} {going} of {Count}";
        }
        if (_copy) return "Send a copy";
        if (Anyway) return "Send anyway";
        var whole = Here.Place.Backup ? "Send to the backup" : $"Send to {Here.Place.Name}";
        return ChipArt.Measure(whole, 16) > 136 ? "Send it" : whole;
    }

    /// <summary>The box and slot the first of them lands in, in words.</summary>
    private (string Box, string Slot)? PlaceText()
    {
        if (Here is not { Barred: false, Read: { Going: [{ Lands: { } lands }, ..] } read }) return null;
        if (Here is { Stale: true, Start: { } start }) lands = start;
        var box = ChipArt.Fit(lands.Box < read.BoxNames.Count ? read.BoxNames[lands.Box] : $"Box {lands.Box + 1}", 62);
        return (box, One ? $"Slot {lands.Slot + 1}" : $"From {lands.Slot + 1}");
    }

    private void Choice(ChipArt a, float open)
    {
        const float top = 294, bottom = 324;
        var w = a.Page.Width;
        var rise = (1 - open) * 44;
        var (stay, go, place) = (StayText(), GoText(), PlaceText());
        // The light is on its way from one to the other: it slides off the first, then onto the second.
        var light = !Playing("light") ? _go ? 1 : 0 : _go ? At("light") : 1 - At("light");
        var barred = go is null;
        a.Canvas.Save();
        a.Canvas.Translate(0, rise);

        var right = ChipArt.Measure(stay, 20) + 25;
        var left = Bar(-9, right, top, bottom, 4);
        a.Plate(left, DialPlate.Cold);
        if (light < 0.5f || (barred && !_go))
        {
            var off = (right + 20) * DialShapes.Ease(Math.Clamp(light * 2, 0, 1));
            a.Plate(Bar(-9 - off, right - off, top, bottom, 4), DialPlate.Gloss, shadow: true);
        }
        a.Say(stay, 11, (top + bottom) / 2, T.Ink, size: 20);
        Tap(left, () => Leave());

        if (go is not null)
        {
            var size = DialShapes.SizeFor(go, 126, 20, 16);
            var wide = ChipArt.Measure(go, size) + (place is { } p ? MathF.Max(ChipArt.Measure(p.Box), ChipArt.Measure(p.Slot)) + 14 : 0) + 34;
            var shape = Bar(w - wide, w + 15, top, bottom, 4);
            a.Plate(shape, DialPlate.Cold);
            if (light > 0.5f)
            {
                var off = (wide + 35) * (1 - DialShapes.Ease(Math.Clamp(light * 2 - 1, 0, 1)));
                a.Plate(Bar(w - wide + off, w + 15 + off, top, bottom, 4), DialPlate.Gloss, shadow: true);
            }
            a.Say(go, w - wide + 18, (top + bottom) / 2, place is null ? Soft : T.Ink, size: size);
            Tap(shape, () => { _touched = true; if (Here.Read is not null) Send(); });
            if (place is { } lands)
            {
                a.Say(lands.Box, w - 8, 302.5f, T.Ink, SKTextAlign.Right);
                a.Say(lands.Slot, w - 8, 316, light > 0.5f ? T.Value : Soft, SKTextAlign.Right);
                if (MayPlace) Tap(new SKRect(w - 22 - MathF.Max(ChipArt.Measure(lands.Box), ChipArt.Measure(lands.Slot)), top, w, bottom), OpenSlot);
            }
        }
        a.Canvas.Restore();
    }
}
