using PKForge.App.Services;
using SkiaSharp;

namespace PKForge.App.Views;

// The waiting bar for the fingers: the same bar, its way out a plate at its end.
public sealed partial class LoadingOverlay
{
    // What comes in under a finger that was still tapping must not be stopped by it.
    private const int FirstMs = 450;

    private readonly bool _touch = TouchMode.On;
    private readonly long _since = Environment.TickCount64;
    private TouchBoard? _board;

    private TouchBoard Board => _board ??= new(_canvas, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface))
    {
        Busy = () => _closed || Environment.TickCount64 - _since < FirstMs,
    };

    private void PaintTouch(TouchArt a)
    {
        var (p, t) = (a.P, DialTone.Current);
        const float cap = 58, stop = 92;
        var (y0, y1) = (p.Height - 82, p.Height - 14);
        var m = (y0 + y1) / 2;
        var count = _count;
        var counted = count.Length == 0 ? 0 : ChipArt.Measure(count) + 18;
        var (title, size) = TouchArt.Sized(_title, 330 - counted);
        var words = MathF.Max(ChipArt.Measure(title, size) + counted, _note is null ? 0 : ChipArt.Measure(_note));
        var wide = Math.Clamp(cap + words + stop + 62, 390, 560);
        var x1 = p.Width - 18;
        var x0 = x1 - wide;
        DialPoint[] Lean(float from, float to, float top, float bottom) =>
            [new(from + (y1 - top) / 3, top, 2), new(to + (y1 - top) / 3 - 22, top, 2), new(to + (y1 - bottom) / 3 - 22, bottom, 2), new(from + (y1 - bottom) / 3, bottom, 2)];

        a.A.Plate(Lean(x0, x1, y0, y1), DialPlate.Cold, shadow: true);
        a.A.Plate(Lean(x0 + 1.5f, x0 + cap, y0 + 1.5f, y1 - 1.5f), DialPlate.Flat(t.Dark));
        if (Ready() && _sprite is { } mon)
        {
            // Its feet on the bar's foot; it faces the way the gauge fills.
            var u = p.Unit;
            var fit = MathF.Min(52 * u / mon.Width, 52 * u / mon.Height);
            if (fit >= 1) fit = MathF.Floor(fit);
            var (w, h) = (mon.Width * fit / u, mon.Height * fit / u);
            var cx = MathF.Round((x0 + cap / 2 + 8) * u) / u;
            var feet = MathF.Round((y1 - 6 - MathF.Abs(MathF.Sin(_tick / 3f)) * 5) * u) / u;
            var c = a.A.Canvas;
            c.Save();
            c.Scale(-1, 1, cx, 0);
            c.DrawImage(mon, SKRect.Create(cx - w / 2, feet - h, w, h), fit >= 1 ? ChipArt.Nearest : ChipArt.Soft);
            c.Restore();
        }

        var x = x0 + cap + 24;
        var end = x1 - stop - 14;
        var line = _note is null ? m - 8 : m - 16;
        a.A.Text(title, x, line, t.Rim, size, shade: t.Shade);
        if (count.Length > 0) a.A.Text(ChipArt.Fit(count, end - x - ChipArt.Measure(title, size) - 8), end, line + 1, t.ColdInk, align: SKTextAlign.Right, shade: t.Shade);
        if (_note is not null) a.A.Text(ChipArt.Fit(_note, end - x), x, m + 4, TouchArt.Soft, shade: t.Shade);
        a.A.Rect(x, y1 - 16, end, y1 - 10, t.Line);
        if (_fraction is { } part) a.A.Rect(x, y1 - 16, x + (end - x) * (float)part, y1 - 10, FillTop);
        else
        {
            // How long it takes isn't known: a piece that goes back and forth.
            var at = (1 - MathF.Cos(_tick / 9f)) / 2;
            var piece = (end - x) * 0.25f;
            a.A.Rect(x + (end - x - piece) * at, y1 - 16, x + (end - x - piece) * at + piece, y1 - 10, FillTop);
        }
        var off = Cancellation.IsCancellationRequested;
        a.Button(Lean(x1 - stop + 4, x1 - 5, y0 + 5, y1 - 5), "Cancel", null, off ? null : Cancel, off ? TouchLook.Off : TouchLook.Cold);
    }
}
