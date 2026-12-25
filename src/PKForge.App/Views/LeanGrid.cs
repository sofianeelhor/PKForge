using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// Rows of cells that lean with their page, one or several abreast, moved by the finger or by the wide thumb at
/// their right. Each row is painted once and laid down where it stands; every cell answers for itself.
/// </summary>
internal sealed class LeanGrid(IDispatcher dispatcher) : ITouchGrip
{
    /// <summary>How the grid stands on its page, in its units.</summary>
    /// <param name="Left">Its left edge at a height.</param>
    /// <param name="Wide">From its left edge to the thumb's room.</param>
    /// <param name="Tall">From one row to the next.</param>
    public sealed record Shape(Func<float, float> Left, float Wide, float Top, float Bottom, int Count, int Columns, float Tall);

    private sealed record Strip(SKImage Image, object Key, float Top, float Left, int Stirred, bool Waits);

    public const float Thumb = 28;

    private readonly Dictionary<int, Strip> _strips = [];
    private TouchScroller? _scroller;
    private TouchBoard? _board;
    private Shape _shape = new(static _ => 0, 1, 0, 1, 0, 1, 1);
    private object? _made;
    private float _offset, _most, _grab;
    private bool _onThumb;

    private float View => _shape.Bottom - _shape.Top;

    /// <summary>Back to its first row.</summary>
    public void Rewind() => Set(0);

    public void Set(float offset)
    {
        _scroller?.Stop();
        _offset = offset;
    }

    /// <summary>Moves as little as it takes to have a cell's row whole on the page.</summary>
    public void Reveal(int cell)
    {
        var row = cell / Math.Max(1, _shape.Columns);
        Set(Math.Clamp(_offset, MathF.Min(row * _shape.Tall, (row + 1) * _shape.Tall - View), row * _shape.Tall));
    }

    public void Free()
    {
        _scroller?.Stop();
        foreach (var strip in _strips.Values) strip.Image.Dispose();
        _strips.Clear();
    }

    /// <param name="key">All a cell's picture depends on.</param>
    /// <param name="cell">Paints a cell: its number, its left and right at its top, its top and its foot.</param>
    /// <param name="act">What a touch on it does.</param>
    public void Paint(TouchArt a, Shape shape, Func<int, object> key, Action<TouchArt, int, float, float, float, float> cell, Func<int, Action?> act)
    {
        var (p, c, u) = (a.P, a.A.Canvas, a.P.Unit);
        (_shape, _board) = (shape, a.Board);
        var (z, top, foot, tall) = (shape.Left, shape.Top, shape.Bottom, shape.Tall);
        _scroller ??= new TouchScroller(dispatcher, () => _offset, To, () => _most, () => View, static () => new SKRect(1e6f, 0, 1e6f, 1), Math.Max(4, FingerTracker.Slop() / u), 0);
        var made = (u, p.Width, p.Height, shape.Wide, top, tall, shape.Columns, (ColorTheme.Version, PixelArt.On));
        if (!made.Equals(_made)) { Free(); _made = made; }
        var rows = (shape.Count + shape.Columns - 1) / shape.Columns;
        _most = MathF.Max(0, rows * tall - View);
        _offset = Math.Clamp(_offset, 0, _most);
        var lean = (z(top) - z(foot)) / (foot - top);
        var wide = shape.Wide / shape.Columns;
        var (first, last) = (Math.Max(0, (int)(_offset / tall)), Math.Min(rows - 1, (int)((_offset + View - 0.5f) / tall)));
        foreach (var gone in _strips.Keys.Where(i => i < first - 3 || i > last + 3).ToList()) { _strips[gone].Image.Dispose(); _strips.Remove(gone); }
        c.Save();
        if (_most > 0) c.ClipRect(new(0, top - 2, p.Width, foot));
        for (var row = first; row <= last; row++)
        {
            var from = row * shape.Columns;
            var n = Math.Min(shape.Columns, shape.Count - from);
            object now = shape.Columns == 1 ? key(from) : string.Join('|', Enumerable.Range(from, n).Select(key));
            var y = top + row * tall - _offset;
            if (!_strips.TryGetValue(row, out var strip) || !strip.Key.Equals(now) || strip.Waits && strip.Stirred != a.Board.Stirred) strip = Again(row, from, n, now, y);
            if (strip is null) continue;
            // By whole screen pixels, or its letters would shiver.
            var dy = MathF.Round((y - strip.Top) * u);
            c.Save();
            c.SetMatrix(a.Board.Base);
            c.DrawImage(strip.Image, strip.Left - MathF.Round((y - strip.Top) * lean * u), MathF.Floor((strip.Top - 4) * u) + dy);
            c.Restore();
            // Only what of it is in sight.
            var (y0, y1) = (MathF.Max(top, y), MathF.Min(foot, y + tall));
            if (y1 - y0 < 6) continue;
            for (var i = 0; i < n; i++)
            {
                var (x0, x1) = (i * wide, (i + 1) * wide);
                a.Hit([new(z(y0) + x0, y0), new(z(y0) + x1, y0), new(z(y1) + x1, y1), new(z(y1) + x0, y1)], act(from + i));
            }
        }
        c.Restore();
        if (_most <= 0) return;
        var t = DialTone.Current;
        var (at, held) = Held();
        DialPoint[] Piece(float x0, float x1, float y0, float y1) => [new(z(y0) + shape.Wide + x0, y0, 1), new(z(y0) + shape.Wide + x1, y0, 1), new(z(y1) + shape.Wide + x1, y1, 1), new(z(y1) + shape.Wide + x0, y1, 1)];
        a.A.Plate(Piece(11, 21, top, foot), new(t.Dark, t.Dark, t.Line, 1));
        a.A.Plate(Piece(5, 27, at, at + held), DialPlate.Gloss, shadow: true);
        for (var i = -1; i <= 1; i++)
        {
            var y = at + held / 2 + i * 5;
            a.A.Rect(z(y) + shape.Wide + 10, y, z(y) + shape.Wide + 22, y + 1, t.Ink);
        }
        a.Grip([new(z(top) - 6, top), new(z(top) + shape.Wide + Thumb + 12, top), new(z(foot) + shape.Wide + Thumb + 12, foot), new(z(foot) - 6, foot)], this);

        Strip? Again(int row, int from, int n, object now, float y)
        {
            if (_strips.Remove(row, out var was)) was.Image.Dispose();
            var up = MathF.Floor((y - 4) * u);
            var left = MathF.Floor((z(y + tall) - 8) * u);
            var info = new SKImageInfo((int)MathF.Ceiling((z(y) + shape.Wide + 10) * u - left), (int)MathF.Ceiling((tall + 8) * u), SKImageInfo.PlatformColorType, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            if (surface is null) return null;
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.Translate(-left, -up);
            p.Chip.Enter(surface.Canvas);
            a.Board.Waiting = false;
            var art = new TouchArt(a.Board, new ChipArt(surface.Canvas, p.Chip), p, [], null);
            for (var i = 0; i < n; i++) cell(art, from + i, z(y) + i * wide, z(y) + (i + 1) * wide, y, y + tall);
            return _strips[row] = new(surface.Snapshot(), now, y, left, a.Board.Stirred, a.Board.Waiting);
        }
    }

    private (float At, float Tall) Held()
    {
        var tall = MathF.Max(48, View * View / (View + _most));
        return (_shape.Top + (View - tall) * (_most > 0 ? Math.Clamp(_offset / _most, 0, 1) : 0), tall);
    }

    private void To(float offset)
    {
        _offset = offset;
        _board?.Redraw();
    }

    private void Slide(float y)
    {
        var (_, tall) = Held();
        if (View - tall is > 0 and var room) To(Math.Clamp((y - _grab - _shape.Top) / room, 0, 1) * _most);
    }

    bool ITouchGrip.Down(SKPoint at)
    {
        if (_scroller is not { } scroller) return false;
        var gliding = scroller.Gliding;
        // The thumb is wider for the finger than it is painted.
        if (_onThumb = at.X > _shape.Left(at.Y) + _shape.Wide)
        {
            scroller.Stop();
            var (from, tall) = Held();
            _grab = at.Y >= from && at.Y <= from + tall ? at.Y - from : tall / 2;
            Slide(at.Y);
            return true;
        }
        scroller.Handle(SKTouchAction.Pressed, at);
        return gliding;
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to) => _onThumb || MathF.Abs(to.Y - from.Y) >= MathF.Abs(to.X - from.X);

    void ITouchGrip.Move(SKPoint to)
    {
        if (_onThumb) Slide(to.Y);
        else _scroller?.Handle(SKTouchAction.Moved, to);
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_onThumb) _scroller?.Handle(cut ? SKTouchAction.Cancelled : SKTouchAction.Released, at);
        _onThumb = false;
        _board?.Redraw();
    }
}
