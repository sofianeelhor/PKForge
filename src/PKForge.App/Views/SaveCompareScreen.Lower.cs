using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The lower screen: the box the Pokémon in front stands in, in its own file, those the other file
/// hasn't on plates of their own. Without one in front, the file's team.
/// </summary>
internal sealed partial class SaveCompareScreen
{
    private const float BoxLeft = 41, BoxRight = 409, BoxTop = 43, BoxBottom = 306;
    private const int Team = -1;

    // The wallpapers boxes wear, asked once. UI thread only.
    private readonly Dictionary<(ReadSave Read, int Box), string?> _papers = [];

    private string? PaperIn(ReadSave read, int box)
    {
        if (_papers.TryGetValue((read, box), out var known)) return known;
        _papers[(read, box)] = null;
        _ = AskPaperAsync(read, box);
        return null;
    }

    private async Task AskPaperAsync(ReadSave read, int box)
    {
        try
        {
            var paper = await read.AskAsync(session => BoxWalls.AssetOf(session, box));
            MainThread.BeginInvokeOnMainThread(() => { _papers[(read, box)] = paper; if (!Closed) Redraw(); });
        }
        catch (OperationCanceledException) { }
    }

    protected override void PaintLower(ChipArt a)
    {
        if (!_here) return;
        var rider = _pair[_focus];
        var mon = _pair.Shape == Shape.One ? null : rider.Mon;
        var box = mon?.Slot.Box ?? Team;
        var paper = rider.Read is { } read && box != Team ? PaperIn(read, box) : null;
        var wall = paper is null ? null : BoxWalls.Of(paper, Came, out _);
        Keep(a, "box", (_pair.Serial, _focus, mon?.Place, paper, wall is null, mon is null ? null : LevelOf(rider, mon)),
            art => PaintBox(art, rider, mon, box, wall));
    }

    private void PaintBox(ChipArt a, Rider rider, RosterMon? mon, int box, DialWall? wall)
    {
        var t = DialTone.Current;
        var (wide, middle) = (a.Page.Width, (a.Page.Width - 413) / 2);
        using var path = DialArt.Path(Dial.Arc(BoxLeft + middle, BoxRight + middle, BoxTop, BoxBottom, 6, 6, 6, 6));
        if (rider.Read is not { } read)
        {
            // Nothing in it, as on its wheel.
            a.Plate(path, DialShapes.Dark);
            if (rider.Lost) a.IconAt("warning", new(ChipArt.Round((BoxLeft + BoxRight) / 2 + middle), ChipArt.Round((BoxTop + BoxBottom) / 2)), 0, t.Ink, 48);
        }
        else
        {
            a.Plate(path, DialPlate.Flat(t.Panel));
            SaveDial.Wallpaper(a, wall, path);
            if (box == Team) a.Outline(path, t.Line, 1);
            else SaveDial.Edge(a, path);
            Dwellers(a, read, mon, box, middle);
        }

        // How many this box has only here; when everyone is, or nobody is in front, how many there are.
        var all = mon is null || !_pair.Linked;
        var count = rider.Read is null ? null
            : $"{(mon is null ? rider.Read.Mons.Count : all ? rider.Read.Snapshot.Slots.Count(slot => slot.Box == box && slot.Species is > 0) : rider.Rim.Count(m => m.Slot.Box == box))}";
        a.Plate(DialArt.Lean(rider.Read is null ? -20 : 40, wide - 83, 9, 32, 23 * DialShapes.BannerLean, 2.5f), DialPlate.Rest);
        var left = 40f;
        if (rider.Read is not null)
        {
            var title = box == Team ? "Party" : rider.Read.OwnNameOf(box) ?? $"Box {box + 1}";
            left = a.Banner(title, -9, 5, 36, DialPlate.Gloss, 24, SKTextAlign.Left, 110)[1].X;
        }
        var size = DialShapes.SizeFor(rider.Name, 112, 24);
        var name = Fitted(rider.Name, _pair[1 - _focus].Name, 112, size);
        const float slant = 31 * DialShapes.BannerLean;
        var right = wide - 6 - ChipArt.Measure(name, size) - 12 - slant / 2;
        a.Plate(DialArt.Lean(right, wide + 10, 5, 36, slant, 4), DialPlate.Cold, shadow: true);
        a.Say(name, right + 12 + slant / 2, 20.5f, t.Ink, size: size);
        if (count is not null)
        {
            var words = all ? "Pokémon" : "only here";
            var (w1, w2) = (ChipArt.Measure(count, 24), ChipArt.Measure(words));
            var from = (left + right) / 2 + 4 - (w1 + 5 + w2) / 2;
            a.Say(count, from, 20.5f, t.Ink, size: 24);
            a.Say(words, from + w1 + 5, 22.5f, Soft);
        }

        a.Plate(DialArt.Lean(mon is null ? -20 : 60, wide + 15, 321, 343, 22 * DialShapes.BannerLean, 2.5f), DialPlate.Rest);
        if (mon is null)
        {
            // Nobody in front: which file this is.
            a.Say(ChipArt.Fit(FileOf(rider.Save), wide - 24), 12, 332.5f, t.Value);
            return;
        }
        var end = wide - 6;
        foreach (var type in TypesOf(mon).Reverse())
        {
            end -= ChipArt.Round(ChipArt.Measure(ChipArt.TypeName(type))) + 12;
            a.TypeTag(type, end, 324);
            end -= 4;
        }
        var own = NickOf(mon);
        var level = LevelOf(rider, mon) is { } lv ? $"Lv. {lv}" : "";
        var x = a.Banner(NameOf(mon), -9, 317, 346, DialPlate.Cold, 24, SKTextAlign.Left, 124, mon.Slot.IsShiny)[1].X + 18;
        if (own is not null)
        {
            var species = ChipArt.Fit(SpeciesOf(mon), end - x - 6 - (level.Length == 0 ? 0 : ChipArt.Measure(level) + 10));
            a.Say(species, x, 332.5f, t.Ink);
            x += ChipArt.Measure(species) + 10;
        }
        if (level.Length > 0 && x + ChipArt.Measure(level) < end) a.Say(level, x, 332.5f, t.Best);
    }

    /// <summary>Everyone in a box where they stand, those only this file has on plates.</summary>
    private void Dwellers(ChipArt a, ReadSave read, RosterMon? mon, int box, float middle)
    {
        SlotSummary[] slots = [.. read.Snapshot.Slots.Where(slot => slot.Box == box).OrderBy(slot => slot.Slot)];
        if (box == Team && slots.Length == 0) slots = [.. read.Mons.Where(m => m.InTeam).Select((m, i) => m.Slot with { Box = Team, Slot = i })];
        var side = _focus;
        var rider = _pair[side];
        var capacity = box == Team ? 6 : Math.Max(20, slots.Length == 0 ? 0 : slots[^1].Slot + 1);
        var columns = box == Team ? 3 : Dial.ColumnsOf(capacity);
        var rows = Math.Max(1, (capacity + columns - 1) / columns);
        var (w, h) = ((BoxRight - BoxLeft - 14) / columns, (BoxBottom - BoxTop - 5.5f) / rows);
        // A team stands closer together than its room, in the middle.
        if (box == Team) (w, h) = (110, 112);
        SKPoint At(int slot)
        {
            var y = (BoxTop + BoxBottom) / 2 - 0.75f + (slot / columns + 0.5f - rows / 2f) * h;
            return new((BoxLeft + BoxRight) / 2 + middle + (slot % columns + 0.5f - columns / 2f) * w + Dial.E(y) + 1, y);
        }

        var mine = new Dictionary<int, int>();
        for (var i = 0; i < rider.Rim.Count; i++)
            if (rider.Rim[i].Slot is var there && there.Box == box) mine[there.Slot] = i;
        var (halfWide, halfTall) = (MathF.Min(27, w / 2 - 2.5f), MathF.Min(24, h / 2 - 1.75f));
        if (box == Team) (halfWide, halfTall) = (51, 49);
        // In two adventures everyone is only here: just the one in front is told apart.
        foreach (var (slot, i) in mine.OrderBy(pair => pair.Key == mon?.Slot.Slot))
        {
            var (at, on) = (At(slot), slot == mon?.Slot.Slot);
            var more = on ? 3 : 0;
            float Lean(float y) => Dial.E(y) - Dial.E(at.Y);
            DialPoint[] plate =
            [
                new(at.X - halfWide - more + Lean(at.Y - halfTall - more), at.Y - halfTall - more, 5), new(at.X + halfWide + more + Lean(at.Y - halfTall - more), at.Y - halfTall - more, 5),
                new(at.X + halfWide + more + Lean(at.Y + halfTall + more), at.Y + halfTall + more, 5), new(at.X - halfWide - more + Lean(at.Y + halfTall + more), at.Y + halfTall + more, 5),
            ];
            if (on || _pair.Shape == Shape.Linked) a.Plate(plate, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            var to = i;
            Tap(plate, () => Go(side, rider.At.To(to, rider.Rim.Count, RoomOf(_pair, side))));
        }
        foreach (var slot in slots.OrderBy(slot => slot.Slot == mon?.Slot.Slot))
        {
            if (slot.Species is not > 0) continue;
            var at = At(slot.Slot);
            var on = slot.Slot == mon?.Slot.Slot;
            var step = box == Team ? 8 : on ? 7 : 5;
            if (slot.IsEgg)
            {
                // What is inside stays unseen, as in the games' boxes.
                if (EggSprite.Get() is { } shell) a.Picture(shell, new SKRectI(0, 0, shell.Width, shell.Height), at.X, at.Y, box == Team ? 6 : 4, standing: false);
                continue;
            }
            a.Rider(Sprites, slot.Look, at, step, Came);
            if (slot.IsShiny && mine.ContainsKey(slot.Slot)) a.Glyph(DialArt.Star, ChipArt.Round(at.X) - halfWide + 3, ChipArt.Round(at.Y) - halfTall + 2, Pksm.ShinyGold);
        }
    }

    // ── Touch ──────────────────────────────────────────────────────────────

    // What the finger holds since it went down there: a rim as it was, or no wheel, and it is for the files.
    private (SKPoint From, int Side, RimTurn Was) _held = (default, -1, default);
    // How many places it has turned the rim, and where along it the finger last was.
    private int _turned;
    private (SKPoint At, float Place)? _along;

    /// <summary>A finger along a rim that has more than it shows turns it; across the page it turns the files.</summary>
    protected override bool Drag(SKPoint from, SKPoint to, bool ended)
    {
        if (_rows is not null || _seen is not { } page || Playing("file")) return false;
        if (_held.From != from) _held = Held(from, to, page);
        var (_, side, was) = _held;
        if (side >= 0)
        {
            var cut = CutOf(_pair, side, Wheel(side, page).Disc, 0);
            var place = Gliding ? Onward(cut, to) : cut.PlaceAt(to) is { } on && on < cut.Room + 2 ? on : null;
            if (place is { } now && cut.PlaceAt(from) is { } first)
            {
                if (!Gliding) _along = (to, now);
                _turned = (int)MathF.Round(first - now);
                Go(side, was.Turned(_turned, _pair[side].Rim.Count, cut.Room));
            }
            // Off the rim it stays as far as it was turned.
            else if (!Gliding) _along = null;
            return true;
        }
        var (dx, dy) = (to.X - from.X, to.Y - from.Y);
        if (MathF.Abs(dx) < 24 || MathF.Abs(dx) < MathF.Abs(dy) * 1.4f) return false;
        if (ended) Turn(dx < 0 ? 1 : -1);
        return true;
    }

    /// <summary>Where along the rim a finger that left it would be, had it gone on around it.</summary>
    private float? Onward(RimCut cut, SKPoint to)
    {
        if (_along is not var (at, place)) return null;
        var (one, way) = (cut.At(place + 0.5f) - cut.At(place - 0.5f), to - at);
        return place + (way.X * one.X + way.Y * one.Y) / MathF.Max(1, one.X * one.X + one.Y * one.Y);
    }

    protected override bool GoesOn(SKPoint from, SKPoint rest, bool low)
    {
        if (low || _held.Side is not (>= 0 and var side) || _seen is not { } page || _rows is not null) return false;
        var cut = CutOf(_pair, side, Wheel(side, page).Disc, 0);
        return cut.PlaceAt(from) is { } first && Onward(cut, rest) is { } then && (int)MathF.Round(first - then) != _turned;
    }

    protected override void DragOver() => (_held, _turned, _along) = ((default, -1, default), 0, null);

    private (SKPoint, int, RimTurn) Held(SKPoint from, SKPoint to, ChipPage page)
    {
        for (var side = 0; side < 2 && _pair.Shape != Shape.One; side++)
        {
            var rider = _pair[side];
            var cut = CutOf(_pair, side, Wheel(side, page).Disc, 0);
            if (rider.Rim.Count <= cut.Room || cut.PlaceAt(from) is not { } place || place >= cut.Room) continue;
            // Across the rim rather than along it is not for the rim.
            var (way, aside) = (to - from, from - new SKPoint(cut.Disc.X, cut.Disc.Y));
            if (MathF.Abs(way.X * aside.X + way.Y * aside.Y) > MathF.Abs(way.X * aside.Y - way.Y * aside.X)) continue;
            return (from, side, rider.At.In(rider.Rim.Count, cut.Room));
        }
        return (from, -1, default);
    }
}
