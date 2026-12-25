using System.Globalization;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What on the save page something can be let go over.</summary>
internal enum TouchOver { Slot, Team, Before, After, Name, Box, Act }

/// <param name="Index">The slot, the place in the party or the box.</param>
/// <param name="Box">For a slot: the box it was painted in.</param>
/// <param name="Choice">For the wheel: what it does.</param>
internal readonly record struct TouchSpot(TouchOver Over, int Index = 0, int Box = -1, string Choice = "");

/// <summary>
/// The save page for two thumbs: the party on the left wheel, the open box beside it, the Pokémon's file, and
/// what can be done with it on the right wheel. The same Pokémon and the same wallpapers as the pad's page.
/// </summary>
internal sealed partial class SaveDial
{
    private readonly ChipLayer _touchBox = new(), _touchNext = new();
    private TouchPage? _touchOn;

    /// <summary>Lets the pictures of the page for the fingers go.</summary>
    internal void FreeTouch()
    {
        _touchBox.Free();
        _touchNext.Free();
    }

    /// <summary>Before a page is painted: what waited for a picture that came in is painted again.</summary>
    internal void TouchArrived(TouchBoard board)
    {
        if (!_arrived) return;
        Arrived();
        board.Stir();
    }

    // Art units to a third of a box icon's pixel: whole screen pixels on any screen.
    private static float Grain(TouchPage p) => MathF.Max(1, MathF.Round(Step / 3 * p.Unit)) * 3 / p.Unit;

    // ── The box ────────────────────────────────────────────────────────────

    /// <summary>The middle of the Pokémon in a slot.</summary>
    internal static SKPoint TouchSlot(TouchPage p, int slot, int capacity)
    {
        var (columns, wide, tall) = Cells(p, capacity);
        var y = p.Top + 1 + tall * (slot / columns + 0.5f);
        return new(p.Left + 8 + wide * (slot % columns + 0.5f) + p.E(y) * 0.96f, y);
    }

    private static (int Columns, float Wide, float Tall) Cells(TouchPage p, int capacity)
    {
        var columns = Dial.ColumnsOf(capacity);
        var rows = Math.Max(1, (capacity + columns - 1) / columns);
        return (columns, (p.Right - p.Left - 16) / columns, (p.Foot - p.Top - 4) / rows);
    }

    // The places keep their shapes until the page or the number of them is another.
    private DialPoint[][] _shapes = [];
    private (float, float, float, int) _shapesFor;

    private DialPoint[] CellOf(TouchPage p, int slot, int capacity)
    {
        var now = (p.Width, p.Height, p.Foot, capacity);
        if (now != _shapesFor) (_shapesFor, _shapes) = (now, [.. Enumerable.Range(0, capacity).Select(i => ShapeOf(p, i, capacity))]);
        return _shapes[slot];
    }

    private static DialPoint[] ShapeOf(TouchPage p, int slot, int capacity)
    {
        var (_, wide, tall) = Cells(p, capacity);
        var at = TouchSlot(p, slot, capacity);
        float X(float y, float k) => at.X + k + (p.E(y) - p.E(at.Y)) * 0.96f;
        return TouchPage.Band(y => X(y, -wide / 2), y => X(y, wide / 2), at.Y - tall / 2, at.Y + tall / 2, 4);
    }

    /// <summary>The open box, and the one sliding in beside it.</summary>
    /// <param name="shift">How far the open one stands from its place.</param>
    /// <param name="next">The other one, <paramref name="aside"/> units from it.</param>
    internal void TouchBox(TouchArt a, SKImageInfo info, SaveScene s, float shift = 0, SaveScene? next = null, float aside = 0)
    {
        _touchOn = a.P;
        Framed(a, () =>
        {
            // Two boxes beside each other keep their own pictures as one slides out and the other in.
            var (one, two) = s.Box % 2 == 0 ? (_touchBox, _touchNext) : (_touchNext, _touchBox);
            LayBox(a, info, one, s, shift);
            if (next is not null) LayBox(a, info, two, next, shift + aside);
        });
    }

    /// <summary>The box's frame, and what is seen in it.</summary>
    private static void Framed(TouchArt a, Action inside)
    {
        var (p, t, c) = (a.P, DialTone.Current, a.A.Canvas);
        using var body = DialArt.Path(p.Bent(p.Left, p.Right, p.Top, p.Foot, 3));
        a.A.Plate(body, DialPlate.Flat(t.Panel), shadow: true);
        c.Save();
        c.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
        inside();
        c.Restore();
        a.A.Outline(body, t.Shade, 3);
        a.A.Outline(body, t.Rim, 2);
    }

    // Which of a box's slots, as one number: asked for at every picture.
    private static UInt128 Bits(IEnumerable<int> slots)
    {
        UInt128 bits = 0;
        foreach (var slot in slots) bits |= UInt128.One << slot;
        return bits;
    }

    private void LayBox(TouchArt a, SKImageInfo info, ChipLayer layer, SaveScene box, float at)
    {
        var (p, c, u) = (a.P, a.A.Canvas, a.P.Unit);
        var bend = MathF.Min(p.E(p.Top), p.E(p.Foot));
        var area = new SKRectI((int)MathF.Floor((p.Left + bend - 3) * u), (int)MathF.Floor((p.Top - 3) * u), (int)MathF.Ceiling((p.Right + 4) * u), (int)MathF.Ceiling((p.Foot + 3) * u));
        c.Save();
        c.SetMatrix(a.Board.Base);
        c.Translate(MathF.Round(at * u), 0);
        var dark = box.Marking || box.Trades.Count > 0;
        Keep(layer, c, info, p.Chip, area, (box.Box, box.Wall, box.Style, box.Bdsp, new Contents(box.Slots), dark, Bits(box.Marked), Bits(box.Lifted), Bits(box.Locked), Bits(box.Trades.Select(x => x.Slot))), b => Within(b, p, box, dark));
        c.Restore();
    }

    private void Within(ChipArt a, TouchPage p, SaveScene s, bool dark)
    {
        var t = DialTone.Current;
        using var body = DialArt.Path(p.Bent(p.Left, p.Right, p.Top, p.Foot, 0));
        a.Plate(body, DialPlate.Flat(t.Panel));
        Wallpaper(a, s.Wall, body);
        // Those who make room for a group are as lit as the marked ones.
        bool Lit(int i) => !dark || s.Marked.Contains(i) || s.Trades.Any(x => x.Who.Slot == i && x.Who.Box == s.Box);
        for (var i = 0; i < s.Slots.Count; i++) if (!dark || !Lit(i)) TouchOne(a, p, s, i, false);
        if (!dark) return;
        using var grey = new SKPaint { Color = new SKColor(128, 128, 128, 128), BlendMode = SKBlendMode.Saturation, IsAntialias = true };
        a.Canvas.DrawPath(body, grey);
        using var night = new SKPaint { Color = new SKColor(88, 104, 172), BlendMode = SKBlendMode.Multiply, IsAntialias = true };
        a.Canvas.DrawPath(body, night);
        for (var i = 0; i < s.Slots.Count; i++) if (Lit(i)) TouchOne(a, p, s, i, s.Marked.Contains(i));
    }

    /// <summary>One of a box, with its star, its lock and its item; ringed in white when it is the one chosen.</summary>
    private void TouchOne(ChipArt a, TouchPage p, SaveScene s, int i, bool ringed)
    {
        var slot = s.Slots[i];
        if (slot.Species is null) return;
        var (at, step) = (TouchSlot(p, i, s.Slots.Count), Grain(p));
        if (s.Lifted.Contains(i))
        {
            using var ghost = new SKPaint { Color = SKColors.White.WithAlpha(64) };
            Mon(a, slot, at.X, at.Y, step, s.Bdsp, ghost);
            return;
        }
        if (ringed) Ringed(a, slot, at.X, at.Y, step, s.Bdsp);
        var tall = Mon(a, slot, at.X, at.Y, step, s.Bdsp);
        if (slot.IsShiny) a.Glyph(DialArt.Star, at.X + 14, at.Y - MathF.Min(24, tall / 2 + 4), Pksm.ShinyGold);
        var locked = s.Locked.Contains(i);
        if (locked) BoxGridRenderer.DrawPadlock(a.Canvas, SKRect.Create(ChipArt.Round(at.X + 11), ChipArt.Round(at.Y + 10), 8, 8));
        if (slot.HasItem) BoxGridRenderer.DrawHeldItemBadge(a.Canvas, SKRect.Create(at.X - 22, at.Y - 22, 44, 44), locked);
    }

    private void Ringed(ChipArt a, SlotSummary slot, float x, float y, float step, bool bdsp)
    {
        foreach (var (dx, dy) in Around) Mon(a, slot, x + dx * step / 3, y + dy * step / 3, step, bdsp, MarkEdge);
    }

    /// <summary>What stands over the box: the one chosen, or where what is held would go; and the slots to touch.</summary>
    /// <param name="over">The slot a hand or a pad's cursor is over, or -1.</param>
    /// <param name="slides">The box is on its way: only its slots answer, where they will be.</param>
    internal void TouchSlots(TouchArt a, SaveScene s, int over, bool slides, Action<int> tap, Func<int, Func<SKPoint, ITouchGrip?>?> hold)
    {
        var p = a.P;
        if (!slides) On(a, () =>
        {
            if (s.Held.Count == 0 && !s.Marking && !s.OnTeam && s.Cursor < s.Slots.Count)
            {
                if (s.Slots[s.Cursor].Species is null) Brackets(a.A, TouchSlot(p, s.Cursor, s.Slots.Count));
                else TouchOne(a.A, p, s, s.Cursor, true);
            }
            if (over >= 0 && over < s.Slots.Count) Brackets(a.A, TouchSlot(p, over, s.Slots.Count));
            if (s.Held.Count == 0) return;
            using var faint = new SKPaint { Color = SKColors.White.WithAlpha(150) };
            var step = Grain(p);
            foreach (var trade in s.Trades)
                if (trade.Slot >= 0 && trade.Slot < s.Slots.Count && TouchSlot(p, trade.Slot, s.Slots.Count) is var place) Mon(a.A, trade.Who, place.X, place.Y, step, s.Bdsp, faint);
            for (var j = 0; j < Math.Min(s.Landing.Count, s.Held.Count); j++)
            {
                if (s.Landing[j] == over) continue;
                var at = TouchSlot(p, s.Landing[j], s.Slots.Count);
                Mon(a.A, s.Held[j], at.X, at.Y - (s.Slots[s.Landing[j]].Species is null || s.Lifted.Contains(s.Landing[j]) ? 0 : 16), step, s.Bdsp, faint);
            }
        });
        for (var i = 0; i < s.Slots.Count; i++)
        {
            var slot = i;
            a.Hit(CellOf(p, i, s.Slots.Count), () => tap(slot), new TouchSpot(TouchOver.Slot, i, s.Box), hold(i));
        }
    }

    /// <summary>Four corners around a slot.</summary>
    private static void Brackets(ChipArt a, SKPoint at)
    {
        const float wide = 22, high = 24, arm = 10;
        var (x, y) = (ChipArt.Round(at.X), ChipArt.Round(at.Y));
        foreach (var (shift, color) in new[] { (1f, new SKColor(8, 24, 60)), (0f, SKColors.White) })
            foreach (var sx in (int[])[-1, 1])
                foreach (var sy in (int[])[-1, 1])
                {
                    var (cx, cy) = (x + sx * wide + shift, y + sy * high + shift);
                    a.Rect(MathF.Min(cx, cx - sx * arm), cy - 1, MathF.Max(cx, cx - sx * arm), cy + 1, color);
                    a.Rect(cx - 1, MathF.Min(cy, cy - sy * arm), cx + 1, MathF.Max(cy, cy - sy * arm), color);
                }
    }

    // ── The bar over it ────────────────────────────────────────────────────

    /// <summary>The box's name between its neighbours: its plate opens the map of the boxes.</summary>
    /// <param name="hot">What is carried stands over one of the three.</param>
    /// <param name="wait">How long it has waited over an arrow, 0 to 1.</param>
    internal static void TouchBar(TouchArt a, SaveScene s, bool map, TouchOver? hot, float wait, Action<int> turn, Action? open)
    {
        var (p, t) = (a.P, DialTone.Current);
        const float top = 2, bottom = 42;
        var (l, r) = (p.Left, p.Right);
        var name = p.Bent(l + 63, r - 63, top, bottom);
        a.Layer("bar", (s.Box, s.Title, s.Slots.Count(x => x.Species is not null), s.Slots.Count, map, hot == TouchOver.Name), b =>
        {
            var d = b.A;
            foreach (var way in (int[])[-1, 1])
            {
                d.Plate(Side(way), DialPlate.Cold);
                TouchArt.Chevron(d, (way < 0 ? l + 32 : r - 32) + p.E(22), 21, way, t.Light ? t.ColdInk : SKColors.White, 6);
            }
            d.Plate(name, DialPlate.Gloss, shadow: true);
            var (from, to) = (l + 71 + p.E(22), r - 63 + p.E(20));
            // Nine boxes: this plate is the way to them all.
            for (var i = 0; i < 9; i++)
                d.Rect(ChipArt.Round(to - 28) + i % 3 * 7, 14 + i / 3 * 6, ChipArt.Round(to - 28) + i % 3 * 7 + 5, 18 + i / 3 * 6, map || i == 4 ? t.Rim : t.Light ? t.ColdInk : PksmPaint.Mix(t.ColdInk, t.GlossBottom, 0.1f));
            var tally = $"{s.Slots.Count(x => x.Species is not null)}/{s.Slots.Count}";
            var room = to - 34 - from;
            // A long name is worth more than how full its box is.
            var counted = ChipArt.Measure(s.Title, 12) + ChipArt.Measure(tally) + 8 <= room && s.Slots.Count > 0;
            var (word, size) = TouchArt.Sized(s.Title, room - (counted ? ChipArt.Measure(tally) + 5 : 0));
            d.Text(word, from, 22, t.Ink, size, shade: Under);
            if (counted) d.Text(tally, to - 34, 25, t.Light ? t.Ink : t.ColdInk, align: SKTextAlign.Right, shade: Under);
        }, new(l + p.E(top) - 4, 0, r + 4, 48));
        if (hot is TouchOver.Before or TouchOver.After)
        {
            var way = hot == TouchOver.Before ? -1 : 1;
            using var side = DialArt.Path(Side(way));
            a.A.Canvas.Save();
            a.A.Canvas.ClipRect(new SKRect(0, bottom - (bottom - top) * Math.Clamp(wait, 0, 1), p.Width, bottom + 2));
            a.A.Plate(side, DialPlate.Gloss);
            a.A.Canvas.Restore();
            a.A.Outline(side, t.Rim, 1.5f);
            TouchArt.Chevron(a.A, (way < 0 ? l + 32 : r - 32) + p.E(22), 21, way, t.Ink, 6);
        }
        a.Hit(Reach(-1), () => turn(-1), new TouchSpot(TouchOver.Before));
        a.Hit(Reach(1), () => turn(1), new TouchSpot(TouchOver.After));
        a.Hit(p.Bent(l + 61, r - 61, 0, 45), open, new TouchSpot(TouchOver.Name));

        DialPoint[] Side(int way) => way < 0 ? p.Bent(l + 6, l + 58, top, bottom) : p.Bent(r - 58, r - 6, top, bottom);
        DialPoint[] Reach(int way) => way < 0 ? p.Bent(l + 5, l + 60, 0, 45) : p.Bent(r - 60, r - 3, 0, 45);
    }

    // ── The party ──────────────────────────────────────────────────────────

    /// <summary>The six of the party for the left wheel, upright on their slices.</summary>
    /// <param name="over">The place a hand is over, or -1.</param>
    internal IReadOnlyList<TouchSlice> TouchTeam(TouchPage p, SaveScene s, int over, Action<int> tap)
    {
        var slices = new TouchSlice[6];
        for (var i = 0; i < 6; i++)
        {
            var (place, member) = (i, i < s.Team.Count ? s.Team[i] : null);
            var lifted = s.TeamLifted.Contains(i);
            var on = s is { OnTeam: true, Marking: false, Held.Count: 0 } && s.Cursor == i;
            slices[i] = new("", null, () => tap(place), on ? TouchLook.Lit : TouchLook.Read)
            {
                Hot = s.TeamMarked.Contains(i) || over == i,
                Tag = new TouchSpot(TouchOver.Team, i),
                FaceKey = (member?.Slot.Look, member?.Slot.IsEgg, member?.Level, member?.Health, lifted, s.Bdsp),
                Face = (b, at, lit) => On(b, () => TeamFace(b.A, p, place, member, at, lit, lifted, s.Bdsp)),
            };
        }
        return slices;
    }

    private void TeamFace(ChipArt a, TouchPage p, int i, DialMember? member, SKPoint at, bool lit, bool lifted, bool bdsp)
    {
        var t = DialTone.Current;
        var up = lit ? 7 : 0;
        var degrees = (i - 2.5f) * p.Step;
        // The wheel says where its slice is on its way: what stands on it moves as much.
        var rest = p.At(false, p.Radius - 43 + up, degrees);
        var (dx, dy) = (at.X - rest.X, at.Y - rest.Y);
        if (member is null)
        {
            a.Text((i + 1).ToString(CultureInfo.InvariantCulture), at.X, at.Y, lit ? t.Ink : PksmPaint.Mix(t.Label, t.Panel, 0.35f), 24, SKTextAlign.Center);
            return;
        }
        if (!member.Slot.IsEgg)
        {
            if (!lit)
            {
                var health = member.Health;
                var (from, to) = (degrees - p.Step / 2 + 0.9f, degrees + p.Step / 2 - 0.9f);
                a.Plate(p.Slice(false, p.Radius - 7, p.Radius - 4, from, to, 0, 0), DialPlate.Flat(t.Dark));
                if (health > 0)
                    a.Plate(p.Slice(false, p.Radius - 7, p.Radius - 4, from, from + (to - from) * Math.Clamp(health, 0.06f, 1), 0, 0), DialPlate.Flat(
                        health > 0.5f ? Pksm.Signal(new(86, 206, 126), new(0x1E, 0x9E, 0x50)) : health > 0.2f ? Pksm.Signal(new(244, 196, 66), new(0xC8, 0x8E, 0x10)) : Pksm.Signal(new(248, 88, 80), new(0xC8, 0x36, 0x30))));
            }
        }
        var spot = p.At(false, p.Radius - 36 + (lit ? 6 : 0), degrees);
        using var ghost = lifted ? new SKPaint { Color = SKColors.White.WithAlpha(64) } : null;
        Mon(a, member.Slot, spot.X + dx, spot.Y + dy, Grain(p), bdsp, ghost);
        if (!member.Slot.IsEgg)
        {
            // Over the picture: a wide one would hide it.
            var level = p.At(false, p.Radius - 71, degrees);
            var (word, x, y) = (member.Level.ToString(CultureInfo.InvariantCulture), level.X + (i is 0 or 5 ? 4 : 6) + dx, level.Y + (i == 0 ? -7 : i == 5 ? 7 : 1) + dy);
            var half = ChipArt.Measure(word) / 2 + 2;
            if (!lit) a.Rect(ChipArt.Round(x - half), ChipArt.Round(y - 7), ChipArt.Round(x + half), ChipArt.Round(y + 6), t.Dark);
            a.Text(word, x, y, lit ? t.Ink : t.Value, align: SKTextAlign.Center, shade: lit ? Under : t.Shade);
        }
        if (member.Slot.IsShiny && ghost is null) a.Glyph(DialArt.Star, spot.X + dx + 14, spot.Y + dy - 18, Pksm.ShinyGold);
    }

    // ── What is in the hand ────────────────────────────────────────────────

    /// <summary>Those carried, over the finger or over where they would go: seen above it, whatever it covers.</summary>
    internal void TouchHeld(TouchArt a, SaveScene s, SKPoint at) => On(a, () =>
    {
        var step = Grain(a.P);
        // Near the top of the screen there is no room over the finger.
        var y = at.Y < 40 ? at.Y + 44 : at.Y - 14;
        var way = at.X < (a.P.Left + a.P.Right) / 2 ? 1 : -1;
        for (var j = Math.Min(s.Held.Count, 6) - 1; j > 0; j--) Mon(a.A, s.Held[j], at.X + way * (j * 23 + 6), y - j % 2 * 4 + 2, step, s.Bdsp);
        Ringed(a.A, s.Held[0], at.X, y, step, s.Bdsp);
        Mon(a.A, s.Held[0], at.X, y, step, s.Bdsp);
    });

    /// <summary>Where what is held stands while no finger holds it: over the slot or the place the cursor is on.</summary>
    internal static SKPoint TouchSpotOf(TouchPage p, SaveScene s) =>
        s.OnTeam ? p.At(false, p.Radius - 36, (Math.Clamp(s.Cursor, 0, 5) - 2.5f) * p.Step) : TouchSlot(p, Math.Clamp(s.Cursor, 0, Math.Max(0, s.Slots.Count - 1)), Math.Max(1, s.Slots.Count));

    // ── The map of the boxes ───────────────────────────────────────────────

    private const float TileTall = 96, TileGap = 6;

    internal static int MapColumns(TouchPage p) => Math.Max(3, (int)((p.Before(p.Cy, 6) - p.Card - 8 + TouchPage.Gap) / 50));
    /// <summary>How far down the map a box's row is.</summary>
    internal static float MapRow(TouchPage p, int box) => box / MapColumns(p) * (TileTall + TileGap);

    /// <summary>Every box on its wallpaper, from a height down; what is not between two heights is left out.</summary>
    /// <param name="hot">The box what is carried is over, or -1.</param>
    /// <returns>Where they end.</returns>
    internal static float TouchMap(TouchArt a, IReadOnlyList<int> counts, Func<int, DialWall?> wall, float y0, float top, float bottom, int open, int hot, Action<int> go)
    {
        var (p, t) = (a.P, DialTone.Current);
        for (var i = 0; i < counts.Count; i++)
        {
            var (box, y) = (i, y0 + 4 + MapRow(p, i));
            if (y > bottom || y + TileTall < top) continue;
            var tile = Tile(p, i, y);
            var on = i == (hot >= 0 ? hot : open);
            using var shape = DialArt.Path([new(tile.Left, tile.Top, 2), new(tile.Right, tile.Top, 2), new(tile.Right, tile.Bottom, 2), new(tile.Left, tile.Bottom, 2)]);
            a.A.Plate(shape, DialPlate.Flat(t.Dark));
            Wallpaper(a.A, wall(i), shape);
            a.A.Plate([new(tile.Left, tile.Bottom - 22), new(tile.Right, tile.Bottom - 22), new(tile.Right, tile.Bottom, 2), new(tile.Left, tile.Bottom, 2)], on ? DialPlate.Gloss with { Line = null } : DialPlate.Flat(t.Panel));
            a.A.Text((i + 1).ToString(CultureInfo.InvariantCulture), tile.Left + 5, tile.Bottom - 10, on ? t.Ink : t.Rim, shade: on ? Under : t.Shade);
            a.A.Text(counts[i].ToString(CultureInfo.InvariantCulture), tile.Right - 5, tile.Bottom - 10, on ? t.Ink : t.Label, align: SKTextAlign.Right, shade: on ? Under : t.Shade);
            a.A.Outline(shape, on ? t.Rim : t.Edge, on ? 2 : 1);
            a.Hit(new SKRect(tile.Left - 1, tile.Top - 3, tile.Right + 2, tile.Bottom + 3), () => go(box), new TouchSpot(TouchOver.Box, box));
        }
        return y0 + 4 + MapRow(p, counts.Count + MapColumns(p) - 1);
    }

    private static SKRect Tile(TouchPage p, int i, float y)
    {
        var columns = MapColumns(p);
        // Where the card is narrowest beside this row.
        var m = Math.Clamp(p.Cy, y, y + TileTall);
        var left = p.Card + 9 + p.E(m);
        var pitch = (p.Before(m, 15) - left + TouchPage.Gap) / columns;
        left = ChipArt.Round(left + i % columns * pitch);
        return new(left, y, left + ChipArt.Round(pitch - TouchPage.Gap), y + TileTall);
    }

    /// <summary>The box's slots for the transfer portal, in screen pixels.</summary>
    private static PortalGrid TouchPortal(TouchPage p, int capacity)
    {
        var (u, k) = (p.Unit, Grain(p) / 3);
        return new PortalGrid(new SKRect((p.Left + p.E(p.Foot)) * u, p.Top * u, p.Right * u, p.Foot * u), k * u,
            slot => TouchSlot(p, slot, capacity) is var at ? new((at.X - 20 * k) * u, (at.Y - 15 * k) * u) : default);
    }

    // ── While the save is read ─────────────────────────────────────────────

    /// <summary>The page with nothing on it yet, where everything will be.</summary>
    internal static void TouchOpening(SKCanvas c, SKImageInfo info)
    {
        var t = DialTone.Current;
        c.Clear(t.Page);
        var board = new TouchBoard(null, static () => { });
        board.Paint(c, info, a =>
        {
            var p = a.P;
            a.Ground();
            static void Nothing() { }
            IReadOnlyList<TouchSlice> Bare(TouchLook look) => [.. Enumerable.Repeat(new TouchSlice("", null, Nothing, look), 6)];
            new TouchWheel("team", false).Paint(a, Bare(TouchLook.Read), "team");
            a.Hub(0, static _ => { });
            a.Back(Nothing);
            foreach (var (l, r, look) in new[] { (p.Left + 6, p.Left + 58, DialPlate.Cold), (p.Right - 58, p.Right - 6, DialPlate.Cold), (p.Left + 63, p.Right - 63, DialPlate.Gloss) })
                a.A.Plate(p.Bent(l, r, 2, 42), look, shadow: look == DialPlate.Gloss);
            using (var box = DialArt.Path(p.Bent(p.Left, p.Right, p.Top, p.Foot, 3)))
            {
                a.A.Plate(box, DialPlate.Flat(t.Panel), shadow: true);
                a.A.Outline(box, t.Shade, 3);
                a.A.Outline(box, t.Rim, 2);
            }
            a.Panel(HeadFoot);
            new TouchWheel("acts", true).Paint(a, Bare(TouchLook.Cold), "acts");
        });
        board.Free();
    }
}
