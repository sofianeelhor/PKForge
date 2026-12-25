using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// One frame of the page and what moves in it: another file rolls in from the right while the first wheel
/// turns once round, the wheels part or cross as their files do, and the cursor slides along its rim.
/// </summary>
internal sealed partial class SaveCompareScreen
{
    // How far aside a file's plates are off the page.
    private const float Aside = 260;
    private const float FileTime = 0.66f, StepTime = 0.3f, RowsTime = 0.3f;

    // Where each wheel was when the pair changed: its seat, how far off the page, how far turned.
    private readonly (Seat Seat, float Off, float Turn)?[] _from = new (Seat, float, float)?[2];
    // What was on a wheel that stays while what rides on it changes: it is swapped half way round.
    private readonly Pair?[] _until = new Pair?[2];
    private Pair? _before;
    // The other file's wheel on its way out, and whether the next one comes in from the right.
    private Shown? _gone;
    private bool _enters;

    // The step along a rim: from where, who stood there and how far aside it was, and which way.
    private readonly float[] _fromPlace = new float[2], _fromTop = new float[2];
    private readonly (RosterMon Mon, float Slide)?[] _left = new (RosterMon, float)?[2];
    private readonly int[] _ways = [1, 1], _steps = new int[2];

    private readonly Dictionary<string, ChipLayer> _laid = new(StringComparer.Ordinal);
    private int _came;
    private ChipPage? _seen;

    private static float Ramp(float t, float from, float to) => Math.Clamp((t - from) / (to - from), 0, 1);

    /// <summary>A picture came in: what is laid down is painted again with it.</summary>
    private Action Came
    {
        get
        {
            // The part being painted waits for it too.
            _ = Arrived;
            return _cameIn ??= () =>
            {
                Interlocked.Increment(ref _came);
                Arrived();
            };
        }
    }

    private Action? _cameIn;

    private void Let()
    {
        foreach (var layer in _laid.Values) layer.Free();
    }

    /// <summary>
    /// Lays down a part that is painted once and then only moved. Unlike <see cref="DialScreen.Keep"/> it can be
    /// put aside, and what the canvas is cut to cuts it.
    /// </summary>
    private void Lay(ChipArt a, string name, object key, SKRect area, float dx, float dy, Action<ChipArt> paint)
    {
        var (page, u, c) = (a.Page, a.Page.Unit, a.Canvas);
        if (!_laid.TryGetValue(name, out var layer)) _laid[name] = layer = new ChipLayer();
        var info = new SKImageInfo((int)MathF.Round(page.Width * u), (int)MathF.Round((360 + page.Spare * 2) * u));
        var where = new SKRectI((int)MathF.Floor(area.Left * u), (int)MathF.Floor((area.Top + page.Spare) * u), (int)MathF.Ceiling(area.Right * u), (int)MathF.Ceiling((area.Bottom + page.Spare) * u));
        c.Save();
        var ground = c.TotalMatrix.PreConcat(SKMatrix.CreateTranslation(0, -page.Spare)).PreConcat(SKMatrix.CreateScale(1 / u, 1 / u));
        c.SetMatrix(ground.PreConcat(SKMatrix.CreateTranslation(MathF.Round(dx * u), MathF.Round(dy * u))));
        layer.Draw(c, info, page, where, (key, Volatile.Read(ref _came)), paint);
        c.Restore();
    }

    // ── What starts to move ────────────────────────────────────────────────

    /// <summary>The page opens: the first file rolls in from its side, the other from the other.</summary>
    private void RollIn()
    {
        _enters = true;
        _rolls = true;
        Play("file", 0.5f);
    }

    private bool _rolls;

    /// <summary>The pair changed: the wheels go from where they are to where the new ones stand.</summary>
    /// <param name="first">The first wheel as it stood then, and the other.</param>
    private void Roll(Pair was, int way, Shown first, Shown other)
    {
        var turned = was.Other.Save.DocumentId != _pair.Other.Save.DocumentId;
        _gone = turned ? other with { Pair = _until[1] ?? was } : null;
        _enters = turned;
        _rolls = false;
        _before = was;
        for (var side = 0; side < 2; side++)
        {
            var wheel = side == 0 ? first : other;
            _until[side] = null;
            if (side == 1 && turned) { _from[1] = null; _left[1] = null; Skip("step1"); Settled(1); continue; }
            var changed = !Same(was[side], _pair[side]) || was.Linked != _pair.Linked;
            // Once round, the way the files go; the two wheels turn against each other, like two cogs.
            var spin = changed && way != 0 ? 360f * way * (side == 0 ? 1 : -1) : 0;
            _from[side] = (wheel.Seat, wheel.Off, wheel.Turn + spin);
            if (spin != 0) _until[side] = was;
            if (Same(was[side].Mon, _pair[side].Mon)) { Settled(side); continue; }
            Settled(side);
            _left[side] = was[side].Mon is { } mon ? (mon, 0) : null;
            _ways[side] = 1;
            _steps[side]++;
            Play("step" + side, 0.36f, way == 0 ? 0 : 0.3f);
        }
        Play("file", FileTime);
    }

    private static bool Same(Rider a, Rider b) => a.Words == b.Words && a.Rim.Count == b.Rim.Count && a.Rim.Zip(b.Rim).All(two => Same(two.First, two.Second));
    private static bool Same(RosterMon? a, RosterMon? b) => a is null ? b is null : b is not null && a.Slot.Box == b.Slot.Box && a.Slot.Slot == b.Slot.Slot && a.Slot.Look == b.Slot.Look;

    private void Settled(int side) => (_fromPlace[side], _fromTop[side]) = (_pair[side].At.Place, _pair[side].At.Top);

    /// <summary>The cursor moved on one rim or on both.</summary>
    private void Stepped(RimTurn first, RimTurn other)
    {
        for (var side = 0; side < 2; side++)
        {
            var (rider, was) = (_pair[side], side == 0 ? first : other);
            if (was == rider.At) continue;
            var t = DialShapes.Settle(At("step" + side));
            var (place, top) = (DialShapes.Between(_fromPlace[side], was.Place, t), DialShapes.Between(_fromTop[side], was.Top, t));
            // Far away on a long rim: it comes from just out of sight, not past everyone.
            var far = rider.At.Top - top;
            if (MathF.Abs(far) > 12) (place, top) = (place + far - 12 * MathF.Sign(far), top + far - 12 * MathF.Sign(far));
            (_fromPlace[side], _fromTop[side]) = (place, top);
            if (was.Place == rider.At.Place) { if (!Playing("step" + side)) _left[side] = null; Play("step" + side, StepTime); continue; }
            var way = Math.Sign(rider.At.Place - was.Place);
            _left[side] = (rider.Rim[RimTurn.IndexOf(was.Place, rider.Rim.Count)], Slide(side, t));
            (_ways[side], _steps[side]) = (way, _steps[side] + 1);
            Play("step" + side, StepTime);
        }
    }

    /// <summary>How far aside the one coming in still is.</summary>
    private float Slide(int side, float t) => 230 * _ways[side] * (side == 0 ? 1 : -1) * (1 - t);

    // ── Where everything is by now ─────────────────────────────────────────

    /// <summary>How far the rows of the wheel in front are open.</summary>
    private float Opened => _rows is null ? _shut is null ? 0 : 1 - DialShapes.Settle(At("rows")) : DialShapes.Settle(At("rows"));

    /// <summary>How far a wheel goes to be off the page on the right, its name plate and level with it.</summary>
    private static float Away(Seat seat, ChipPage page) => page.Width - MathF.Min(seat.Disc.X - seat.Disc.Radius, seat.Name - 60) + 14;

    private Shown Wheel(int side, ChipPage page)
    {
        var seat = SeatOf(_pair.Shape, side, page);
        var t = At("file");
        var away = Away(seat, page);
        float off = 0, turn = 0;
        if (side == 0 && _rolls)
        {
            off = -(seat.Disc.X + seat.Disc.Radius + 14) * (1 - DialShapes.Settle(t));
            turn = off / seat.Disc.Radius * 57.3f;
            seat = seat.Moved(off);
        }
        else if (side == 1 && _enters)
        {
            off = away * (1 - DialShapes.Settle(_rolls ? t : Ramp(t, 0.42f, 1)));
            turn = off / seat.Disc.Radius * 57.3f;
            seat = seat.Moved(off);
        }
        else if (_from[side] is { } from && t < 1)
        {
            var q = DialShapes.Ease(t);
            seat = Seat.Between(from.Seat, seat, q);
            (off, turn) = (from.Off * (1 - q), from.Turn * (1 - q));
        }
        if (Opened is > 0 and var open)
        {
            // The one in front comes forward; the other makes room, or comes along when it stands on it.
            var (mine, one) = (side == _focus, _pair.Shape == Shape.One);
            if (mine || one) seat = Seat.Between(seat, Forward(_focus, page), open);
            if (!mine)
            {
                var gone = (one ? side == 0 ? -Aside : Aside : side == 0 ? -(seat.Disc.X + seat.Disc.Radius + 14) : away) * open;
                off += gone;
                if (!one) (seat, turn) = (seat.Moved(gone), turn + gone / seat.Disc.Radius * 57.3f);
            }
        }
        var riding = t < 0.5f && _until[side] is { } still ? still : _pair;
        return new(riding, side, seat, turn, off);
    }

    /// <summary>The wheel on its way out, or null once it is gone.</summary>
    private Shown? Leaving(ChipPage page)
    {
        if (_gone is not { } gone || At("file") >= 1) return null;
        var away = Away(gone.Seat, page) * DialShapes.Ease(Ramp(At("file"), 0, 0.8f));
        return gone with { Seat = gone.Seat.Moved(away), Off = gone.Off + away, Turn = gone.Turn + away / gone.Disc.Radius * 57.3f };
    }

    /// <summary>How much something the page shows with some pairs is there, on its way in or out with them.</summary>
    private float There(Func<Pair, bool> shows)
    {
        var now = shows(_pair) ? 1f : 0;
        return _before is null ? _rolls ? now * DialShapes.Settle(At("file")) : now : DialShapes.Between(shows(_before) ? 1 : 0, now, DialShapes.Ease(At("file")));
    }

    private static bool Meet(SaveDisc a, SaveDisc b) => SKPoint.Distance(new(a.X, a.Y), new(b.X, b.Y)) < a.Radius + b.Radius + 6;

    // ── A frame ────────────────────────────────────────────────────────────

    protected override void Paint(ChipArt a)
    {
        if (!_here) return;
        var page = _seen = a.Page;
        var moving = Playing("file") || Playing("rows");
        if (!Playing("file")) (_gone, _rolls, _enters, _before, _from[0], _from[1], _until[0], _until[1]) = (null, false, false, null, null, null, null, null);
        if (!Playing("rows")) _shut = null;
        var (first, other) = (Wheel(0, page), Wheel(1, page));
        // With the rows open the other wheel is off the page.
        bool Shows(int side) => Opened < 1 || side == _focus || _pair.Shape == Shape.One;
        var wheels = new List<Shown>(3);
        if (Shows(0)) wheels.Add(first);
        if (Leaving(page) is { } gone) wheels.Add(gone);
        if (Shows(1)) wheels.Add(other);
        // Nothing but the crowd shows of two wheels that stand on each other.
        var one = _pair.Shape == Shape.One && !Playing("file");

        a.Canvas.Save();
        a.Canvas.ClipRect(new SKRect(-1, -page.Spare - 1, page.Width + 1, Floor + page.Spare));
        if (!one)
            foreach (var wheel in wheels)
            {
                SaveDisc? beside = wheel.Side == 1 ? Meet(first.Disc, wheel.Disc) && wheels.Contains(first) ? first.Disc : null
                    : wheels.Where(w => w.Side == 1 && w.Pair.Met is not null && Meet(first.Disc, w.Disc)).Select(w => (SaveDisc?)w.Disc).FirstOrDefault();
                Turning(a, wheel, beside, moving);
            }
        var open = 0f;
        foreach (var wheel in wheels.Where(w => w.Side == 1))
        {
            if (!wheels.Contains(first) || wheel.Pair.Shape == Shape.Apart) continue;
            var much = Crossing(a, wheel.Pair, first.Disc, wheel.Disc);
            if (much > 0) Shared(a, wheel.Pair, SaveDisc.Amid(first.Disc, wheel.Disc), much);
            open = MathF.Max(open, much);
        }
        a.Canvas.Restore();
        Between(a, page, SaveDisc.Amid(first.Disc, (_pair.Shape == Shape.One || wheels.Count < 3 ? other : wheels[1]).Disc));

        // The corners end on the wheels: they are only kept while these stand still.
        if (moving) Corners(a, wheels);
        else Keep(a, "corners", (_pair.Serial, _focus, _rows is not null, _index), art => Corners(art, wheels));

        a.Canvas.Save();
        a.Canvas.ClipRect(new SKRect(-1, -page.Spare - 1, page.Width + 1, Floor + page.Spare));
        if (!one || Playing("file"))
        {
            foreach (var wheel in wheels) if (wheel.Pair.Shape != Shape.One) Heroes(a, wheel);
            Names(a, wheels);
        }
        if (_rows is not null || _shut is not null) PaintRows(a, wheels[^1].Side == _focus ? wheels[^1] : first);
        a.Canvas.Restore();
    }

    private void Corners(ChipArt a, List<Shown> wheels)
    {
        foreach (var wheel in wheels)
        {
            if (MathF.Abs(wheel.Off) >= Aside) continue;
            var counter = wheel.Side == 0 || _others.Count < 2 ? null : $"{IndexOf(wheel.Rider) + 1}/{_others.Count}";
            Corner(a, wheel, wheel.Side == _focus && _rows is null, counter);
        }
    }

    private int IndexOf(Rider rider) => Math.Max(0, _others.FindIndex(row => row.Entry.Save.DocumentId == rider.Save.DocumentId));

    /// <summary>A wheel: its rim, its face and the slice in front.</summary>
    private void Turning(ChipArt a, Shown wheel, SaveDisc? beside, bool moving)
    {
        var (rider, side) = (wheel.Rider, wheel.Side);
        var cut = CutOf(wheel.Pair, side, wheel.Disc, wheel.Turn);
        var mine = ReferenceEquals(rider, _pair[side]);
        var t = mine ? DialShapes.Settle(At("step" + side)) : 1;
        var at = rider.At.In(rider.Rim.Count, cut.Room);
        var (place, top) = (DialShapes.Between(_fromPlace[side], at.Place, t), DialShapes.Between(_fromTop[side], at.Top, t));
        if (!mine || t >= 1) (place, top) = (at.Place, at.Top);
        if (moving || (t < 1 && _fromTop[side] != at.Top)) PaintRim(a, rider, cut, top, beside);
        else
        {
            var disc = wheel.Disc;
            Keep(a, "rim" + side, (wheel.Pair.Serial, at.Top, _rows is not null), art => PaintRim(art, rider, cut, top, beside),
                new SKRect(disc.X - disc.Radius - 14, MathF.Max(-a.Page.Spare, disc.Y - disc.Radius - 14), disc.X + disc.Radius + 14, disc.Y + disc.Radius + 14));
        }
        Face(a, wheel, beside);
        if (rider.Lost) Unread(a, wheel.Disc);
        else if (rider.Words.Length == 0) Runs(a, cut);
        if (mine) PaintFront(a, rider, cut, top, place, side == _focus && _rows is null);
        else PaintFront(a, rider, cut, top, place, side == _focus);
        if (moving || _rows is not null) return;
        // Each slice answers a finger: the first touch goes there, the next one looks at it.
        for (var i = 0; i < Math.Min(rider.Rim.Count, cut.Room); i++)
        {
            var to = new RimTurn(at.Top, at.Top + i);
            if (rider.Rim.Count <= cut.Room) to = new(0, i);
            Tap(cut.Seat(i, 0, 4, 9), () => { if (side == _focus && _pair[side].At.Place == to.Place) Look(); else { if (side != _focus) Focus(side); Go(side, to); } });
        }
    }

    /// <summary>A file that can't be read: its wheel is empty and says so.</summary>
    private void Unread(ChipArt a, SaveDisc disc)
    {
        a.IconAt("warning", new(ChipArt.Round(disc.X), ChipArt.Round(disc.Y - 30)), 0, DialTone.Current.Ink, 32);
        Tie(a, disc.X, disc.Y - 6, disc.Y + 22, DialPlate.Cold, 20, "Can't be read", icon: true);
    }

    /// <summary>A file being read: one slice runs round its rim.</summary>
    private void Runs(ChipArt a, RimCut cut)
    {
        if (_pair.Shape != Shape.Reading) return;
        if (MotionSetting.Decorative && !Playing("run")) Play("run", 1);
        var at = -90 + (At("run") % 1) * 360 * cut.Side;
        var half = cut.Disc.Degrees(24.2f) / 2;
        a.Plate(cut.Disc.Wheel.Slice(cut.Disc.Inner, cut.Disc.Radius, at - half, at + half, 2.5f), DialPlate.Cold);
    }

    /// <summary>What the two files have in common, in a word, over the wheels.</summary>
    /// <param name="amid">The middle of the two wheels that are, or were, the same.</param>
    private void Between(ChipArt a, ChipPage page, float amid)
    {
        var (middle, back) = (page.Extra / 2, 1 - Opened);
        // The game's icon alone, between the wheels wherever these part.
        var (linked, reading) = (There(pair => pair.Shape == Shape.Linked) * back, There(pair => pair.Shape == Shape.Reading) * back);
        if (linked + reading is > 0 and var shows && _icon is not null)
            a.PictureAt(_icon, new(ChipArt.Round(320 + 70 * reading / shows) + middle, 15 - MathF.Round(34 * (1 - MathF.Min(1, shows)))), 0, 24);
        var apart = There(pair => pair is { Shape: Shape.Apart, Met: not null }) * back;
        if (apart > 0) Tie(a, 390 + middle, 4 - MathF.Round(44 * (1 - apart)), 32 - MathF.Round(44 * (1 - apart)), Tied, 20, "Two adventures", icon: true);
        var one = There(pair => pair.Shape == Shape.One);
        if (one <= 0) return;
        var down = MathF.Round(-200 * (1 - one));
        Tie(a, amid, 148 + down, 186 + down, DialPlate.Gloss, Playing("rows") || _rows is not null ? 24 : 32, _pair.Same || _before is { Same: true } ? "The same save" : "The same Pokémon", icon: true);
    }

    /// <summary>How many both hold; the plate sinks behind the key bar as the part they share closes.</summary>
    private void Shared(ChipArt a, Pair pair, float amid, float open)
    {
        var down = MathF.Round(66 * (1 - open));
        var centre = pair.Shape == Shape.One ? amid : 320 + a.Page.Extra / 2;
        Tie(a, centre, 268 + down, 296 + down, Tied, 24, pair.Met!.InBoth.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), "in both");
    }

    private void Heroes(ChipArt a, Shown wheel)
    {
        var side = wheel.Side;
        // One that leaves takes its Pokémon along.
        if (_gone is { } gone && ReferenceEquals(wheel.Rider, gone.Rider)) { if (wheel.Rider.Mon is { } last) Stand(a, wheel, last, 0); return; }
        var step = At("step" + side);
        wheel = wheel with { Pair = _pair };
        var mon = _pair[side].Mon;
        if (step >= 1) { if (mon is not null) Stand(a, wheel, mon, 0); }
        else
        {
            // They change places behind the rim.
            using var inside = wheel.Disc.Circle(wheel.Pair.Linked ? 3 : -wheel.Disc.Rim - 1);
            var t = DialShapes.Settle(step);
            a.Canvas.Save();
            a.Canvas.ClipPathPx(inside);
            if (_left[side] is { } before) Stand(a, wheel, before.Mon, DialShapes.Between(before.Slide, Slide(side, 0) * -1, t));
            if (mon is not null) Stand(a, wheel, mon, Slide(side, t));
            a.Canvas.Restore();
        }
        if (_rows is null && mon is not null && !Playing("file"))
            Tap(new SKRect(wheel.Disc.X - 50, wheel.Disc.Y - 60, wheel.Disc.X + 50, 298), () => { if (side == _focus) Look(); else Focus(side); });
    }

    private void Names(ChipArt a, List<Shown> wheels)
    {
        foreach (var wheel in wheels)
        {
            var side = wheel.Side;
            var mine = ReferenceEquals(wheel.Rider, _pair[side]) || _gone is null;
            var pair = mine ? _pair : wheel.Pair;
            var step = mine ? At("step" + side) : 1;
            var mon = step < 0.5f ? _left[side]?.Mon : pair[side].Mon;
            var down = step < 1 ? MathF.Round(40 * (1 - MathF.Abs(2 * step - 1))) : 0;
            // Nobody before, or nobody after: it only comes, or only goes.
            if (mon is null) continue;
            if (step >= 1 && pair[side].Mon is null) continue;
            var room = pair.Linked ? 80f : 100;
            var size = NameSize(mon, 24, room);
            // Side by side the two are written the same size.
            if (pair.Linked && _rows is null && pair[1 - side].Mon is { } beside) size = MathF.Min(size, NameSize(beside, 24, room));
            Name(a, wheel, mon, size, room - (mon.Slot.IsShiny ? 14 : 0), down);
        }
    }
}
