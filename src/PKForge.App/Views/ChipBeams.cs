using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// A cry as the page shows it, at a moment of it: how near the Pokémon has come, how loud it is
/// and how far it is thrown aside. It comes closer, roars, and steps back.
/// </summary>
internal readonly struct Roar
{
    public const int PerSecond = 20, Loud = 15, Back = 7;
    /// <summary>How long all of it lasts.</summary>
    public const float Seconds = (Loud + Back) / (float)PerSecond;

    // One more than its moment: nothing at all, default(Roar), is a Pokémon at rest.
    private readonly int _next;
    private int _t => _next - 1;

    public Roar(float? seconds) => _next = seconds is { } s && s >= 0 && s < Seconds ? (int)(s * PerSecond) + 1 : 0;

    public int Frame => Math.Max(0, _t);
    public bool Quiet => _t < 0;

    /// <summary>The voice, 0 to 1: a burst that wavers and dies out.</summary>
    private float Voice
    {
        get
        {
            if (_t < 0 || _t >= Loud) return 0;
            var fade = 1 - MathF.Pow(_t / (float)Loud, 2.2f);
            return MathF.Min(1, (_t + 1) / 2f) * fade * (0.72f + 0.28f * MathF.Sin(_t * 2.1f));
        }
    }

    public float Shake => _t < 0 || _t >= Loud ? 0 : MathF.Round(Voice * 3) * (_t % 2 == 1 ? 1 : -1);

    public float Near => _t < 0 ? 0 : _t < Loud ? Ease((_t + 1) / 4f) : Ease(1 - (_t - Loud + 1) / 5f);

    public float Volume => _t < 0 ? 0 : _t < Loud ? MathF.Max(Voice, 0.35f * MathF.Min(1, (_t + 1) / 2f)) : 0.35f * MathF.Max(0, 1 - (_t - Loud + 1) / 6f);

    private static float Ease(float u)
    {
        u = Math.Clamp(u, 0, 1);
        return u * u * (3 - 2 * u);
    }
}

/// <summary>
/// What stands behind a Pokémon: beams of its types' colours, leaning like the page, rising from
/// the file in a pixel weave (the Pixel look) or fading up (the Smooth look). A cry throws them up.
/// </summary>
internal static class ChipBeams
{
    // Offset from the window's edge, width, height, and which of its types.
    private static readonly (float X, float Width, float Height, int Type)[] Beams =
    [
        (50, 10, .44f, 2), (66, 6, .6f, 2), (78, 38, .8f, 2), (122, 8, .92f, 2), (136, 56, .9f, 1),
        (198, 10, 1.06f, 1), (214, 64, 1.2f, 1), (284, 12, .9f, 1), (302, 70, 1.05f, 1),
    ];

    private static readonly int[] Bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    /// <summary>A type's colour at a strength, kept clean: darkened (or paled on a light theme), never greyed.</summary>
    internal static SKColor Tint(SKColor c, float q)
    {
        var t = ChipTone.Current;
        if (t.Light) return PksmPaint.Mix(c, SKColors.White, 0.72f - 0.5f * q);
        var dark = c.Red > 220 && c.Green > 170 ? new SKColor(96, 44, 0) : SKColors.Black;
        return PksmPaint.Mix(PksmPaint.Mix(c, dark, 0.74f - 0.62f * q), t.Window, 0.12f);
    }

    /// <summary>One cell of the weave: two neighbouring strengths mixed by the pattern.</summary>
    internal static SKColor Weave(int cellX, int cellY, float t, ReadOnlySpan<SKColor> levels)
    {
        t = Math.Clamp(t, 0, levels.Length - 1.001f);
        var i = (int)t;
        return levels[(t - i) * 16 > Bayer[(cellY & 3) * 4 + (cellX & 3)] + 0.5f ? i + 1 : i];
    }

    /// <param name="rise">How high they stand, of their usual height.</param>
    public static void Paint(ChipArt a, Func<float, float> left, float bottom, IReadOnlyList<SKColor> types, Roar roar, float rise = 1)
    {
        var page = a.Page;
        var ground = a.T.Window;
        var top = -MathF.Ceiling(page.Spare / 2) * 2;
        a.Poly(ground, new(left(top), top), new(page.Width + 1, top), new(page.Width + 1, bottom), new(left(bottom), bottom));
        if (types.Count == 0) return;
        var v = roar.Volume;
        var grow = v * 16;
        var spread = (page.Width - left(224)) / 319f;
        var up = 0.1f * v;
        var x0 = (int)left(bottom) / 2 * 2;
        var cells = ((int)(page.Width - x0) / 2 + 2, (int)(bottom - top) / 2 + 1);
        using var woven = PixelArt.On ? new SKBitmap(cells.Item1, cells.Item2, SKColorType.Rgba8888, SKAlphaType.Premul) : null;
        var pixels = woven is null ? [] : new SKColor[cells.Item1 * cells.Item2];
        for (var n = 0; n < Beams.Length; n++)
        {
            var (bx, w, h, which) = Beams[n];
            var c = which == 1 ? types[0] : types[^1];
            var low = Tint(c, 0.28f + up);
            // A blue's palest step sinks into the panel's own blue.
            if (c.Blue > Math.Max(c.Red, c.Green)) low = PksmPaint.Mix(low, ground, 0.5f);
            SKColor[] levels = [ground, low, Tint(c, 0.56f + up), Tint(c, MathF.Min(1, 0.84f + up))];
            h = h * rise + v * (0.65f + 0.15f * ((n * 2 + roar.Frame) % 3));
            (bx, w) = (bx * spread - grow / 2, w * spread + grow);
            if (woven is null)
            {
                Fade(a, left, bx, w, h, bottom, levels);
                continue;
            }
            for (var row = 0; row < cells.Item2; row++)
            {
                var y = top + row * 2;
                var t = (y / 224 - (1 - h)) * 3.1f;
                if (t <= 0) continue;
                var from = ((int)(left(y) + bx) / 2 * 2 - x0) / 2;
                for (var x = Math.Max(0, from); x < Math.Min(cells.Item1, from + (int)w / 2 + 1); x++)
                    pixels[row * cells.Item1 + x] = Weave(x + x0 / 2, (int)y / 2, t, levels);
            }
        }
        if (woven is null) return;
        woven.Pixels = pixels;
        using var image = SKImage.FromBitmap(woven);
        a.Canvas.Save();
        a.Canvas.ClipRect(new SKRect(x0 - 2, top, page.Width + 2, bottom));
        a.Canvas.DrawImage(image, SKRect.Create(x0, top, cells.Item1 * 2, cells.Item2 * 2), ChipArt.Nearest);
        a.Canvas.Restore();
    }

    /// <summary>One beam that stands as a bar: lit from <paramref name="y0"/> down, deeper the closer to <paramref name="top"/>.</summary>
    public static void Column(ChipArt a, float x, float width, float y0, float top, float floor, SKColor[] levels)
    {
        if (!PixelArt.On)
        {
            using var paint = new SKPaint { IsAntialias = true, Shader = SKShader.CreateLinearGradient(new(0, floor), new(0, top), levels, SKShaderTileMode.Clamp) };
            using var beam = new SKPath();
            beam.MoveTo(x + (floor - y0) / 3, y0);
            beam.LineTo(x + width + 1 + (floor - y0) / 3, y0);
            beam.LineTo(x + width + 1, floor + 1);
            beam.LineTo(x, floor + 1);
            beam.Close();
            a.Canvas.DrawPath(beam, paint);
            return;
        }
        // Each row on the bar's own edges, its weave on the page's cells.
        for (var y = y0; y <= floor; y++)
        {
            var left = ChipArt.Round(x + (floor - y) / 3);
            var t = (floor - y) / (floor - top) * (levels.Length - 1);
            var (start, color) = (left, Weave((int)left / 2, (int)y / 2, t, levels));
            for (var cx = left; cx <= left + width; cx++)
            {
                var next = Weave((int)cx / 2, (int)y / 2, t, levels);
                if (next == color) continue;
                a.Rect(start, y, cx, y + 1, color);
                (start, color) = (cx, next);
            }
            a.Rect(start, y, left + width + 1, y + 1, color);
        }
    }

    private static void Fade(ChipArt a, Func<float, float> left, float x, float w, float h, float bottom, SKColor[] levels)
    {
        float At(float t) => 224 * (t / 3.1f + 1 - h);
        var top = MathF.Max(-a.Page.Spare, At(0));
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new(0, At(0)), new(0, At(3)), [levels[1].WithAlpha(0), levels[1], levels[2], levels[3]], SKShaderTileMode.Clamp),
        };
        using var beam = new SKPath();
        beam.MoveTo(left(top) + x, top);
        beam.LineTo(left(top) + x + w, top);
        beam.LineTo(left(bottom) + x + w, bottom);
        beam.LineTo(left(bottom) + x, bottom);
        beam.Close();
        a.Canvas.DrawPath(beam, paint);
    }
}
