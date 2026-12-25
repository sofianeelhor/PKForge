using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// A Pokémon's colours thrown outward from the middle of a wheel, in a few bands that turn with it: a pixel
/// weave in the Pixel look, a fade in the Smooth one. The pattern itself never turns, so it stays crisp.
/// </summary>
/// <param name="foot">How far down the page it goes.</param>
internal sealed class WheelBurst(DialWheel wheel, float foot = 332) : IDisposable
{
    // From, to (degrees), how strong, and which of its types.
    private static readonly (float From, float To, float Height, int Type)[] Bands =
        [(-22, -15.5f, 0.75f, 2), (-14, -12.6f, 0.8f, 1), (-11, -2.5f, 1.1f, 1), (-1, 0.6f, 0.8f, 1), (2.6f, 10.5f, 1, 2), (12, 13.2f, 0.8f, 2), (15, 22, 1.1f, 1)];
    private const float Cell = 2, Most = 0.66f;

    // Where each cell of the pattern stands, for one size of page.
    private (float Left, float Top, int Across, int Down) _made;
    private float[] _radius = [], _degrees = [];
    private SKColor[] _pixels = [];
    private SKBitmap? _woven;

    /// <param name="inside">The slice it shows in.</param>
    /// <param name="turned">How far the slice stands from its place, in degrees.</param>
    /// <param name="strength">0 to 1: it comes and goes with its slice.</param>
    public void Paint(ChipArt a, SKPath inside, IReadOnlyList<SKColor> types, float turned, float strength)
    {
        if (types.Count == 0 || strength <= 0) return;
        var (near, far) = (400f, a.Page.Width);
        SKColor[][] levels = [.. new[] { types[0], types[^1] }.Select(color => new[]
            { DialTone.Current.Panel, DialArt.Strength(color, 0.22f), DialArt.Strength(color, 0.22f + (Most - 0.22f) * 0.5f), DialArt.Strength(color, Most) })];
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * MathF.Min(1, strength))), IsAntialias = true };
        a.Inside(inside, () =>
        {
            if (PixelArt.On) Weave(a, levels, turned, near, far, paint);
            else Fade(a, levels, turned, near, far, paint);
        });
    }

    private void Weave(ChipArt a, SKColor[][] levels, float turned, float near, float far, SKPaint paint)
    {
        Measure(a.Page);
        var (left, top, across, down) = _made;
        Span<float> from = stackalloc float[Bands.Length], to = stackalloc float[Bands.Length];
        for (var i = 0; i < Bands.Length; i++) (from[i], to[i]) = (Bands[i].From + turned, Bands[i].To + turned);
        for (var at = 0; at < _pixels.Length; at++)
        {
            var color = SKColors.Transparent;
            if (_radius[at] is var r && r >= near && _degrees[at] is var d && d >= from[0] && d < to[^1])
                for (var i = 0; i < Bands.Length; i++)
                {
                    if (d < from[i] || d >= to[i]) continue;
                    color = ChipBeams.Weave(at % across, at / across, (r - near) / (far - near) * 3.2f * Bands[i].Height, levels[Bands[i].Type - 1]);
                    break;
                }
            _pixels[at] = color;
        }
        _woven!.Pixels = _pixels;
        using var image = SKImage.FromBitmap(_woven);
        a.Canvas.DrawImage(image, SKRect.Create(left, top, across * Cell, down * Cell), ChipArt.Nearest, paint);
    }

    private void Measure(ChipPage page)
    {
        var left = MathF.Floor((wheel.X + 300) / Cell) * Cell;
        var top = -MathF.Ceiling(page.Spare / Cell) * Cell;
        var made = (left, top, (int)MathF.Ceiling((page.Width - left) / Cell) + 1, (int)MathF.Ceiling((foot + page.Spare - top) / Cell) + 1);
        if (made == _made && _woven is not null) return;
        _made = made;
        _woven?.Dispose();
        _woven = new SKBitmap(made.Item3, made.Item4, SKColorType.Rgba8888, SKAlphaType.Premul);
        (_radius, _degrees, _pixels) = (new float[made.Item3 * made.Item4], new float[made.Item3 * made.Item4], new SKColor[made.Item3 * made.Item4]);
        for (var i = 0; i < _pixels.Length; i++)
            (_radius[i], _degrees[i]) = wheel.Of(new(left + (i % made.Item3 + 0.5f) * Cell, top + (i / made.Item3 + 0.5f) * Cell));
    }

    private void Fade(ChipArt a, SKColor[][] levels, float turned, float near, float far, SKPaint paint)
    {
        foreach (var (from, to, height, type) in Bands)
        {
            var colors = levels[type - 1];
            float At(int level) => MathF.Min(1, (near + (far - near) * level / (3.2f * height)) / (far * 1.2f));
            using var shader = SKShader.CreateRadialGradient(new(wheel.X, wheel.Y), far * 1.2f, [colors[0].WithAlpha(0), colors[1], colors[2], colors[3]], [At(0), At(1), At(2), At(3)], SKShaderTileMode.Clamp);
            paint.Shader = shader;
            using var band = DialArt.Path(wheel.Slice(near, far * 1.3f, from + turned, to + turned, 0));
            a.Canvas.DrawPath(band, paint);
            paint.Shader = null;
        }
    }

    public void Dispose() => _woven?.Dispose();
}
