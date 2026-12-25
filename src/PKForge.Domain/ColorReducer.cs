namespace PKForge.Domain;

/// <summary>
/// Brings a picture down to a few colours, as a console's palette did. A colour weighs the square
/// root of its surface, more when it is vivid: a small bright mark keeps its colour beside a large
/// plain ground.
/// </summary>
public static class ColorReducer
{
    private const int Bins = 1 << 15;

    /// <param name="pixels">Opaque colours, 0xAARRGGBB; replaced in place.</param>
    public static void Reduce(Span<uint> pixels, int colors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(colors, 1);
        var counts = new int[Bins];
        foreach (var pixel in pixels) counts[BinOf(pixel)]++;
        var dots = new List<Dot>();
        for (var bin = 0; bin < Bins; bin++)
        {
            if (counts[bin] == 0) continue;
            var (r, g, b) = ((bin >> 10 << 3) + 4, (bin >> 5 & 31) * 8 + 4, (bin & 31) * 8 + 4);
            var vivid = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
            dots.Add(new Dot(bin, r, g, b, MathF.Sqrt(counts[bin]) * (1 + vivid / 110f)));
        }
        var palette = Gather(dots, Cut(dots, colors));
        var to = new uint[Bins];
        foreach (var dot in dots)
        {
            var (r, g, b) = palette[Nearest(palette, dot)];
            to[dot.Bin] = 0xFF000000 | Byte(r) << 16 | Byte(g) << 8 | Byte(b);
        }
        for (var i = 0; i < pixels.Length; i++) pixels[i] = to[BinOf(pixels[i])];
    }

    private readonly record struct Dot(int Bin, float R, float G, float B, float Weight);

    private static int BinOf(uint pixel) => (int)(pixel >> 19 & 31) << 10 | (int)(pixel >> 11 & 31) << 5 | (int)(pixel >> 3 & 31);
    private static uint Byte(float value) => (uint)Math.Clamp((int)MathF.Round(value), 0, 255);

    /// <summary>The colours parted in as many boxes as asked, the one that errs most first, across its longest side.</summary>
    private static List<(float R, float G, float B)> Cut(List<Dot> dots, int colors)
    {
        var boxes = new List<List<Dot>> { dots };
        while (boxes.Count < colors)
        {
            var worst = boxes.Where(box => box.Count > 1).MaxBy(Error);
            if (worst is null) break;
            float Range(Func<Dot, float> of) => worst.Max(of) - worst.Min(of);
            var (r, g, b) = (Range(d => d.R), Range(d => d.G), Range(d => d.B));
            List<Dot> sorted = [.. r >= g && r >= b ? worst.OrderBy(d => d.R) : g >= b ? worst.OrderBy(d => d.G) : worst.OrderBy(d => d.B)];
            var (half, sum, at) = (sorted.Sum(d => d.Weight) / 2, 0f, 0);
            while (at < sorted.Count - 1 && (sum += sorted[at].Weight) < half) at++;
            at = Math.Clamp(at, 1, sorted.Count - 1);
            boxes.Remove(worst);
            boxes.Add(sorted[..at]);
            boxes.Add(sorted[at..]);
        }
        return [.. boxes.Select(Mean)];
    }

    private static (float R, float G, float B) Mean(List<Dot> box)
    {
        float r = 0, g = 0, b = 0, sum = 0;
        foreach (var d in box) (r, g, b, sum) = (r + d.R * d.Weight, g + d.G * d.Weight, b + d.B * d.Weight, sum + d.Weight);
        return (r / sum, g / sum, b / sum);
    }

    private static float Error(List<Dot> box)
    {
        var (r, g, b) = Mean(box);
        return box.Sum(d => d.Weight * ((d.R - r) * (d.R - r) + (d.G - g) * (d.G - g) + (d.B - b) * (d.B - b)));
    }

    /// <summary>Each colour goes to the nearest of the palette, and the palette to the middle of its colours, a few times over.</summary>
    private static List<(float R, float G, float B)> Gather(List<Dot> dots, List<(float R, float G, float B)> palette)
    {
        for (var round = 0; round < 6; round++)
        {
            var sums = new (float R, float G, float B, float Weight)[palette.Count];
            foreach (var d in dots)
            {
                ref var sum = ref sums[Nearest(palette, d)];
                sum = (sum.R + d.R * d.Weight, sum.G + d.G * d.Weight, sum.B + d.B * d.Weight, sum.Weight + d.Weight);
            }
            for (var i = 0; i < palette.Count; i++)
                if (sums[i].Weight > 0) palette[i] = (sums[i].R / sums[i].Weight, sums[i].G / sums[i].Weight, sums[i].B / sums[i].Weight);
        }
        return palette;
    }

    private static int Nearest(List<(float R, float G, float B)> palette, Dot d)
    {
        var (best, near) = (0, float.MaxValue);
        for (var i = 0; i < palette.Count; i++)
        {
            var (r, g, b) = palette[i];
            var far = (d.R - r) * (d.R - r) + (d.G - g) * (d.G - g) + (d.B - b) * (d.B - b);
            if (far < near) (best, near) = (i, far);
        }
        return best;
    }
}
