using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// Where the Pokémon two saves share stand in the part their wheels share: shoulder to shoulder when they
/// are many, in a few balanced rows and larger when they are few, each of them once. When they don't all
/// fit the first ones do.
/// </summary>
internal static class SaveCrowd
{
    // One Pokémon's room at the smallest size, three screen pixels to one of its own.
    private const float Wide = 17, High = 13;
    // From this much room on they stand whole inside, clear of the plates.
    private const float Few = 1.7f;

    /// <param name="inside">Whether a point is in the shape.</param>
    /// <param name="covered">What lies over a part of it: nobody stands behind while there is room elsewhere.</param>
    /// <param name="loose">How far apart they stand when there are many.</param>
    public static (IReadOnlyList<SKPoint> Spots, float Step) Of(int count, SKRect bounds, Func<float, float, bool> inside, IReadOnlyList<SKRect> covered, float loose)
    {
        if (count == 0) return ([], 3);
        for (var spread = 4f; spread >= Few; spread -= 0.1f)
            if (Rows(count, spread, bounds, inside, covered) is { } rows) return (rows, Math.Clamp(MathF.Floor(spread * 2.2f), 3, 7));

        // The widest spacing that still has a place for each.
        var (near, far) = (1f, Few);
        if (Places(near, bounds, inside, covered).Count < count) far = near;
        for (var i = 0; i < 14 && far - near > 0.02f; i++)
        {
            var middle = (near + far) / 2;
            if (Places(middle, bounds, inside, covered).Count >= count) near = middle; else far = middle;
        }
        // Many of them: as loose as asked, or as tight as it takes.
        if (loose > near && Places(loose, bounds, inside, []).Count >= count) near = loose;
        var places = Places(near, bounds, inside, covered);
        if (places.Count < count) places = [.. places.Concat(Places(near, bounds, inside, []).Except(places))];
        // The ones left over are taken from the ends.
        if (places.Count > count) places = [.. places.OrderBy(p => MathF.Abs(p.Y - bounds.MidY) + MathF.Abs(p.X - bounds.MidX) * 0.5f).Take(count)];
        return ([.. places.OrderBy(p => p.Y).ThenBy(p => p.X)], Math.Clamp(MathF.Floor(near * 3 / 1.1f), 3, 6));
    }

    /// <summary>A few in rows as full as each other, or null when that many don't fit so far apart.</summary>
    private static List<SKPoint>? Rows(int count, float spread, SKRect bounds, Func<float, float, bool> inside, IReadOnlyList<SKRect> covered)
    {
        var (dx, dy) = (Wide * spread, High * spread * 1.1f);
        var (halfWide, halfTall) = (dx * 0.42f, dy * 0.42f);
        List<SKPoint>? best = null;
        // One row in the middle, or the middle between two.
        foreach (var shift in new[] { 0f, 0.5f })
        {
            var rows = new List<(float Y, float Left, float Right, int Room)>();
            var most = (int)(bounds.Height / 2 / dy) + 1;
            for (var row = -most; row <= most; row++)
            {
                var y = bounds.MidY + (row + shift) * dy;
                if (y - halfTall < bounds.Top || y + halfTall > bounds.Bottom) continue;
                if (covered.Any(plate => plate.Top < y + halfTall && plate.Bottom > y - halfTall)) continue;
                bool Stands(float x) => inside(x, y - halfTall) && inside(x, y + halfTall);
                if (!Stands(bounds.MidX)) continue;
                float Edge(float inner, float outer)
                {
                    for (var i = 0; i < 10; i++) { var x = (inner + outer) / 2; if (Stands(x)) inner = x; else outer = x; }
                    return inner;
                }
                var (left, right) = (Edge(bounds.MidX, bounds.Left), Edge(bounds.MidX, bounds.Right));
                if (right - left >= halfWide * 2) rows.Add((y, left, right, 1 + (int)((right - left - halfWide * 2) / dx)));
            }
            if (rows.Sum(row => row.Room) < count) continue;
            // One at a time to the row with the most room left, the ones near the middle first.
            var taken = new int[rows.Count];
            for (var i = 0; i < count; i++)
            {
                var to = Enumerable.Range(0, rows.Count).Where(r => taken[r] < rows[r].Room)
                    .MinBy(r => (taken[r] + 0.5f) / rows[r].Room + MathF.Abs(rows[r].Y - bounds.MidY) / bounds.Height * 0.6f);
                taken[to]++;
            }
            var spots = new List<SKPoint>(count);
            for (var r = 0; r < rows.Count; r++)
                for (var i = 0; i < taken[r]; i++) spots.Add(new((rows[r].Left + rows[r].Right) / 2 + (i - (taken[r] - 1) / 2f) * dx, rows[r].Y));
            // The one whose middle is the shape's.
            if (best is null || MathF.Abs(spots.Average(p => p.Y) - bounds.MidY) < MathF.Abs(best.Average(p => p.Y) - bounds.MidY) - 1) best = spots;
        }
        return best;
    }

    private static List<SKPoint> Places(float spread, SKRect bounds, Func<float, float, bool> inside, IReadOnlyList<SKRect> covered)
    {
        var places = new List<SKPoint>();
        var (dx, dy) = (Wide * spread, High * spread);
        // Tight, they fill it to its edge and are cut there; loose, they stand whole inside it.
        var edge = Math.Clamp((spread - 1) * 14 - 7, -7, 12);
        var rows = (int)(bounds.Height / 2 / dy) + 1;
        var columns = (int)(bounds.Width / 2 / dx) + 1;
        for (var row = -rows; row <= rows; row++)
            for (var column = -columns; column <= columns; column++)
            {
                var at = new SKPoint(bounds.MidX + (column + ((row & 1) != 0 ? 0.5f : 0)) * dx, bounds.MidY + row * dy);
                if (Stands(at) && !covered.Any(plate => plate.Contains(at.X, at.Y))) places.Add(at);
            }
        return places;

        bool Stands(SKPoint at) => edge > 0
            ? inside(at.X - edge, at.Y) && inside(at.X + edge, at.Y) && inside(at.X, at.Y - edge) && inside(at.X, at.Y + edge) && at.Y - edge > bounds.Top && at.Y + edge < bounds.Bottom
            : inside(at.X, at.Y) || inside(at.X + edge, at.Y) || inside(at.X - edge, at.Y) || inside(at.X, at.Y + edge) || inside(at.X, at.Y - edge);
    }
}
