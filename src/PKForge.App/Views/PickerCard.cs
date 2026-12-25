using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// One row of a picker: its name, an optional effect under it, the item art, a type badge,
/// the move category (an id the host draws), a right-hand tag, and a muted look for
/// entries outside the legal set.
/// </summary>
public sealed record PickerLine(
    string Name,
    string? Detail = null,
    SKImage? Icon = null,
    string? TypeName = null,
    SKColor? TypeColor = null,
    int? Category = null,
    string? Tag = null,
    SKColor? TagColor = null,
    bool Muted = false,
    int? TypeId = null)
{
    /// <summary>Stats it raises (▲, red) and lowers (▼, blue), drawn before the detail.</summary>
    public IReadOnlyList<(bool Up, string Stat)>? Marks { get; init; }
}

/// <summary>A toggle on the card's top edge ("Holdable", a move type), lit while it is on.</summary>
public sealed record PickerChip(string Label, bool On, SKColor? Accent = null);

/// <summary>
/// Everything a picker shows at one moment. Rows come through <see cref="Line"/> so only the
/// visible ones are built (their icons decoded); <see cref="Offset"/> is the list's scroll in
/// design pixels, so a drag moves it smoothly.
/// </summary>
public sealed record PickerScene(
    string Title,
    string Query,
    int Count,
    Func<int, PickerLine> Line,
    int Cursor,
    float Offset,
    IReadOnlyList<PickerChip> Chips,
    IReadOnlyList<(string Key, string Label)> Keys,
    bool DetailRows,
    // True when the rows carry pictures: every plate then gets the dark cap, so the names line up.
    bool Icons,
    // True when the host lays a live card (the move or nature preview) over the space it is given.
    bool Preview = false,
    Action<SKCanvas, SKRect, int>? DrawCategory = null,
    // The app's own pixel type plate (TypePlates), drawn for each row's type id.
    Action<SKCanvas, SKRect, int>? DrawType = null,
    // A card the picker paints itself in the preview's space (the nature's stat hexagon).
    Action<SKCanvas, SKRect>? PaintPreview = null);

/// <summary>Where everything landed, in canvas pixels, plus the list's geometry in design pixels.</summary>
public sealed record PickerHits(
    float Unit,
    SKRect Panel,
    SKRect List,
    IReadOnlyList<(int Index, SKRect Rect)> Rows,
    SKRect Search,
    IReadOnlyList<SKRect> Chips,
    IReadOnlyList<(string Key, SKRect Rect)> Keys,
    SKRect Side,
    float RowHeight,
    float ListHeight,
    float MaxOffset);

/// <summary>
/// The searchable picker for big lists (held items, moves, abilities, natures, balls, community
/// boxes…), in the pop-ups' language: one card with its title on a plate over the top-left edge,
/// its toggles as tabs on the top edge, the search plate, the rows on plates (the cursor's slides
/// out with the white frame and ▶), the rail with its plate, and the pad's own keys at the foot.
/// Only the visible rows are painted.
/// </summary>
internal static class PickerCard
{
    private const float Margin = 24, Pad = 30, Head = 58, SearchHeight = 64, Foot = 92, Rail = 38, SideGap = 34, StackedSide = 400;
    private const float TitleSize = 44, NameSize = 36, DetailSize = 26, TagSize = 24;

    private static ColorTheme T => ColorTheme.Current;

    public static float RowHeight(bool detailRows) => detailRows ? 118 : 96;

    public static PickerHits Paint(SKCanvas c, SKImageInfo info, PickerScene scene)
    {
        var unit = info.Width / UiScale.DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);

        var side = scene.Preview && height <= 1300;
        var width = side ? UiScale.DesignWidth - 2 * Margin - 20 : MathF.Min(1440, UiScale.DesignWidth - 2 * Margin - 20);
        var card = new SKRect((UiScale.DesignWidth - width) / 2 + 10, Margin + 32, (UiScale.DesignWidth + width) / 2 + 10, height - Margin);

        MenuPaint.CardFill(c, card, MenuPaint.FootBand);
        MenuPaint.CardRim(c, card);

        // The title on a plate over the card's top-left edge.
        var title = SummaryInk.Fit(scene.Title, TitleSize, width * 0.5f);
        var plate = new SKRect(card.Left - 22, card.Top - 32, card.Left - 22 + SummaryInk.Width(title, TitleSize) + 90, card.Top + 34);
        MenuPaint.NamePlate(c, plate);
        MenuPaint.Shadowed(c, title, plate.Left + 34, SummaryInk.Center(plate.MidY, TitleSize), TitleSize, Pksm.Ink);

        // The toggles, as tabs on the top edge, ending at the card's right.
        var chipRects = new List<SKRect>();
        var x = card.Right - 30;
        for (var i = scene.Chips.Count - 1; i >= 0; i--)
        {
            var w = SummaryInk.Width(scene.Chips[i].Label, 30) + 100;
            var r = SKRect.Create(x - w, card.Top - 26, w, 50);
            chipRects.Insert(0, r);
            x = r.Left - 8;
        }
        for (var i = 0; i < scene.Chips.Count; i++) Chip(c, chipRects[i], scene.Chips[i]);

        // The list's column, and the room the live card gets.
        var footTop = card.Bottom - Foot;
        var listLeft = card.Left + Pad;
        var columnRight = side ? card.Left + (card.Width - 2 * Pad) * 0.6f + Pad : card.Right - Pad;
        var sideRect = SKRect.Empty;
        if (side) sideRect = new SKRect(columnRight + SideGap, card.Top + Head + 26, card.Right - Pad - 6, footTop - 16);
        else if (scene.Preview)
        {
            sideRect = new SKRect(listLeft + 16, footTop - StackedSide + 30, card.Right - Pad - 6, footTop - 16);
            footTop -= StackedSide;
        }

        var search = new SKRect(listLeft, card.Top + Head, columnRight, card.Top + Head + SearchHeight);
        Search(c, search, scene.Query);

        // The rows, then the rail with its plate.
        var rowHeight = RowHeight(scene.DetailRows);
        var list = new SKRect(listLeft, search.Bottom + 20, columnRight - Rail - 14, footTop - 14);
        var listHeight = MathF.Max(rowHeight, list.Height);
        var maxOffset = MathF.Max(0f, scene.Count * rowHeight - listHeight);
        var offset = Math.Clamp(scene.Offset, 0f, maxOffset);
        var rows = new List<(int, SKRect)>();
        if (scene.Count == 0)
        {
            var empty = scene.Query.Length > 0 ? $"Nothing matches \"{scene.Query}\"." : "Nothing to pick here.";
            MenuPaint.Shadowed(c, SummaryInk.Fit(empty, NameSize, list.Width - 40), list.MidX, SummaryInk.Center(list.MidY, NameSize), NameSize,
                Pksm.InkSoft, SKTextAlign.Center);
        }
        else
        {
            c.Save();
            // The cursor's frame and ▶ reach left of the column; the rows stop at the list's top and bottom.
            c.ClipRect(new SKRect(card.Left + 4, list.Top - 6, list.Right + 40, list.Bottom + 6));
            var cap = scene.Icons ? 110f : 0;
            var first = Math.Max(0, (int)(offset / rowHeight));
            var last = Math.Min(scene.Count - 1, (int)((offset + listHeight) / rowHeight));
            for (var i = first; i <= last; i++)
            {
                var y = list.Top + i * rowHeight - offset;
                var row = new SKRect(list.Left, y, list.Right, y + rowHeight);
                rows.Add((i, row));
                Row(c, row, scene.Line(i), i == scene.Cursor, cap, scene);
            }
            c.Restore();
        }
        SearchListPaint.ScrollBar(c, new SKRect(columnRight - Rail, list.Top, columnRight, list.Bottom),
            (int)MathF.Round(scene.Count * rowHeight), (int)MathF.Round(offset), (int)MathF.Ceiling(listHeight), 1);

        // The live card: painted here, or a frame the host lays its card into.
        if (!sideRect.IsEmpty)
        {
            if (scene.PaintPreview is { } paint) paint(c, sideRect);
            else
            {
                using (var fill = new SKPaint { Color = T.CardRow }) c.DrawRectPx(sideRect, fill);
                using var edge = new SKPaint { Color = MenuPaint.Outline, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
                c.DrawRectPx(SKRect.Inflate(sideRect, 1.5f, 1.5f), edge);
            }
        }

        // The foot: a line, then the pad's keys, centred as on the screen's own bar.
        var keys = Legend(c, scene.Keys, card.MidX, card.Bottom - MenuPaint.FootBand / 2);

        c.Restore();
        SKRect Up(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return new PickerHits(unit, Up(SKRect.Union(card, plate)), Up(list), [.. rows.Select(r => (r.Item1, Up(r.Item2)))], Up(search),
            [.. chipRects.Select(Up)], [.. keys.Select(k => (k.Item1, Up(k.Item2)))], sideRect.IsEmpty ? SKRect.Empty : Up(sideRect),
            rowHeight, listHeight, maxOffset);
    }

    // A row on its plate: the picture in the cap, the type and category, the name and what it does, the tag on the right.
    private static void Row(SKCanvas c, SKRect row, PickerLine line, bool selected, float cap, PickerScene scene)
    {
        var plate = MenuPaint.Plate(c, row, selected, line.Muted, cap);
        // The empty choice reads "None", with a dash where a picture would be.
        var none = line.Name == "(none)";
        if (line.Icon is { } icon) Icon(c, icon, plate, line.Muted && !selected);
        else if (none && cap > 0)
        {
            using var dash = new SKPaint { Color = Pksm.InkSoft };
            c.DrawRectPx(new SKRect(plate.CapMidX - 16, plate.MidY - 3, plate.CapMidX + 16, plate.MidY + 3), dash);
        }
        var name = none ? "None" : line.Name;
        var left = plate.TextLeft;
        var right = plate.TextRight;

        // The type and category plates side by side, as on the summary's moves.
        if (line.TypeId is { } typeId && scene.DrawType is { } type)
        {
            var hasCategory = line.Category is not null && scene.DrawCategory is not null;
            if (line.Muted && !selected)
            {
                using var fade = new SKPaint { Color = SKColors.White.WithAlpha(150) };
                c.SaveLayer(fade);
            }
            type(c, SKRect.Create(left, plate.MidY - 22, TypeWidth, 44), typeId);
            if (hasCategory) scene.DrawCategory!(c, SKRect.Create(left + TypeWidth + 8, plate.MidY - 22, CategoryWidth, 44), line.Category!.Value);
            if (line.Muted && !selected) c.Restore();
            left += TypeWidth + (hasCategory ? 8 + CategoryWidth : 0) + 24;
        }

        if (line.Tag is { Length: > 0 } tag) right = Tag(c, right, plate.MidY, tag, line.TagColor ?? T.Rim, selected) - 16;

        var max = right - left;
        var ink = line.Muted && !selected ? Pksm.InkSoft : Pksm.Ink;
        if (line.Marks is { Count: > 0 } marks)
        {
            Label(c, name, left, plate.MidY - 16, max, ink);
            var x = left;
            var mid = plate.MidY + 21;
            foreach (var (up, stat) in marks)
            {
                var color = up ? StatUp : StatDown;
                StatArrow(c, new SKPoint(x + 9, mid), up, color);
                MenuPaint.Shadowed(c, stat, x + 24, SummaryInk.Center(mid, DetailSize), DetailSize, color);
                x += 24 + SummaryInk.Width(stat, DetailSize) + 18;
            }
            if (line.Detail is { Length: > 0 } after)
                MenuPaint.Shadowed(c, SummaryInk.Fit(after, DetailSize, right - x), x + 4, SummaryInk.Center(mid, DetailSize), DetailSize,
                    selected ? Pksm.Ink : Pksm.InkSoft);
        }
        else if (line.Detail is { Length: > 0 } more)
        {
            var lines = SummaryInk.Wrap(more, DetailSize, max);
            if (lines.Count > 2) lines = [lines[0], SummaryInk.Fit(string.Join(' ', lines.Skip(1)), DetailSize, max)];
            // Two lines of detail sit closer under the name, so all three fit on the plate.
            var two = lines.Count > 1;
            var nameMid = two ? plate.MidY - 32 : plate.MidY - 16;
            Label(c, name, left, nameMid, max, ink);
            for (var i = 0; i < lines.Count; i++)
                MenuPaint.Shadowed(c, lines[i], left, SummaryInk.Center(two ? plate.MidY + 3 + i * 27 : plate.MidY + 21, DetailSize), DetailSize,
                    selected ? Pksm.Ink : Pksm.InkSoft);
        }
        else Label(c, name, left, plate.MidY, max, ink);
    }

    internal const float TypeWidth = 136, CategoryWidth = 100;

    /// <summary>
    /// A move's category as a plate like a type's (PHYS, SPEC, STAT), in the app's own blue so it never
    /// reads as a type, as on the summary's moves.
    /// </summary>
    internal static void CategoryPlate(SKCanvas c, SKRect r, MoveCategory category) =>
        TypePlates.Paint(c, r, T.ToolEdge, T.CategoryDark, category switch
        {
            MoveCategory.Physical => "PHYS",
            MoveCategory.Special => "SPEC",
            _ => "STAT",
        });

    /// <summary>The games' stat colours: red for a stat that rises, blue for one that falls.</summary>
    internal static SKColor StatUp => Pksm.Signal(new(0xF0, 0x6A, 0x5E), new(0xC8, 0x2A, 0x20));
    internal static SKColor StatDown => Pksm.Signal(new(0x64, 0xA6, 0xF6), new(0x1E, 0x5C, 0xC8));

    /// <summary>A small ▲ or ▼ in the stat's colour, with a dark edge.</summary>
    internal static void StatArrow(SKCanvas c, SKPoint center, bool up, SKColor color)
    {
        var d = up ? -1f : 1f;
        using var path = new SKPath();
        path.MoveTo(center.X, center.Y + d * 9);
        path.LineTo(center.X + 10, center.Y - d * 7);
        path.LineTo(center.X - 10, center.Y - d * 7);
        path.Close();
        using (var fill = new SKPaint { Color = color, IsAntialias = true }) c.DrawPathPx(path, fill);
        using var edge = new SKPaint { Color = MenuPaint.Outline, Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = true };
        c.DrawPathPx(path, edge);
    }

    /// <summary>A name shrinks a little before it is cut.</summary>
    private static void Label(SKCanvas c, string text, float x, float mid, float max, SKColor ink)
    {
        if (SymbolArt.Split(text) is { } sign)
        {
            SymbolArt.Draw(c, sign.Sign, x + 16, mid, 32, ink);
            (x, max, text) = (x + 42, max - 42, sign.Text);
        }
        var size = NameSize;
        while (size > 30 && SummaryInk.Width(text, size) > max) size -= 1;
        MenuPaint.Shadowed(c, SummaryInk.Fit(text, size, max), x, SummaryInk.Center(mid, size), size, ink);
    }

    /// <summary>The row's picture in the plate's dark cap, in whole pixels when it grows.</summary>
    private static void Icon(SKCanvas c, SKImage image, MenuPaint.PlateBox plate, bool faded)
    {
        var place = PixelFit.Rect(image, SKRect.Create(plate.CapMidX - 33, plate.MidY - 31, 66, 62));
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha(faded ? (byte)120 : (byte)255) };
        c.DrawImage(image, place, PixelFit.Sampling(image, place), paint);
    }

    /// <summary>A small slanted tag at the row's right ("✓ Lv 32", "Illegal", "Now"); returns its left edge.</summary>
    private static float Tag(SKCanvas c, float right, float mid, string text, SKColor color, bool selected)
    {
        var accent = Pksm.Legible(color);
        var width = CheckedWidth(text, TagSize) + 44;
        var box = new SKRect(right - width, mid - 20, right, mid + 20);
        using (var path = MenuPaint.Quad(new(box.Left + 10, box.Top), new(box.Right, box.Top), new(box.Right - 10, box.Bottom), new(box.Left, box.Bottom)))
        {
            using (var fill = new SKPaint { Color = selected ? MenuPaint.Outline.WithAlpha(150) : PksmPaint.Mix(T.CardRow, accent, 0.22f), IsAntialias = true })
                c.DrawPathPx(path, fill);
            using var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            c.DrawPathPx(path, edge);
        }
        Checked(c, text, box.MidX, mid, accent);
        return box.Left;
    }

    // The pixel font has no check mark: a leading "✓ " is drawn as two strokes instead.
    private const string Check = "✓ ";

    private static float CheckedWidth(string text, float size) =>
        text.StartsWith(Check, StringComparison.Ordinal) ? size * 0.8f + SummaryInk.Width(text[Check.Length..], size) : SummaryInk.Width(text, size);

    private static void Checked(SKCanvas c, string text, float cx, float mid, SKColor color)
    {
        if (!text.StartsWith(Check, StringComparison.Ordinal))
        {
            SummaryInk.Draw(c, text, cx, SummaryInk.Center(mid, TagSize), TagSize, color, align: SKTextAlign.Center);
            return;
        }
        var rest = text[Check.Length..];
        var mark = TagSize * 0.8f;
        var left = cx - (mark + SummaryInk.Width(rest, TagSize)) / 2;
        var s = TagSize * 0.5f;
        using (var pen = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3, StrokeCap = SKStrokeCap.Square })
        using (var path = new SKPath())
        {
            path.MoveTo(left + s * 0.05f, mid);
            path.LineTo(left + s * 0.45f, mid + s * 0.4f);
            path.LineTo(left + s * 1.1f, mid - s * 0.5f);
            c.DrawPathPx(path, pen);
        }
        SummaryInk.Draw(c, rest, left + mark, SummaryInk.Center(mid, TagSize), TagSize, color);
    }

    /// <summary>A toggle as a tab on the top edge: its box ticked and the tab lit while it is on.</summary>
    private static void Chip(SKCanvas c, SKRect t, PickerChip chip)
    {
        var top = chip.On ? t.Top - 4 : t.Top;
        var mid = (top + t.Bottom) / 2;
        using var shape = MenuPaint.Quad(new(t.Left + 14, top), new(t.Right, top), new(t.Right - 14, t.Bottom), new(t.Left, t.Bottom));
        if (chip.On && chip.Accent is { } accent)
        {
            using var fill = new SKPaint { Color = accent, IsAntialias = true };
            c.DrawPathPx(shape, fill);
        }
        else
            using (var half = MenuPaint.Quad(new(t.Left + 14, top), new(t.Right, top), new(t.Right - 7, mid), new(t.Left + 7, mid)))
                MenuPaint.TwoTone(c, shape, half, top, t.Bottom,
                    chip.On ? PksmPaint.Mix(T.TabActiveTop, SKColors.White, 0.08f) : T.TabTop, chip.On ? T.TabActiveBottom : T.TabBottom);
        using (var edge = new SKPaint { Color = chip.On ? MenuPaint.CursorInk : MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 })
            c.DrawPathPx(shape, edge);

        // The box, ticked while the toggle is on.
        var box = SKRect.Create(t.Left + 30, mid - 12, 24, 24);
        using (var outer = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(box, outer);
        using (var inner = new SKPaint { Color = chip.On ? SKColors.White : T.Well }) c.DrawRectPx(SKRect.Inflate(box, -3, -3), inner);
        if (chip.On)
        {
            using var pen = new SKPaint { Color = MenuPaint.Outline, StrokeWidth = 4, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Square };
            using var tick = new SKPath();
            tick.MoveTo(box.Left + 6, box.MidY);
            tick.LineTo(box.Left + 10, box.MidY + 5);
            tick.LineTo(box.Right - 6, box.Top + 7);
            c.DrawPathPx(tick, pen);
        }
        var ink = chip.On && chip.Accent is { } a && a.Red * 0.299f + a.Green * 0.587f + a.Blue * 0.114f > 150 ? MenuPaint.Outline : Pksm.Ink;
        MenuPaint.Shadowed(c, chip.Label, box.Right + 14, SummaryInk.Center(mid, 30), 30, chip.On ? ink : Pksm.InkSoft);
    }

    /// <summary>The search plate: a dark slot with the magnifier, and what is typed or "Search".</summary>
    private static void Search(SKCanvas c, SKRect r, string query)
    {
        using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(r, 3, 3), edge);
        using (var well = new SKPaint { Color = T.Well }) c.DrawRectPx(r, well);
        using (var shade = new SKPaint { Color = PksmPaint.Mix(T.Well, SKColors.Black, 0.35f) }) c.DrawRectPx(new SKRect(r.Left, r.Top, r.Right, r.Top + 4), shade);
        var ink = query.Length > 0 ? Pksm.Ink : Pksm.InkSoft;
        var cx = r.Left + 38;
        var cy = r.MidY - 3;
        using (var glass = new SKPaint { Color = Pksm.InkSoft, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4 })
        {
            c.DrawCirclePx(cx, cy, 11, glass);
            c.DrawLinePx(cx + 8, cy + 8, cx + 17, cy + 17, glass);
        }
        var text = query.Length > 0 ? query : "Search";
        SummaryInk.Draw(c, SummaryInk.Fit(text, 32, r.Width - 100), r.Left + 74, SummaryInk.Center(r.MidY, 32), 32, ink);
    }

    /// <summary>The keys centred at the foot, each with what it does; returns their touch areas. One that goes two ways has two, its first half first.</summary>
    internal static List<(string, SKRect)> Legend(SKCanvas c, IReadOnlyList<(string Key, string Label)> keys, float centerX, float mid)
    {
        const float key = 48, size = 34, gap = 12, between = 46;
        var total = keys.Sum(k => key + gap + SummaryInk.Width(k.Label, size)) + between * (keys.Count - 1);
        var x = centerX - total / 2;
        var hits = new List<(string, SKRect)>();
        foreach (var (glyph, label) in keys)
        {
            Kit.PaintKey(c, glyph, SKRect.Create(x, mid - key / 2, key, key));
            MenuPaint.Shadowed(c, label, x + key + gap, SummaryInk.Center(mid, size), size, Pksm.Ink);
            var width = key + gap + SummaryInk.Width(label, size);
            var from = x - 16;
            if (glyph is "LR" or "◀▶" or "▲▼")
            {
                hits.Add((glyph, new SKRect(from, mid - 36, x + key / 2, mid + 36)));
                from = x + key / 2;
            }
            hits.Add((glyph, new SKRect(from, mid - 36, x + width + 16, mid + 36)));
            x += width + between;
        }
        return hits;
    }
}
