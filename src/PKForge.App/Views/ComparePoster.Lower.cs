using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The poster's lower screen: both of them whole, and in plain words what each does better.</summary>
internal sealed partial class ComparePoster
{
    private const float Floor = 206, Cut = 208;
    private const int Rows = 4;

    private IReadOnlyList<string>[] _better;
    private int _crying = -1;

    /// <summary>The line between the two at a height; it goes on with the same circle on a taller screen.</summary>
    private static float CutAt(float y) => Cut + Dial.E(y);

    protected override void PaintLower(ChipArt a)
    {
        var t = DialTone.Current;
        var (w, top, bottom) = (a.Page.Width, -a.Page.Spare, 360 + a.Page.Spare);
        var middle = w / 2 - 413 / 2f;
        float Edge(float y) => middle + CutAt(y);
        for (var side = 0; side < 2; side++)
        {
            var which = side;
            DialPoint[] window = side == 0
                ? [new(-8, Floor), new(-8, top - 8), .. Down(top - 8, Floor, Edge)]
                : [new(w + 8, top - 8), new(w + 8, Floor), .. Enumerable.Reverse(Down(top - 8, Floor, Edge))];
            Keep(a, "window" + side, 0, art => art.Inside(window, () =>
            {
                art.Rect(-1, top, w + 1, Floor + 1, Ground(which));
                art.Beams(y => (which == 0 ? -46 : 176) + middle + Dial.E(y), top, Floor, LowBands, TypeInks(which), 0.6f, 0, 1);
            }));
            Tap(window, () => Choose(which));
            if (Body(side) is { } body)
                a.Inside(window, () =>
                {
                    var room = (side == 0 ? middle + 196 : w - middle - 212) - 4;
                    var step = body.Step(room, Floor - top - 36, Head(which).IsEgg ? 26 : 7);
                    a.Body(body, new((side == 0 ? middle + 104 : middle + 312) + Cry(which).Shake, Floor), step);
                });
        }

        Better(a, w, Edge);
        using (var line = new SKPath())
        {
            line.AddPoly([.. Down(top - 4, bottom + 4, Edge).Select(p => new SKPoint(p.X, p.Y))], close: false);
            if (!_model.Copies)
            {
                a.Outline(line, PksmPaint.Mix(t.Dark, t.Page, 0.35f), 5.4f);
                a.Outline(line, t.Rim, 2.8f);
            }
        }

        for (var side = 0; side < 2; side++)
        {
            var which = side;
            var look = side == _focus ? DialPlate.Gloss : DialPlate.Cold;
            var plate = a.Banner(Head(side).Name, side == 0 ? -7 : w + 11, 6, 32, look, 24, side == 0 ? SKTextAlign.Left : SKTextAlign.Right, 128, Head(side).Shiny);
            Tap(plate, () => Choose(which));
            Voice(a, which, side == 0 ? 8 : w - 24);
        }
        if (_model.Copies) a.Banner("Exact copies", w / 2, 268, 298, DialPlate.Gloss, 24, SKTextAlign.Center);
    }

    private static readonly (float, float, float, int)[] LowBands = [(70, 36, 1.1f, 1), (112, 8, 0.8f, 1), (128, 26, 1.2f, 2), (160, 7, 0.8f, 2), (176, 40, 1, 1)];

    private static List<DialPoint> Down(float from, float to, Func<float, float> edge)
    {
        List<DialPoint> points = [];
        for (var y = from; y < to; y += 8) points.Add(new(edge(y), y));
        points.Add(new(edge(to), to));
        return points;
    }

    /// <summary>Each one's reasons, the best first; the places left over stay dark.</summary>
    private void Better(ChipArt a, float w, Func<float, float> edge)
    {
        if (_model.Copies) return;
        var t = DialTone.Current;
        float Middle(int row) => Floor + 22 + row * 37.5f;
        float Room(int side, int row) => side == 0 ? edge(Middle(row)) - 20 : w - edge(Middle(row)) - 23;
        // All of them in one size: the largest the longest fits its place in.
        var size = 16f;
        for (var side = 0; side < 2; side++)
            for (var i = 0; i < Math.Min(Rows, _better[side].Count); i++)
                while (size > 12 && ChipArt.Measure(_better[side][i], size) > Room(side, i)) size -= 2;
        for (var n = 0; n < Rows * 2; n++)
        {
            var (side, i) = (n % 2, n / 2);
            var mid = Middle(i);
            var (y0, y1) = (mid - 17, mid + 17);
            var lit = i < _better[side].Count;
            var said = lit ? _better[side][i] : i == 0 ? "Nothing better" : null;
            float At(float y) => edge(y) + (side == 0 ? -5 : 6);
            DialPoint[] place = side == 0
                ? [new(-14, y0), new(At(y0), y0, 4), new(At(mid), mid), new(At(y1), y1, 4), new(-14, y1)]
                : [new(w + 14, y1), new(At(y1), y1, 4), new(At(mid), mid), new(At(y0), y0, 4), new(w + 14, y0)];
            a.Plate(place, lit ? DialPlate.Cold : DialPlate.Rest);
            if (said is null) continue;
            a.Say(ChipArt.Fit(said, Room(side, i), size), At(mid) + (side == 0 ? -11 : 13), mid, lit ? t.Ink : t.Faint, side == 0 ? SKTextAlign.Right : SKTextAlign.Left, size);
        }
    }

    // ── The cry ────────────────────────────────────────────────────────────

    private Roar Cry(int side) => new(side == _crying && Playing("cry") ? At("cry") * Roar.Seconds : null);

    /// <summary>The artist's sound mark; while it cries its strokes come out one after the other.</summary>
    private void Voice(ChipArt a, int side, float x)
    {
        var mon = _table.Entries[side].Summary;
        if (!CryButton.Shows(mon.Species, mon.Form, mon.Generation, mon.Traits.Gigantamax, mon.IsEgg) || ChipArt.IconImage("cry") is not { } image) return;
        var t = DialTone.Current;
        var roar = Cry(side);
        var cell = image.Width / 16;
        var shown = (roar.Quiet ? 3 : roar.Frame / 2 % 4) switch { 0 => 0, 1 => 4, 2 => 8, _ => 13 };
        if (shown > 0)
            foreach (var (o, color) in new[] { (1f, t.Shade), (0f, t.Rim) })
            {
                using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn) };
                a.Canvas.DrawImage(image, SKRect.Create(2 * cell, 0, shown * cell, 16 * cell), SKRect.Create(x + o, 40 + o, shown, 16), ChipArt.Nearest, tint);
            }
        Tap(SKRect.Create(x - 12, 34, 40, 34), () => Run(() => CryAsync(side)));
    }

    private async Task CryAsync(int side)
    {
        var mon = _table.Entries[side].Summary;
        if (!await CryButton.PlayAsync(mon.Species, mon.Form, mon.Generation, mon.Traits.Gigantamax, mon.IsEgg, Tell)) return;
        (_crying, LowerMoves) = (side, true);
        Play("cry", Roar.Seconds);
    }
}
