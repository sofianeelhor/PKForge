using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The poster before it has its other half, at the right of a box: whoever was picked stands in the left one, and
/// the empty one says that the other is to be chosen.
/// </summary>
internal static class CompareLeaf
{
    private static readonly (float, float, float, int)[] Bands = [(22, 44, 1.2f, 0), (76, 9, 0.9f, 0), (96, 38, 1.05f, 1), (144, 9, 0.8f, 1), (162, 40, 1, 0)];

    /// <summary>Paints it from the middle to the page's right edge, over where the card and the right wheel are. False: nobody waits.</summary>
    public static bool Paint(TouchArt a, ISpriteService sprites)
    {
        if (CompareFlow.Picked is not { Count: > 0 } picked) return false;
        var (p, first) = (a.P, picked[^1]);
        a.Layer("leaf", (first, picked.Count), b => Leaf(b, sprites, first, picked.Count), new(p.Card + p.E(p.Height) - 6, 0, p.Width + 1, p.Height + 1));
        return true;
    }

    private static void Leaf(TouchArt a, ISpriteService sprites, CompareEntry first, int count)
    {
        var (t, d, p, mon) = (DialTone.Current, a.A, a.P, first.Summary);
        var half = (p.Width - p.Card) / 2 + 6;
        float Left(float y) => p.Card + p.E(y);
        float Cut(float y) => Left(y) + half;
        d.Plate(TouchPage.Band(Left, _ => p.Width + 6, -4, p.Height + 4, 0), new(t.Dark, t.Dark, t.Edge, 1));
        var types = mon.IsEgg ? [] : mon.Types.Select(x => InfoKit.TypeColor(x).ToSKColor()).ToArray();
        var side = TouchPage.Band(y => Left(y) + 1, Cut, -4, p.Height + 4, 0);
        d.Inside(side, () =>
        {
            d.Rect(p.Card - 80, 0, p.Width + 1, p.Height + 1, t.Panel);
            if (types.Length > 0) d.Beams(Left, 0, p.Height, Bands, types, 0.62f, 0, half / 178);
        });
        var foot = p.Height - 6;
        var middle = p.Card + half - 6;
        if (Body(a, sprites, mon) is { } body)
        {
            var step = Trips.Fit(a, body, 420, p.Height + 20, (mon.IsEgg ? 8 : 12) * MathF.Min(1.5f, p.Height / TouchPage.Tall));
            // Its shape goes on past the line, where the other one will stand.
            using (var shape = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(PksmPaint.Mix(t.Dark, t.Panel, 0.75f), SKBlendMode.SrcIn) })
                d.Inside(TouchPage.Band(Cut, _ => p.Width + 6, -4, p.Height + 4, 0), () => d.Picture(body.Image, body.Drawn, middle, foot, step, true, shape));
            d.Inside(side, () => d.Picture(body.Image, body.Drawn, middle, foot, step, true));
        }
        using var line = new SKPath();
        for (var y = -6f; y <= p.Height + 6; y += 6) if (y < 0) line.MoveTo(Cut(y), y); else line.LineTo(Cut(y), y);
        d.Outline(line, t.Shade, 5.4f);
        d.Outline(line, t.Rim, 2.8f);

        a.NamePlate(first.Name, p.Card + 14, half - 8, top: 4, bottom: 38);
        var level = mon.IsEgg ? "" : $"Lv. {mon.Level}";
        var at = Left(50) + 26;
        var room = half - 60 - ChipArt.Measure(level);
        var box = first.Where.LastIndexOf(", ", StringComparison.Ordinal) is >= 0 and var comma ? first.Where[(comma + 2)..] : first.Where;
        var where = ChipArt.Measure(first.Where) <= room ? first.Where : ChipArt.Fit(box, room);
        var after = level.Length > 0 ? ChipArt.Measure(level) + 7 : 0;
        d.Plate(DialArt.Lean(at - 12, at + after + ChipArt.Measure(where) + 14, 42, 58, -4, 2), DialPlate.Flat(t.Dark));
        d.Text(level, at, 51, t.Best, shade: t.Shade);
        d.Text(where, at + after, 51, t.Value, shade: t.Shade);

        var (x, y0) = ((Cut(p.Cy) + p.Width) / 2, p.Cy - 10);
        d.Text("Choose", x, y0 - 12, t.Rim, 24, SKTextAlign.Center, t.Shade);
        d.Text(count > 1 ? "another" : "the other", x, y0 + 12, t.Rim, 24, SKTextAlign.Center, t.Shade);
    }

    private static DialBody? Body(TouchArt a, ISpriteService sprites, MonSummary mon)
    {
        if (mon.IsEgg) return EggSprite.Get() is { } egg ? new(egg, new SKRectI(0, 0, egg.Width, egg.Height)) : null;
        var look = mon.Look;
        if (!sprites.TryGetShowdownFront(look, a.Board.Arrived, out var front)) return null;
        return front is null ? Trips.Icon(a, sprites, look) : new(SpriteImages.Of(front), ChipArt.Bounds(front));
    }
}
