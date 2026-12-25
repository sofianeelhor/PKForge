using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What the byte editor shows: the bytes, the cursor and the staged changes.</summary>
internal sealed record HexScene(byte[] Bytes, IReadOnlyDictionary<int, byte> Edits, int Offset, int PageBase);

/// <summary>Where the byte editor's parts landed, in pixels.</summary>
internal sealed record HexHits(SKRect Jump, IReadOnlyList<(int Offset, SKRect Cell)> Cells, int Rows);

/// <summary>
/// The byte editor in the app's look: the card with its "Bytes" plate, the Jump plate and the
/// size, page and changes on tags; in a dark well, the column header, the offsets, sixteen bytes a
/// row and their characters. Zero bytes are dimmed so the real values stand out, staged ones are
/// green, and the cursor is a gold tag whose row, offset and column light up.
/// </summary>
internal static class HexPaint
{
    public const int Columns = 16;
    public const float DesignWidth = 1892;
    private const float RowHeight = 56, CellWidth = 66, CharWidth = 28, ByteSize = 40, CharSize = 34, HeadSize = 36, TagSize = 32;

    private static ColorTheme T => ColorTheme.Current;

    public static HexHits Paint(SKCanvas c, SKImageInfo info, HexScene s)
    {
        var unit = info.Width / DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);

        var card = new SKRect(12, 56, DesignWidth - 12, height - 10);
        MenuPaint.CardFill(c, card);
        MenuPaint.CardRim(c, card);
        var plate = new SKRect(card.Left - 6, card.Top - 44, card.Left - 6 + SummaryInk.Width("Bytes", 44) + 90, card.Top + 22);
        MenuPaint.NamePlate(c, plate);
        MenuPaint.Shadowed(c, "Bytes", plate.Left + 34, SummaryInk.Center(plate.MidY, 44), 44, Pksm.Ink);

        // The Jump plate: the Y key and the offset to go to.
        var jump = new SKRect(plate.Right + 24, card.Top - 40, plate.Right + 24 + 400, card.Top + 16);
        using (var path = MenuPaint.Quad(new(jump.Left + 16, jump.Top), new(jump.Right, jump.Top), new(jump.Right - 16, jump.Bottom), new(jump.Left, jump.Bottom)))
        {
            using (var fill = new SKPaint { Color = MenuPaint.FootFill(T.CardFill), IsAntialias = true }) c.DrawPathPx(path, fill);
            using var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            c.DrawPathPx(path, edge);
        }
        Kit.PaintKey(c, "-", SKRect.Create(jump.Left + 22, jump.MidY - 22, 44, 44));
        SummaryInk.Draw(c, "Jump to", jump.Left + 82, SummaryInk.Center(jump.MidY, TagSize), TagSize, Pksm.InkSoft);
        var field = new SKRect(jump.Left + 218, jump.Top + 10, jump.Right - 32, jump.Bottom - 10);
        using (var well = new SKPaint { Color = T.Well }) c.DrawRectPx(field, well);
        var at = $"0x{s.Offset:X}";
        SummaryInk.Draw(c, at, field.MidX - SummaryInk.Width(at, 34) / 2, SummaryInk.Center(field.MidY, 34), 34, MenuPaint.Gold);

        // The tags on the right: how big, which page, how many changed.
        var rowsFit = 1;
        var wellRect = new SKRect(card.Left + 30, card.Top + 50, card.Right - 30, card.Bottom - 24);
        var top = wellRect.Top + 70;
        rowsFit = Math.Max(1, (int)((wellRect.Bottom - top) / RowHeight));
        var pageSize = rowsFit * Columns;
        var pages = Math.Max(1, (s.Bytes.Length + pageSize - 1) / pageSize);
        var x = card.Right - 18;
        if (s.Edits.Count > 0) x = Tag(c, x, card.Top - 36, $"{s.Edits.Count} changed", gold: true);
        x = Tag(c, x, card.Top - 36, $"Page {s.Offset / pageSize + 1} / {pages}", gold: false);
        Tag(c, x, card.Top - 36, $"{s.Bytes.Length:N0} bytes", gold: false);

        // The well: header, offsets, bytes, characters.
        using (var well = new SKPaint { Color = T.Well }) c.DrawRectPx(wellRect, well);
        var gx = wellRect.Left + 30;
        var hx = wellRect.Left + 220;
        var ax = hx + Columns * CellWidth + 40;
        var curRow = (s.Offset - s.PageBase) / Columns;
        var curCol = s.Offset % Columns;
        var zero = PksmPaint.Mix(Pksm.InkSoft, T.Well, 0.5f);
        SummaryInk.Draw(c, "Offset", gx, SummaryInk.Center(wellRect.Top + 36, 30), 30, zero);
        for (var col = 0; col < Columns; col++)
        {
            var label = col.ToString("X");
            var cx = hx + col * CellWidth + CellWidth / 2;
            SummaryInk.Draw(c, label, cx - SummaryInk.Width(label, HeadSize) / 2, SummaryInk.Center(wellRect.Top + 36, HeadSize), HeadSize, col == curCol ? MenuPaint.Gold : T.Rim);
        }

        var cells = new List<(int, SKRect)>();
        using var band = new SKPaint { Color = PksmPaint.Mix(T.Well, T.Rim, 0.05f) };
        using var lit = new SKPaint { Color = PksmPaint.Mix(T.Well, T.Rim, 0.2f) };
        for (var row = 0; row < rowsFit; row++)
        {
            var rowOffset = s.PageBase + row * Columns;
            if (rowOffset >= s.Bytes.Length) break;
            var rowRect = new SKRect(wellRect.Left, top + row * RowHeight, wellRect.Right, top + (row + 1) * RowHeight);
            if (row == curRow) c.DrawRectPx(rowRect, lit);
            else if (row % 2 == 1) c.DrawRectPx(rowRect, band);
            var mid = rowRect.MidY;
            SummaryInk.Draw(c, rowOffset.ToString(rowOffset > 0xFFFFF ? "X6" : "X5"), gx, SummaryInk.Center(mid, ByteSize), ByteSize, row == curRow ? MenuPaint.Gold : Pksm.InkSoft);
            for (var col = 0; col < Columns; col++)
            {
                var offset = rowOffset + col;
                if (offset >= s.Bytes.Length) break;
                var edited = s.Edits.TryGetValue(offset, out var staged);
                var value = edited ? staged : s.Bytes[offset];
                var cx = hx + col * CellWidth + CellWidth / 2;
                var text = value.ToString("X2");
                var tw = SummaryInk.Width(text, ByteSize);
                if (offset == s.Offset)
                {
                    using var tag = MenuPaint.Quad(new(cx - 30, mid - 26), new(cx + 34, mid - 26), new(cx + 30, mid + 26), new(cx - 34, mid + 26));
                    using (var gold = new SKPaint { Color = MenuPaint.Gold, IsAntialias = true }) c.DrawPathPx(tag, gold);
                    using (var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 }) c.DrawPathPx(tag, edge);
                    SummaryInk.Draw(c, text, cx - tw / 2, SummaryInk.Center(mid + 1, ByteSize), ByteSize, MenuPaint.Outline);
                }
                else
                {
                    SummaryInk.Draw(c, text, cx - tw / 2, SummaryInk.Center(mid, ByteSize), ByteSize, edited ? Pksm.Legal : value == 0 ? zero : Pksm.Ink);
                }
                cells.Add((offset, new SKRect(cx - CellWidth / 2, rowRect.Top, cx + CellWidth / 2, rowRect.Bottom)));

                var ch = value is >= 0x20 and < 0x7F ? ((char)value).ToString() : "·";
                var acx = ax + col * CharWidth + CharWidth / 2;
                if (offset == s.Offset)
                    using (var ring = new SKPaint { Color = MenuPaint.Gold, Style = SKPaintStyle.Stroke, StrokeWidth = 3 })
                        c.DrawRectPx(new SKRect(acx - 14, mid - 22, acx + 14, mid + 22), ring);
                SummaryInk.Draw(c, ch, acx - SummaryInk.Width(ch, CharSize) / 2, SummaryInk.Center(mid, CharSize), CharSize,
                    edited ? Pksm.Legal : ch == "·" ? zero : Pksm.InkSoft);
            }
        }
        c.Restore();

        SKRect Px(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return new HexHits(Px(jump), [.. cells.Select(h => (h.Item1, Px(h.Item2)))], rowsFit);
    }

    /// <summary>A slanted tag ending at <paramref name="right"/>; returns where the next one ends.</summary>
    private static float Tag(SKCanvas c, float right, float top, string text, bool gold)
    {
        var w = SummaryInk.Width(text, TagSize) + 56;
        using var path = MenuPaint.Quad(new(right - w + 14, top), new(right, top), new(right - 14, top + 48), new(right - w, top + 48));
        using (var fill = new SKPaint { Color = gold ? MenuPaint.Gold : MenuPaint.FootFill(T.CardFill), IsAntialias = true }) c.DrawPathPx(path, fill);
        using (var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 }) c.DrawPathPx(path, edge);
        SummaryInk.Draw(c, text, right - w / 2 - SummaryInk.Width(text, TagSize) / 2, SummaryInk.Center(top + 24, TagSize), TagSize, gold ? MenuPaint.Outline : Pksm.Ink);
        return right - w - 14;
    }

    /// <summary>The lower screen: the byte under the cursor, read every way, and the staged changes.</summary>
    public static void PaintLower(SKCanvas c, SKRect r, HexScene s)
    {
        var card = new SKRect(r.Left, r.Top + 10, r.Right, r.Bottom);
        MenuPaint.CardFill(c, card);
        MenuPaint.CardRim(c, card);
        var title = $"Byte 0x{s.Offset:X}";
        var plate = new SKRect(card.Left - 6, card.Top - 36, card.Left - 6 + SummaryInk.Width(title, 36) + 80, card.Top + 20);
        MenuPaint.NamePlate(c, plate);
        MenuPaint.Shadowed(c, title, plate.Left + 30, SummaryInk.Center(plate.MidY, 36), 36, Pksm.Ink);

        byte At(int o) => s.Edits.TryGetValue(o, out var v) ? v : s.Bytes[o];
        var value = At(s.Offset);
        var big = value.ToString("X2");
        LevelCard.Outlined(c, big, card.MidX - SummaryInk.Width(big, 110) / 2, SummaryInk.Center(card.Top + 110, 110), 110, MenuPaint.Gold);

        var left = card.Left + 50;
        var right = card.Right - 50;
        var y = card.Top + 200f;
        void Fact(string label, string text)
        {
            SummaryInk.Draw(c, label, left, SummaryInk.Center(y, 28), 28, Pksm.InkSoft);
            SummaryInk.Draw(c, text, right - SummaryInk.Width(text, 30), SummaryInk.Center(y, 30), 30, Pksm.Ink);
            y += 42;
        }
        Fact("Decimal", value.ToString());
        Fact("Signed", ((sbyte)value).ToString());
        if (value is >= 0x20 and < 0x7F) Fact("Character", ((char)value).ToString());
        if (s.Offset + 1 < s.Bytes.Length) Fact("16-bit", (At(s.Offset) | At(s.Offset + 1) << 8).ToString());
        if (s.Offset + 3 < s.Bytes.Length) Fact("32-bit", ((uint)(At(s.Offset) | At(s.Offset + 1) << 8 | At(s.Offset + 2) << 16 | At(s.Offset + 3) << 24)).ToString());

        // The eight bits, lit when set.
        y += 12;
        SummaryInk.Draw(c, "Bits", left, SummaryInk.Center(y, 28), 28, Pksm.InkSoft);
        var bw = (right - left - 170) / 8;
        for (var i = 0; i < 8; i++)
        {
            var on = (value >> (7 - i) & 1) == 1;
            var x0 = left + 170 + i * bw;
            using var cell = MenuPaint.Quad(new(x0 + 6, y - 20), new(x0 + bw - 2, y - 20), new(x0 + bw - 8, y + 20), new(x0, y + 20));
            using (var fill = new SKPaint { Color = on ? MenuPaint.Gold : PksmPaint.Mix(T.CardFill, T.Rim, 0.2f), IsAntialias = true }) c.DrawPathPx(cell, fill);
            using (var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 }) c.DrawPathPx(cell, edge);
            var b = on ? "1" : "0";
            SummaryInk.Draw(c, b, x0 + bw / 2 - 2 - SummaryInk.Width(b, 28) / 2, SummaryInk.Center(y, 28), 28, on ? MenuPaint.Outline : Pksm.InkSoft);
        }

        // The staged changes, old value to new.
        if (s.Edits.Count == 0) return;
        y += 62;
        SummaryInk.Draw(c, "Changed", left, SummaryInk.Center(y, 28), 28, Pksm.InkSoft);
        y += 44;
        foreach (var (offset, now) in s.Edits)
        {
            if (y > card.Bottom - 24) break;
            SummaryInk.Draw(c, $"0x{offset:X}", left + 30, SummaryInk.Center(y, 28), 28, Pksm.Ink);
            var was = s.Bytes[offset].ToString("X2");
            SummaryInk.Draw(c, was, card.MidX - 60, SummaryInk.Center(y, 28), 28, PksmPaint.Mix(Pksm.InkSoft, T.CardFill, 0.4f));
            SummaryInk.Draw(c, "→", card.MidX, SummaryInk.Center(y, 28), 28, Pksm.InkSoft);
            SummaryInk.Draw(c, now.ToString("X2"), card.MidX + 50, SummaryInk.Center(y, 28), 28, Pksm.Legal);
            y += 38;
        }
    }
}
