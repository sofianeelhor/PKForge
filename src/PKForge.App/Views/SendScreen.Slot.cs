using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>Where they land: the other game's own box in place of the wheel, and on the lower screen.</summary>
internal sealed partial class SendScreen
{
    private readonly SaveDial _boxes;
    // The save page's own places, whatever the size of this page: the box is that page's.
    private static readonly Dial BoxAt = new(new ChipPage(new SKImageInfo(1920, 1080)));
    private static readonly SaveScene Bare = new()
    {
        Box = 0, Title = "", Slots = [], Team = [], Cursor = -1, Marked = new HashSet<int>(), TeamMarked = new HashSet<int>(), Held = [],
        Lifted = new HashSet<int>(), TeamLifted = new HashSet<int>(), Landing = [], Locked = new HashSet<int>(), Keys = [], Trainer = "",
    };

    private int _box, _slot;

    /// <summary>A place can be chosen there: Let's Go fills its one list in order.</summary>
    private bool MayPlace => Here is { Barred: false, Read.Storage: not StorageShape.OneList };
    private bool Closes => Here.Read is { Storage: StorageShape.ListPerBox };

    /// <summary>The cursor on the place the first of them would take.</summary>
    private void SyncBox()
    {
        if (Here.Read is not { } read) return;
        var place = Here.Start ?? read.Going.FirstOrDefault()?.Lands ?? new SlotRef(0, 0);
        (_box, _slot) = (Math.Clamp(place.Box, 0, Math.Max(0, read.BoxNames.Count - 1)), place.Slot);
        if (Closes) _slot = Math.Max(0, FirstFree(read, _box));
    }

    private static int FirstFree(TransferRehearsal read, int box) =>
        read.Slots.Where(slot => slot.Box == box && slot.Species is null).Select(slot => slot.Slot).DefaultIfEmpty(-1).Min();

    private static int Capacity(TransferRehearsal read, int box) => read.Slots.Count(slot => slot.Box == box);

    private void OpenSlot()
    {
        if (!MayPlace || _face != Face.Trip) return;
        SyncBox();
        _face = Face.Slot;
        MenuSounds.Play(MenuSound.Open);
        Play("box", 0.28f);
        Redraw();
    }

    private void PressSlot(PadButton button)
    {
        if (Here.Read is not { } read) { Close(); return; }
        var columns = Dial.ColumnsOf(Capacity(read, _box));
        switch (button)
        {
            case PadButton.A: PutHere(); break;
            case PadButton.B: SyncBox(); Close(); break;
            case PadButton.L: TurnBox(-1); break;
            case PadButton.R: TurnBox(1); break;
            case PadButton.Select: ToFirstFree(); break;
            // The Game Boy games close their boxes up: only the box is there to choose.
            case PadButton.Left or PadButton.Up when Closes: TurnBox(-1); break;
            case PadButton.Right or PadButton.Down when Closes: TurnBox(1); break;
            case PadButton.Left:
                if (_slot % columns > 0) MoveTo(_slot - 1);
                else { TurnBox(-1); MoveTo(Math.Min(_slot + columns - 1, Capacity(read, _box) - 1)); }
                break;
            case PadButton.Right:
                if (_slot % columns < columns - 1 && _slot + 1 < Capacity(read, _box)) MoveTo(_slot + 1);
                else { var row = _slot / columns; TurnBox(1); MoveTo(Math.Min(row * columns, Capacity(read, _box) - 1)); }
                break;
            case PadButton.Up when _slot >= columns: MoveTo(_slot - columns); break;
            case PadButton.Down when _slot + columns < Capacity(read, _box): MoveTo(_slot + columns); break;
        }
    }

    private void MoveTo(int slot)
    {
        _slot = slot;
        Redraw();
    }

    private void TurnBox(int way)
    {
        if (Here.Read is not { BoxNames.Count: > 0 } read) return;
        ToBox((_box + way + read.BoxNames.Count) % read.BoxNames.Count);
    }

    private void ToBox(int box)
    {
        if (Here.Read is not { } read) return;
        _box = box;
        _slot = Closes ? Math.Max(0, FirstFree(read, box)) : Math.Clamp(_slot, 0, Math.Max(0, Capacity(read, box) - 1));
        Redraw();
    }

    private void ToFirstFree()
    {
        if (Here.Read is not { } read || SlotPlanning.FreeSlotsFrom(read.Slots, null).Select(at => (SlotRef?)at).FirstOrDefault() is not { } free) return;
        (_box, _slot) = (free.Box, free.Slot);
        Redraw();
    }

    /// <summary>They land from the cursor on: the save is read again with that.</summary>
    private void PutHere()
    {
        if (Place()) Close();
    }

    private bool Place()
    {
        if (Here is not { Read: { } read } here) return false;
        var start = new SlotRef(_box, _slot);
        if (!SlotPlanning.FreeSlotsFrom(read.Slots, start).Any())
        {
            Tell("There's no free slot from there on.", NoticeTone.Problem);
            return false;
        }
        if (here.Start != start)
        {
            (here.Start, here.Stale) = (start, true);
            _stamp++;
            _ = ReadAsync();
        }
        Redraw();
        return true;
    }

    // ── Painting ───────────────────────────────────────────────────────────

    private IReadOnlyList<(string, string)> SlotKeys() => [("A", One ? "Put it here" : "Start here"), ("LR", "Box"), ("-", "First free slot"), ("B", "Back")];

    private (string, string, bool) ToldSlot()
    {
        if (Here.Read is not { } read) return ("", "", false);
        var slots = SlotPlanning.FreeSlotsFrom(read.Slots, new SlotRef(_box, _slot)).Take(read.Going.Count).ToList();
        if (slots.Count == 0) return (Closes ? $"{Named(read, _box)} is full" : $"Slot {_slot + 1} is taken", "and there's no free slot after it.", true);
        if (Closes && slots[0].Box == _box) return ($"{Named(read, _box)} closes up", One ? "so it goes last." : "so they go last.", false);
        if (!One && slots.Count < read.Going.Count) return ($"{slots.Count} of {read.Going.Count}", "fit from there on.", false);
        var (lands, taken) = (slots[0], slots[0] != new SlotRef(_box, _slot));
        if (!taken) return ($"Slot {_slot + 1}", "is free.", false);
        return (Closes ? $"{Named(read, _box)} is full" : $"Slot {_slot + 1} is taken",
            lands.Box == _box ? $"so {(One ? "it goes" : "they start")} to slot {lands.Slot + 1}." : $"so {(One ? "it goes" : "they go")} to {Named(read, lands.Box)}.", false);
    }

    private static string Named(TransferRehearsal read, int box) => box < read.BoxNames.Count ? read.BoxNames[box] : $"Box {box + 1}";

    /// <summary>Who would stand where in the open box, were they to land from the cursor on.</summary>
    private List<(int Slot, SlotSummary Mon)> Coming(TransferRehearsal read) =>
        [.. (MayPlace ? SlotPlanning.FreeSlotsFrom(read.Slots, new SlotRef(_box, _slot)) : read.Going.Select(one => one.Lands ?? default)).Zip(read.Going)
            .Where(pair => pair.First.Box == _box && pair.Second.After is not null)
            .Select(pair => (pair.First.Slot, Standing(pair.Second.After!, pair.First)))];

    private static SlotSummary Standing(MonSummary mon, SlotRef at) =>
        new(at.Box, at.Slot, mon.Species, mon.DisplayName, mon.IsShiny, true, mon.Form, mon.IsEgg, mon.HeldItem, mon.Traits);

    private SaveScene Scene(TransferRehearsal read)
    {
        var n = read.BoxNames.Count;
        DialWall? Wall(int box) => BoxWalls.Of(BoxWalls.Asset(box, read.Walls[box]), Arrived, out _);
        return Bare with
        {
            Box = _box, Boxes = n, Title = Named(read, _box), Slots = [.. read.Slots.Where(slot => slot.Box == _box).OrderBy(slot => slot.Slot)],
            Bdsp = BdspIcons.AppliesTo(read.Format), Wall = Wall(_box), Before = Wall((_box + n - 1) % n), After = Wall((_box + 1) % n),
        };
    }

    private void PaintSlot(ChipArt a)
    {
        if (Here.Read is not { } read) return;
        var come = DialShapes.Settle(At("box"));
        var aside = a.Page.Width - 640;
        Middle(a, 0);
        void Box(ChipArt art) => PaintBox(art, read, 165 + aside * 0.45f, 0, 590 + aside, a.Page.Width, 6, 322, () => PutHere());
        if (Playing("box"))
        {
            // It comes from the wheel's far side, behind its rim.
            using var beyond = OnPage(a, DialArt.Path(Wheel.Slice(Rim + 1, a.Page.Width + 300, -89, 89, 0)));
            a.Inside(beyond, () =>
            {
                a.Canvas.Translate(-(1 - come) * 300, 0);
                Box(a);
            });
        }
        else Keep(a, "box", (_at, Here.Version, _box, _slot), Box);
        PaintLeft(a);
        var landing = SlotPlanning.FreeSlotsFrom(read.Slots, new SlotRef(_box, _slot)).Select(at => (SlotRef?)at).FirstOrDefault() ?? new SlotRef(_box, _slot);
        Whither(a, landing);
    }

    /// <summary>The game in question, in the buttons' place, with the slot in question.</summary>
    private void Whither(ChipArt a, SlotRef? landing = null)
    {
        var name = Here.Place.Name;
        var size = DialShapes.SizeFor(name, 130, 20);
        name = Short(name, 130, size);
        var from = Here.Icon is null ? 11 : 36;
        var (box, slot) = landing is { } at && Here.Read is { } read ? (ChipArt.Fit(Named(read, at.Box), 70), $"Slot {at.Slot + 1}") : ("", "");
        var end = from + ChipArt.Measure(name, size) + (box.Length > 0 ? 16 + MathF.Max(ChipArt.Measure(box), ChipArt.Measure(slot)) : 4);
        a.Plate(Bar(-9, end + 8, 294, 324, 4), Here.Barred ? DialPlate.Rest : DialPlate.Cold);
        if (Here.Icon is { } icon) a.PictureAt(icon, new(19, 309), 0, 22);
        a.Say(name, from, 309, T.Ink, size: size);
        if (box.Length == 0) return;
        a.Say(box, end, 302.5f, T.Ink, SKTextAlign.Right);
        a.Say(slot, end + 4, 316, Soft, SKTextAlign.Right);
    }

    /// <summary>The box on its own, and every box of the save with how full it is.</summary>
    /// <param name="left">How far the box stands from its place on the save page, across and down.</param>
    /// <param name="rows">Where the boxes begin, and their end.</param>
    private void PaintBox(ChipArt a, TransferRehearsal read, float left, float down, float rows, float right, float top, float height, Action put)
    {
        var scene = Scene(read);
        var capacity = scene.Slots.Count;
        a.Canvas.Save();
        a.Canvas.Translate(left, down);
        _boxes.PaintAway(a, BoxAt, scene, Coming(read));
        if (capacity > 0 && MayPlace && !(Closes && FirstFree(read, _box) < 0)) Corners(a, BoxAt.Slot(Math.Min(_slot, capacity - 1), capacity));
        a.Canvas.Restore();

        var bend = Dial.E(23);
        Tap(new SKRect(BoxAt.BoxLeft - 4 + bend + left, down, BoxAt.BoxLeft + 43 + bend + left, down + 42), () => TurnBox(-1));
        Tap(new SKRect(BoxAt.BoxRight - 40 + bend + left, down, BoxAt.BoxRight + 8 + bend + left, down + 42), () => TurnBox(1));
        for (var i = 0; MayPlace && i < capacity; i++)
        {
            var (at, slot) = (BoxAt.Slot(i, capacity), i);
            Tap(new SKRect(at.X - 23 + left, at.Y - 28 + down, at.X + 23 + left, at.Y + 28 + down), () => { if (slot == _slot) put(); else if (!Closes) { MoveTo(slot); if (a.Page.Width < 640) Place(); } });
        }

        // As many boxes as there is room for a finger, the open one among them.
        var n = read.BoxNames.Count;
        var shown = Math.Min(n, 18);
        var first = Math.Clamp(_box - shown / 2, 0, n - shown);
        var h = height / shown;
        float Edge(float y) => rows + Dial.E(y - down);
        for (var pass = 0; pass < 2; pass++)
            for (var i = first; i < first + shown; i++)
            {
                var on = i == _box;
                if (on != (pass == 1)) continue;
                var (y0, box) = (top + (i - first) * h, i);
                var y1 = y0 + h - 2.5f;
                var (middle, pulled) = ((y0 + y1) / 2, on ? 7 : 0);
                var (free, room) = (read.Slots.Count(slot => slot.Box == box && slot.Species is null), Capacity(read, box));
                DialPoint[] shape = [new(Edge(y1) - pulled, y1, 3), new(Edge(middle) - pulled, middle), new(Edge(y0) - pulled, y0, 3), new(right + 320, y0), new(right + 320, y1)];
                a.Plate(shape, on ? DialPlate.Gloss : free == 0 ? DialShapes.Dark : DialPlate.Cold, shadow: on);
                var x = Edge(middle) - pulled + 9;
                a.Say((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), x, middle + 0.5f, free == 0 && !on ? Quiet : T.Ink, size: on && h > 18 ? 16 : 12);
                a.Gauge(ChipArt.Round(x + 19), right - 8, ChipArt.Round(middle) - 2, room == 0 ? 0 : (room - free) / (float)room, on ? T.Rim : free == 0 ? PksmPaint.Mix(T.Label, T.ColdTop, 0.4f) : T.Best, 5);
                Tap(shape, () => ToBox(box));
            }
    }

    /// <summary>Four corners around the cursor's slot, leaning as the box does there.</summary>
    private static void Corners(ChipArt a, SKPoint at)
    {
        const float wide = 25, tall = 21, arm = 11;
        var bend = Dial.E(at.Y);
        foreach (var x in (float[])[-wide, wide])
            foreach (var y in (float[])[-tall, tall])
            {
                float X(float dy) => at.X + x + (Dial.E(at.Y + dy) - bend) * 0.92f;
                using var path = new SKPath();
                path.MoveTo(X(y) - MathF.Sign(x) * arm, at.Y + y);
                path.LineTo(X(y), at.Y + y);
                path.LineTo(X(y - MathF.Sign(y) * arm), at.Y + y - MathF.Sign(y) * arm);
                using (var under = new SKPath(path))
                {
                    under.Transform(SKMatrix.CreateTranslation(1, 1));
                    a.Outline(under, ChipArt.Edge, 2);
                }
                a.Outline(path, SKColors.White, 2);
            }
    }
}
