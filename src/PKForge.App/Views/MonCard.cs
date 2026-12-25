using System.Globalization;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>What the right side of a page for the fingers says of a Pokémon: its types' colours behind it, its six stats in bars.</summary>
internal static class MonCard
{
    public static readonly string[] Stats = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed"];

    public static readonly (float From, float To, int Type, float Full)[] BehindIt = [(0, 24, 0, 0.45f), (32, 38, 1, 0.7f), (48, 96, 1, 1), (108, 152, 0, 1), (166, 236, 1, 1)];
    public static readonly (float From, float To, int Type, float Full)[] Around = [(0, 10, 0, 0.45f), (22, 50, 0, 1), (58, 64, 1, 1), (74, 124, 1, 1), (134, 178, 0, 1), (190, 200, 1, 0.45f)];

    /// <summary>Its types' colours, leaning across a shape. Painted flat: <paramref name="soft"/> is how much of the page they keep.</summary>
    public static void Bands(TouchArt a, IReadOnlyList<int> types, DialPoint[] shape, float x, float y, (float From, float To, int Type, float Full)[] bands, float soft = 0.25f, float wide = 1)
    {
        if (types.Count == 0) return;
        var page = DialTone.Current.Page;
        var (top, bottom) = (shape.Min(q => q.Y), shape.Max(q => q.Y));
        a.A.Canvas.Save();
        using var sight = DialArt.Path(shape);
        a.A.Canvas.ClipPath(sight);
        using var ink = new SKPaint { IsAntialias = !PixelArt.On };
        foreach (var (from, to, type, full) in bands)
        {
            ink.Color = PksmPaint.Mix(page, PksmPaint.Mix(InfoKit.TypeColor(types[type == 0 ? 0 : types.Count - 1]).ToSKColor(), page, soft), full);
            using var band = new SKPath();
            float Lean(float k, float at) => x + k * wide + (at - y) * 0.36f;
            band.MoveTo(Lean(from, top), top);
            band.LineTo(Lean(to, top), top);
            band.LineTo(Lean(to, bottom), bottom);
            band.LineTo(Lean(from, bottom), bottom);
            band.Close();
            a.A.Canvas.DrawPath(band, ink);
        }
        a.A.Canvas.Restore();
    }

    /// <summary>Who it is over the panel, with its types: it stands on the panel's edge.</summary>
    /// <param name="draw">False leaves its place empty: it is somewhere else for now.</param>
    /// <returns>Where it stands.</returns>
    public static (float X, float Foot, float Step)? Stands(TouchArt a, SaveDial dial, SpriteLook? look, IReadOnlyList<int> types, float left, float panel, float aside = 26, float tall = 0, bool egg = false, bool tags = true, bool draw = true)
    {
        var p = a.P;
        var known = types.Where(TypeFacts.IsValid).ToList();
        Bands(a, known, TouchPage.Band(y => left + p.E(y), y => p.Before(y, 0), -2, panel, 0), p.Width - 276, 0, BehindIt);
        var y = 10f;
        if (tags) foreach (var type in known.Take(2)) { a.A.TypeTag(type, left + p.E(10) + 22, y); y += 17; }
        var stood = look is null && !egg ? null : dial.Stand(a, look ?? default, (left + p.E(panel) + p.Before(panel, 14)) / 2 + aside, panel - 4, 130, tall > 0 ? tall : panel - 16, egg, draw);
        a.Panel(panel, left: left);
        return stood;
    }

    /// <summary>Six bars with their number, a dark band under every other one.</summary>
    public static void Bars(TouchArt a, IReadOnlyList<int> values, float left, float top, float bottom, float most)
    {
        var (t, p, pitch) = (DialTone.Current, a.P, (bottom - top) / 6);
        for (var i = 0; i < 6; i++)
        {
            var (y, m) = (top + i * pitch, top + (i + 0.5f) * pitch);
            if (i % 2 == 0) a.A.Plate(TouchPage.Band(v => left + p.E(v) + 2, v => p.Before(v, 8), y, y + pitch, 0), DialPlate.Flat(t.Dark));
            a.A.Text(Stats[i], left + p.E(m) + 14, m, t.Label);
            SaveDial.Meter(a.A, left + p.E(m) + 70, p.Before(m, 14) - 30, m - 3, 6, MathF.Min(1, values[i] / most), SaveDial.StatInks[i]);
            a.A.Text(values[i].ToString(CultureInfo.InvariantCulture), p.Before(m, 14), m, t.Rim, align: SKTextAlign.Right);
        }
    }

    /// <summary>A name and its value, on one line of the panel.</summary>
    public static void Line(TouchArt a, string name, string value, float left, float y)
    {
        var (t, p) = (DialTone.Current, a.P);
        a.A.Text(name, left + p.E(y) + 14, y, t.Label);
        a.A.Text(ChipArt.Fit(value, p.Before(y, 14) - left - p.E(y) - 22 - ChipArt.Measure(name)), p.Before(y, 14), y, t.Rim, align: SKTextAlign.Right);
    }
}
