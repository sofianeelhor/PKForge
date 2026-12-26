using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// One line of the panel's menu: it opens a page (<paramref name="Page"/>) or is an answer
/// (<paramref name="Choice"/>). <paramref name="Why"/> stands beside it, or under it on a page of
/// its own; what choosing it does (<paramref name="Told"/>) is said on the key bar.
/// </summary>
internal sealed record DialRow(string Name, string Icon, string? Choice = null, string? Page = null, string Why = "", string? Told = null, bool Bad = false, bool Off = false);

/// <summary>A page of the panel's menu. <paramref name="Half"/>: Send (0) and Copy (1) are two halves of one page, Y goes between them.</summary>
internal sealed record DialSheet(string? Title, string? Icon, IReadOnlyList<DialRow> Rows, int Half = -1, string Verb = "Choose", int Halves = 2);

/// <summary>The menu as it shows: its page, the row the cursor is on, whom it is about.</summary>
internal sealed record DialMenu(DialSheet Sheet, int Row, IReadOnlyList<SlotSummary> Many, int Count, IReadOnlyList<int> Types);

/// <summary>A tool of the disc's other faces: its name on the tile and in full, and what it counts.</summary>
internal sealed record DialTile(string Short, string Icon, string Title, string Detail, string Value = "");

internal sealed record DialGroup(string Name, IReadOnlyList<DialTile> Tiles);

/// <summary>The save (1) or its tools (2), spread from the disc: a place of the disc to a group, its tools beside it.</summary>
internal sealed record DialFan(int Face, IReadOnlyList<DialGroup> Groups, int Group, int Tile,
    string Name = "", string? Time = null, string? Id = null, string? Money = null, IReadOnlyList<(string Name, string Value)>? Facts = null)
{
    public DialTile? Chosen => Group < Groups.Count && Tile < Groups[Group].Tiles.Count ? Groups[Group].Tiles[Tile] : null;
}

internal sealed partial class SaveDial
{
    private readonly ChipLayer _fan = new();
    private readonly List<(SKRect Where, DialHit Hit)> _fanHits = [];

    // ── The panel's menu ───────────────────────────────────────────────────

    private void PaintMenu(ChipArt a, Dial at, DialMenu menu)
    {
        var t = DialTone.Current;
        const float top = 96;
        var edge = new List<DialPoint>();
        for (var y = at.Foot + 20; y > top; y -= 8) edge.Add(new(at.X(y), y));
        edge.Add(new(at.X(top), top));
        edge.Add(new(at.Width + 20, top));
        edge.Add(new(at.Width + 20, at.Foot + 20));
        using (var panel = DialArt.Path(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(edge))) a.Plate(panel, new(t.Panel, t.Panel, t.Edge, 1.2f));

        var sheet = menu.Sheet;
        var right = at.R(635);
        var y0 = 100f;
        var ownPage = sheet.Title is not null || sheet.Half >= 0;
        if (sheet.Half >= 0)
        {
            y0 = 139;
            var x = at.X(118, 20);
            if (sheet.Halves == 2)
            {
                a.Key("LR", x + 2, 119, t.Key);
                x += 25;
            }
            var w = (at.R(626) - x) / sheet.Halves;
            for (var i = 0; i < 2; i++)
            {
                if (sheet.Halves == 1 && i != sheet.Half) continue;
                var on = i == sheet.Half;
                var left = x + (sheet.Halves == 1 ? 0 : i * w);
                a.Plate(DialArt.Lean(left, left + w - 2, 108, 131, 5), on ? DialPlate.Gloss : new(t.Dark, t.Dark, t.Line, 1));
                a.Say(i == 0 ? "Send" : "Copy", left + w / 2 + 1.5f, 119.5f, on ? t.Ink : t.Label, SKTextAlign.Center, shade: on ? Under : null);
                _sheetHits.Add((new(left, 102, left + w, 136), new("half", i)));
            }
        }
        else if (sheet.Title is { } title)
        {
            y0 = 139;
            Icon(a, sheet.Icon ?? "", at.X(119, 26), 119, t.Label, 1.6667f);
            a.Text(title, at.X(119, 50), 119, PksmPaint.Mix(t.Label, t.Value, 0.5f), 20);
            a.Rect(at.X(136, 10), 136, at.R(634), 137, t.Line);
        }

        if (sheet.Rows.Count == 0) return;
        var h = MathF.Min(38, (at.Foot - 3 - y0) / sheet.Rows.Count);
        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            var row = sheet.Rows[i];
            var y = y0 + h * i + h / 2;
            var on = i == menu.Row;
            var off = row.Off;
            if (on) a.Plate(DialArt.Bent(at, 6, right, y - h / 2 + 1, y + h / 2 - 1, 4), DialPlate.Gloss);
            else if (row.Bad) a.Plate(DialArt.Bent(at, 6, right, y - h / 2 + 1, y + h / 2 - 1, 4), new(new SKColor(124, 34, 58), new SKColor(82, 20, 48), new SKColor(255, 104, 112), 1));
            else if (i > 0 && i - 1 != menu.Row && !sheet.Rows[i - 1].Bad) a.Fade(at.X(y, 10), at.R(634), y - h / 2);
            var faint = PksmPaint.Mix(t.Label, t.Panel, 0.25f);
            var ink = off ? on ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.35f) : faint : on ? t.Ink : row.Bad ? SKColors.White : t.Value;
            var shade = on ? Under : row.Bad ? new SKColor(40, 8, 24) : t.Shade;
            Icon(a, row.Icon, at.X(y, 26), y, off || on || row.Bad ? ink : PksmPaint.Mix(t.Label, t.Value, 0.45f), h > 35 ? 2 : 1.6667f);
            var x = at.X(y, 50);
            var under = row.Why.Length > 0 && ownPage;
            a.Text(row.Name, x, y - (under ? 7 : 0), ink, 16, shade: shade);
            if (row.Why.Length > 0)
            {
                var soft = on ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.18f) : row.Bad ? new SKColor(255, 214, 214) : off ? faint : PksmPaint.Mix(t.Label, t.Value, 0.35f);
                if (under) a.Text(ChipArt.Fit(row.Why, at.R(630) - x), x + 1, y + 9, soft);
                else if (at.R(630) - x - ChipArt.Measure(row.Name, 16) - 10 is > 40 and var room) a.Text(ChipArt.Fit(row.Why, room), at.R(630), y, soft, align: SKTextAlign.Right);
            }
            _sheetHits.Add((new(at.X(y), y - h / 2, at.Width + 10, y + h / 2), new("row", i)));
        }
    }

    /// <summary>Several Pokémon in the place of one: how many, and the first of them.</summary>
    private void PaintMany(ChipArt a, Dial at, SaveScene s, DialMenu menu)
    {
        var t = DialTone.Current;
        float X(float y, float more = 0) => at.X(y, more);
        IReadOnlyList<SKColor> types = [.. menu.Types.Where(TypeFacts.IsValid).Select(x => SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(x)))];
        a.HeadBeamsOf(y => X(y), at.Top - 14, 112, types, 0);
        var text = menu.Count == 0 ? "No Pokémon" : $"{menu.Count} Pokémon";
        var end = X(34, 10) + ChipArt.Measure(text, 24) + 6;
        a.Plate([new(X(6, 4), 8, 4), new(end, 8, 4), new(end + 9, 36, 4), new(X(36, 4), 36, 4)], DialPlate.Gloss, shadow: true);
        a.Text(text, X(34, 10), 22, t.Ink, 24, shade: Under);
        var room = at.Width - X(66, 34) - 30;
        var shown = Math.Min(menu.Many.Count, Math.Max(1, 1 + (int)(room / 44)));
        for (var i = 0; i < shown; i++) Mon(a, menu.Many[i], X(66, 34) + i * MathF.Min(50, shown < 2 ? 50 : room / (shown - 1)), 67, Step, s.Bdsp);
    }

    /// <summary>One of the artist's icons, <paramref name="scale"/> art units to one of its pixels, its middle on a point.</summary>
    internal static void Icon(ChipArt a, string name, float x, float y, SKColor ink, float scale)
    {
        if (name == "star")
        {
            for (var r = 0; r < DialArt.Star.Length; r++)
                for (var i = 0; i < DialArt.Star[r].Length; i++)
                    if (DialArt.Star[r][i] == '#') a.Rect(ChipArt.Round(x) - 13 + i * 3, ChipArt.Round(y) - 13 + r * 3, ChipArt.Round(x) - 10 + i * 3, ChipArt.Round(y) - 10 + r * 3, ink);
            return;
        }
        if ((name.Contains('_') ? Asset($"ui/pksm/{name}.png") : Art(name)) is not { } image) return;
        // Whole screen pixels to one of the drawing's own, whatever size its file is.
        var u = a.Page.Unit;
        var side = MathF.Max(1, MathF.Round(scale * u)) * 16 / u;
        var left = MathF.Round((x - side / 2) * u) / u;
        var top = MathF.Round((y - side / 2) * u) / u;
        using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(ink, SKBlendMode.SrcIn) };
        a.Canvas.DrawImage(image, SKRect.Create(left, top, side, side), ChipArt.Nearest, tint);
    }

    // ── The disc's other faces: the save, and its tools ────────────────────

    private const float TileWidth = 85.5f, FanLeft = 126;

    private static float Bound(int i) => MathF.Max(0, MathF.Min(331, Dial.CY + Dial.Radius * MathF.Sin((Dial.First + Dial.Step * i) * MathF.PI / 180)));

    /// <summary>A group's row beside its place: its top and bottom, where it starts, how wide a tile is.</summary>
    private static (float Top, float Bottom, float Left, float Wide) RowOf(Dial at, DialFan fan, int i)
    {
        var (top, bottom) = (MathF.Max(3, Bound(i) + 2), MathF.Min(328, Bound(i + 1) - 2));
        var left = FanLeft + (i == fan.Group ? 9 : 0);
        var n = i < fan.Groups.Count ? fan.Groups[i].Tiles.Count : 0;
        var bulge = MathF.Max(MathF.Max(Dial.E(top), Dial.E(bottom)), Dial.E((top + bottom) / 2));
        return (top, bottom, left, n == 0 ? TileWidth : MathF.Min(TileWidth, (at.Width - 4 - left - bulge) / n));
    }

    private void PaintFan(ChipArt a, Dial at, DialFan fan)
    {
        var t = DialTone.Current;
        _fanHits.Clear();
        var page = at.Page;
        ScreenEdge.Grid(page.Unit, 4, 11, t.Page, t.Grid);
        a.Rect(0, -page.Spare - 1, page.Width + 1, 361 + page.Spare, t.Page);
        for (var x = 4f; x < page.Width; x += 11) a.Rect(x, -page.Spare - 1, x + 1, 361 + page.Spare, t.Grid);
        for (var y = -MathF.Ceiling(page.Spare / 11) * 11 + 4; y < 360 + page.Spare; y += 11) a.Rect(0, y, page.Width + 1, y + 1, t.Grid);

        if (fan.Face == 1) SaveHead(a, at, fan);
        Side(a, at, fan);

        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < fan.Groups.Count; i++)
            {
                var (top, bottom, left, wide) = RowOf(at, fan, i);
                var here = i == fan.Group;
                for (var j = 0; j < fan.Groups[i].Tiles.Count; j++)
                {
                    var on = here && j == fan.Tile;
                    if (on != (pass == 1)) continue;
                    var tile = fan.Groups[i].Tiles[j];
                    a.Plate(Dial.Arc(left + j * wide, left + (j + 1) * wide - 3.5f, top, bottom, 4, 4, 4, 4), on ? DialPlate.Gloss : here ? DialPlate.Cold : DialPlate.Rest, shadow: on);
                    var mid = (top + bottom) / 2;
                    var x = left + (j + 0.5f) * wide - 1.7f;
                    var ink = on ? t.Ink : here ? t.ColdInk : t.Value;
                    var tall = bottom - top;
                    var iconY = mid - MathF.Min(7, tall / 2 - 17);
                    Icon(a, tile.Icon, x + Dial.E(iconY) - (tile.Value.Length > 0 ? 3 + 3 * tile.Value.Length : 0), iconY, on ? t.Ink : here ? t.Rim : PksmPaint.Mix(t.Label, t.Value, 0.45f), 2);
                    var line = mid + MathF.Min(16, tall / 2 - 8);
                    a.Text(ChipArt.Fit(tile.Short, wide - 8), x + Dial.E(line), line, ink, align: SKTextAlign.Center, shade: on ? Under : here ? t.Shade : null);
                    if (tile.Value.Length > 0)
                        a.Text(tile.Value, left + (j + 1) * wide - 10 + Dial.E(top + 10), top + 10, on ? t.Ink : here ? t.Best : t.Label, align: SKTextAlign.Right, shade: on ? Under : null);
                    _fanHits.Add((new(left + j * wide + Dial.E(mid), top, left + (j + 1) * wide + Dial.E(mid), bottom), new("tile", i * 16 + j)));
                }
            }
        for (var i = 0; i < fan.Groups.Count; i++)
            _fanHits.Add((new(36, Bound(i), 118 + Dial.E((Bound(i) + Bound(i + 1)) / 2), Bound(i + 1)), new("group", i)));
    }

    /// <summary>The disc, turned to these groups.</summary>
    private void FanWheel(SKCanvas c, SKImageInfo info, ChipPage page, Dial at, DialFan fan, SKImage? hero)
    {
        var t = DialTone.Current;
        void Name(ChipArt a, int i, float pulled) => a.Along(257 + 5 * pulled, Dial.First + Dial.Step * (i + 0.5f), () =>
            a.Text(ChipArt.Fit(fan.Groups[i].Name, 74), 0, 0, pulled > 0.5f ? t.Ink : t.Value, align: SKTextAlign.Center, shade: pulled > 0.5f ? Under : t.Shade));
        Wheel(c, info, page, at, $"fan{fan.Face}", fan.Face == 1 ? -1 : 1, fan.Group, (hero, string.Join('|', fan.Groups.Select(g => g.Name))), a =>
        {
            Ring(a);
            for (var i = -7; i < 14; i++) Place(a, Dial.Wedge(i), new(t.PlaceTop, t.Panel, t.Line, 1), hero);
            for (var i = 0; i < fan.Groups.Count; i++) Name(a, i, 0);
        }, (a, place, pulled) =>
        {
            a.Plate(Dial.Wedge(place, 9 * pulled, 3), DialPlate.Gloss, shadow: true);
            for (var i = 0; i < fan.Groups.Count; i++)
                if (MathF.Abs(i - place) is < 0.6f and var off) Name(a, i, pulled * (1 - off));
        });
    }

    /// <summary>The save: whose it is, beside the first row when its tools leave the room.</summary>
    private static void SaveHead(ChipArt a, Dial at, DialFan fan)
    {
        var t = DialTone.Current;
        var (_, firstBottom, firstLeft, firstWide) = RowOf(at, fan, 0);
        var after = firstLeft + firstWide * fan.Groups[0].Tiles.Count;
        if (at.Width - after - Dial.E(17) < 140) return;
        a.Plate(Dial.Arc(after, at.Width + 40, 3, firstBottom, 4), DialPlate.Rest);
        var left0 = after + 9;
        var right = at.R(634);
        var time = fan.Time ?? "";
        var timeWide = time.Length == 0 ? 0 : ChipArt.Measure(time, 24) + 10;
        a.Say(ChipArt.Fit(fan.Name, right - left0 - Dial.E(17) - timeWide, 24), left0 + Dial.E(17), 17, t.Rim, size: 24);
        if (time.Length > 0) a.Say(time, right, 17, t.Rim, SKTextAlign.Right, 24);
        var low = left0 + Dial.E(42);
        if (fan.Id is { } id)
        {
            a.Text("ID", low, 42, t.Label);
            a.Text(id, low + 14, 42, t.Value);
            low += 14 + ChipArt.Measure(id);
        }
        if (fan.Money is { } money)
        {
            var x = right - ChipArt.Measure(money);
            a.Text(money, x, 42, t.Value);
            if (x - 5 - ChipArt.Measure("Money") > low + 8) a.Text("Money", x - 5, 42, t.Label, align: SKTextAlign.Right);
        }
    }

    /// <summary>What the chosen tile does, and a few facts of the save under it.</summary>
    private static void Side(ChipArt a, Dial at, DialFan fan)
    {
        if (fan.Chosen is not { } tile) return;
        var t = DialTone.Current;
        var row = Enumerable.Range(0, fan.Groups.Count).LastOrDefault(i => fan.Groups[i].Tiles.Count > 4, -1) + 1;
        row = Math.Clamp(row, 1, 3);
        var top = Bound(row) + 2;
        var after = Enumerable.Range(row, 6 - row).Max(i => { var (_, _, left, wide) = RowOf(at, fan, i); return FanLeft + wide * (i < fan.Groups.Count ? fan.Groups[i].Tiles.Count : 0); });
        a.Plate(Dial.Arc(after, at.Width + 40, top, 328, 5, bl: 5), DialPlate.Rest with { Line = t.Edge });
        float X(float y) => after + 12 + Dial.E(y);
        var right = at.R(630);
        var size = 24f;
        var name = X(top + 20);
        while (size > 16 && ChipArt.Measure(tile.Title, size) > right - name - 14) size -= 4;
        var title = ChipArt.Fit(tile.Title, right - name - 14, size);
        a.Plate(DialArt.Lean(name - 8, name + ChipArt.Measure(title, size) + 9, top + 8, top + 37, 9, 4), DialPlate.Gloss, shadow: true);
        a.Text(title, name + 4, top + 22, t.Ink, size, shade: Under);
        var y = top + 52;
        foreach (var line in Wrap(tile.Detail, right - after - 24).Take(4))
        {
            a.Text(line, MathF.Max(X(y), X(top + 52)), y, t.Value);
            y += 15;
        }
        var facts = fan.Facts ?? [];
        y = MathF.Max(y + 14, 328 - 20 * facts.Count);
        foreach (var (what, value) in facts)
        {
            a.Text(what, X(y) + 2, y, t.Label);
            a.Text(value, right, y, t.Rim, align: SKTextAlign.Right);
            y += 20;
        }
    }
}
