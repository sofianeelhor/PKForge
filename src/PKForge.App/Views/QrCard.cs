using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>Who a QR code carries: its name, its battle sprite and a few facts to tell it apart.</summary>
public sealed record QrSubject(string Name, SKImage? Art, IReadOnlyList<string> Facts);

/// <summary>
/// A QR code as the games' Wonder Card: a band across the top with the name and what the code holds,
/// the Pokémon on its base with its facts on the left, and the code on white paper on the right.
/// Flat fills and dark edges; every colour but the paper's comes from the theme.
/// </summary>
internal static class QrCard
{
    private const float Width = 1200, Height = 760, Shadow = 14, Band = 96, Code = 440, Quiet = 20, Foot = 104;
    private const float NameSize = 56, KindSize = 40, FactSize = 40;

    private static ColorTheme T => ColorTheme.Current;
    private static SKColor BandFill => PksmPaint.Mix(T.Rim, T.Well, 0.35f);

    public static SKRect Layout(float height) =>
        SKRect.Create((UiScale.DesignWidth - Width) / 2, MathF.Max(60, (height - Height) / 2 - 20), Width, Height);

    /// <summary>Paints the card; returns it and the legend's keys, in pixels.</summary>
    public static (SKRect Card, List<(string, SKRect)> Keys) Paint(SKCanvas c, SKImageInfo info, QrSubject who, string kind, SKImage code)
    {
        var unit = info.Width / UiScale.DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);
        using (var dim = new SKPaint { Color = MenuPaint.Outline.WithAlpha(160) })
            c.DrawRect(new SKRect(0, 0, UiScale.DesignWidth, height), dim);

        var r = Layout(height);
        using var edge = new SKPaint { Color = MenuPaint.Outline };
        c.DrawRectPx(SKRect.Create(r.Left + Shadow, r.Top + Shadow, r.Width, r.Height), edge);
        c.DrawRectPx(SKRect.Inflate(r, 6, 6), edge);
        using (var rim = new SKPaint { Color = T.Rim }) c.DrawRectPx(r, rim);
        var body = SKRect.Inflate(r, -6, -6);
        using (var fill = new SKPaint { Color = T.Well }) c.DrawRectPx(body, fill);
        using (var foot = new SKPaint { Color = MenuPaint.FootFill(T.Well) })
            c.DrawRectPx(new SKRect(body.Left, body.Bottom - Foot, body.Right, body.Bottom), foot);

        // The band: a row of stitches along its top, like a Wonder Card's.
        var band = new SKRect(body.Left, body.Top, body.Right, body.Top + Band);
        using (var paint = new SKPaint { Color = BandFill }) c.DrawRectPx(band, paint);
        using (var stitch = new SKPaint { Color = PksmPaint.Mix(BandFill, SKColors.White, 0.22f) })
            for (var x = band.Left; x < band.Right - 12; x += 28) c.DrawRectPx(new SKRect(x, band.Top, x + 12, band.Top + 6), stitch);
        c.DrawRectPx(new SKRect(band.Left, band.Bottom - 6, band.Right, band.Bottom), edge);
        var kindWidth = SummaryInk.Width(kind, KindSize);
        var name = SummaryInk.Fit(who.Name, NameSize, band.Width - kindWidth - 140);
        LevelCard.Outlined(c, name, band.Left + 38, SummaryInk.Center(band.MidY - 2, NameSize), NameSize, Pksm.Ink);
        LevelCard.Outlined(c, kind, band.Right - 38 - kindWidth, SummaryInk.Center(band.MidY - 2, KindSize), KindSize, Pksm.Ink);

        // The code on paper, right; the Pokémon and its facts, left.
        // Every module the same whole number of screen pixels, or the code shimmers and scans worse; the paper fits round it.
        // The white margin is four modules wide, as scanners need.
        var room = SKRect.Create(body.Right - 74 - Code - 2 * Quiet, band.Bottom + 34, Code + 2 * Quiet, Code + 2 * Quiet);
        var module = MathF.Max(1, MathF.Floor(room.Width * unit / (code.Width + 8)));
        var side = module * code.Width / unit;
        var quiet = 4 * module / unit;
        var at = new SKPoint(MathF.Round((room.MidX - side / 2) * unit) / unit, MathF.Round((room.MidY - side / 2) * unit) / unit);
        var paper = SKRect.Create(at.X - quiet, at.Y - quiet, side + 2 * quiet, side + 2 * quiet);
        c.DrawRectPx(SKRect.Inflate(paper, 6, 6), edge);
        using (var white = new SKPaint { Color = SKColors.White }) c.DrawRectPx(paper, white);
        c.DrawImage(code, SKRect.Create(at.X, at.Y, side, side), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));

        var midX = (body.Left + room.Left) / 2;
        var feet = band.Bottom + 370;
        MenuPaint.BattleBase(c, midX, feet, 150);
        if (who.Art is { } art) LevelCard.Sprite(c, art, midX, feet, 330, 290);
        var columns = new[] { body.Left + 60, body.Left + 330 };
        for (var i = 0; i < who.Facts.Count && i < 4; i++)
        {
            var x = columns[i % 2];
            var fact = SummaryInk.Fit(who.Facts[i], FactSize, (i % 2 == 0 ? columns[1] - columns[0] : room.Left - columns[1]) - 30);
            SummaryInk.Draw(c, fact, x, feet + 90 + i / 2 * 54, FactSize, i % 2 == 0 ? Pksm.Ink : Pksm.InkSoft);
        }

        var keys = PromptCard.Legend(c, [("B", "Close")], body.MidX, body.Bottom - Foot / 2);
        c.Restore();

        SKRect Px(SKRect x) => new(x.Left * unit, x.Top * unit, x.Right * unit, x.Bottom * unit);
        return (Px(SKRect.Inflate(r, Shadow, Shadow)), [.. keys.Select(k => (k.Item1, Px(k.Item2)))]);
    }
}
