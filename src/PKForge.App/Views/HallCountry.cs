using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>
/// The land a game is played in, behind its champions: a light of its own and the outline its region is known for,
/// low and hazy on the horizon. Before the first victory it is night there. A game without a known region has
/// mountains and no landmark.
/// </summary>
internal sealed class HallCountry
{
    private const float Horizon = 176;
    private enum Ink { Lit, Snow, Smoke, Arch, Rim }

    private static readonly Dictionary<string, HallHour> Lights = new(StringComparer.Ordinal)
    {
        ["Kanto"] = new(new(38, 34, 92), new(150, 88, 142), new(255, 206, 176), new(226, 142, 150), new(104, 62, 124), new(34, 24, 66)),
        ["Johto"] = new(new(48, 30, 84), new(168, 78, 110), new(255, 200, 164), new(206, 118, 124), new(110, 50, 96), new(38, 18, 52)),
        ["Hoenn"] = new(new(10, 36, 104), new(30, 96, 190), new(186, 228, 250), new(126, 184, 230), new(34, 84, 160), new(10, 26, 68)),
        ["Sinnoh"] = new(new(26, 42, 104), new(88, 124, 194), new(232, 240, 252), new(166, 186, 226), new(62, 84, 148), new(18, 28, 68)),
        ["Unova"] = new(new(22, 20, 74), new(86, 72, 164), new(240, 192, 214), new(148, 126, 196), new(56, 50, 122), new(16, 16, 54)),
        ["Kalos"] = new(new(48, 42, 122), new(142, 116, 206), new(252, 218, 232), new(192, 160, 218), new(88, 74, 152), new(26, 22, 66)),
        ["Alola"] = new(new(6, 56, 118), new(22, 134, 190), new(206, 244, 238), new(112, 200, 210), new(18, 100, 140), new(6, 32, 62)),
        ["Galar"] = new(new(26, 54, 92), new(86, 142, 162), new(232, 240, 222), new(152, 188, 180), new(46, 96, 110), new(12, 34, 50)),
        ["Paldea"] = new(new(58, 38, 108), new(186, 98, 122), new(255, 216, 188), new(214, 140, 134), new(112, 62, 112), new(36, 22, 58)),
    };

    private static readonly Dictionary<(string, bool), HallCountry> Known = [];

    /// <summary>The land of a region; at night when nobody is champion there yet.</summary>
    public static HallCountry Of(string region, bool champion)
    {
        if (region == "Hisui") region = "Sinnoh";
        if (!Lights.ContainsKey(region)) region = "";
        if (!Known.TryGetValue((region, champion), out var land)) Known[(region, champion)] = land = new HallCountry(region, champion);
        return land;
    }

    private readonly SKPath _shape = new() { FillType = SKPathFillType.Winding };
    private readonly List<(Ink Ink, SKPath Path)> _details = [];
    private readonly List<SKPoint[]> _parts = [];
    private readonly bool _night;

    public HallHour Hour { get; }
    /// <summary>Islands: the horizon is the sea.</summary>
    public bool Wet { get; }

    private HallCountry(string region, bool champion)
    {
        var day = Lights.GetValueOrDefault(region, HallHour.At(0.6f));
        Hour = champion ? day : HallHour.Night.To(day, 0.22f);
        (_night, Wet) = (!champion, region is "Hoenn" or "Alola");
        Build(region);
        foreach (var part in _parts)
        {
            // Overlapping parts add up whichever way they turn, so each goes the same way.
            var area = 0f;
            for (var i = 0; i < part.Length; i++) area += part[i].X * part[(i + 1) % part.Length].Y - part[(i + 1) % part.Length].X * part[i].Y;
            _shape.AddPoly(area < 0 ? [.. part.Reverse()] : part);
        }
    }

    // ── What each region is known for ──────────────────────────────────────

    // Lower than drawn here, so that nothing reaches the games' road in the sky.
    private float Sea => Horizon + (Wet ? 4 : 14);
    private float Low(float y) => y < Sea ? MathF.Round(Sea - (Sea - y) * 0.76f) : y;

    private void Part(params ReadOnlySpan<(float X, float Y)> points)
    {
        var part = new SKPoint[points.Length];
        for (var i = 0; i < points.Length; i++) part[i] = new(MathF.Round(points[i].X), Low(points[i].Y));
        _parts.Add(part);
    }

    private void Box(float x0, float y0, float x1, float y1) => Part((x0, y0), (x1, y0), (x1, y1), (x0, y1));

    private void Peak(float x, float wide, float high, float steep = 1)
    {
        // An island stops at the water; on land, the foot goes on behind the swells.
        var foot = Wet ? Sea : Sea + 16;
        var points = new List<(float, float)>();
        for (var at = (int)(x - wide); at <= (int)(x + wide); at += 2)
        {
            var u = MathF.Max(0, 1 - MathF.Abs(at - x) / wide);
            points.Add((at, MathF.Min(foot, Sea - high * MathF.Pow(u, steep) + 2 * MathF.Sin(at / 5f) * u)));
        }
        points.Add((x + wide, foot));
        points.Add((x - wide, foot));
        Part([.. points]);
    }

    private SKPath Detail(Ink ink)
    {
        foreach (var (known, path) in _details)
            if (known == ink) return path;
        var made = new SKPath();
        _details.Add((ink, made));
        return made;
    }

    private void Lit(float x0, float y0, float x1, float y1) => Detail(Ink.Lit).AddRect(new SKRect(x0, y0, x1, y1));

    /// <summary>The outline's own height at a point across.</summary>
    private float TopAt(float x)
    {
        var top = float.MaxValue;
        foreach (var part in _parts)
            for (var i = 0; i < part.Length; i++)
            {
                var (a, b) = (part[i], part[(i + 1) % part.Length]);
                if (MathF.Min(a.X, b.X) > x || MathF.Max(a.X, b.X) < x || a.X == b.X) continue;
                top = MathF.Min(top, a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X));
            }
        return top;
    }

    /// <summary>Snow on a summit, its lower edge running down in uneven tongues.</summary>
    private void Snow(float x, float wide)
    {
        var snow = Detail(Ink.Snow);
        for (var at = (int)(x - wide); at < (int)(x + wide); at++)
        {
            var top = MathF.Round(MathF.Max(TopAt(at), TopAt(at + 1)));
            var foot = MathF.Round(TopAt(x) + wide * 0.78f + 3 * MathF.Sin(at * 0.9f + x) + 3.4f * MathF.Sin(at * 0.41f) - MathF.Abs(at - x) * 0.18f);
            if (foot > top) snow.AddRect(new SKRect(at, top, at + 1, foot));
        }
    }

    private void Round(Ink ink, float x, float y, float rx, float ry)
    {
        var points = new SKPoint[16];
        for (var a = 0; a < 16; a++) points[a] = new(x + rx * MathF.Cos(a * MathF.PI / 8), y + ry * MathF.Sin(a * MathF.PI / 8));
        Detail(ink).AddPoly(points);
    }

    private void Arch(float x, float y, float r)
    {
        var points = new List<SKPoint> { new(x - r, y + 26) };
        for (var a = 14; a >= 0; a--) points.Add(new(x + r * MathF.Cos(a * MathF.PI / 14), y - r * MathF.Sin(a * MathF.PI / 14)));
        points.Add(new(x + r, y + 26));
        Detail(Ink.Arch).AddPoly([.. points]);
    }

    private void Build(string region)
    {
        const float hz = Horizon;
        var foot = Wet ? Sea : hz + 30;
        switch (region)
        {
            case "Kanto":
                Peak(96, 120, 86, 1.25f); Peak(190, 84, 40); Peak(560, 130, 58, 1.1f);
                Box(520, hz - 60, 556, foot); Box(530, hz - 70, 546, foot);
                Snow(96, 22);
                break;
            case "Johto":
                foreach (var (x, floors, wide) in new[] { (92f, 6, 23f), (560f, 4, 18f) })
                {
                    var y = hz + 12;
                    for (var k = 0; k < floors; k++, y -= 17)
                    {
                        var half = wide - k * 2.4f;
                        Box(x - half + 6, y - 15, x + half - 6, y);
                        Part((x - half - 5, y - 13), (x - half, y - 14), (x - half + 9, y - 19), (x + half - 9, y - 19), (x + half, y - 14), (x + half + 5, y - 13));
                        for (var lamp = -(int)MathF.Max(0, half - 10); lamp <= half - 10; lamp += 6) Lit(x + lamp - 1, Low(y - 7) - 2, x + lamp + 1, Low(y - 7) + 1);
                    }
                    Box(x - 1, y - 16, x + 1, y);
                }
                Peak(200, 120, 34); Peak(20, 90, 28); Peak(470, 130, 30);
                break;
            case "Hoenn":
                Part((10, foot), (58, hz - 34), (78, hz - 66), (88, hz - 68), (94, hz - 62), (110, hz - 62), (116, hz - 69), (126, hz - 66), (150, hz - 30), (214, foot));
                Peak(560, 90, 26); Peak(640, 70, 38);
                foreach (var (dx, dy, r) in new[] { (0f, -3f, 5f), (6f, -10f, 7f), (16f, -18f, 9f) }) Round(Ink.Smoke, 102 + dx, Low(hz - 70) + dy, r, r * 0.62f);
                break;
            case "Sinnoh":
                Peak(108, 96, 118, 1.15f); Peak(66, 70, 74, 1.1f); Peak(176, 80, 60, 1.1f); Peak(560, 130, 66, 1.1f); Peak(630, 80, 84, 1.1f);
                Snow(108, 34); Snow(66, 16); Snow(630, 24); Snow(560, 18);
                break;
            case "Unova":
                City();
                foreach (var x in new[] { 420f, 560f }) Box(x - 3, hz - 44, x + 3, foot);
                Box(230, hz + 4, 640, hz + 8);
                static float Cable(float x) => Horizon - 42 + 44 * (1 - MathF.Pow((x - 490) / 70, 2));
                var cable = new List<(float, float)>();
                for (var x = 420; x <= 560; x += 4) cable.Add((x, Cable(x)));
                for (var x = 560; x >= 420; x -= 4) cable.Add((x, Cable(x) + 3));
                Part([.. cable]);
                for (var x = 428; x < 556; x += 10) Box(x, Cable(x), x + 1, hz + 5);
                break;
            case "Kalos":
                const float c = 96;
                Part((c - 32, foot), (c - 25, hz + 2), (c - 13, hz - 34), (c - 7, hz - 70), (c - 3, hz - 108), (c + 3, hz - 108), (c + 7, hz - 70), (c + 13, hz - 34), (c + 25, hz + 2), (c + 32, foot));
                Box(c - 1, hz - 122, c + 1, hz); Box(c - 19, hz - 34, c + 19, hz - 30); Box(c - 11, hz - 72, c + 11, hz - 68);
                Arch(c, hz + 4, 13);
                for (float x = -4, k = 0; x < 240; k++)
                {
                    var (wide, high) = (14 + 4 * (int)(HallLand.NoiseOf((int)k * 5 + 1) * 3), 8 + HallLand.NoiseOf((int)k * 9 + 2) * 14);
                    Box(x, hz - high, x + wide, foot);
                    Part((x, hz - high), (x + 3, hz - high - 7), (x + wide - 3, hz - high - 7), (x + wide, hz - high));
                    x += wide + 1;
                }
                Peak(560, 150, 30);
                break;
            case "Alola":
                Peak(100, 92, 78, 1.5f); Peak(40, 60, 24, 1.2f); Peak(180, 56, 22, 1.2f); Peak(596, 86, 46, 1.4f);
                Snow(100, 18);
                break;
            case "Galar":
                foreach (var (x, wide, high) in new[] { (34f, 22f, 54f), (74f, 16f, 76f), (118f, 16f, 76f), (156f, 22f, 54f) })
                {
                    Box(x - wide / 2, hz - high, x + wide / 2, foot);
                    for (var k = 0; k < 4; k++) Box(x - wide / 2 - 2 + k * (wide + 4) / 4, hz - high - 8, x - wide / 2 - 2 + k * (wide + 4) / 4 + (wide + 4) / 7, hz - high);
                    Box(x - wide / 2 - 2, hz - high - 4, x + wide / 2 + 2, hz - high + 1);
                    Lit(x - 1, Low(hz - high + 14) - 2, x + 1, Low(hz - high + 14) + 1);
                }
                Box(34, hz - 26, 156, foot); Peak(560, 160, 40); Peak(240, 100, 22);
                for (var k = 0; k < 10; k++) Box(48 + k * 10, hz - 32, 53 + k * 10, hz - 25);
                Arch(96, hz + 6, 9);
                break;
            case "Paldea":
                Part((-10, foot), (30, hz - 20), (52, hz - 58), (70, hz - 66), (92, hz - 62), (118, hz - 67), (146, hz - 61), (164, hz - 64), (182, hz - 52), (206, hz - 14), (250, foot));
                Peak(560, 130, 36); Peak(640, 70, 52);
                var rim = Low(hz - 60);
                Detail(Ink.Rim).AddPoly([new(66, rim), new(86, rim + 7), new(116, rim + 9), new(146, rim + 7), new(166, rim), new(141, rim + 3), new(91, rim + 3)]);
                break;
            default:
                Peak(70, 120, 58, 1.15f); Peak(170, 100, 38, 1.1f); Peak(560, 130, 62, 1.15f); Peak(640, 90, 44, 1.1f);
                break;
        }
    }

    private void City()
    {
        var k = 0;
        float Next() => HallLand.NoiseOf(k++ * 17 + 11);
        for (var x = -4f; x < 230;)
        {
            var wide = new[] { 10f, 12, 14, 18 }[(int)(Next() * 4)];
            var high = 26 + 74 * MathF.Exp(-MathF.Pow((x - 96) / 52, 2)) * (0.55f + Next() * 0.55f) + Next() * 12;
            var top = Low(Horizon - high);
            Box(x, Horizon - high, x + wide, Horizon + 30);
            if (Next() < 0.4f) Box(x + wide / 2 - 1, Horizon - high - 12, x + wide / 2 + 1, Horizon + 30);
            for (var i = 0; i < (int)((wide - 2) / 4); i++)
                for (var y = top + 5; y + 2 < Horizon; y += 6)
                    if (Next() < 0.42f) Lit(x + 2 + i * 4, y, x + 4 + i * 4, y + 2);
            x += wide + new[] { 0f, 0, 1, 3 }[(int)(Next() * 4)];
        }
    }

    // ── Painting it ────────────────────────────────────────────────────────

    /// <summary>The outline and its details, slid by <paramref name="dx"/>, in this moment's light.</summary>
    public void Landmark(GiftCloth g, HallHour hour, float dx = 0)
    {
        var low = g.H - 360;
        g.On(GiftPlane.Flat, -dx, dy: low);
        var colour = Mix(hour.Horizon, hour.Far, 0.72f);
        using (var haze = HallLand.Steps(g.Pixel, Horizon - 34, Horizon + 16, colour, Mix(colour, hour.Horizon, 0.72f), 5)) g.Shaded(_shape, haze);
        foreach (var (ink, path) in _details)
            g.Path(path, ink switch
            {
                Ink.Lit => _night ? new SKColor(255, 224, 168) : Mix(colour, hour.Horizon, 0.6f),
                Ink.Snow => Mix(hour.Horizon, White, _night ? 0.25f : 0.55f),
                Ink.Smoke => Mix(hour.Middle, hour.Horizon, 0.66f),
                Ink.Arch => Mix(hour.Horizon, White, 0.1f),
                _ => Mix(hour.Horizon, White, 0.2f),
            });
        g.On(GiftPlane.Flat);
    }

    /// <summary>From the horizon to the hill: the sea with its glints, or low swells of land.</summary>
    public void Ground(GiftCloth g, HallHour hour)
    {
        g.On(GiftPlane.Flat);
        var hz = Horizon + g.H - 360;
        if (Wet)
        {
            using var path = new SKPath();
            path.AddRect(new SKRect(0, hz, g.W, g.H));
            using var water = HallLand.Steps(g.Pixel, hz, hz + 70, Mix(hour.Horizon, hour.Far, 0.55f), hour.Far, 6);
            g.Shaded(path, water);
            for (var k = 0; k < 40; k++)
            {
                var (x, y) = (HallLand.NoiseOf(k * 3 + 8) * g.W, hz + 3 + MathF.Floor(MathF.Pow(k / 40f, 1.5f) * 60));
                g.Rect(x, y, x + 5 + k * 0.5f * HallLand.NoiseOf(k * 5 + 1), y + 1, Mix(hour.Horizon, White, 0.35f));
            }
            return;
        }
        for (var k = 0; k < 3; k++)
        {
            var (at, y, high) = (k, hz + new[] { 8f, 22, 42 }[k], 4 + 2 * k);
            var colour = k == 0 ? Mix(hour.Horizon, hour.Far, 0.62f) : k == 1 ? Mix(hour.Horizon, hour.Far, 0.75f) : Mix(hour.Far, hour.Near, 0.28f);
            using var swell = HallLand.Ground(g, x => y + high * MathF.Sin(x / (74 + 22 * at) + at * 2.2f + 1) + 2 * MathF.Sin(x / 23 + at));
            using var haze = HallLand.Steps(g.Pixel, y + 4, y + 40, colour, Mix(colour, hour.Horizon, 0.35f), 4);
            g.Shaded(swell, haze);
        }
    }
}
