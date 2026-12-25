using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

// The picked image for the fingers: in its frame, and one plate to take it.
public sealed partial class GameArtPreview
{
    private TouchBoard? _board;

    private TouchBoard Board => _board ??= new(_canvas, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface)) { Busy = () => _result.Task.IsCompleted };

    private void PaintTouch(TouchArt a)
    {
        var (p, t) = (a.P, DialTone.Current);
        a.Ground();
        var end = a.Title(GameArtPaint.KindTitle(_kind), 62, 180);
        a.A.Text(ChipArt.Fit(_gameName, p.Width - end - 40), end + 14, 25, t.ColdInk, shade: t.Shade);
        var foot = p.Height - 62;
        using (var small = new SKFont(_face, 14))
            GameArtPaint.Framed(a.A.Canvas, new SKRect(40, 52, p.Width - 40, foot - 24), _result.Task.IsCompleted ? null : _image, _kind, _plastic, small, 1);
        a.A.Text(ChipArt.Fit(_caption, p.Width - 60), p.Width / 2, foot - 9, TouchArt.Soft, align: SKTextAlign.Center, shade: t.Shade);
        if (_image is not null)
        {
            var (y0, y1, x) = (foot + 4, p.Height - 10, p.Width / 2);
            a.Button(Lean(x - 226, x - 3), "Cancel", null, () => Close(false), size: 24);
            a.Button(Lean(x + 3, x + 226), "Use this image", null, () => Close(true), TouchLook.Lit, 24);

            DialPoint[] Lean(float from, float to) => [new(from + 8, y0, 2), new(to + 8, y0, 2), new(to - 8, y1, 2), new(from - 8, y1, 2)];
        }
        a.Back(() => Close(false));
    }
}
