using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// What can be done with the chosen one: the poster closes on it, only an edge of the other is left,
/// and the choices stand along the curve.
/// </summary>
internal sealed partial class ComparePoster
{
    private const float FirstRow = 74, RowPitch = 50.5f, RowHeight = 46;

    private IReadOnlyList<CompareAction>? _acts;
    // The rows stay to be drawn while they go away.
    private IReadOnlyList<CompareAction> _rows = [];
    private int _act;

    private void Act()
    {
        var rows = _table.ActionsFor(_focus);
        if (rows.Count == 0) return;
        (_acts, _rows, _act) = (rows, rows, 0);
        Play("act", 0.34f);
        Redraw();
    }

    private void PutAway()
    {
        _acts = null;
        Play("act", 0.24f);
        Redraw();
    }

    private void PressAction(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: Walk(-1); break;
            case PadButton.Down: Walk(1); break;
            case PadButton.A: Do(_act); break;
            case PadButton.B or PadButton.X: PutAway(); break;
        }
    }

    private void Walk(int by)
    {
        _act = (_act + by + _rows.Count) % _rows.Count;
        Redraw();
    }

    private void Do(int row)
    {
        if (_acts is not { } acts) return;
        _act = row;
        if (_table.DoHere(_focus, acts[row].Wish) is not { } said) { End(acts[row].Wish); return; }
        Tell(said);
        _acts = _rows = _table.ActionsFor(_focus);
        _act = Math.Min(_act, _rows.Count - 1);
        Redraw();
    }

    /// <param name="open">How far it has closed on the chosen one, 1 when it has.</param>
    private void PaintActions(ChipArt a, float open)
    {
        var t = DialTone.Current;
        var at = new Dial(a.Page);
        var (w, foot, top) = (a.Page.Width, at.Foot, at.Top);
        // Two leaves meet on the curve: the stage from the left, the choices from the right.
        var (stage, side) = (-(1 - open) * (at.PanelX + 40), (1 - open) * (w - at.PanelX + 60));
        var cut = 66 + (at.PanelX - 420) * 0.2f;
        a.Canvas.Save();
        a.Canvas.Translate(side, 0);
        DialPoint[] shore = [.. Down(top - 8, foot, y => at.X(y, 4)), new(w + 80, foot), new(w + 80, top - 8)];
        Tap(shore, () => { });
        a.Inside(shore, () => SaveDial.Ground(a, a.Page));
        a.Canvas.Restore();

        a.Canvas.Save();
        a.Canvas.Translate(stage, 0);
        DialPoint[] window = [new(-8, foot), new(-8, top - 8), .. Down(top - 8, foot, y => at.X(y, 4))];
        a.Inside(window, () =>
        {
            a.Rect(-1, top, w, foot, t.Panel);
            a.Beams(y => cut + 44 + Dial.E(y), top, foot, StageBands, TypeInks(_focus), 0.6f, 0, 1);
            for (var other = 1; other >= 0; other--)
            {
                var one = other == 1 ? 1 - _focus : _focus;
                DialPoint[] part = other == 1 ? [new(-8, foot), new(-8, top - 8), .. Down(top - 8, foot, y => cut + Dial.E(y))]
                    : [new(w, top - 8), new(w, foot), .. Enumerable.Reverse(Down(top - 8, foot, y => cut + Dial.E(y)))];
                if (Body(one) is { } body) a.Inside(part, () => OnStage(a, body, one, other == 1 ? 0 : cut + 146, foot, other == 0));
            }
            using var line = Curve(top - 4, foot + 4, y => cut + Dial.E(y));
            a.Outline(line, PksmPaint.Mix(t.Dark, t.Page, 0.35f), 5.4f);
            a.Outline(line, t.Rim, 2.8f);
        });
        using (var rim = Curve(top - 4, foot + 4, y => at.X(y, 4))) a.Outline(rim, t.Edge, 1.2f);
        a.Canvas.Restore();
        Tap(window, PutAway);

        a.Canvas.Save();
        a.Canvas.Translate(side, 0);
        var head = Head(_focus);
        a.Banner(head.Name, w + 11, 8, 44, DialPlate.Gloss, 36, SKTextAlign.Right, 176, head.Shiny);
        About(a, _focus, w, 48, right: true);
        for (var i = 0; i < _rows.Count; i++)
        {
            var (row, which, on) = (_rows[i], i, i == _act);
            var (y0, y1) = (FirstRow + i * RowPitch, FirstRow + i * RowPitch + RowHeight);
            var mid = (y0 + y1) / 2;
            var plate = DialArt.Bent(at, on ? 2 : 14, w + 14, y0, y1, 4);
            a.Plate(plate, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            var x = at.X(mid, on ? 2 : 14);
            SaveDial.Icon(a, row.Icon, x + 24, mid, on ? t.Ink : t.ColdInk, 2);
            a.Say(row.Name, x + 46, mid - (row.Why.Length > 0 ? 7 : 0), t.Ink, size: 24);
            if (row.Why.Length > 0) a.Say(row.Why, x + 47, mid + 13, on ? t.Ink : t.ColdInk);
            if (open >= 1) Tap(plate, () => Do(which));
        }
        a.Canvas.Restore();
        a.Rect(0, foot, w + 1, foot + 40 + a.Page.Spare, t.Page);
    }

    private static readonly (float, float, float, int)[] StageBands = [(0, 60, 1.2f, 1), (72, 11, 0.9f, 1), (98, 46, 1.1f, 2), (158, 9, 0.8f, 2), (190, 60, 1, 1), (268, 30, 0.8f, 1)];

    private static SKPath Curve(float from, float to, Func<float, float> edge)
    {
        var path = new SKPath();
        path.AddPoly([.. Down(from, to, edge).Select(p => new SKPoint(p.X, p.Y))], close: false);
        return path;
    }

    /// <summary>One of them standing on the key bar, its face in sight when it is the chosen one.</summary>
    private void OnStage(ChipArt a, DialBody body, int side, float middle, float foot, bool chosen)
    {
        var face = Face(side, body);
        var step = Large(side, body);
        var u = step / 3;
        var (bw, bh) = (body.Drawn.Width * u, body.Drawn.Height * u);
        var (fx, fy) = ((face.LooksRight && face.Turns ? body.Drawn.Width - face.X : face.X) * u, face.Y * u);
        var (left, up) = (middle - bw / 2, foot - bh);
        if (chosen)
        {
            left += Math.Clamp(left + fx, middle - 84, middle + 96) - (left + fx);
            up = MathF.Max(up, 58 - fy);
        }
        a.Body(body, new(left + bw / 2, up + bh), step, face.LooksRight && face.Turns);
    }
}
