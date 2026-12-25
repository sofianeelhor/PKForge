using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What the pages of a trip, of an evolution and of a comparison share on the screens for two thumbs.</summary>
internal static class Trips
{
    /// <summary>
    /// How large a Pokémon stands in a room given in units, as <see cref="ChipArt.Picture"/> takes it: whole screen
    /// pixels to one of its own on any screen, a modern game's model fitted.
    /// </summary>
    /// <param name="most">The largest it may be on a phone, in screen pixels to one of its own.</param>
    public static float Fit(TouchArt a, DialBody body, float wide, float tall, float most)
    {
        var u = a.P.Unit;
        var fit = MathF.Min(wide / Math.Max(1, body.Drawn.Width), tall / Math.Max(1, body.Drawn.Height)) * u;
        if (body.Large || fit < 1) return MathF.Min(fit, most * u / 6) * 3 / u;
        return MathF.Min(MathF.Floor(fit), MathF.Max(1, MathF.Round(most * u / 3))) * 3 / u;
    }

    /// <summary>A Pokémon's box picture for a row of a list, which is painted again when it comes in; null while it loads.</summary>
    public static DialBody? Icon(TouchArt a, ISpriteService sprites, SpriteLook look)
    {
        if (sprites.GetSprite(look) is { } icon) return new(SpriteImages.Of(icon), ChipArt.Bounds(icon));
        sprites.Warm(look, a.Board.Arrived);
        return null;
    }

    /// <summary>The degrees of a right wheel's six slices under its head.</summary>
    public static float CrownStep(TouchPage p) => p.Step * 0.947f;

    /// <summary>The head of the right wheel: whom it acts on; a finger there takes another.</summary>
    /// <param name="key">What its picture hangs on, besides its name.</param>
    public static void Crown(TouchArt a, string name, object key, Func<DialBody?> icon, Action act)
    {
        var (t, p, top) = (DialTone.Current, a.P, -3 * CrownStep(a.P));
        static float Turned(float units, float radius) => units / radius * 180 / MathF.PI;
        a.Layer("crown", (name, key), b =>
        {
            var d = b.A;
            d.Plate(p.Slice(true, 0, p.Radius + 7, -92, top), DialPlate.Gloss, shadow: true);
            var at = p.At(true, p.Radius - 48, top - Turned(13, p.Radius - 48));
            d.Around(at, -top, () => d.Text(ChipArt.Fit(name, 92), 0, 0, t.Ink, align: SKTextAlign.Center, shade: SaveDial.Under));
            if (icon() is not { } body) return;
            at = p.At(true, p.Radius - 53, top - Turned(46, p.Radius - 53));
            d.Picture(body.Image, body.Drawn, at.X, at.Y, Fit(b, body, 42, 36, 4), false);
        }, new(p.Width - 170, 0, p.Width + 1, p.Height / 2));
        a.Hit(p.Slice(true, p.Hub - 40, p.Radius + 7, -92, top, 0, 0), act);
    }

    /// <summary>Who one is, for its plate at the top of a page.</summary>
    public readonly record struct Who(string Name, int Gender, bool Shiny, int? Level, string Where, bool Illegal);

    /// <summary>A name, where it lives under it, and its cry beside them, at the page's left or, mirrored, at its right.</summary>
    /// <param name="cry">Null: it has none.</param>
    public static void Named(TouchArt a, bool first, bool on, Who mon, Action act, Action? cry)
    {
        const float leaning = 0.28f, most = 148;
        var (t, d, p) = (DialTone.Current, a.A, a.P);
        var (way, edge) = (first ? 1 : -1, first ? 90 : p.Width - 101);
        DialPoint[] Bar(float from, float to, float top, float bottom) =>
            TouchPage.Band(y => MathF.Min(from, to) + way * (y - top) * leaning, y => MathF.Max(from, to) + way * (y - top) * leaning, top, bottom);

        var signs = (mon.Shiny ? 14 : 0) + (mon.Gender is 0 or 1 ? 15 : 0);
        var (name, size) = TouchArt.Sized(mon.Name, most - 24 - signs);
        var wide = MathF.Max(70, ChipArt.Measure(name, size) + 24 + signs);
        d.Plate(Bar(edge, edge + way * wide, 4, 38), on ? DialPlate.Gloss : DialPlate.Cold, on);
        var x = edge + way * 15;
        d.Text(name, x, 22, on ? t.Ink : t.ColdInk, size, first ? SKTextAlign.Left : SKTextAlign.Right, on ? SaveDial.Under : t.Shade);
        x += way * (ChipArt.Measure(name, size) + 11);
        if (mon.Gender is 0 or 1)
        {
            SymbolArt.Draw(d.Canvas, mon.Gender == 1 ? '♀' : '♂', x, 22, 14, mon.Gender == 1 ? Pksm.Female : on ? t.Ink : Pksm.SignalBlue);
            x += way * 15;
        }
        if (mon.Shiny) d.Glyph(DialArt.Star, x - 4, 17, Pksm.ShinyGold);

        List<(float Wide, Action<float> Paint)> parts = [];
        if (mon.Level is { } level) parts.Add((ChipArt.Measure($"Lv. {level}"), at => d.Text($"Lv. {level}", at, 51, t.Best, shade: t.Shade)));
        var room = most - 20 - parts.Sum(s => s.Wide + 7) - (mon.Illegal ? 23 : 0);
        // Its box says more than its game where both don't fit.
        var box = mon.Where.LastIndexOf(", ", StringComparison.Ordinal) is >= 0 and var comma ? mon.Where[(comma + 2)..] : mon.Where;
        var where = ChipArt.Measure(mon.Where) <= room ? mon.Where : ChipArt.Fit(box, room);
        parts.Add((ChipArt.Measure(where), at => d.Text(where, at, 51, t.Value, shade: t.Shade)));
        if (mon.Illegal) parts.Add((16, at => SaveDial.Icon(d, "art_illegal", at + 8, 50, DialShapes.BadInk, 1)));
        d.Plate(Bar(edge + way * 12, edge + way * (32 + parts.Sum(s => s.Wide) + 7 * (parts.Count - 1)), 42, 57), DialPlate.Flat(t.Dark));
        x = edge + way * 24;
        foreach (var (width, paint) in parts)
        {
            paint(first ? x : x - width);
            x += way * (width + 7);
        }
        a.Hit(first ? new SKRect(edge, 0, edge + most, 58) : new SKRect(edge - most, 0, edge, 58), act);

        if (cry is null || SaveDial.Picture("art_cry") is not { } sound) return;
        var from = first ? 242 : p.Width - 241;
        var plate = Bar(from, from + way * 44, 4, 57);
        d.Plate(plate, DialPlate.Cold);
        d.Canvas.Save();
        d.Canvas.Translate(from + way * 29.5f, 31);
        d.Canvas.Scale(way, 1);
        d.Trace(sound, 1, 1, 16, t.Shade);
        d.Trace(sound, 0, 0, 16, t.ColdInk);
        d.Canvas.Restore();
        a.Hit(plate, cry);
    }

    /// <summary>A few words on a dark strip, around a middle.</summary>
    public static void Said(TouchArt a, string text, float x, float y)
    {
        var t = DialTone.Current;
        var wide = ChipArt.Measure(text) + 24;
        a.A.Plate(DialArt.Lean(x - wide / 2, x + wide / 2, y - 9, y + 8, 0, 2), DialPlate.Flat(t.Dark));
        a.A.Text(text, x, y, t.Ink, align: SKTextAlign.Center, shade: t.Shade);
    }
}
