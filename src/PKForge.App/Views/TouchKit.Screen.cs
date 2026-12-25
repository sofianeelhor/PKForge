using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The page for two thumbs. One made for the pad has it by itself: its own picture between the thumbs, what its
/// two-way keys turn under the left one, what its other keys do on a wheel under the right one, and its way back in
/// the corner. A page that wants its own paints all of it with the kit (<see cref="PaintTouch"/>).
/// </summary>
internal abstract partial class DialScreen
{
    private TouchBoard? _board;
    private TouchWheel? _keysWheel;
    // The page painted itself with the kit; a finger is on what stands around its picture.
    private bool _ownTouch, _boardHas;
    // Where a page made for the pad has its picture, in screen pixels.
    private SKRectI _inset;

    /// <summary>The page is painted for the fingers.</summary>
    protected static bool ByTouch => TouchMode.On;

    /// <summary>What the page's pieces for the fingers are painted on; it holds the finger.</summary>
    protected TouchBoard Board => _board ??= new(_canvas, _frame.Request) { Busy = () => Busy || _closed, Swiped = Swiped };

    /// <summary>Paints the page with the kit, its ground included. False: it keeps its picture made for the pad, with its keys around it.</summary>
    protected virtual bool PaintTouch(TouchArt a) => false;

    /// <summary>A finger went across the page: 1 to what comes next, -1 back. By itself it turns what L and R turn.</summary>
    protected virtual void Swiped(int way)
    {
        if (Keys.Any(k => k.Key == "LR")) Pushed(way > 0 ? PadButton.R : PadButton.L);
    }

    /// <summary>A touch that does what one of the page's buttons does.</summary>
    protected void Pushed(PadButton button)
    {
        if (!_closed && !Busy) OnPadButton(button);
    }

    private void StyleChanged()
    {
        LetGo();
        Redraw();
    }

    private void OnPaintTouch(SKCanvas c, SKImageInfo info)
    {
        var whole = c.TotalMatrix;
        Board.Paint(c, info, a =>
        {
            _ownTouch = true;
            if (PaintTouch(a)) return;
            _ownTouch = false;
            Around(a, whole, info);
        });
    }

    // The picture made for the pad, whole, between a column for the left thumb and a wheel for the right one. Its key
    // bar is below the screen's edge: what it says stands around the picture.
    private void Around(TouchArt a, SKMatrix whole, SKImageInfo info)
    {
        var p = a.P;
        a.Ground();
        var (left, right) = (56f, p.Width - p.Rim - 6);
        var (keys, (who, more, bad)) = (Keys, Told);
        var pairs = keys.Where(k => k.Key is "LR" or "◀▶" or "▲▼").ToList();
        var acts = keys.Where(k => k.Key is not ("LR" or "◀▶" or "▲▼" or "B") && ButtonOf(new("key:" + k.Key, 0)) is not null).ToList();
        if (acts.Count == 0) right = p.Width - 8;
        var wide = (int)((right - left) * p.Unit);
        var tall = info.Height + (int)MathF.Ceiling(30 * MathF.Min(wide / 640f, info.Height / 330f));
        _inset = new((int)(left * p.Unit), 0, (int)(left * p.Unit) + wide, tall);
        var c = a.A.Canvas;
        c.Save();
        c.SetMatrix(whole.PreConcat(SKMatrix.CreateTranslation(_inset.Left, 0)));
        (_info, _base, _lower) = (new(wide, tall), c.TotalMatrix, false);
        var page = _page = new ChipPage(_info);
        Forget(_topTaps);
        _taps = _topTaps;
        _keyHits.Clear();
        page.Enter(c);
        using (Dial.Unbent())
        {
            var art = new ChipArt(c, page);
            Paint(art);
            Light(art, _above, _topTaps, []);
        }
        c.Restore();

        if (acts.Count > 0)
            (_keysWheel ??= new("keys", true)).Paint(a, [.. acts.OrderBy(k => k.Key == "A").Select(k => new TouchSlice(k.Text, null, () => Pushed(ButtonOf(new("key:" + k.Key, 0))!.Value), k.Key == "A" ? TouchLook.Lit : TouchLook.Cold))], "keys");
        var y = 64f;
        foreach (var (key, text) in pairs)
        {
            a.A.Text(ChipArt.Fit(text, 52), 28, y + 6, TouchArt.Soft, align: SKTextAlign.Center, shade: DialTone.Current.Shade);
            foreach (var way in (int[])[-1, 1])
            {
                var top = y + 16 + (way > 0 ? TouchPage.Finger + TouchPage.Gap : 0);
                var shape = SKRect.Create(5, top, 47, TouchPage.Finger);
                a.A.Plate(DialArt.Lean(shape.Left, shape.Right, shape.Top, shape.Bottom, 0, 2), DialPlate.Cold);
                a.A.Canvas.Save();
                a.A.Canvas.Translate(shape.MidX, shape.MidY);
                if (key == "▲▼") a.A.Canvas.RotateDegrees(90);
                TouchArt.Chevron(a.A, 0, 0, way, DialTone.Current.ColdInk);
                a.A.Canvas.Restore();
                a.Hit(shape, () => Pushed(ButtonOf(new("key:" + key, way))!.Value));
            }
            y += 16 + 2 * TouchPage.Finger + 16;
        }
        if (more.Length > 0)
        {
            var from = who.Length > 0 ? 62 + ChipArt.Measure(who) + 6 : 62;
            a.A.Text(who, 62, 16, DialTone.Current.Rim, shade: DialTone.Current.Shade);
            a.A.Text(ChipArt.Fit(more, right - 40 - from), from, 16, bad ? TouchArt.DangerInk : TouchArt.Soft, shade: DialTone.Current.Shade);
        }
        a.Back(() => Pushed(PadButton.B));
    }

    // The finger is the board's when it came down on one of its pieces, else the picture's.
    private bool TouchedAround(ref SKTouchEventArgs args)
    {
        if (args.ActionType == SKTouchAction.Pressed && !_touching) _boardHas = _ownTouch || Board.Answers(args.Location);
        if (_ownTouch || _boardHas) { Board.Touch(args); return true; }
        var at = args.Location;
        args = new(args.Id, args.ActionType, args.MouseButton, args.DeviceType, new SKPoint(at.X - _inset.Left, at.Y), args.InContact) { Handled = true };
        return false;
    }
}
