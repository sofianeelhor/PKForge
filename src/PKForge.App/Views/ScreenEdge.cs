using System.Runtime.CompilerServices;
using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The strip beside a phone's camera. Everything that is read or touched stays clear of it, but a page's
/// ground goes on to the screen's edge: a canvas as wide as the window reaches into the strip, is painted as if
/// it did not (<see cref="PaintGuard"/>, <see cref="TouchGuard"/>), and what stood at its side is carried on.
/// Without a camera in the way, as on a handheld, none of this happens.
/// </summary>
internal static class ScreenEdge
{
    private sealed class Reaching
    {
        public Thickness Margin;
        public int Left, Right, Room;
        public (float Unit, float From, float Step, SKColor Page, SKColor Line)? Grid;
        public readonly List<SKColor> Veils = [];
        // How far inside its side a page's last line of pixels is taken: past the outline of what stands there.
        public int Inside;
        // What leans on the page, and from which height down.
        public (float Slope, float From)? Lean;
        public readonly List<(int Top, int Foot)> Cuts = [];
    }

    private static readonly ConditionalWeakTable<View, Reaching> Views = [];
    private static readonly List<WeakReference<View>> Known = [];
    private static Reaching? _painting;
    private static int _left, _right;

    /// <summary>The camera is at the right.</summary>
    public static bool OnRight => _right > 0;

    /// <summary>The strips as Android tells them, in pixels.</summary>
    public static void Set(int left, int right)
    {
        if ((left, right) == (_left, _right)) return;
        (_left, _right) = (left, right);
        // The phone was turned over: the camera is on the other side now.
        MainThread.BeginInvokeOnMainThread(() =>
        {
            Known.RemoveAll(k => !k.TryGetTarget(out _));
            foreach (var known in Known.ToArray())
                if (known.TryGetTarget(out var view))
                    // A page closed since: its canvas is gone, and nothing is left to carry on.
                    try { Reach(view); (view as SKCanvasView)?.InvalidateSurface(); }
                    catch (ObjectDisposedException) { Known.Remove(known); }
        });
    }

    /// <summary>Lets a view as wide as the window go on into the strips. Any other stays as it is.</summary>
    public static void Reach(View? view)
    {
#if ANDROID
        if (view is null) return;
        var known = Views.TryGetValue(view, out var it);
        if (!known && _left == 0 && _right == 0) return;
        if (known && it!.Left == _left && it.Right == _right) return;
        if (view.Handler?.PlatformView is not Android.Views.View { IsAttachedToWindow: true } native
            || Platform.CurrentActivity?.Window?.DecorView is not { } decor || native.RootView != decor) return;
        var room = decor.Width - decor.PaddingLeft - decor.PaddingRight;
        if (!known)
        {
            var at = new int[2];
            native.GetLocationInWindow(at);
            if (native.Width != room || at[0] != decor.PaddingLeft) return;
            Views.Add(view, it = new Reaching { Margin = view.Margin });
            Known.Add(new(view));
        }
        (it!.Left, it.Right, it.Room) = (_left, _right, room);
        for (var above = native.Parent as Android.Views.ViewGroup; above is not null; above = above.Parent as Android.Views.ViewGroup)
        {
            above.SetClipChildren(false);
            above.SetClipToPadding(false);
        }
        var density = native.Context?.Resources?.DisplayMetrics?.Density ?? 1;
        var margin = new Thickness(it.Margin.Left - _left / density, it.Margin.Top, it.Margin.Right - _right / density, it.Margin.Bottom);
        // Asked for while it is painted: laid out after that.
        view.Dispatcher.Dispatch(() =>
        {
            // The setup lies on the window itself, outside any page.
            if (native.Parent == decor && native.LayoutParameters is Android.Views.ViewGroup.MarginLayoutParams own)
            {
                own.SetMargins(-it.Left, 0, -it.Right, 0);
                native.LayoutParameters = own;
            }
            else view.Margin = margin;
        });
#endif
    }

    /// <summary>How much of a view's width, in pixels, is strip at its left and its right.</summary>
    public static (int Left, int Right) Of(object? view, float width) =>
        view is View v && Views.TryGetValue(v, out var it) && MathF.Abs(width - it.Room - it.Left - it.Right) <= 2
            ? (it.Left, Math.Max(0, (int)width - it.Room - it.Left)) : (0, 0);

    /// <summary>A canvas's size without the strips: what its page is laid out on.</summary>
    public static SKSize PageSize(this SKCanvasView canvas)
    {
        var size = canvas.CanvasSize;
        var (left, right) = Of(canvas, size.Width);
        return new(size.Width - left - right, size.Height);
    }

    // ── What the strips show ───────────────────────────────────────────────

    /// <summary>The page being painted stands on a grid: it goes on in the strips.</summary>
    public static void Grid(float unit, float from, float step, SKColor page, SKColor line)
    {
        if (_painting is { } it) it.Grid = (unit, from, step, page, line);
    }

    /// <summary>The grid told so far: a layer drawn from its kept picture tells it again.</summary>
    public static (float Unit, float From, float Step, SKColor Page, SKColor Line)? Ground
    {
        get => _painting?.Grid;
        set { if (_painting is { } it) it.Grid = value; }
    }

    /// <summary>What stands at the side of the page being painted has an outline this thick, not to be spread.</summary>
    public static void Outline(float pixels)
    {
        if (_painting is { } it) it.Inside = Math.Max(it.Inside, (int)MathF.Ceiling(pixels));
    }

    /// <summary>What crosses the page being painted leans: it goes on leaning in the strips, below this height.</summary>
    public static void Lean(float slope, float from)
    {
        if (_painting is { } it) it.Lean = (slope, from);
    }

    /// <summary>Between these heights a row runs off the page's right side, cut anywhere: it ends there, and the strip shows what is around it.</summary>
    public static void Cut(float top, float foot) => _painting?.Cuts.Add(((int)MathF.Floor(top), (int)MathF.Ceiling(foot)));

    /// <summary>The page being painted is darkened, all of it.</summary>
    public static void Veil(SKColor dark) => _painting?.Veils.Add(dark);

    /// <summary>Paints a page between the strips, then the strips.</summary>
    public static void Paint(object? sender, SKPaintSurfaceEventArgs args, EventHandler<SKPaintSurfaceEventArgs> paint)
    {
        Reach(sender as View);
        var (left, right) = Of(sender, args.Info.Width);
        if (left + right == 0 || !Views.TryGetValue((View)sender!, out var it)) { paint(sender, args); return; }
        var info = args.Info.WithSize(args.Info.Width - left - right, args.Info.Height);
        var canvas = args.Surface.Canvas;
        var before = _painting;
        _painting = it;
        it.Veils.Clear();
        it.Cuts.Clear();
        (it.Grid, it.Inside, it.Lean) = (null, 0, null);
        var saved = canvas.Save();
        try
        {
            canvas.Translate(left, 0);
            canvas.ClipRect(SKRect.Create(info.Width, info.Height));
            paint(sender, new SKPaintSurfaceEventArgs(args.Surface, info));
        }
        finally
        {
            canvas.RestoreToCount(saved);
            _painting = before;
        }
        CarryOn(args.Surface, args.Info, left, info.Width, it);
    }

    // Each line of the page's side goes on to the screen's edge: a tab that ran off the page runs off the screen.
    private static void CarryOn(SKSurface surface, SKImageInfo info, int left, int width, Reaching it)
    {
        surface.Canvas.Flush();
        using var pixels = surface.PeekPixels();
        if (pixels is null || info.BytesPerPixel != 4) return;
        var all = pixels.GetPixelSpan<uint>();
        var stride = pixels.RowBytes / 4;
        var end = left + width;
        var (page, line) = it.Grid is { } g ? Shades(info, g.Page, g.Line, it.Veils) : (0u, 0u);
        var plainLeft = left > 0 ? Plain(all, stride, info.Height, left + it.Inside, 1, page) : null;
        var plainRight = end < info.Width ? Plain(all, stride, info.Height, end - 1 - it.Inside, -1, page) : null;
        for (var y = 0; y < info.Height; y++)
        {
            var row = all.Slice(y * stride, info.Width);
            if (it.Lean is { } lean && y >= lean.From)
            {
                for (var x = 0; x < left; x++) row[x] = all[Beside(y, x - left, lean) * stride + left + it.Inside];
                for (var x = end; x < info.Width; x++) row[x] = all[Beside(y, x - end + 1, lean) * stride + end - 1 - it.Inside];
                continue;
            }
            var (first, last) = (left + it.Inside, end - 1 - it.Inside);
            // One of the grid's uprights stands at the very side: the page is what is just past it.
            if (it.Grid is { } g0)
            {
                var thick = (int)MathF.Ceiling(g0.Unit);
                if (row[first] == line && row[first + thick] == page) first += thick;
                if (row[last] == line && row[last - thick] == page) last -= thick;
            }
            // A picture or a line of text at the side is not spread: the ground goes on instead.
            row[..left].Fill(plainLeft?[y] ?? row[first]);
            row[end..].Fill(plainRight?[y] ?? row[last]);
            if (it.Grid is not { } grid) continue;
            if (left > 0 && (plainLeft?[y] ?? row[first]) == page)
                for (var x = grid.From - grid.Step; (x + 1) * grid.Unit > -left; x -= grid.Step) Upright(row[..left], left, x, grid.Unit, line);
            if (end < info.Width && (plainRight?[y] ?? row[last]) == page)
                for (var x = grid.From + MathF.Ceiling((width / grid.Unit - grid.From - 1) / grid.Step) * grid.Step; x * grid.Unit < info.Width - left; x += grid.Step) Upright(row[end..], left - end, x, grid.Unit, line);
        }

        if (end < info.Width)
            foreach (var cut in it.Cuts)
            {
                var (top, foot) = (Math.Clamp(cut.Top, 0, info.Height), Math.Clamp(cut.Foot, 0, info.Height));
                var around = top > 0 ? top - 1 : Math.Min(foot, info.Height - 1);
                var shade = all[around * stride + end - 1 - it.Inside];
                var grid = it.Grid is { } g1 && (shade == page || shade == line) ? it.Grid : null;
                for (var y = top; y < foot; y++)
                {
                    var strip = all.Slice(y * stride + end, info.Width - end);
                    strip.Fill(shade);
                    if (grid is not { } g2) continue;
                    var into = (y / g2.Unit - g2.From) % g2.Step;
                    strip.Fill(into is >= 0 and < 1 ? line : page);
                    for (var x = g2.From + MathF.Ceiling((width / g2.Unit - g2.From - 1) / g2.Step) * g2.Step; x * g2.Unit < info.Width - left; x += g2.Step) Upright(strip, left - end, x, g2.Unit, line);
                }
            }

        int Beside(int y, int away, (float Slope, float From) lean) => Math.Clamp(y - (int)MathF.Round(away * lean.Slope), (int)MathF.Ceiling(lean.From), info.Height - 1);

        static void Upright(Span<uint> strip, int origin, float x, float unit, uint line)
        {
            var from = Math.Clamp(origin + (int)MathF.Round(x * unit), 0, strip.Length);
            var to = Math.Clamp(origin + (int)MathF.Round((x + 1) * unit), from, strip.Length);
            strip[from..to].Fill(line);
        }
    }

    // What the strip beside one side shows: the page's ground, the colour its side is most made of when no grid is told.
    private static uint[] Plain(Span<uint> all, int stride, int height, int x, int inward, uint page)
    {
        // Wider and taller than any block of scaled-up pixel art: only a real band counts.
        const int Across = 32, Tall = 16;
        var own = new uint?[height];
        for (var y = 0; y < height; y++)
        {
            var c = all[y * stride + x];
            var flat = true;
            for (var i = 1; i <= Across && flat; i++) flat = all[y * stride + x + i * inward] == c;
            if (flat) own[y] = c;
        }
        // A band only a few lines tall is a hairline.
        for (var y = 0; y < height;)
        {
            var to = y;
            while (to < height && own[to] is { } c && c == own[y]) to++;
            if (to == y) { y++; continue; }
            if (to - y < Tall) for (var k = y; k < to; k++) own[k] = null;
            y = to;
        }
        uint ground = page;
        if (ground == 0)
        {
            var count = new Dictionary<uint, int>();
            foreach (var c in own) if (c is { } v) count[v] = count.GetValueOrDefault(v) + 1;
            ground = count.Count == 0 ? all[x] : count.MaxBy(k => k.Value).Key;
        }
        // Only the ground: a picture, a tab or a line carried on would be stretched, and art has wide plain patches too.
        var result = new uint[height];
        result.AsSpan().Fill(ground);
        return result;
    }

    // The grid's two colours as they come out of this canvas, under what darkened the page.
    private static (uint Page, uint Line) Shades(SKImageInfo info, SKColor page, SKColor line, List<SKColor> veils)
    {
        using var small = SKSurface.Create(info.WithSize(2, 1));
        if (small is null) return (0, 0);
        using var ink = new SKPaint { IsAntialias = false, Color = page };
        small.Canvas.Clear();
        small.Canvas.DrawRect(0, 0, 2, 1, ink);
        ink.Color = line;
        small.Canvas.DrawRect(1, 0, 1, 1, ink);
        foreach (var veil in veils)
        {
            ink.Color = veil;
            small.Canvas.DrawRect(0, 0, 2, 1, ink);
        }
        small.Canvas.Flush();
        using var pixels = small.PeekPixels();
        var span = pixels.GetPixelSpan<uint>();
        return (span[0], span[1]);
    }

    /// <summary>A touch as the page knows it: from where the page begins, not the screen.</summary>
    public static void Touch(object? sender, SKTouchEventArgs args, EventHandler<SKTouchEventArgs> touch)
    {
        var (left, _) = sender switch
        {
            SKCanvasView canvas => Of(canvas, canvas.CanvasSize.Width),
            SKGLView park => Of(park, park.CanvasSize.Width),
            _ => (0, 0),
        };
        if (left == 0) { touch(sender, args); return; }
        var inner = new SKTouchEventArgs(args.Id, args.ActionType, args.MouseButton, args.DeviceType, new SKPoint(args.Location.X - left, args.Location.Y), args.InContact, args.WheelDelta, args.Pressure);
        try { touch(sender, inner); }
        finally { args.Handled = inner.Handled; }
    }
}
