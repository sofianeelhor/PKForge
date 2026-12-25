using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// A Bank search result as a row of the Black and White Pokédex: a plate in two tones, slanted at
/// its far end, with a dark cap holding the box icon, then the number, the name and the level, a
/// star when shiny and a gold tag when it holds an item. The cursor's plate slides out, lights up,
/// gets a white frame and the ▶ arrow. Drawn in a 100-high design row through the pixel grid, so it
/// follows the Pixel / Smooth setting.
/// </summary>
internal static class SearchListPaint
{
    private static ColorTheme T => ColorTheme.Current;

    private static SKColor Outline => MenuPaint.Outline;

    private static SKPath Quad(SKPoint a, SKPoint b, SKPoint c2, SKPoint d) => MenuPaint.Quad(a, b, c2, d);

    /// <summary>A five-pointed star, the games' shiny mark.</summary>
    public static void PaintStar(SKCanvas c, SKPoint center, float radius, SKColor color)
    {
        using var path = new SKPath();
        for (var i = 0; i < 10; i++)
        {
            var angle = -MathF.PI / 2 + i * MathF.PI / 5;
            var length = i % 2 == 0 ? radius : radius * 0.45f;
            var p = new SKPoint(center.X + MathF.Cos(angle) * length, center.Y + MathF.Sin(angle) * length);
            if (i == 0) path.MoveTo(p); else path.LineTo(p);
        }
        path.Close();
        using var fill = new SKPaint { Color = color, IsAntialias = true };
        c.DrawPathPx(path, fill);
    }

    /// <summary>
    /// The scroll bar: a dark slot with ▲ and ▼ at its ends, and a plate in the rows' two tones,
    /// with grip lines, over the part of the list on screen. Drawn on a grid of 14 units across the
    /// track's width, so it keeps the same pixel art at any size. Nothing when everything shows.
    /// </summary>
    public static void ScrollBar(SKCanvas c, SKRect track, int count, int top, int visible, float unit)
    {
        if (count <= visible || track.Height <= 0) return;
        var g = track.Width / 14f;
        var rows = (int)MathF.Floor(track.Height / g);
        // A rectangle in grid units, both ends included, as in the Aseprite file.
        SKRect At(int x0, int y0, int x1, int y1) =>
            new(track.Left + x0 * g, track.Top + y0 * g, track.Left + (x1 + 1) * g, track.Top + (y1 + 1) * g);
        void Fill(SKRect r, SKColor color) { using var paint = new SKPaint { Color = color }; c.DrawRectPx(r, paint); }

        const int cx = 7;
        int slotTop = 9, slotBottom = rows - 10;
        Fill(At(cx - 5, slotTop, cx + 5, slotBottom), Outline);
        Fill(At(cx - 4, slotTop + 1, cx + 4, slotBottom - 1), PksmPaint.Mix(T.Well, T.Shadow, 0.55f));

        using (var arrow = new SKPaint { Color = T.Rim, IsAntialias = true })
        {
            float Px(float x) => track.Left + x * g;
            float Py(float y) => track.Top + y * g;
            using (var up = Quad(new(Px(cx - 5), Py(7)), new(Px(cx + 0.5f), Py(1)), new(Px(cx + 0.5f), Py(1)), new(Px(cx + 6), Py(7))))
                c.DrawPathPx(up, arrow);
            using var down = Quad(new(Px(cx - 5), Py(rows - 7)), new(Px(cx + 6), Py(rows - 7)), new(Px(cx + 0.5f), Py(rows - 1)), new(Px(cx + 0.5f), Py(rows - 1)));
            c.DrawPathPx(down, arrow);
        }

        // The plate over the shown rows, at least 12 units tall.
        var room = slotBottom - slotTop - 1;
        var height = Math.Clamp((int)MathF.Round(room * (float)visible / count), 12, room);
        var t0 = slotTop + 1 + (int)MathF.Round((room - height) * (float)top / Math.Max(1, count - visible));
        var t1 = t0 + height - 1;
        var mid = (t0 + t1) / 2;
        Fill(At(cx - 6, t0 - 1, cx + 6, t1 + 1), Outline);
        MenuPaint.TwoTone(c, At(cx - 5, t0, cx + 5, t1), At(cx - 5, t0, cx + 5, mid), PksmPaint.Mix(T.TabActiveTop, SKColors.White, 0.08f), T.TabActiveBottom);
        Fill(At(cx - 4, t0 + 1, cx + 4, t0 + 1), PksmPaint.Mix(T.TabActiveTop, SKColors.White, 0.4f));
        foreach (var k in new[] { -3, 0, 3 }) Fill(At(cx - 3, mid + k, cx + 3, mid + k), Outline);
    }
}
