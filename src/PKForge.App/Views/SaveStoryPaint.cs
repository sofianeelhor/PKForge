using PKForge.Chrome;
using SkiaSharp;


namespace PKForge.App.Views;

/// <summary>
/// What Save data shows below: the open game's banner and logo, then the save's story
/// (badges, when the adventure started, the Hall of Fame, the last save, the restore points)
/// and, small, the file it lives in. A line the game does not keep is left out.
/// </summary>
/// <param name="HallOfFame">Null when the game keeps no such date; "" when it has not happened yet.</param>
internal sealed record SaveStory(
    SKImage? Hero, SKImage? Logo, string GameLabel,
    int BadgesGot, int BadgesTotal,
    string? Started, string? HallOfFame, string? LastSaved,
    int? RestorePoints, string Emulator, string FileName);

internal static class SaveStoryPaint
{
    // Laid out on a 1240-wide screen, scaled to the rect it is given.
    private const float Width = 1240;
    private static ColorTheme T => ColorTheme.Current;

    public static void Paint(SKCanvas c, SKRect r, SaveStory s)
    {
        var k = r.Width / Width;
        c.Save();
        c.Translate(r.Left, r.Top);
        c.Scale(k);
        var height = r.Height / k;

        var y = Banner(c, s);
        var left = 70f;
        var right = Width - 70;

        if (s.BadgesTotal > 0)
        {
            Badges(c, new SKRect(left, y, right, y + 92), s.BadgesGot, s.BadgesTotal);
            y += 102;
        }

        var facts = new List<(string Label, string Value, bool Gold, bool Dim)>();
        if (s.Started is { } started) facts.Add(("Started", started, false, false));
        if (s.HallOfFame is { } fame) facts.Add(("Hall of Fame", fame.Length > 0 ? fame : "Not yet", false, fame.Length == 0));
        if (s.LastSaved is { } last) facts.Add(("Last saved", last, false, false));
        if (s.RestorePoints is { } points) facts.Add(("Restore points", points.ToString(System.Globalization.CultureInfo.InvariantCulture), true, false));
        var half = (right - left - 20) / 2;
        for (var i = 0; i < facts.Count; i++)
        {
            var (label, value, gold, dim) = facts[i];
            // An odd last fact takes the whole row.
            var whole = i == facts.Count - 1 && i % 2 == 0;
            var x0 = whole || i % 2 == 0 ? left : left + half + 20;
            var x1 = whole ? right : x0 + half;
            Fact(c, new SKRect(x0, y, x1, y + 92), label, value, gold, dim);
            if (i % 2 == 1 || whole) y += 102;
        }

        // Where the file lives, small: the emulator, then the file's name.
        y += 34;
        if (y < height - 20)
        {
            var x = left + 14;
            x += SummaryInk.Draw(c, s.Emulator, x, SummaryInk.Center(y, 32), 32, Pksm.Ink) + 18;
            var name = SummaryInk.Fit(s.FileName, 32, right - x);
            SummaryInk.Draw(c, name, x, SummaryInk.Center(y, 32), 32, PksmPaint.Mix(Pksm.InkSoft, T.Well, 0.3f));
        }
        c.Restore();
    }

    /// <summary>The game's banner in a slanted band, its logo on the right; the logo alone on the grid when there is no banner.</summary>
    private static float Banner(SKCanvas c, SaveStory s)
    {
        using var band = MenuPaint.Quad(new(0, 40), new(Width, 0), new(Width, 330), new(0, 400));
        if (s.Hero is { } hero)
        {
            c.Save();
            c.ClipPath(band, antialias: true);
            var scale = Math.Max(Width / hero.Width, 410f / hero.Height);
            var w = hero.Width * scale;
            var h = hero.Height * scale;
            c.DrawImage(hero, SKRect.Create((Width - w) / 2, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            c.Restore();
            using var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 6 };
            c.DrawLinePx(0, 40, Width, 0, edge);
            c.DrawLinePx(0, 400, Width, 330, edge);
            using var shine = new SKPaint { Color = Pksm.Ink, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            c.DrawLinePx(0, 404, Width, 334, shine);
        }

        var center = s.Hero is null ? new SKPoint(Width / 2, 200) : new SKPoint(860, 200);
        if (s.Logo is { } logo)
        {
            var fit = Math.Min(520f / logo.Width, 230f / logo.Height);
            var w = logo.Width * fit;
            var h = logo.Height * fit;
            c.DrawImage(logo, SKRect.Create(center.X - w / 2, center.Y - h / 2, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        else
        {
            var title = SummaryInk.Fit(s.GameLabel, 64, 900);
            LevelCard.Outlined(c, title, center.X - SummaryInk.Width(title, 64) / 2, SummaryInk.Center(center.Y, 64), 64, Pksm.Ink);
        }
        return 460;
    }

    /// <summary>One slanted pip per badge, gold when earned, and the count on the right.</summary>
    private static void Badges(SKCanvas c, SKRect r, int got, int total)
    {
        var plate = MenuPaint.Plate(c, r, selected: false, cap: 230);
        Label(c, plate, "Badges");
        var count = $"{got}/{total}";
        var countX = plate.Right - 20 - MenuPaint.Slant;
        var cy = (plate.Top + plate.Bottom) / 2;
        LevelCard.Outlined(c, count, countX - SummaryInk.Width(count, 44), SummaryInk.Center(cy, 44), 44, Pksm.Ink);
        var room = countX - SummaryInk.Width(count, 44) - 24 - (plate.Left + plate.Cap + 10);
        var gap = total > 8 ? 8f : 14f;
        var pw = Math.Min(total > 8 ? 36f : 56f, (room - gap * (total - 1)) / total);
        var ph = 40f;
        for (var i = 0; i < total; i++)
        {
            var px = plate.Left + plate.Cap + 10 + i * (pw + gap);
            var top = cy - ph / 2;
            using var pip = MenuPaint.Quad(new(px + 8, top), new(px + pw, top), new(px + pw - 8, top + ph), new(px, top + ph));
            using (var fill = new SKPaint { Color = i < got ? MenuPaint.Gold : PksmPaint.Mix(T.Well, T.Shadow, 0.45f), IsAntialias = true }) c.DrawPathPx(pip, fill);
            using (var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 }) c.DrawPathPx(pip, edge);
        }
    }

    private static void Fact(SKCanvas c, SKRect r, string label, string value, bool gold, bool dim)
    {
        var cap = SummaryInk.Width(label, 32) + 60;
        MenuPaint.PlateBox plate;
        if (gold)
        {
            plate = GoldPlate(c, r, cap);
            Label(c, plate, label, PksmPaint.Mix(MenuPaint.Gold, SKColors.White, 0.5f));
        }
        else
        {
            plate = MenuPaint.Plate(c, r, selected: false, cap: cap);
            Label(c, plate, label);
        }
        var x = plate.Left + plate.Cap + 6;
        var room = plate.Right - MenuPaint.Slant - 14 - x;
        var size = 42f;
        while (size > 28 && SummaryInk.Width(value, size) > room) size -= 2;
        var cy = (plate.Top + plate.Bottom) / 2;
        if (gold) SummaryInk.Draw(c, value, x, SummaryInk.Center(cy, size), size, MenuPaint.Outline);
        else if (dim) SummaryInk.Draw(c, value, x, SummaryInk.Center(cy, size), size, PksmPaint.Mix(Pksm.Ink, T.CardRow, 0.3f));
        else LevelCard.Outlined(c, value, x, SummaryInk.Center(cy, size), size, Pksm.Ink);
    }

    private static void Label(SKCanvas c, MenuPaint.PlateBox plate, string label, SKColor? color = null)
    {
        var cy = (plate.Top + plate.Bottom) / 2;
        var x = plate.Left + (plate.Cap - MenuPaint.Slant) / 2;
        SummaryInk.Draw(c, label, x - SummaryInk.Width(label, 32) / 2, SummaryInk.Center(cy, 32), 32, color ?? Pksm.InkSoft);
    }

    /// <summary>The plate in gold, for the one number PKForge itself keeps.</summary>
    private static MenuPaint.PlateBox GoldPlate(SKCanvas c, SKRect r, float cap)
    {
        var x0 = r.Left + 10;
        var x1 = r.Right - 30;
        var top = r.Top + 4;
        var bottom = r.Bottom - 6;
        var cy = (top + bottom) / 2;
        using var plate = MenuPaint.Quad(new(x0, top), new(x1, top), new(x1 - MenuPaint.Slant, bottom), new(x0, bottom));
        using (var fill = new SKPaint { Color = PksmPaint.Mix(MenuPaint.Gold, SKColors.Black, 0.12f), IsAntialias = true }) c.DrawPathPx(plate, fill);
        using (var upper = MenuPaint.Quad(new(x0, top), new(x1, top), new(x1 - MenuPaint.Slant / 2, cy), new(x0, cy)))
        using (var fill = new SKPaint { Color = MenuPaint.Gold, IsAntialias = true }) c.DrawPathPx(upper, fill);
        using (var cell = MenuPaint.Quad(new(x0, top), new(x0 + cap, top), new(x0 + cap - MenuPaint.Slant, bottom), new(x0, bottom)))
        using (var fill = new SKPaint { Color = PksmPaint.Mix(T.Well, T.Shadow, 0.45f), IsAntialias = true }) c.DrawPathPx(cell, fill);
        using var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
        c.DrawLinePx(x0 + cap, top, x0 + cap - MenuPaint.Slant, bottom, edge);
        c.DrawPathPx(plate, edge);
        return new MenuPaint.PlateBox(x0, x1, top, bottom, cap);
    }
}
