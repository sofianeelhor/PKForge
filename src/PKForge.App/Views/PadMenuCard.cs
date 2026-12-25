using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// Every small menu and question of the app: one card with its
/// title on a plate over the top-left edge, the question in plain words, the choices on plates
/// (the cursor's slides out with the white frame and ▶), and the pad's own A and B keys at the foot.
/// </summary>
internal static class PadMenuCard
{
    private const float Pad = 28, Gap = 16, Head = 62, Foot = 92, Margin = 44, IconCap = 102;
    private const float TitleSize = 44, LabelSize = 36, DetailSize = 26, BodySize = 31, Leading = 40, PageRow = 44;

    private static ColorTheme T => ColorTheme.Current;

    private static float RowHeight(PadMenuScene s) => s.Lines.Any(l => l.Detail is { Length: > 0 }) ? 102 : 96;

    private static float CardWidth(int columns) =>
        MathF.Min(columns switch { 1 => 1000, 2 => 1440, _ => 1760 }, UiScale.DesignWidth - 2 * Margin);

    public static PadMenuHits Paint(SKCanvas c, SKImageInfo info, PadMenuScene scene)
    {
        var unit = info.Width / UiScale.DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);

        var width = CardWidth(scene.Columns);
        List<string> WrapAt(float w) => string.IsNullOrEmpty(scene.Message) ? []
            : [.. scene.Message.Split('\n').SelectMany(p => p.Length == 0 ? [""] : SummaryInk.Wrap(p, BodySize, w - 2 * Pad - 12))];
        var message = WrapAt(width);
        // A long explanation over a short list gets the wide card: fewer lines, nothing cut.
        if (message.Count > 5 && width < CardWidth(2))
        {
            width = CardWidth(2);
            message = WrapAt(width);
        }
        var rowHeight = RowHeight(scene);
        var rows = (scene.Lines.Count + scene.Columns - 1) / scene.Columns;
        // The message never pushes the choices off the screen: past what fits beside at least
        // two rows of choices, it is read in pages (a tap on it or L/R turns them).
        var frame = Margin + Head + Foot + 24;
        var fitLines = Math.Max(2, (int)((height - frame - Math.Min(rows, 2) * rowHeight - 18 - PageRow) / Leading));
        var pages = message.Count > fitLines ? (message.Count + fitLines - 1) / fitLines : 1;
        var page = Math.Clamp(scene.MessagePage, 0, pages - 1);
        if (pages > 1) message = [.. message.Skip(page * fitLines).Take(fitLines)];
        var messageHeight = message.Count == 0 ? 0 : (pages > 1 ? fitLines : message.Count) * Leading + 18 + (pages > 1 ? PageRow : 0);
        var visible = Math.Max(1, Math.Min(rows, (int)((height - frame - messageHeight) / rowHeight)));
        var cardHeight = Head + messageHeight + visible * rowHeight + Foot;
        var card = SKRect.Create((UiScale.DesignWidth - width) / 2, MathF.Max(Margin, (height - cardHeight) / 2), width, cardHeight);

        MenuPaint.CardFill(c, card, MenuPaint.FootBand);
        MenuPaint.CardRim(c, card);

        // The title on a plate over the card's top-left edge.
        var title = SummaryInk.Fit(scene.Title, TitleSize, width - 140);
        var plate = new SKRect(card.Left - 22, card.Top - 32, card.Left - 22 + SummaryInk.Width(title, TitleSize) + 90, card.Top + 34);
        MenuPaint.NamePlate(c, plate);
        MenuPaint.Shadowed(c, title, plate.Left + 34, SummaryInk.Center(plate.MidY, TitleSize), TitleSize, Pksm.Ink);

        var y = card.Top + Head;
        var messageRect = new SKRect(card.Left + Pad, y, card.Right - Pad, y + messageHeight);
        foreach (var line in message)
        {
            var heading = line.StartsWith(PadMenuScene.Heading, StringComparison.Ordinal);
            var text = SummaryInk.Fit(heading ? line[PadMenuScene.Heading.Length..] : line, BodySize, width - 2 * Pad - 12);
            var ink = heading ? T.Rim : T.Value;
            var x = card.Left + Pad + 6;
            if (SymbolArt.Split(text) is { } sign)
            {
                SymbolArt.Draw(c, sign.Sign, x + 16, y + 18, SymbolArt.Side(BodySize), ink);
                (x, text) = (x + SymbolArt.Advance(BodySize), sign.Text);
            }
            SummaryInk.Draw(c, text, x, SummaryInk.Center(y + 18, BodySize), BodySize, ink);
            y += Leading;
        }
        if (pages > 1)
        {
            PageTag(c, card, card.Top + Head + fitLines * Leading + 4, page, pages);
            y = card.Top + Head + fitLines * Leading + PageRow;
        }
        if (message.Count > 0) y += 18;

        // The choices. A cap for pictures on every plate as soon as one has a picture, so the labels line up.
        var hits = new List<(int, SKRect)>();
        var cap = scene.Lines.Any(l => l.Icon is not null || l.Glyph is { Length: > 0 }) ? IconCap : 0;
        // The cursor's plate slides out to the right: the last column reaches into the margin.
        var colWidth = (width - 2 * Pad + 14 - (scene.Columns - 1) * Gap) / scene.Columns;
        for (var i = scene.Scroll * scene.Columns; i < scene.Lines.Count && i < (scene.Scroll + visible) * scene.Columns; i++)
        {
            var r = i / scene.Columns - scene.Scroll;
            var col = i % scene.Columns;
            var row = SKRect.Create(card.Left + Pad + col * (colWidth + Gap), y + r * rowHeight, colWidth, rowHeight);
            hits.Add((i, row));
            Line(c, row, scene.Lines[i], i == scene.Cursor, cap);
        }

        // More above or below: a small arrow at the edge of the list.
        var end = y + visible * rowHeight;
        if (scene.Scroll > 0) Caret(c, card.Right - 40, y - 8, up: true);
        if (scene.Scroll + visible < rows) Caret(c, card.Right - 40, end + 2, up: false);

        // The foot: the pad's keys, centred as on the screen's own bar.
        var (choose, leave) = Legend(c, card.MidX, card.Bottom - MenuPaint.FootBand / 2, scene.Leave);

        c.Restore();
        SKRect Up(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return new PadMenuHits(Up(SKRect.Union(card, plate)), [.. hits.Select(h => (h.Item1, Up(h.Item2)))], visible, Up(choose), Up(leave),
            pages, Up(messageRect));
    }

    private static void Line(SKCanvas c, SKRect row, PadMenuLine line, bool selected, float cap)
    {
        var plate = MenuPaint.Plate(c, row, selected, cap: cap);
        if (line.Icon is { } mon && line.Mon) MonIcon(c, mon, plate);
        else if (line.Icon is { } game && line.Game) GameIcon(c, game, plate);
        else if (line.Icon is { } image) Icon(c, image, plate);
        else if (line.Glyph is { Length: > 0 } glyph) Badge(c, glyph, line.Accent ?? T.Rim, plate, selected);
        var left = plate.TextLeft;
        var max = plate.TextRight - left;
        if (line.Detail is { Length: > 0 } more)
        {
            Label(c, line.Label, left, plate.MidY - 16, max);
            MenuPaint.Shadowed(c, SummaryInk.Fit(more, DetailSize, max), left, SummaryInk.Center(plate.MidY + 21, DetailSize), DetailSize,
                selected ? Pksm.Ink : Pksm.InkSoft);
        }
        else Label(c, line.Label, left, plate.MidY, max);
    }

    /// <summary>A label shrinks a little before it is cut.</summary>
    private static void Label(SKCanvas c, string text, float x, float mid, float max)
    {
        if (SymbolArt.Split(text) is { } sign)
        {
            SymbolArt.Draw(c, sign.Sign, x + 16, mid, 32, Pksm.Ink);
            (x, max, text) = (x + 42, max - 42, sign.Text);
        }
        var size = LabelSize;
        while (size > 30 && SummaryInk.Width(text, size) > max) size -= 1;
        MenuPaint.Shadowed(c, SummaryInk.Fit(text, size, max), x, SummaryInk.Center(mid, size), size, Pksm.Ink);
    }

    /// <summary>The choice's picture in the plate's dark cap, in whole pixels when it grows.</summary>
    private static void Icon(SKCanvas c, SKImage image, MenuPaint.PlateBox plate)
    {
        var place = PixelFit.Rect(image, SKRect.Create(plate.CapMidX - 32, plate.MidY - 29, 64, 58));
        c.DrawImage(image, place, PixelFit.Sampling(image, place));
    }

    /// <summary>A game's own picture, as tall as the plate lets it be.</summary>
    private static void GameIcon(SKCanvas c, SKImage image, MenuPaint.PlateBox plate)
    {
        var side = MathF.Floor(Math.Min(76, plate.Bottom - plate.Top - 14));
        var k = side / Math.Max(image.Width, image.Height);
        c.DrawImage(image, SKRect.Create(MathF.Round(plate.CapMidX - image.Width * k / 2), MathF.Round(plate.MidY - image.Height * k / 2), image.Width * k, image.Height * k),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    }

    /// <summary>A Pokémon's box icon, as big as whole pixels let it be in the cap, standing on its floor with the games' dark shadow.</summary>
    private static void MonIcon(SKCanvas c, SKImage image, MenuPaint.PlateBox plate)
    {
        var k = Math.Clamp(MathF.Floor(Math.Min(96f / image.Width, (plate.Bottom - plate.Top + 8) / image.Height)), 1, 4);
        var w = image.Width * k;
        var h = image.Height * k;
        var place = SKRect.Create(MathF.Round(plate.CapMidX - w / 2), MathF.Round(plate.Bottom - 4 - h), w, h);
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        using (var shadow = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(MenuPaint.Outline, SKBlendMode.SrcIn) })
            c.DrawImage(image, SKRect.Create(place.Left + 4, place.Top + 4, w, h), sampling, shadow);
        c.DrawImage(image, place, sampling);
    }

    /// <summary>A coloured glyph (a save's colour, a warning) on a slanted badge in the cap.</summary>
    private static void Badge(SKCanvas c, string glyph, SKColor accent, MenuPaint.PlateBox plate, bool selected)
    {
        var box = SKRect.Create(plate.CapMidX - 26, plate.MidY - 22, 52, 44);
        using var path = MenuPaint.Quad(new(box.Left + 10, box.Top), new(box.Right, box.Top), new(box.Right - 10, box.Bottom), new(box.Left, box.Bottom));
        using (var fill = new SKPaint { Color = accent.WithAlpha(selected ? (byte)255 : (byte)220), IsAntialias = true }) c.DrawPathPx(path, fill);
        using (var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 }) c.DrawPathPx(path, edge);
        if (glyph.Length == 1 && SymbolArt.Draw(c, glyph[0], box.MidX, box.MidY, 32, Pksm.Ink)) return;
        SummaryInk.Draw(c, glyph, box.MidX, SummaryInk.Center(box.MidY, DetailSize), DetailSize, Pksm.Ink, align: SKTextAlign.Center);
    }

    /// <summary>Which page of a long message, and that there is more: a slanted tag with carets.</summary>
    private static void PageTag(SKCanvas c, SKRect card, float top, int page, int pages)
    {
        var tag = $"Page {page + 1} / {pages}";
        var width = SummaryInk.Width(tag, DetailSize) + 120;
        var box = SKRect.Create(card.Right - Pad - width, top, width, 38);
        using (var path = MenuPaint.Quad(new(box.Left + 10, box.Top), new(box.Right, box.Top), new(box.Right - 10, box.Bottom), new(box.Left, box.Bottom)))
        {
            using (var fill = new SKPaint { Color = T.CardRow, IsAntialias = true }) c.DrawPathPx(path, fill);
            using var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            c.DrawPathPx(path, edge);
        }
        SummaryInk.Draw(c, tag, box.MidX, SummaryInk.Center(box.MidY, DetailSize), DetailSize, T.Value, align: SKTextAlign.Center);
        if (page > 0) Pointer(c, box.Left + 30, box.MidY, -1);
        if (page < pages - 1) Pointer(c, box.Right - 30, box.MidY, 1);
        SummaryInk.Draw(c, SummaryInk.Fit("L / R or tap the text", DetailSize, box.Left - card.Left - Pad - 36), card.Left + Pad + 6,
            SummaryInk.Center(box.MidY, DetailSize), DetailSize, T.SubInk);
    }

    private static void Pointer(SKCanvas c, float x, float mid, int direction)
    {
        using var path = MenuPaint.Quad(new(x - 6 * direction, mid - 9), new(x + 6 * direction, mid), new(x + 6 * direction, mid), new(x - 6 * direction, mid + 9));
        using var paint = new SKPaint { Color = T.Rim, IsAntialias = true };
        c.DrawPathPx(path, paint);
    }

    private static void Caret(SKCanvas c, float x, float y, bool up)
    {
        var d = up ? -1f : 1f;
        using var path = MenuPaint.Quad(new(x - 12, y - d * 6), new(x + 12, y - d * 6), new(x, y + d * 8), new(x, y + d * 8));
        using var paint = new SKPaint { Color = T.Rim, IsAntialias = true };
        c.DrawPathPx(path, paint);
    }

    /// <summary>A Choose and B Back (or Cancel, Close), with the screen bar's own keys; returns their touch areas.</summary>
    private static (SKRect Choose, SKRect Leave) Legend(SKCanvas c, float centerX, float mid, string leave)
    {
        const float key = 48, size = 34, gap = 12, between = 50;
        var choose = SummaryInk.Width("Choose", size);
        var x = centerX - (2 * (key + gap) + choose + between + SummaryInk.Width(leave, size)) / 2;

        SKRect Prompt(string glyph, string label, float left)
        {
            Kit.PaintKey(c, glyph, SKRect.Create(left, mid - key / 2, key, key));
            MenuPaint.Shadowed(c, label, left + key + gap, SummaryInk.Center(mid, size), size, Pksm.Ink);
            return new SKRect(left - 16, mid - 36, left + key + gap + SummaryInk.Width(label, size) + 16, mid + 36);
        }
        return (Prompt("A", "Choose", x), Prompt("B", leave, x + key + gap + choose + between));
    }
}
