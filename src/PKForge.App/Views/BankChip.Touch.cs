using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// Where things are on the Bank's page for two thumbs: the Bank's halls and tools under the left one, the leaning
/// box, the Pokémon's file, and what can be done with it under the right one. Every edge leans like the box, one
/// across for three down on a phone; on a taller screen the box and the file take the height and it leans less.
/// </summary>
internal sealed class BankLean
{
    public const float Top = 48, Gap = TouchPage.Gap;
    private const float Shift = 118, Column = 76;

    public BankLean(TouchPage page)
    {
        (P, Width, Height) = (page, page.Width, page.Height);
        Foot = Height - 6;
        Slope = Shift / Foot;
        var tall = Height - TouchPage.Tall;
        Box = 266 + ChipArt.Round(MathF.Max(0, Width - TouchPage.Wide) * 0.5f);
        Split = 196 + ChipArt.Round(tall * 0.45f);
        // Whole screen pixels to one of a Pokémon's own, on any screen.
        Grain = MathF.Max(1, MathF.Round(5f / 3 * page.Unit)) * 3 / page.Unit;
        Row = (Foot - Top - 1) / 5;
    }

    public TouchPage P { get; }
    public float Width { get; }
    public float Height { get; }
    /// <summary>The box's foot; how much an edge leans for one unit of height; how wide the box is; where the Pokémon's own ground ends.</summary>
    public float Foot { get; }
    public float Slope { get; }
    public float Box { get; }
    public float Split { get; }
    public float Grain { get; }
    public float Row { get; }

    /// <summary>The box's left and right edges at a height, and the file's.</summary>
    public float L(float y) => Shift + (Foot - y) * Slope;
    public float R(float y) => L(y) + Box;
    public float E(float y) => R(y) + 16;

    /// <summary>Where what the file says has to end, clear of the column.</summary>
    public float Limit => Width - 104;
    public float ColumnPitch => (Height - 6) / 6;
    /// <summary>Where the tools begin.</summary>
    public float Tools => Height - 154;

    /// <summary>A plate whose sides lean with the page, told by where they would stand from the box's left edge.</summary>
    public DialPoint[] Plate(float left, float right, float top, float bottom, float round = 2) =>
        [new(L(top) + left, top, round), new(L(top) + right, top, round), new(L(bottom) + right, bottom, round), new(L(bottom) + left, bottom, round)];

    /// <summary>The same from the file's left edge.</summary>
    public DialPoint[] Filed(float left, float right, float top, float bottom, float round = 2) => Plate(Box + 16 + left, Box + 16 + right, top, bottom, round);

    /// <summary>The six plates under the right thumb.</summary>
    public DialPoint[] Act(int i)
    {
        var (top, foot) = (4 + i * ColumnPitch, i * ColumnPitch + ColumnPitch);
        var lean = 18f;
        return [new(Width - Column, top, 2), new(Width + 4, top), new(Width + 4, foot), new(Width - Column - lean, foot, 2)];
    }

    // The first and last columns keep clear of the leaning edges, so that a large one isn't cut by them.
    private const float Inset = 5;
    private float Across => (Box - 12) / 6;

    public SKPoint Slot(int i)
    {
        var y = Top + 1 + Row * (i / 6 + 0.5f);
        return new(L(y) + Inset + Across * (i % 6 + 0.5f), y);
    }

    public DialPoint[] Cell(int i)
    {
        var (top, column) = (Top + 1 + Row * (i / 6), i % 6);
        return Plate(column == 0 ? 0 : Inset + Across * column, column == 5 ? Box : Inset + Across * (column + 1), top, top + Row, 0);
    }

    public DialPoint[] Bed(float round = 0) => Plate(0, Box, Top, Foot, round);

    /// <summary>How wide the Pokédex' words are, where the file is narrowest.</summary>
    public float DexWidth => Limit - E(Split + 170) - 14;
}

/// <summary>Who makes room for what is in hand: their name, and where they go.</summary>
internal readonly record struct BankTrade(SlotSummary Who, string Name, string To);

/// <summary>One plate at the page's right: the first ones first.</summary>
internal readonly record struct BankSaid(string Small, string Big);

// The Bank's page for two thumbs, painted with the same boxes, wallpapers and pictures as the pad's.
internal sealed partial class BankChip
{
    private static DialTone D => DialTone.Current;
    /// <summary>The names of the facts.</summary>
    private static SKColor Tint => D.Light ? D.Label : PksmPaint.Mix(D.Label, D.Value, 0.4f);
    /// <summary>The file's two grounds: behind the Pokémon, and under what is said of it.</summary>
    private static SKColor High => D.Light ? D.Panel : PksmPaint.Mix(D.Page, D.ColdTop, 0.4f);
    private static SKColor Low => D.Light ? D.Dark : PksmPaint.Mix(D.Dark, D.Shade, 0.5f);

    private readonly List<SlidBox> _touchBoxes = [];
    private readonly Dictionary<object, SKImage> _tiles = [];
    private BankLean? _lean;

    /// <summary>Where things are on the page that is painted.</summary>
    internal BankLean LeanOf(TouchPage page) => _lean is { } lean && ReferenceEquals(lean.P, page) ? lean : _lean = new BankLean(page);

    /// <summary>Lets the pictures of the page for the fingers go.</summary>
    internal void FreeTouch()
    {
        foreach (var box in _touchBoxes) box.Layer.Free();
        _touchBoxes.Clear();
        foreach (var tile in _tiles.Values) tile.Dispose();
        _tiles.Clear();
    }

    /// <summary>Before the page is painted: what waited for a picture that came in is painted again.</summary>
    internal void TouchArrived(TouchBoard board)
    {
        if (!_arrived) return;
        _arrived = false;
        foreach (var box in _touchBoxes) if (box.Waits) box.Layer.Drop();
        board.Stir();
    }

    /// <summary>What is painted here may lack a picture: it is painted again once it came.</summary>
    private void With(TouchArt a, Action paint)
    {
        _missing = false;
        paint();
        if (_missing) a.Board.Waits();
    }

    // ── The left: where one is ─────────────────────────────────────────────

    /// <summary>The Bank's three halls.</summary>
    /// <param name="here">The one that is open, or -1.</param>
    /// <param name="aimed">The one a pad's cursor is on, or -1.</param>
    internal static void TouchHalls(TouchArt a, BankLean l, int here, int pokemon, int items, Action<int>? open, int aimed = -1)
    {
        a.Layer("halls", (here, pokemon, items, open is null, aimed), b =>
        {
            var d = b.A;
            d.Text("Bank", 62, 20, D.Rim, 24, shade: D.Shade);
            for (var i = 0; i < Sections.Length; i++)
            {
                var shape = Hall(l, i);
                var look = i == here ? TouchLook.Lit : open is null ? TouchLook.Off : TouchLook.Cold;
                d.Plate(shape, TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
                if (i == aimed) Aim(d, shape);
                var y = 71 + 46 * i;
                var shade = look == TouchLook.Lit ? SaveDial.Under : D.Shade;
                d.Text(Sections[i], 12, y, TouchArt.InkOf(look), shade: shade);
                if (i > 1) continue;
                d.Text((i == 0 ? pokemon : items).ToString(CultureInfo.InvariantCulture), l.L(y + 21) - 26, y,
                    look == TouchLook.Lit ? D.Ink : look == TouchLook.Off ? D.Faint : Tint, align: SKTextAlign.Right, shade: shade);
            }
        }, new(0, 0, l.L(48) + 8, 190));
        if (open is null) return;
        for (var i = 0; i < Sections.Length; i++)
        {
            var hall = i;
            if (i != here) a.Hit(Hall(l, i), () => open(hall));
        }
    }

    private static DialPoint[] Hall(BankLean l, int i)
    {
        var (top, foot) = (50f + 46 * i, 92f + 46 * i);
        return [new(-3, top), new(l.L(top) - 14, top, 2), new(l.L(foot) - 14, foot, 2), new(-3, foot)];
    }

    /// <summary>The tools under the halls, two by two; a single one takes the place of the four.</summary>
    internal static void TouchTools(TouchArt a, BankLean l, IReadOnlyList<TouchSlice> tools, int aimed = -1)
    {
        a.Layer("tools", (string.Join('|', tools.Select(t => t.Word + (int)t.Look + t.Hot)), aimed), b =>
        {
            for (var i = 0; i < tools.Count; i++)
            {
                var (shape, tool) = (Tool(l, i, tools.Count), tools[i]);
                var look = tool.Hot ? TouchLook.Lit : tool.Look;
                b.A.Plate(shape, TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
                if (i == aimed) Aim(b.A, shape);
                var (x, y, big) = ((shape[0].X + shape[1].X) / 2, shape[0].Y, tools.Count == 1);
                if (tool.Icon is { } icon) SaveDial.Icon(b.A, icon, x, y + (big ? 61 : 24), TouchArt.InkOf(look), big ? 2 : 1);
                b.A.Text(tool.Word, x, y + (big ? 94 : 48), TouchArt.InkOf(look), align: SKTextAlign.Center, shade: look == TouchLook.Lit ? SaveDial.Under : D.Shade);
            }
        }, new(0, l.Tools - 3, 126, l.Height));
        for (var i = 0; i < tools.Count; i++)
            if (tools[i].Look != TouchLook.Off) a.Hit(Tool(l, i, tools.Count), tools[i].Act, tools[i].Tag);
    }

    private static DialPoint[] Tool(BankLean l, int i, int count)
    {
        if (count == 1) return DialArt.Lean(4, 119, l.Tools, l.Tools + 144, 0, 1);
        var (row, side) = (i / 2, i % 2);
        // The second row is narrower: the box's foot comes nearer.
        var (y, w) = (l.Tools + row * 74, 56f - 2 * row);
        var x = 4 + side * (w + 3);
        return DialArt.Lean(x, x + w, y, y + 70, 0, 1);
    }

    /// <summary>Where a pad's cursor stands.</summary>
    private static void Aim(ChipArt a, ReadOnlySpan<DialPoint> shape)
    {
        using var path = DialArt.Path(shape);
        a.Outline(path, D.Rim, 2.5f);
    }

    // ── The right: what to do with it ──────────────────────────────────────

    /// <summary>What can be done, on six plates under the right thumb, always at the same places.</summary>
    internal static void TouchColumn(TouchArt a, BankLean l, IReadOnlyList<TouchSlice> acts)
    {
        a.Layer("column", string.Join('|', acts.Select(s => s.Word + s.Icon + (int)s.Look + s.Hot)), b =>
        {
            for (var i = 0; i < acts.Count; i++)
            {
                var (shape, act) = (l.Act(i), acts[i]);
                if (act.Word.Length == 0) continue;
                var look = act.Hot && act.Look != TouchLook.Red ? TouchLook.Lit : act.Look;
                b.A.Plate(shape, TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
                if (act is { Hot: true, Look: TouchLook.Red }) Aim(b.A, shape);
                var y = (shape[0].Y + shape[3].Y) / 2;
                var shade = look == TouchLook.Lit ? SaveDial.Under : D.Shade;
                if (act.Icon is { } icon) SaveDial.Icon(b.A, icon, l.Width - 40, y - 9, TouchArt.InkOf(look), 1);
                b.A.Text(ChipArt.Fit(act.Word, 72), l.Width - 41, y + 14, TouchArt.InkOf(look), align: SKTextAlign.Center, shade: shade);
            }
        }, new(l.Width - 98, 0, l.Width + 1, l.Height));
        for (var i = 0; i < acts.Count; i++)
            if (acts[i].Look != TouchLook.Off && acts[i].Act is { } act) a.Hit(l.Act(i), act, acts[i].Tag);
    }

    // ── The bar over the box ───────────────────────────────────────────────

    /// <summary>The box's name between its neighbours: its plate opens the map of the boxes.</summary>
    /// <param name="hot">What is carried stands over one of the three.</param>
    /// <param name="wait">How long it has waited over an arrow, 0 to 1.</param>
    internal static void TouchHeader(TouchArt a, BankLean l, BankScene s, bool map, bool before, bool after, TouchOver? hot, float wait, Action<int> turn, Action open)
    {
        const float top = 1, bottom = 43;
        var wide = l.Box;
        var count = s.Slots.Count(x => x is not null);
        DialPoint[] Side(int way) => way < 0 ? l.Plate(2, 50, top, bottom) : l.Plate(wide - 50, wide - 2, top, bottom);
        float Middle(int way) => l.L(21) + (way < 0 ? 26 : wide - 26);
        a.Layer("bar", (s.Box, s.Title, count, s.Scope, s.Locked, before, (after, map, hot == TouchOver.Name)), b =>
        {
            var d = b.A;
            foreach (var way in (int[])[-1, 1])
            {
                var on = way < 0 ? before : after;
                d.Plate(Side(way), on ? DialPlate.Cold : DialPlate.Rest);
                TouchArt.Chevron(d, Middle(way), 21, way, !on ? D.Faint : D.Light ? D.ColdInk : SKColors.White, 6);
            }
            var plate = l.Plate(54, wide - 54, top, bottom);
            d.Plate(plate, DialPlate.Gloss, shadow: true);
            if (hot == TouchOver.Name) Aim(d, plate);
            var ink = D.Light ? D.Ink : D.ColdInk;
            var (x, to) = (l.L(24) + 68, l.L(24) + wide - 66);
            // Nine boxes: this plate is the way to them all.
            var mark = ChipArt.Round(to - 20);
            for (var i = 0; i < 9; i++) d.Rect(mark + i % 3 * 7, 15 + i / 3 * 6, mark + i % 3 * 7 + 5, 19 + i / 3 * 6, map || i == 4 ? D.Rim : ink);
            to = mark - 6;
            var number = $"{s.Box + 1:00}";
            d.Text(number, x, 24, D.Ink, 24, shade: SaveDial.Under);
            x += ChipArt.Measure(number, 24) + 7;
            if (s.Locked) { SaveDial.Icon(d, "art_lock", to - 7, 22, ink, 1); to -= 20; }
            // The group one stays in says more than how full the box is; a long name more than both.
            var tally = s.Scope ?? $"{count}/{IBankService.SlotsPerBox}";
            var fits = ChipArt.Measure(s.Title) + 8 + ChipArt.Measure(tally) <= to - x;
            if (fits)
            {
                d.Text(s.Title, x, 25, D.Ink, shade: SaveDial.Under);
                d.Text(tally, to, 25, ink, align: SKTextAlign.Right, shade: SaveDial.Under);
            }
            else
            {
                IReadOnlyList<string> lines = s.Scope is { } scope ? [ChipArt.Fit(s.Title, to - x), Ending(scope, to - x)] : TouchArt.Words(s.Title, to - x, 2);
                for (var i = 0; i < lines.Count; i++)
                    d.Text(lines[i], x - (lines.Count > 1 ? (i * 13 - 6) * l.Slope : 0), 24 + (lines.Count > 1 ? i * 13 - 7 : 1), i > 0 && s.Scope is not null ? ink : D.Ink, shade: SaveDial.Under);
            }
        }, new(l.L(bottom) - 4, 0, l.R(top) + 6, 48));
        if (hot is TouchOver.Before or TouchOver.After && (hot == TouchOver.Before ? before : after))
        {
            var way = hot == TouchOver.Before ? -1 : 1;
            using var side = DialArt.Path(Side(way));
            a.A.Canvas.Save();
            a.A.Canvas.ClipRect(new SKRect(0, bottom - (bottom - top) * Math.Clamp(wait, 0, 1), l.Width, bottom + 2));
            a.A.Plate(side, DialPlate.Gloss);
            a.A.Canvas.Restore();
            a.A.Outline(side, D.Rim, 1.5f);
            TouchArt.Chevron(a.A, Middle(way), 21, way, D.Ink, 6);
        }
        a.Hit(l.Plate(0, 52, 0, 46, 0), before ? () => turn(-1) : null, new TouchSpot(TouchOver.Before));
        a.Hit(l.Plate(wide - 52, wide, 0, 46, 0), after ? () => turn(1) : null, new TouchSpot(TouchOver.After));
        a.Hit(l.Plate(52, wide - 52, 0, 46, 0), open, new TouchSpot(TouchOver.Name));
    }

    // ── The box ────────────────────────────────────────────────────────────

    /// <summary>The open box, and the one sliding in beside it.</summary>
    /// <param name="shift">How far the open one stands from its place.</param>
    /// <param name="next">The other one, <paramref name="aside"/> units from it.</param>
    /// <param name="lit">With somebody chosen, or making room, the lights go down over everybody else.</param>
    internal void TouchBox(TouchArt a, SKImageInfo info, BankLean l, ChipBeside box, float shift, ChipBeside? next, float aside, IReadOnlyList<int>? lit)
    {
        var c = a.A.Canvas;
        using var body = DialArt.Path(l.Bed(1));
        a.A.Plate(body, DialPlate.Flat(D.Panel), shadow: true);
        c.Save();
        c.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
        With(a, () =>
        {
            LayTouched(a, info, l, box, shift, lit);
            if (next is not null) LayTouched(a, info, l, next, shift + aside, lit is null ? null : next.Marked);
        });
        c.Restore();
        a.A.Outline(body, D.Shade, 5);
        a.A.Outline(body, D.Light ? D.Edge : new SKColor(96, 160, 226), 2);
    }

    private void LayTouched(TouchArt a, SKImageInfo info, BankLean l, ChipBeside box, float at, IReadOnlyList<int>? lit)
    {
        var wall = BankBoxArt.Art(box.Box, Redraw);
        var tone = BankBoxArt.Tone(box.Box);
        var key = (box.Box, wall?.Art, tone, BoxBackground.Style, lit is null ? "" : "lit" + string.Join(',', lit), string.Join(',', box.Marked), string.Join(',', box.Lifted),
            string.Join(';', box.Slots.Select(m => m is null ? "" : $"{m.Look.CacheKey} {m.IsEgg} {m.HasItem}")));
        if (_touchBoxes.Find(x => Equals(x.Key, key)) is not { } kept)
        {
            // The one longest unused goes: three are enough to go either way.
            if (_touchBoxes.Count < 3) kept = new SlidBox();
            else { kept = _touchBoxes[0]; _touchBoxes.RemoveAt(0); }
            kept.Key = key;
        }
        else _touchBoxes.Remove(kept);
        _touchBoxes.Add(kept);
        var (c, u) = (a.A.Canvas, a.P.Unit);
        var area = new SKRectI((int)MathF.Floor((l.L(l.Foot) - 3) * u), (int)MathF.Floor((BankLean.Top - 2) * u), (int)MathF.Ceiling((l.R(BankLean.Top) + 4) * u), (int)MathF.Ceiling((l.Foot + 3) * u));
        c.Save();
        c.SetMatrix(a.Board.Base);
        c.Translate(MathF.Round(at * u), 0);
        var was = _missing;
        kept.Layer.Draw(c, info, a.P.Chip, area, key, d => kept.Waits = Waits(() => Within(d, l, box, wall, tone, lit)));
        _missing |= was;
        c.Restore();
    }

    private void Within(ChipArt a, BankLean l, ChipBeside box, (SKBitmap Art, SKColor Average)? wall, SKColor tone, IReadOnlyList<int>? lit)
    {
        Wallpaper(a, wall, tone, l.L, l.Box, BankLean.Top, l.Foot, l.Slope);
        bool Lit(int i) => lit is null || lit.Contains(i);
        for (var i = 0; i < box.Slots.Count; i++) if (lit is null || !Lit(i)) One(a, l, box, i, false);
        if (lit is null) return;
        using var body = DialArt.Path(l.Bed());
        using var grey = new SKPaint { Color = new SKColor(128, 128, 128, 128), BlendMode = SKBlendMode.Saturation, IsAntialias = true };
        a.Canvas.DrawPath(body, grey);
        using var night = new SKPaint { Color = new SKColor(88, 104, 172), BlendMode = SKBlendMode.Multiply, IsAntialias = true };
        a.Canvas.DrawPath(body, night);
        for (var i = 0; i < box.Slots.Count; i++) if (Lit(i)) One(a, l, box, i, box.Marked.Contains(i));
    }

    /// <summary>One of a box, with its star and its item; ringed in white when it is chosen.</summary>
    private void One(ChipArt a, BankLean l, ChipBeside box, int i, bool ringed)
    {
        if (box.Slots[i] is not { } mon) return;
        var at = l.Slot(i);
        if (box.Lifted.Contains(i))
        {
            using var ghost = new SKPaint { Color = SKColors.White.WithAlpha(64) };
            Body(a, mon, at.X, at.Y, l.Grain, ghost);
            return;
        }
        if (ringed) Ringed(a, mon, at.X, at.Y, l.Grain);
        var tall = Body(a, mon, at.X, at.Y, l.Grain);
        if (mon.IsShiny) a.Glyph(DialArt.Star, at.X + 14, at.Y - MathF.Min(24, tall / 2 + 4), Pksm.ShinyGold);
        if (mon.HasItem) BoxGridRenderer.DrawHeldItemBadge(a.Canvas, SKRect.Create(at.X - 22, at.Y - 22, 44, 44));
    }

    private static readonly SKPaint WhiteEdge = new() { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn) };

    private void Ringed(ChipArt a, SlotSummary mon, float x, float y, float step)
    {
        var k = step / 3;
        foreach (var (dx, dy) in ((int, int)[])[(-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, -1), (-1, 1), (1, 1)]) Body(a, mon, x + dx * k, y + dy * k, step, WhiteEdge);
    }

    /// <summary>A Pokémon's box icon, what is seen of it with its middle on a point; returns how tall it stands.</summary>
    private float Body(ChipArt a, SlotSummary mon, float x, float y, float step, SKPaint? shade = null)
    {
        var (look, k) = (mon.Look, step / 3);
        var (tall, dx, foot) = (24f * k, 0f, y + 14 * k);
        if (mon.IsEgg) (tall, foot) = (EggSprite.Height * k, y + EggSprite.Height * k / 2);
        else if (sprites.TryGetShowdownIcon(look, Redraw, out var sheet, out var cell) && sheet is not null)
        {
            var drawn = BoxGridRenderer.FootprintOf(sheet, cell);
            if (!drawn.IsEmpty)
            {
                tall = drawn.Height * k;
                dx = (cell.MidX - drawn.MidX) * k;
                foot = y + tall / 2 + (cell.Bottom - drawn.Bottom) * k;
            }
        }
        _missing |= !Icon(a, look, mon.Nickname, mon.IsEgg, x + dx, foot, step, sprites, Redraw, shade);
        return tall;
    }

    /// <summary>What stands over the box: the one chosen, or where what is held would go; and the slots to touch.</summary>
    /// <param name="aimed">The slot a hand or a pad's cursor is over, or -1.</param>
    /// <param name="chosen">The one the file is about, or -1.</param>
    /// <param name="slides">The box is on its way: only its slots answer, where they will be.</param>
    internal void TouchSlots(TouchArt a, BankLean l, BankScene s, ChipBeside box, int aimed, int chosen, bool slides, Action<int> tap, Func<int, Func<SKPoint, ITouchGrip?>?> hold)
    {
        if (!slides) With(a, () =>
        {
            if (chosen >= 0 && chosen < s.Slots.Length)
            {
                if (s.Slots[chosen] is null) Brackets(a.A, l.Slot(chosen));
                else if (!box.Lifted.Contains(chosen)) One(a.A, l, box, chosen, true);
            }
            if (aimed >= 0 && aimed < s.Slots.Length) Brackets(a.A, l.Slot(aimed));
            if (s.Hand.Count == 0) return;
            using var faint = new SKPaint { Color = SKColors.White.WithAlpha(150) };
            for (var j = 0; j < Math.Min(s.Trades.Count, s.TradesTo.Count); j++)
                if (s.TradesTo[j] >= 0 && l.Slot(s.TradesTo[j]) is var place) Body(a.A, s.Trades[j], place.X, place.Y, l.Grain, faint);
            for (var j = 0; j < Math.Min(s.Landing.Count, s.Hand.Count); j++)
            {
                if (s.Landing[j] == aimed) continue;
                var at = l.Slot(s.Landing[j]);
                Body(a.A, s.Hand[j], at.X, at.Y - (s.Slots[s.Landing[j]] is null || box.Lifted.Contains(s.Landing[j]) ? 0 : 16), l.Grain, faint);
            }
        });
        for (var i = 0; i < s.Slots.Length; i++)
        {
            var slot = i;
            a.Hit(l.Cell(i), () => tap(slot), new TouchSpot(TouchOver.Slot, i, s.Box), hold(i));
        }
    }

    /// <summary>A group's name and one's place in it: the name gives way, the place stays.</summary>
    private static string Ending(string scope, float room)
    {
        var at = scope.LastIndexOf(' ');
        return at < 0 || ChipArt.Measure(scope) <= room ? ChipArt.Fit(scope, room) : ChipArt.Fit(scope[..at], room - ChipArt.Measure(scope[at..])) + scope[at..];
    }

    /// <summary>Four corners around a slot.</summary>
    private static void Brackets(ChipArt a, SKPoint at)
    {
        const float wide = 21, high = 26, arm = 10;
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

    /// <summary>Those carried, over the finger or over where they would go: seen above it, whatever it covers.</summary>
    /// <param name="clear">What of the screen's top stays in sight: a title says what letting go does.</param>
    internal void TouchHeld(TouchArt a, BankLean l, BankScene s, SKPoint at, float clear) => With(a, () =>
    {
        // Near the top of the screen there is no room over the finger.
        var y = at.Y < 40 ? at.Y + 44 : MathF.Max(at.Y - 14, clear + 22);
        var way = at.X < (l.L(at.Y) + l.R(at.Y)) / 2 ? 1 : -1;
        for (var j = Math.Min(s.Hand.Count, 6) - 1; j > 0; j--) Body(a.A, s.Hand[j], at.X + way * (j * 23 + 6), y - j % 2 * 4 + 2, l.Grain);
        Ringed(a.A, s.Hand[0], at.X, y, l.Grain);
        Body(a.A, s.Hand[0], at.X, y, l.Grain);
    });

    /// <summary>The box's slots for the transfer portal, in screen pixels.</summary>
    internal PortalGrid? TouchPortal()
    {
        if (_lean is not { } l) return null;
        var (u, k) = (l.P.Unit, l.Grain / 3);
        return new PortalGrid(new SKRect(l.L(l.Foot) * u, BankLean.Top * u, l.R(BankLean.Top) * u, l.Foot * u), k * u,
            slot => l.Slot(slot) is var at ? new((at.X - 20 * k) * u, (at.Y - 15 * k) * u) : default);
    }
}
