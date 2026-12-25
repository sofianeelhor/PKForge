using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>The colours of one hour of the day, from the top of the sky to the ground in front.</summary>
internal readonly record struct HallHour(SKColor Top, SKColor Middle, SKColor Horizon, SKColor Far, SKColor Near, SKColor Front)
{
    private static readonly HallHour Dawn = new(new(38, 34, 92), new(150, 88, 142), new(255, 206, 176), new(226, 142, 150), new(104, 62, 124), new(34, 24, 66));
    private static readonly HallHour Morning = new(new(24, 44, 116), new(74, 118, 196), new(250, 222, 214), new(166, 168, 212), new(62, 82, 156), new(18, 28, 74));
    private static readonly HallHour Day = new(new(10, 36, 104), new(30, 96, 190), new(186, 228, 250), new(126, 184, 230), new(34, 84, 160), new(10, 26, 68));
    public static readonly HallHour Night = new(new(5, 9, 28), new(12, 24, 62), new(44, 66, 122), new(30, 48, 98), new(18, 30, 70), new(7, 11, 32));

    /// <summary>From the dawn of the first victory, 0, to the full day of the latest one, 1.</summary>
    public static HallHour At(float t) => t < 0.5f ? Dawn.To(Morning, t * 2) : Morning.To(Day, t * 2 - 1);

    public HallHour To(HallHour other, float u) => new(Mix(Top, other.Top, u), Mix(Middle, other.Middle, u), Mix(Horizon, other.Horizon, u), Mix(Far, other.Far, u), Mix(Near, other.Near, u), Mix(Front, other.Front, u));

    public HallHour Toned(SKColor c, float u) => new(Mix(Top, c, u), Mix(Middle, c, u), Mix(Horizon, c, u), Mix(Far, c, u), Mix(Near, c, u), Mix(Front, c, u));

    /// <summary>What a Pokémon in the shade is covered with.</summary>
    public SKColor Shade => Mix(Near, Front, 0.3f);
}

/// <summary>
/// The Hall of Fame's landscape: a sky, one dot in it per victory with the sun on the one shown, and the older
/// teams as ridges cut from their own Pokémon. In the pixel look one colour melts into the next in dithered
/// bands; in the smooth one they blend.
/// </summary>
internal static class HallLand
{
    // The order in which a 4 by 4 block fills up.
    private static readonly byte[] Bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    /// <summary>From one colour to the other, downwards, in <paramref name="n"/> bands.</summary>
    public static SKShader Steps(bool pixel, float y0, float y1, SKColor a, SKColor b, int n)
    {
        if (!pixel) return SKShader.CreateLinearGradient(new SKPoint(0, y0), new SKPoint(0, y1), [a, b], SKShaderTileMode.Clamp);
        const float soft = 3.2f;
        var (from, to) = ((int)MathF.Floor(y0) - 4, (int)MathF.Ceiling(y1) + 5);
        using var tile = new SKBitmap(new SKImageInfo(4, to - from, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var bands = new uint[n + 1];
        for (var k = 0; k <= n; k++) bands[k] = Bits(Mix(a, b, k / (float)n));
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(tile.GetPixelSpan());
        for (var y = 0; y < tile.Height; y++)
            for (var x = 0; x < 4; x++)
            {
                var colour = bands[0];
                for (var k = 1; k <= n; k++)
                {
                    var into = (y + from - (y0 + (y1 - y0) * k / n) + soft) / (2 * soft);
                    if (into * 16 > Bayer[((y + from) & 3) * 4 + x] + 0.5f) colour = bands[k];
                }
                pixels[y * 4 + x] = colour;
            }
        return SKShader.CreateBitmap(tile, SKShaderTileMode.Repeat, SKShaderTileMode.Clamp, SKMatrix.CreateTranslation(0, from));
    }

    public static uint Bits(SKColor c) => 0xFF000000u | (uint)c.Blue << 16 | (uint)c.Green << 8 | c.Red;

    /// <summary>A shape down to the bottom of the sheet, its top edge given at every other unit across.</summary>
    public static SKPath Ground(GiftCloth g, Func<float, float> edge, int by = 2)
    {
        var path = new SKPath();
        path.MoveTo(-4, g.H + 4);
        for (float x = -4; x < g.W + by + 4; x += by)
        {
            var y = edge(x);
            path.LineTo(x, g.Pixel ? MathF.Round(y) : y);
        }
        path.LineTo(g.W + by + 4, g.H + 4);
        path.Close();
        return path;
    }

    private static void Fill(GiftCloth g, float top, float bottom, SKShader shader)
    {
        using (shader)
        using (var path = new SKPath())
        {
            path.AddRect(new SKRect(0, top, g.W, bottom));
            g.Shaded(path, shader);
        }
    }

    // ── The sky ────────────────────────────────────────────────────────────

    // Where each cloud is, and how long: a fixed handful, so the sky is the same every time.
    private static readonly (float X, float Long)[] Clouds = [.. Enumerable.Range(0, 15).Select(i => (Noise(i * 7 + 3), Noise(i * 13 + 5)))];

    private static float Noise(int seed)
    {
        var h = (uint)seed * 2654435761u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }

    public static float NoiseOf(int seed) => Noise(seed);

    public static void Sky(GiftCloth g, HallHour hour, float horizon = 172, bool clouds = true, float drift = 0)
    {
        g.On(GiftPlane.Flat);
        var hz = horizon + g.H - 360;
        var turn = MathF.Round(hz * 0.62f);
        var meet = turn + (g.Pixel ? 5 : 0); // the first band's dither reaches past its line
        Fill(g, 0, meet, Steps(g.Pixel, 0, turn, hour.Top, hour.Middle, 7));
        Fill(g, meet, g.H, Steps(g.Pixel, turn, hz, hour.Middle, hour.Horizon, 6));
        for (var i = 0; clouds && i < Clouds.Length; i++)
        {
            var f = i / 14f;
            var y = hz - 44 + f * 58;
            var wide = 50 + 130 * f + Clouds[i].Long * 60;
            var round = g.W + 180;
            var x = Clouds[i].X * round + drift * (6 + 18 * f);
            x -= MathF.Floor(x / round) * round + 120;
            Cloud(g, x, y, wide, y < hz - 14 ? Mix(hour.Middle, hour.Horizon, 0.55f + 0.45f * f) : Mix(hour.Horizon, White, 0.4f), 4 + 5 * f);
        }
    }

    /// <summary>A low bank: a few flat runs, the longest in the middle.</summary>
    private static void Cloud(GiftCloth g, float x, float y, float wide, SKColor c, float high)
    {
        ReadOnlySpan<(float From, float Of)> runs = [(0.16f, 0.34f), (0.05f, 0.72f), (0, 1), (0.2f, 0.6f)];
        for (var k = 0; k < runs.Length; k++)
        {
            var left = x + wide * runs[k].From;
            g.Rect(left, y + k * high / 4, left + wide * runs[k].Of * (1 - runs[k].From), y + (k + 1) * high / 4, c);
        }
    }

    /// <summary>Where a victory's dot stands: low at dawn on the left for the first, high on the right for the latest.</summary>
    /// <param name="up">How much higher the land stands, for the plates under it: the sun keeps its own way across the sky.</param>
    public static SKPoint SunAt(GiftCloth g, int count, float at, float up = 0)
    {
        static float Up(float u) => 132 - 104 * MathF.Pow(MathF.Sin(u * MathF.PI / 2 * 0.98f), 1.15f);
        var u = count > 1 ? Math.Clamp(at / (count - 1), 0, 1) : 0;
        if (up > 0) return new SKPoint(26 + (g.W - 52) * u, up + 27 + (Up(u) - 28) * 0.55f + (g.H - 360) * 0.6f);
        return new SKPoint(22 + (g.W - 52) * u, Up(u) + (g.H - 360) * 0.6f);
    }

    public static void Sun(GiftCloth g, HallHour hour, int count, float at, float down = 0, float up = 0)
    {
        g.On(GiftPlane.Flat);
        const float r = 11;
        var sun = SunAt(g, count, at, up);
        var s = count > 24 ? 1 : 1.5f;
        for (var i = 0; i < count; i++)
        {
            var dot = SunAt(g, count, i, up);
            if (MathF.Abs(dot.X - sun.X) < r + 4) continue;
            g.Rect(dot.X - s, dot.Y - s, dot.X + s, dot.Y + s, White.WithAlpha((byte)(i == 0 || i == count - 1 ? 230 : 150)));
        }
        g.Disc(sun.X, sun.Y + down, r, Mix(hour.Horizon, White, 0.7f));
    }

    // ── The older teams ────────────────────────────────────────────────────

    private static readonly float[] Bases = [268, 268, 228, 208, 197, 190, 185, 181], Spots = [150, 150, 300, 585, 60, 196, 520, 330];
    public const int Ridges = 7;

    private static float Between(float[] table, float d)
    {
        var a = Math.Clamp((int)d, 1, Ridges);
        return table[a] + (table[Math.Min(a + 1, Ridges)] - table[a]) * Math.Clamp(d - a, 0, 1);
    }

    /// <summary>The height of a ridge's ground, and its middle: <paramref name="d"/> victories ago.</summary>
    public static (float X, float Y) RidgeAt(GiftCloth g, float d) => (Between(Spots, d) * g.W / 640, Between(Bases, d) + g.H - 360);

    /// <summary>The team standing <paramref name="d"/> victories behind the one shown, as the outline of a far hill.</summary>
    public static void Ridge(GiftCloth g, HallHour hour, IReadOnlyList<HallStand> team, float d, float down = 0)
    {
        g.On(GiftPlane.Flat);
        var q = 1 / d;
        var (cx, foot) = RidgeAt(g, d);
        foot += down;
        var colour = Mix(hour.Near, hour.Far, MathF.Pow(Math.Clamp((d - 1) / 4, 0, 1), 0.7f));
        foreach (var (stand, x) in Spread(team))
            if (stand.Art is { } art)
                g.Picture(art.Image, art.Drawn, cx + x * q, foot - stand.Lift * 0.3f * q, q * (art.Large ? 0.5f : 1), feet: true, tint: colour);
        using var ground = Ground(g, x => foot - 5 * q - 30 * q * MathF.Exp(-MathF.Pow((x - cx) / (190 * q + 40), 2))
            + 7 * MathF.Sin(x / (61 + 9 * d) + d * 2.1f) * (0.45f + 0.55f * q), 4);
        using var haze = Steps(g.Pixel, foot - 6, foot + 40 / MathF.Sqrt(d), colour, Mix(colour, hour.Horizon, 0.5f), 4);
        g.Shaded(ground, haze);
    }

    /// <summary>The team far away: side by side rather than in front of each other, around the middle.</summary>
    public static IEnumerable<(HallStand Stand, float X)> Spread(IReadOnlyList<HallStand> team)
    {
        if (team.Count == 0) yield break;
        var at = new float[team.Count];
        for (var k = 1; k < team.Count; k++) at[k] = at[k - 1] + (team[k - 1].Wide + team[k].Wide) * 0.46f;
        foreach (var k in Enumerable.Range(0, team.Count).OrderByDescending(k => team[k].Lift))
            yield return (team[k], at[k] - at[^1] / 2);
    }

    // ── In front ───────────────────────────────────────────────────────────

    /// <summary>The ground names and choices are written on.</summary>
    public static void Hill(GiftCloth g, HallHour hour, Func<float, float>? edge = null)
    {
        g.On(GiftPlane.Flat);
        using var path = Ground(g, edge ?? (x => 296 + g.H - 360 - 4 * MathF.Cos((x - 400) / 150)));
        g.Path(path, hour.Front);
    }

    /// <summary>The ground the back row stands on: it swells exactly as high as they do.</summary>
    public static void Rise(GiftCloth g, HallHour hour, IReadOnlyList<HallStand> team, float down = 0)
    {
        if (!team.Any(s => s.Lift > Back)) return;
        g.On(GiftPlane.Flat);
        var low = g.H - 360 + down;
        SKPoint[] points = [new(-60, 306 + low), .. team.OrderBy(s => s.X).Select(s => new SKPoint(s.X, s.Y - 8 + down)), new(g.W + 60, 304 + low)];
        using var path = Ground(g, x => Along(points, x));
        using var shade = Steps(g.Pixel, 236 + low, 304 + low, Mix(hour.Near, hour.Front, 0.45f), Mix(hour.Near, hour.Front, 0.85f), 4);
        g.Shaded(path, shade);
    }

    /// <summary>Standing higher than this is the back row.</summary>
    public const float Back = 12;

    /// <summary>A line through points, level at each of them.</summary>
    public static float Along(ReadOnlySpan<SKPoint> points, float x)
    {
        if (x <= points[0].X) return points[0].Y;
        if (x >= points[^1].X) return points[^1].Y;
        var k = 0;
        while (k < points.Length - 2 && points[k + 1].X <= x) k++;
        var wide = points[k + 1].X - points[k].X;
        return points[k].Y + (points[k + 1].Y - points[k].Y) * Ease(wide <= 0 ? 1 : (x - points[k].X) / wide);
    }
}

/// <summary>One Pokémon where it stands in its team's portrait, in units of the sheet.</summary>
/// <param name="Wide">Its width with one unit to a pixel of a usual sprite.</param>
internal sealed record HallStand(int Member, GiftPicture? Art, float X, float Y, float Lift, float Wide, float High);
