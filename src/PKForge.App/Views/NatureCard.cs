using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The nature picker's card, as the newer games show a Pokémon's stats: the Pokémon
/// with its name on the card's edge, then the stats' hexagon. The highlighted nature's shape
/// is filled, the current one dashed behind it; the stat it raises is red with ▲, the one it
/// lowers blue with ▼.
/// </summary>
internal static class NatureCard
{
    // Clockwise from the top, as the hexagon reads: HP, Attack, Defense, Speed, Sp. Def, Sp. Atk (display indices).
    private static readonly int[] Order = [0, 1, 2, 5, 4, 3];
    private static readonly string[] Names = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed"];

    private static ColorTheme T => ColorTheme.Current;
    private static SKColor Up => PickerCard.StatUp;
    private static SKColor Down => PickerCard.StatDown;

    public static void Paint(SKCanvas c, SKRect r, NatureStatPreview preview, int nature, string? note, ISpriteService? sprites, Action redraw, bool bare = false)
    {
        if (!bare)
        {
            using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(r, 3, 3), edge);
            using (var fill = new SKPaint { Color = PksmPaint.Mix(T.CardFill, T.CardRow, 0.3f) }) c.DrawRectPx(r, fill);
        }

        // The wall and the Pokémon before it; on a save's page its panel is the wall.
        var wall = new SKRect(r.Left, r.Top, r.Right, r.Top + MathF.Min(250, r.Height * 0.32f));
        if (!bare) Wall(c, wall);
        if (preview.Look is { } look && sprites is not null) Pokemon(c, wall, look, sprites, redraw);

        // The name on the card's edge, its level on the right.
        var name = preview.Name ?? "";
        if (name.Length > 0)
        {
            var shiny = preview.Look?.Shiny == true;
            var plate = new SKRect(r.Left - 16, r.Top - 30, r.Left - 16 + SummaryInk.Width(name, 40) + (shiny ? 120 : 84), r.Top + 30);
            if (!bare) MenuPaint.NamePlate(c, plate);
            MenuPaint.Shadowed(c, name, plate.Left + 32, SummaryInk.Center(plate.MidY, 40), 40, Pksm.Ink);
            if (shiny)
            {
                var at = new SKPoint(plate.Right - 52, plate.MidY);
                SearchListPaint.PaintStar(c, at, 18, MenuPaint.Outline);
                SearchListPaint.PaintStar(c, at, 14, MenuPaint.Gold);
            }
        }
        if (preview.Level > 0)
            MenuPaint.Shadowed(c, $"Lv. {preview.Level}", r.Right - 22, SummaryInk.Center(r.Top, 34), 34, Pksm.Ink, SKTextAlign.Right);

        // Below the hexagon: a mint that holds the stats, or what made-up numbers assume (a Pokémon not made yet).
        var foot = note ?? Basis(preview.Basis);
        var bottom = r.Bottom;
        if (foot.Length > 0)
        {
            bottom -= 44;
            MenuPaint.Shadowed(c, SummaryInk.Fit(foot, 26, r.Width - 40), r.MidX, SummaryInk.Center(r.Bottom - 26, 26), 26,
                note is null ? Pksm.InkSoft : MenuPaint.Gold, SKTextAlign.Center);
        }
        Hexagon(c, new SKRect(r.Left, wall.Bottom, r.Right, bottom), preview, nature);
    }

    // "Lv.50 · 31 IVs · 0 EVs": the level is on the edge already. A real Pokémon's own numbers need no note.
    private static string Basis(string basis)
    {
        var rest = basis.StartsWith("Lv.", StringComparison.Ordinal) && basis.IndexOf('·') is var dot and > 0 ? basis[(dot + 1)..].Trim() : basis;
        if (rest.StartsWith("its ", StringComparison.Ordinal) || rest.StartsWith("edited ", StringComparison.Ordinal)) return "";
        rest = rest.Replace(" \u00b7 vs neutral", "", StringComparison.Ordinal);
        return rest.Length > 0 ? char.ToUpperInvariant(rest[0]) + rest[1..] : rest;
    }

    internal static void Wall(SKCanvas c, SKRect wall)
    {
        using (var fill = new SKPaint { Color = PksmPaint.Mix(T.CardFill, T.Rim, 0.12f) }) c.DrawRectPx(wall, fill);
        using (var line = new SKPaint { Color = PksmPaint.Mix(T.CardFill, T.Rim, 0.2f) })
        {
            for (var x = wall.Left + 40; x < wall.Right; x += 40) c.DrawRectPx(new SKRect(x, wall.Top, x + 2, wall.Bottom), line);
            for (var y = wall.Bottom - 40; y > wall.Top; y -= 40) c.DrawRectPx(new SKRect(wall.Left, y, wall.Right, y + 2), line);
        }
        using var edge = new SKPaint { Color = MenuPaint.Outline };
        c.DrawRectPx(new SKRect(wall.Left, wall.Bottom - 2, wall.Right, wall.Bottom + 2), edge);
    }

    internal static void Pokemon(SKCanvas c, SKRect wall, SpriteLook look, ISpriteService sprites, Action redraw)
    {
        if (!sprites.TryGetShowdownFront(look, redraw, out var sprite)) return;
        sprite ??= sprites.GetSprite(look);
        if (sprite is null) { sprites.Warm(look, redraw); return; }
        var feet = wall.Bottom - 14;
        var midX = wall.MidX;
        var k = Math.Clamp(MathF.Floor(MathF.Min(wall.Width * 0.5f / sprite.Width, (feet - wall.Top - 16) / sprite.Height)), 1, 3);
        var (w, h) = (sprite.Width * k, sprite.Height * k);
        c.DrawImage(SpriteImages.Of(sprite), SKRect.Create(midX - w / 2, feet + 6 - h, w, h),
            new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
    }

    private static void Hexagon(SKCanvas c, SKRect area, NatureStatPreview preview, int nature) =>
        Hexagon(c, area, preview.Current, preview.StatsFor(nature), nature);

    /// <summary>
    /// The stats' hexagon on its own: <paramref name="next"/> filled, <paramref name="now"/> dashed behind it
    /// when they differ, and the stats <paramref name="nature"/> raises and lowers marked (none for -1).
    /// </summary>
    internal static void Hexagon(SKCanvas c, SKRect area, IReadOnlyList<int> now, IReadOnlyList<int> next, int nature)
    {
        // Room for a name over each top corner and a number under each bottom one.
        const float reach = 48;
        var radius = MathF.Min((area.Width / 2 - 150) / 0.866f, area.Height / 2 - reach - 40);
        if (radius < 40) return;
        var center = new SKPoint(area.MidX, area.MidY - 2);
        SKPoint At(int corner, float distance)
        {
            var angle = -MathF.PI / 2 + corner * MathF.PI / 3;
            return new SKPoint(center.X + distance * MathF.Cos(angle), center.Y + distance * MathF.Sin(angle));
        }
        SKPath Shape(Func<int, float> distance)
        {
            var path = new SKPath();
            path.MoveTo(At(0, distance(0)));
            for (var i = 1; i < 6; i++) path.LineTo(At(i, distance(i)));
            path.Close();
            return path;
        }

        // The rings, the spokes, the rim.
        (float Scale, SKColor Color)[] rings = [(1, T.CardRow), (2 / 3f, PksmPaint.Mix(T.CardFill, T.CardRow, 0.55f)), (1 / 3f, T.CardRow)];
        foreach (var (scale, color) in rings)
        {
            using var ring = Shape(_ => radius * scale);
            using var paint = new SKPaint { Color = color, IsAntialias = true };
            c.DrawPathPx(ring, paint);
        }
        using (var spoke = new SKPaint { Color = PksmPaint.Mix(T.CardFill, T.Rim, 0.3f), StrokeWidth = 2, IsAntialias = true })
            for (var i = 0; i < 6; i++) c.DrawLine(center, At(i, radius), spoke);
        using (var rim = Shape(_ => radius))
        using (var edge = new SKPaint { Color = MenuPaint.Outline, Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = true })
            c.DrawPathPx(rim, edge);

        // Both shapes on one scale, the biggest stat near the rim.
        var top = Enumerable.Range(0, 6).Max(i => Math.Max(now[i], next[i]));
        var scaleTo = MathF.Max(1, top * 1.12f);
        float Of(IReadOnlyList<int> stats, int corner) => radius * Math.Clamp(stats[Order[corner]] / scaleTo, 0.08f, 1f);

        using (var shape = Shape(i => Of(next, i)))
        {
            using (var fill = new SKPaint { Color = T.Cyan.WithAlpha(T.Light ? (byte)90 : (byte)150), IsAntialias = true }) c.DrawPathPx(shape, fill);
            using var edge = new SKPaint
            {
                Color = T.Light ? PksmPaint.Mix(T.Cyan, SKColors.Black, 0.2f) : PksmPaint.Mix(T.Cyan, SKColors.White, 0.4f),
                Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = true,
            };
            c.DrawPathPx(shape, edge);
        }
        if (Enumerable.Range(0, 6).Any(i => now[i] != next[i]))
        {
            using var before = Shape(i => Of(now, i));
            using var dash = SKPathEffect.CreateDash([10, 8], 0);
            using var pen = new SKPaint { Color = T.Light ? MenuPaint.Outline : SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 3, IsAntialias = true, PathEffect = dash };
            c.DrawPath(before, pen);
        }

        // Each stat at its corner: its name, its number; the one the nature raises red with ▲, the one it lowers blue
        // with ▼ (even when a mint keeps the numbers).
        for (var i = 0; i < 6; i++)
        {
            var stat = Order[i];
            // Top and bottom names sit centred past their corner; the side ones lean away from the rim.
            var corner = At(i, radius);
            var side = i is 1 or 2 ? 1 : i is 4 or 5 ? -1 : 0;
            var p = side == 0 ? At(i, radius + reach) : new SKPoint(corner.X + side * 20, corner.Y);
            var raised = NatureFacts.Raised(nature) == stat;
            var lowered = NatureFacts.Lowered(nature) == stat;
            var color = raised ? Up : lowered ? Down : Pksm.Ink;
            var label = Names[stat];
            var marked = raised || lowered;
            var width = SummaryInk.Width(label, 30) + (marked ? 30 : 0);
            var value = next[stat].ToString();
            var left = side switch { 1 => p.X, -1 => p.X - width, _ => p.X - width / 2 };
            var x = left;
            if (marked)
            {
                PickerCard.StatArrow(c, new SKPoint(x + 10, p.Y - 16), raised, color);
                x += 30;
            }
            MenuPaint.Shadowed(c, label, x, SummaryInk.Center(p.Y - 16, 30), 30, color);
            var valueX = side switch { 1 => x, -1 => p.X, _ => p.X };
            MenuPaint.Shadowed(c, value, valueX, SummaryInk.Center(p.Y + 18, 32), 32, color,
                side switch { 1 => SKTextAlign.Left, -1 => SKTextAlign.Right, _ => SKTextAlign.Center });
        }
    }
}
