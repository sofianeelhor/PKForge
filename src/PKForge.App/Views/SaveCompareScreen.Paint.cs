using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>The wheels, what stands in them and the plates around them.</summary>
internal sealed partial class SaveCompareScreen
{
    private const float Floor = 331;

    /// <summary>Where a wheel stands, and what goes with it: every number of it can be half way to another seat.</summary>
    /// <param name="Cap">How far from its side of the page a file's plates may reach when the wheel is further.</param>
    /// <param name="Foot">Where the Pokémon's feet are.</param>
    /// <param name="Most">How many screen pixels one of its own may take.</param>
    /// <param name="Name">The name plate's end toward the middle of the page.</param>
    private readonly record struct Seat(SaveDisc Disc, float Cap, float Foot, float Wide, float Tall, float Most, float Name)
    {
        public static Seat Between(Seat a, Seat b, float t) => new(SaveDisc.Between(a.Disc, b.Disc, t), DialShapes.Between(a.Cap, b.Cap, t), DialShapes.Between(a.Foot, b.Foot, t),
            DialShapes.Between(a.Wide, b.Wide, t), DialShapes.Between(a.Tall, b.Tall, t), DialShapes.Between(a.Most, b.Most, t), DialShapes.Between(a.Name, b.Name, t));

        public Seat Moved(float by) => this with { Disc = Disc.Moved(by), Name = Name + by };
    }

    /// <summary>A wheel as one frame shows it.</summary>
    /// <param name="Off">How far it is from its seat, on its way in or out.</param>
    private readonly record struct Shown(Pair Pair, int Side, Seat Seat, float Turn, float Off)
    {
        public Rider Rider => Pair[Side];
        public SaveDisc Disc => Seat.Disc;
    }

    private static Seat SeatOf(Shape shape, int side, ChipPage page) => (shape, side) switch
    {
        (Shape.Linked, 0) => new Seat(new(225, 169, 155, 33), 146, 275, 172, 195, 9, 262),
        (Shape.Linked, _) => new Seat(new(415, 169, 155, 33), 146, 270, 172, 195, 9, 370),
        (Shape.One, 0) => new Seat(new(320, 166, 206, 33), 400, 275, 172, 195, 9, 262),
        (Shape.One, _) => new Seat(new(320, 166, 206, 33), 400, 270, 172, 195, 9, 370),
        (_, 0) => new Seat(new(207, 158, 146, 33), 128, 250, 205, 190, 9, 270),
        _ => new Seat(new(486, 184, 105, 31), 136, 249, 150, 132, 6, 394),
    } is var seat ? seat.Moved(page.Extra / 2) : default;

    /// <summary>The wheel whose rows are open comes forward, on its own side.</summary>
    private static Seat Forward(int side, ChipPage page) =>
        new Seat(new(side == 0 ? 225 : 415, 169, 155, 33), 146, 286, 205, 215, 10, side == 0 ? 262 : 378).Moved(page.Extra / 2);

    // ── The rims ───────────────────────────────────────────────────────────

    private static float WordsLong(Rider rider) => ChipArt.Measure(rider.Rim.Count.ToString(CultureInfo.InvariantCulture), 24) + ChipArt.Measure(rider.Words) + 19;

    private static RimCut CutOf(Pair pair, int side, SaveDisc disc, float turn) =>
        RimCut.Of(disc, side == 0 ? -1 : 1, WordsLong(pair[side]), pair[side].Rim.Count, pair.Shape != Shape.Linked, turn);

    /// <summary>How many of its Pokémon a rim shows at once.</summary>
    private static int RoomOf(Pair pair, int side) => CutOf(pair, side, SeatOf(pair.Shape, side, new ChipPage(new SKImageInfo(1920, 1080))).Disc, 0).Room;

    /// <summary>Everything on a rim but the slice in front.</summary>
    /// <param name="top">The first place that shows; between two while the rim turns.</param>
    private void PaintRim(ChipArt a, Rider rider, RimCut cut, float top, SaveDisc? other)
    {
        var t = DialTone.Current;
        using var around = other?.Around(a.Page.Width);
        a.Canvas.Save();
        if (around is not null) a.Canvas.ClipPathPx(around);
        using (var edge = cut.Disc.Circle(3)) a.Plate(edge, new(t.Dark, t.Dark, t.Edge, 1.2f));
        if (rider.Words.Length == 0)
        {
            // Nothing is known of it yet, or ever will be: a wheel with nobody on it.
            using (var ring = cut.Disc.Circle()) a.Plate(ring, DialPlate.Rest);
            using (var hole = cut.Disc.Circle(-cut.Disc.Rim)) a.Plate(hole, DialShapes.Dark);
            a.Canvas.Restore();
            return;
        }
        var count = rider.Rim.Count;
        var shown = Math.Min(count, cut.Room);
        if (cut.Rest(shown) is { } rest) a.Plate(rest, DialPlate.Rest);
        var turning = top != MathF.Floor(top);
        a.Canvas.Save();
        if (turning)
        {
            using var window = DialArt.Path(cut.Piece(cut.First - shown * cut.Slice, cut.First, 4, 4));
            a.Canvas.ClipPathPx(window);
        }
        var seat = new DialPlate(t.PlaceTop, t.Panel, t.Line, 1);
        var first = (int)MathF.Floor(top);
        for (var place = first; place < first + shown + (turning ? 1 : 0); place++) a.Plate(cut.Seat(place - top), seat);
        for (var place = first; place < first + shown + (turning ? 1 : 0); place++) Ride(a, rider.Rim[RimTurn.IndexOf(place, count)], cut, place - top);
        a.Canvas.Restore();

        a.Plate(cut.Sector(), DialPlate.Cold);
        var number = count.ToString(CultureInfo.InvariantCulture);
        var (w1, w2) = (ChipArt.Measure(number, 24), ChipArt.Measure(rider.Words));
        var radius = cut.Disc.Ride - 0.5f;
        var each = 180 / MathF.PI / radius;
        var from = MathF.Min(cut.Angle(cut.First), cut.Angle(cut.First + cut.Words)) + (cut.Words - (w1 + 5 + w2) * each) / 2;
        foreach (var (text, wide, size, at) in new[] { (number, w1, 24f, from), (rider.Words, w2, 12f, from + (w1 + 5) * each) })
        {
            var angle = at + wide * each / 2;
            a.SayAt(text, cut.Disc.Wheel.At(radius, angle), Upright(angle + 90), t.Ink, SKTextAlign.Center, size);
        }
        a.Canvas.Restore();
    }

    private static float Upright(float degrees) => ((degrees + 180) % 360 + 360) % 360 - 180;

    /// <summary>One Pokémon on its slice: it never turns with the wheel.</summary>
    private void Ride(ChipArt a, RosterMon mon, RimCut cut, float place, float outward = 0)
    {
        var at = cut.At(place, outward);
        a.Rider(Sprites, mon.Slot.Look, at, 3, Came);
        if (mon.Slot.IsShiny) a.Glint(new(at.X + 9 * cut.Side, at.Y - 9));
    }

    /// <summary>The slice the cursor is on, pulled out of the rim: iced on the wheel in front. It may stand between two.</summary>
    private void PaintFront(ChipArt a, Rider rider, RimCut cut, float top, float place, bool lit)
    {
        if (rider.Rim.Count == 0) return;
        var pulled = lit ? DialShapes.Between(3, 7, DialShapes.Spring(At("focus"))) : DialShapes.Between(7, 3, DialShapes.Settle(At("focus")));
        a.Plate(cut.Seat(place - top, 0.1f, 3, pulled), lit ? DialPlate.Gloss : DialPlate.Cold, shadow: true);
        for (var i = (int)MathF.Floor(place); i <= MathF.Ceiling(place); i++)
            Ride(a, rider.Rim[RimTurn.IndexOf(i, rider.Rim.Count)], cut, i - top, MathF.Abs(i - place) < 0.5f ? pulled / 2 : 0);
    }

    // ── The faces ──────────────────────────────────────────────────────────

    // Beside a crossing the colours bend like the other wheel's rim; alone like their own.
    private static readonly (float X, float Width, float Height, int Type)[] LeftBeams = [(0, 40, 1.15f, 1), (52, 7, .9f, 1), (80, 38, 1.1f, 2), (125, 7, .8f, 2)];
    private static readonly (float X, float Width, float Height, int Type)[] RightBeams = [(4, 7, .8f, 2), (20, 42, 1.1f, 1), (72, 7, .9f, 1), (92, 34, 1.1f, 2)];
    private static readonly (float X, float Width, float Height, int Type)[] OwnBeams = [(.06f, .03f, .8f, 1), (.13f, .2f, 1.15f, 1), (.38f, .035f, .9f, 1), (.47f, .035f, .9f, 2), (.55f, .2f, 1.1f, 2), (.8f, .035f, .8f, 2)];

    private static readonly Dictionary<(int, int), int[]> Types = [];

    private static int[] TypesOf(RosterMon mon)
    {
        var key = (mon.Slot.Species ?? 0, mon.Slot.Form);
        if (Types.TryGetValue(key, out var known)) return known;
        return Types[key] = [.. HabitatCatalog.TypesFor(key.Item1, key.Item2).Where(type => type > 0).Select(type => type - 1).Distinct()];
    }

    /// <summary>A whole face in a Pokémon's colours, for a wheel at rest: laid down once, then only moved and cut.</summary>
    private static void PaintFace(ChipArt a, SaveDisc disc, int side, SaveDisc? other, int[] types)
    {
        using var face = disc.Circle(-disc.Rim);
        a.Plate(face, DialPlate.Flat(DialTone.Current.Panel));
        if (types.Length == 0) return;
        SKColor[] inks = [.. types.Select(type => InfoKit.TypeColor(type).ToSKColor())];
        var (top, bottom) = (disc.Y - disc.Inner, disc.Y + disc.Inner);
        a.Inside(face, () =>
        {
            if (other is { } o) a.Beams(side == 0 ? y => o.Edge(y, -1) - 150 : y => o.Edge(y, 1) + 12, top, bottom, side == 0 ? LeftBeams : RightBeams, inks, 0.66f, 0, 1);
            else
            {
                var wide = 2 * disc.Inner;
                a.Beams(y => side == 0 ? disc.Edge(y, -1) + disc.Rim : disc.Edge(y, 1) - wide - disc.Rim, top, bottom,
                    [.. OwnBeams.Select(beam => (beam.X * wide, beam.Width * wide, beam.Height, beam.Type))], inks, 0.66f, 0, 1);
            }
        });
    }

    /// <summary>A wheel's face now; the next Pokémon's colours come in from the side the wheels share.</summary>
    private void Face(ChipArt a, Shown wheel, SaveDisc? other)
    {
        if (wheel.Rider.Words.Length == 0) return;
        using var shape = wheel.Disc.Face(other);
        a.Plate(shape, DialPlate.Flat(DialTone.Current.Panel));
        if (wheel.Rider.Mon is not { } mon) return;
        var home = _rows is null || wheel.Side != _focus || _pair.Shape == Shape.One ? SeatOf(wheel.Pair.Shape, wheel.Side, a.Page).Disc : Forward(wheel.Side, a.Page).Disc;
        var beside = _rows is null && wheel.Pair.Linked ? SeatOf(Shape.Linked, 1 - wheel.Side, a.Page).Disc : (SaveDisc?)null;
        a.Canvas.Save();
        a.Canvas.ClipPathPx(shape);
        void Colours(int[] types, bool next)
        {
            var area = SKRect.Create(home.X - home.Inner - 1, home.Y - home.Inner - 1, home.Inner * 2 + 2, home.Inner * 2 + 2);
            Lay(a, $"face{wheel.Side}{(next ? _steps[wheel.Side] & 1 : 1 - (_steps[wheel.Side] & 1))}", (home, beside, string.Join('-', types)), area, wheel.Disc.X - home.X, wheel.Disc.Y - home.Y,
                art => PaintFace(art, home, wheel.Side, beside, types));
        }
        var step = At("step" + wheel.Side);
        if (step < 1 && _left[wheel.Side] is { } before)
        {
            Colours(TypesOf(before.Mon), false);
            using var coming = (wheel.Disc with { X = wheel.Disc.X + (wheel.Side == 0 ? 2 : -2) * wheel.Disc.Radius * (1 - DialShapes.Settle(step)) }).Circle(4);
            a.Canvas.ClipPathPx(coming);
        }
        Colours(TypesOf(mon), true);
        a.Canvas.Restore();
    }

    // ── The Pokémon in front ───────────────────────────────────────────────

    /// <summary>A Pokémon standing in its wheel, <paramref name="slide"/> aside on its way in or out.</summary>
    private void Stand(ChipArt a, Shown wheel, RosterMon mon, float slide)
    {
        if (Front(mon.Slot.Look) is not { } body) return;
        var (seat, lit) = (wheel.Seat, wheel.Side == _focus || _rows is not null);
        // The one the cursor isn't on stands a little back when they stand side by side.
        var near = !wheel.Pair.Linked || _rows is not null ? 1 : lit ? At("focus") : 1 - At("focus");
        var step = body.Step(DialShapes.Between(156, seat.Wide, near), DialShapes.Between(165, seat.Tall, near), MathF.Round(DialShapes.Between(7, seat.Most, near)));
        var half = body.Drawn.Width * step / 6;
        var middle = a.Page.Extra / 2;
        // Its arms may cross what they share, not hide it.
        var linked = wheel.Side == 0 ? MathF.Min(196, 270 - half) : MathF.Max(454, 372 + half);
        var x = wheel.Pair.Linked && _rows is null ? linked + middle + (wheel.Disc.X - SeatOf(Shape.Linked, wheel.Side, a.Page).Disc.X) : wheel.Disc.X;
        a.Body(body, new(x + slide, seat.Foot), step);
    }

    /// <summary>Its name on a plate at the foot of the page, its level beside it toward the other one's.</summary>
    private void Name(ChipArt a, Shown wheel, RosterMon mon, float size, float room, float down)
    {
        var t = DialTone.Current;
        var lit = wheel.Side == _focus;
        var x = wheel.Seat.Name;
        var plate = a.Banner(NameOf(mon), x, 300 + down, 328 + down, lit ? DialPlate.Gloss : DialPlate.Cold, size, wheel.Side == 0 ? SKTextAlign.Right : SKTextAlign.Left, room, mon.Slot.IsShiny);
        var side = wheel.Side;
        Tap(plate, () => { if (side == _focus) Look(); else Focus(side); });
        if (LevelOf(wheel.Rider, mon) is not { } level) return;
        var text = $"Lv. {level}";
        var wide = ChipArt.Measure(text) + 14;
        var left = wheel.Side == 0 ? plate[1].X + 5 : plate[0].X - wide - 2;
        a.Plate(DialArt.Lean(left, left + wide, 305 + down, 324 + down, 19 * DialShapes.BannerLean, 2.5f), lit ? DialPlate.Cold : DialPlate.Rest);
        a.Say(text, left + wide / 2 + 3, 314.5f + down, lit ? t.Best : Dim, SKTextAlign.Center);
    }

    private float NameSize(RosterMon mon, float most, float room) => DialShapes.SizeFor(NameOf(mon), room - (mon.Slot.IsShiny ? 14 : 0), most);

    /// <summary>What is behind the other's, and what is said in passing.</summary>
    private static SKColor Dim => PksmPaint.Mix(DialTone.Current.Label, DialTone.Current.Value, 0.25f);
    private static SKColor Soft => PksmPaint.Mix(DialTone.Current.Label, DialTone.Current.Value, 0.72f);

    // ── What both hold ─────────────────────────────────────────────────────

    /// <summary>The part the wheels share, cut out of the crowd that stands still behind it. Returns how far it is open.</summary>
    private float Crossing(ChipArt a, Pair pair, SaveDisc here, SaveDisc there)
    {
        if (pair.Met is not { } met) return 0;
        using var shared = SaveDisc.Shared(here, there, 3);
        if (shared is null || shared.IsEmpty) return 0;
        var t = DialTone.Current;
        var one = pair.Shape == Shape.One;
        var (left, right) = (SeatOf(one ? Shape.One : Shape.Linked, 0, a.Page).Disc, SeatOf(one ? Shape.One : Shape.Linked, 1, a.Page).Disc);
        a.Plate(shared, DialPlate.Flat(met.InBoth.Count == 0 ? t.Dark : t.Panel));
        if (met.InBoth.Count > 0)
        {
            using var room = SaveDisc.Shared(left, right, 3)!;
            var area = SKRect.Intersect(room.Bounds, new SKRect(0, -a.Page.Spare, a.Page.Width, Floor + a.Page.Spare));
            area.Inflate(2, 2);
            a.Canvas.Save();
            a.Canvas.ClipPathPx(shared);
            Lay(a, "crowd" + (pair.Serial & 1), (pair.Serial, one), area, one ? here.X - left.X : 0, one ? here.Y - left.Y : 0,
                art => Crowd(art, room.Bounds, (x, y) => left.Holds(x, y, 3) && right.Holds(x, y, 3), met.InBoth, one));
            a.Canvas.Restore();
        }
        using var line = SaveDisc.Shared(here, there, 3)!;
        a.Outline(line, t.Rim, 1.6f);
        var half = line.Bounds.Height / 2;
        return Math.Clamp((half - 98) / 22, 0, 1);
    }

    private void Crowd(ChipArt a, SKRect room, Func<float, float, bool> inside, IReadOnlyList<MetPair> both, bool one)
    {
        var bounds = SKRect.Intersect(room, new SKRect(0, -a.Page.Spare, a.Page.Width, Floor + a.Page.Spare));
        var middle = room.MidX;
        // Nobody stands all behind a plate while there is room elsewhere.
        SKRect[] covered = one ? [new(middle - 130, 155, middle + 130, 180), new(middle - 46, 274, middle + 46, 291)] : [new(middle - 46, 274, middle + 46, 291)];
        var (spots, step) = SaveCrowd.Of(both.Count, bounds, inside, covered, one ? 1.7f : 1);
        for (var i = 0; i < spots.Count; i++) a.Rider(Sprites, both[i].First.Slot.Look, spots[i], step, Came);
    }

    /// <summary>What ties the two files, on a plate edged in white.</summary>
    private void Tie(ChipArt a, float centre, float top, float bottom, DialPlate look, float size, string text, string? after = null, bool icon = false)
    {
        var t = DialTone.Current;
        var (w1, w2) = (ChipArt.Measure(text, size), after is null ? 0 : ChipArt.Measure(after) + 5);
        var picture = icon && _icon is not null ? 27 : 0;
        var wide = w1 + w2 + 20 + picture;
        var slant = (bottom - top) * DialShapes.BannerLean;
        var left = centre - (wide + slant) / 2;
        a.Plate(DialArt.Lean(left, left + wide, top, bottom, slant, 4), look, shadow: true);
        var (x, y) = (left + 10 + slant / 2, (top + bottom) / 2);
        if (picture > 0) a.PictureAt(_icon!, new(x + 9.5f, y), 0, 22);
        x += picture;
        a.Say(text, x, y, t.Ink, size: size);
        if (after is not null) a.Say(after, x + w1 + 5, y + 2, t.Value);
    }

    private static DialPlate Tied => DialPlate.Cold with { Line = DialTone.Current.Rim, Width = 1.5f };

    // ── The corners ────────────────────────────────────────────────────────

    /// <summary>Who a file is and how far it is, above its wheel and below: every plate ends on the wheel.</summary>
    private void Corner(ChipArt a, Shown wheel, bool lit, string? counter)
    {
        var t = DialTone.Current;
        var (side, disc, w) = (wheel.Side == 0 ? -1 : 1, wheel.Disc, a.Page.Width);
        var (mine, theirs) = (wheel.Rider, wheel.Pair[1 - wheel.Side]);
        var off = wheel.Side == 0 ? MathF.Min(0, wheel.Off) : MathF.Max(0, wheel.Off);
        var align = side < 0 ? SKTextAlign.Left : SKTextAlign.Right;
        var edge = (side < 0 ? 8 : w - 8) + off;
        // A wheel further than that is not waited for: the plate leans like the name beside it.
        float End(float y)
        {
            var lean = (y - (y > 200 ? 317 : 50)) * DialShapes.BannerLean;
            var rim = MathF.Abs(y - disc.Y) < disc.Radius + 7 ? disc.Edge(y, side, 7) : disc.X;
            return side < 0 ? MathF.Min(rim, wheel.Seat.Cap + lean + off) : MathF.Max(rim, w - wheel.Seat.Cap + lean + off);
        }
        void Plate(float top, float bottom, bool ahead)
        {
            Span<DialPoint> points = stackalloc DialPoint[9];
            var outside = (side < 0 ? -10 : w + 10) + off;
            points[0] = new(outside, top);
            for (var i = 0; i <= 6; i++)
            {
                var y = top + (bottom - top) * i / 6;
                points[i + 1] = new(End(y), y, i is 0 or 6 ? 3.5f : 0);
            }
            points[8] = new(outside, bottom);
            a.Plate(points, ahead ? DialPlate.Cold : DialPlate.Rest);
        }

        if (MinutesOf(mine) is { } minutes)
        {
            var ahead = MinutesOf(theirs) is not { } other || minutes >= other;
            Plate(35, 65, ahead);
            a.Say($"{minutes / 60}:{minutes % 60:00}", edge, 50.5f, ahead ? t.Ink : Dim, align, 24);
        }

        var y = 76f;
        foreach (var note in Notes(wheel, (at, far) => MathF.Abs(End(at + far) - edge) + 3)) { a.Say(note, edge, y, Soft, align); y += 15; }

        var facts = Facts(mine, theirs);
        for (var i = 0; i < facts.Count; i++)
        {
            var top = 307 - 22.5f * (facts.Count - 1 - i);
            var (label, value, ahead) = facts[i];
            Plate(top, top + 20, ahead);
            a.Say(label, edge, top + 10.5f, ahead ? t.Value : Dim, align);
            var end = side < 0 ? MathF.Min(End(top), End(top + 20)) - 9 : MathF.Max(End(top), End(top + 20)) + 9;
            a.Say(value, end, top + 10.5f, ahead ? t.Ink : Dim, side < 0 ? SKTextAlign.Right : SKTextAlign.Left);
        }

        // The file's name over it all.
        var room = 122 - (counter is null ? 0 : 22);
        var size = DialShapes.SizeFor(mine.Name, room, 24);
        var name = Fitted(mine.Name, theirs.Name, room, size);
        var wide = ChipArt.Measure(name, size) + 24 + (side < 0 ? 0 : counter is null ? 6 : 36);
        const float slant = 29 * DialShapes.BannerLean;
        var left = side < 0 ? -9 + off : w + 15 - wide - slant + off;
        a.Plate(DialArt.Lean(left, left + wide, 3, 32, slant, 4), lit ? DialPlate.Gloss : DialPlate.Cold, shadow: true);
        a.Say(name, left + 12 + slant / 2, 17.5f, t.Ink, size: size);
        if (counter is not null) a.Say(counter, w - 6 + off, 19, lit ? t.Value : t.Best, SKTextAlign.Right);
        if (off != 0) return;
        // Where a finger takes the file: its name, and what is told of it.
        var file = wheel.Side;
        Tap(side < 0 ? new SKRect(-1, -a.Page.Spare, 96, 116) : new SKRect(w - 96, -a.Page.Spare, w + 1, 116), () => Focus(file));
        Tap(side < 0 ? new SKRect(-1, 258, 84, Floor) : new SKRect(w - 84, 258, w + 1, Floor), () => Focus(file));
        Tap(side < 0 ? new SKRect(-1, 0, left + wide, 35) : new SKRect(left, 0, w + 1, 35), () => Focus(file));
        if (counter is not null) Tap(new SKRect(w - 36, 0, w + 1, 40), () => Turn(1));
    }

    /// <summary>A name cut to its room; when the other one begins the same its end is kept, where they differ.</summary>
    private static string Fitted(string name, string beside, float room, float size)
    {
        var cut = ChipArt.Fit(name, room, size);
        if (cut == name || cut != ChipArt.Fit(beside, room, size)) return cut;
        for (var kept = name.Length - 2; kept > 4; kept--)
        {
            var end = kept / 2;
            cut = $"{name[..(kept - end)].TrimEnd()}…{name[^end..].TrimStart()}";
            if (ChipArt.Measure(cut, size) <= room) break;
        }
        return cut;
    }

    /// <summary>When the file was written, whether it is a copy, and whose game it is when they are two.</summary>
    private static List<string> Notes(Shown wheel, Func<float, float, float> room)
    {
        var (save, notes) = (wheel.Rider.Save, new List<string>(4));
        float Room() => room(76 + 15 * notes.Count, wheel.Disc.Y > 76 + 15 * notes.Count ? 5 : -5);
        if (save.LastModified is { } modified)
        {
            var when = RestorePoints.When(modified, DateTimeOffset.Now);
            when = char.ToUpperInvariant(when[0]) + when[1..];
            // Too long for beside the wheel: the hour goes under the day.
            if (ChipArt.Measure(when) > Room() && when.LastIndexOf(' ') is > 0 and var cut) { notes.Add(when[..cut].TrimEnd(',')); notes.Add(when[(cut + 1)..]); }
            else notes.Add(when);
        }
        if (save.IsCopy && wheel.Rider.Name != SaveTargets.Backup) notes.Add(ChipArt.Measure("Backup copy") > Room() ? "Copy" : "Backup copy");
        if (wheel.Pair.Shape == Shape.Apart && wheel.Pair.Met is not null && wheel.Rider.Read is { } read) notes.Add($"ID {read.Facts.Insight.Ids.TidText}");
        return notes;
    }

    /// <summary>The time played: the game's own, else what the shelf read of it ("31:59:12").</summary>
    private static int? MinutesOf(Rider rider)
    {
        if (rider.Read?.Facts.PlayMinutes is { } minutes) return minutes;
        var parts = rider.Save.PlayTime?.Split(':') ?? [];
        return parts.Length >= 2 && int.TryParse(parts[0], out var hours) && int.TryParse(parts[1], out var rest) ? hours * 60 + rest : null;
    }

    /// <summary>What a file has, each with whether the other has no more. What a game doesn't tell is left out.</summary>
    private static List<(string Label, string Value, bool Ahead)> Facts(Rider mine, Rider theirs)
    {
        var facts = new List<(string, string, bool)>(3);
        if (mine.Read?.Facts.Insight is not { } own) return facts;
        var other = theirs.Read?.Facts.Insight;
        if (own.Badges is { Total: > 0 } badges) facts.Add(("Badges", badges.Earned.ToString(CultureInfo.InvariantCulture), badges.Earned >= (other?.Badges?.Earned ?? 0)));
        // Some games' Pokédex can't be read: none caught beside a Pokémon in hand says so.
        if (own.DexTotal > 0 && (own.DexCaught > 0 || mine.Read!.Mons.Count == 0)) facts.Add(("Caught", own.DexCaught.ToString(CultureInfo.InvariantCulture), own.DexCaught >= (other?.DexCaught ?? 0)));
        if (own.Money > 0 || other is { Money: > 0 }) facts.Add(("Money", own.Money.ToString("N0", CultureInfo.InvariantCulture), own.Money >= (other?.Money ?? 0)));
        return facts;
    }
}
