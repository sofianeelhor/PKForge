using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>What a list shows: where it stands on the page and how a row is painted.</summary>
/// <param name="Left">Its sides, as on the left wheel's middle line; the thumb takes the last 26 units when it scrolls.</param>
/// <param name="Bottom">Its foot; the screen's own when its rows run out of sight there.</param>
/// <param name="Pitch">From one row's top to the next one's.</param>
/// <param name="Key">All a row's picture depends on.</param>
/// <param name="Row">Paints a row with its top at a height, and registers what it does.</param>
internal sealed record TouchRows(float Left, float Right, float Top, float Bottom, int Count, float Pitch, Func<int, object> Key, Action<TouchArt, int, float> Row)
{
    /// <summary>Rows that are not all as tall: where each begins, from the first one's top, and where the last ends.</summary>
    public IReadOnlyList<float>? Edges { get; init; }
    /// <summary>The room under the last row, when the rows run to the screen's foot.</summary>
    public float Tail { get; init; } = 6;

    public float At(int row) => Edges is { } edges ? edges[Math.Clamp(row, 0, edges.Count - 1)] : row * Pitch;
    public float Tall => At(Count) + Tail;
    public float Most => MathF.Max(0, Tall - (Bottom - Top));

    public int RowAt(float offset)
    {
        if (Edges is not { } edges) return Math.Clamp((int)(offset / Pitch), 0, Math.Max(0, Count - 1));
        var row = 0;
        while (row < Count - 1 && edges[row + 1] <= offset) row++;
        return row;
    }
}

/// <summary>
/// A list as long as it needs, turned by the finger pixel by pixel: it follows, flies on, and has a thumb wide
/// enough to be held. Each row is a picture of its own, slid along the wheel's curve and painted again for
/// its new lean once it stands.
/// </summary>
internal sealed class TouchList(IDispatcher dispatcher) : ITouchGrip
{
    public const float ThumbWide = 22, ThumbRoom = 26;

    private sealed class Strip
    {
        public required SKImage Image;
        public required SKRect Area;
        public required object Key;
        public float Top;
        public int Pictures, Stirred;
        public bool Waits;
        public List<TouchHit> Hits = [];
    }

    private readonly Dictionary<int, Strip> _strips = [];
    private TouchScroller? _scroller;
    private TouchBoard? _board;
    private TouchRows? _rows;
    private (float Unit, int Theme, bool Pixels, float Left, float Right) _made;
    private float _offset, _thumb;
    private int _pictures;
    private bool _onThumb;

    /// <summary>How far down the list is, in units.</summary>
    public float Offset => _offset;

    /// <summary>The finger moved it.</summary>
    public Action? Moved { get; set; }

    public bool Scrolls => _rows is { Most: > 0 };

    /// <summary>Goes straight to a place; it stops there.</summary>
    public void Set(float offset)
    {
        _scroller?.Stop();
        _offset = Math.Max(0, offset);
    }

    /// <summary>Brings a whole row in sight, by the shortest way.</summary>
    public void Reveal(TouchRows rows, int row)
    {
        var (from, to) = (rows.At(row), rows.At(row + 1) + 4);
        Set(Math.Clamp(_offset, MathF.Min(from, to - (rows.Bottom - rows.Top)), MathF.Max(0, from)));
    }

    /// <summary>What its rows show changed.</summary>
    public void Stale() => _pictures++;

    public void Free()
    {
        _scroller?.Stop();
        foreach (var strip in _strips.Values) Gone(strip);
        _strips.Clear();
    }

    private static void Gone(Strip strip)
    {
        strip.Image.Dispose();
        foreach (var hit in strip.Hits) hit.Shape.Dispose();
    }

    public void Paint(TouchArt a, TouchRows rows)
    {
        (_board, _rows) = (a.Board, rows);
        var p = a.P;
        _scroller ??= new TouchScroller(dispatcher, () => _offset, To, () => _rows?.Most ?? 0, () => _rows is { } r ? r.Bottom - r.Top : 1,
            static () => new SKRect(1e6f, 0, 1e6f, 1), Math.Max(4, FingerTracker.Slop() / p.Unit), 0);
        var made = (p.Unit, ColorTheme.Version, PixelArt.On, rows.Left, rows.Right);
        if (_made != made) { foreach (var strip in _strips.Values) Gone(strip); _strips.Clear(); }
        _made = made;
        _offset = Math.Clamp(_offset, 0, rows.Most);
        var still = !_scroller.Gliding && !_onThumb && !_dragging;
        if (rows.Count > 0) Lay(a, rows, still);
        if (rows.Most > 0)
        {
            Thumb(a, rows);
            a.Grip(p.Bent(rows.Left, rows.Right + 10, rows.Top, rows.Bottom, 0), this);
        }
    }

    private void Lay(TouchArt a, TouchRows rows, bool still)
    {
        var (p, c, u) = (a.P, a.A.Canvas, a.P.Unit);
        float Y(int row) => rows.Top + rows.At(row) - _offset;
        var (first, last) = (rows.RowAt(_offset), rows.RowAt(_offset + rows.Bottom - rows.Top));
        foreach (var gone in _strips.Keys.Where(row => row < first - 2 || row > last + 2).ToList())
        {
            Gone(_strips[gone]);
            _strips.Remove(gone);
        }
        // A row on the move keeps its picture while its lean is close; two a frame are painted again, the furthest off first.
        var late = new List<(int Row, float Off)>();
        for (var row = first; row <= last; row++)
        {
            var key = rows.Key(row);
            if (!_strips.TryGetValue(row, out var strip) || !strip.Key.Equals(key) || strip.Pictures != _pictures || strip.Waits && strip.Stirred != a.Board.Stirred) Again(row, key);
            else if (MathF.Abs(strip.Top - Y(row)) is var off && off > (still ? 0.01f : 10)) late.Add((row, off));
        }
        foreach (var (row, _) in late.OrderByDescending(x => x.Off).Take(still ? 3 : 2)) Again(row, rows.Key(row));
        if (late.Count > (still ? 3 : 2)) a.Board.Again();

        c.Save();
        var clip = new SKRect(-10, rows.Top - 3, p.Width + 10, rows.Bottom);
        c.ClipRect(clip);
        c.SetMatrix(a.Board.Base);
        for (var row = first; row <= last; row++)
        {
            if (!_strips.TryGetValue(row, out var strip)) continue;
            var (y, half) = (Y(row), (rows.At(row + 1) - rows.At(row)) / 2);
            // By whole screen pixels, or its letters would shiver.
            var (dx, dy) = (MathF.Round((p.E(y + half) - p.E(strip.Top + half)) * u), MathF.Round((y - strip.Top) * u));
            c.DrawImage(strip.Image, strip.Area.Left + dx, strip.Area.Top + dy);
            var within = new SKRect(-10, rows.Top, p.Width + 10, rows.Bottom);
            foreach (var hit in strip.Hits) a.Add(hit.Moved(dx / u, dy / u, within));
        }
        c.Restore();

        void Again(int row, object key)
        {
            if (_strips.Remove(row, out var was)) Gone(was);
            const float edge = 8;
            var (y, tall) = (Y(row), rows.At(row + 1) - rows.At(row));
            var bends = new[] { p.E(y), p.E(y + tall / 2), p.E(y + tall) };
            var area = new SKRectI((int)MathF.Floor((rows.Left + bends.Min() - edge) * u), (int)MathF.Floor((y - edge) * u),
                (int)MathF.Ceiling((rows.Right + bends.Max() + edge) * u), (int)MathF.Ceiling((y + tall + edge) * u));
            using var surface = SKSurface.Create(new SKImageInfo(area.Width, area.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
            if (surface is null) return;
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.Translate(-area.Left, -area.Top);
            p.Chip.Enter(surface.Canvas);
            var hits = new List<TouchHit>();
            a.Board.Waiting = false;
            a.Board.PaintsRow = true;
            try { rows.Row(new TouchArt(a.Board, new ChipArt(surface.Canvas, p.Chip), p, hits, null), row, y); }
            finally { a.Board.PaintsRow = false; }
            _strips[row] = new Strip { Image = surface.Snapshot(), Area = area, Key = key, Top = y, Pictures = _pictures, Hits = hits, Waits = a.Board.Waiting, Stirred = a.Board.Stirred };
        }
    }

    // ── Its thumb ──────────────────────────────────────────────────────────

    private (float Top, float Bottom) Track(TouchRows rows) => (rows.Top, MathF.Min(rows.Bottom, (_board?.Page?.Height ?? rows.Bottom) - 6));

    private (float Top, float Tall) Held(TouchRows rows)
    {
        var (top, bottom) = Track(rows);
        var tall = MathF.Max(54, (bottom - top) * (rows.Bottom - rows.Top) / rows.Tall);
        return (top + (bottom - top - tall) * Math.Clamp(_offset / rows.Most, 0, 1), tall);
    }

    private void Thumb(TouchArt a, TouchRows rows)
    {
        var (top, tall) = Held(rows);
        var (from, to) = Track(rows);
        Rail(a, rows.Right - ThumbWide, from, to, top, tall);
    }

    /// <summary>A track and the thumb on it, from their left side on the wheel's middle line.</summary>
    public static void Rail(TouchArt a, float left, float from, float to, float top, float tall)
    {
        var (p, t) = (a.P, DialTone.Current);
        a.A.Plate(p.Bent(left + 8, left + ThumbWide - 6, from + 4, to, 0), DialPlate.Flat(t.Light ? t.Line : t.Shade));
        a.A.Plate(p.Bent(left, left + ThumbWide, top, top + tall), DialPlate.Gloss, shadow: true);
        for (var i = -1; i <= 1; i++)
        {
            var y = top + tall / 2 + i * 5;
            var x = left + ThumbWide / 2 + p.E(y);
            a.A.Rect(x - 6, y, x + 7, y + 1, t.Ink);
        }
    }

    private void To(float offset)
    {
        _offset = offset;
        Moved?.Invoke();
        _board?.Redraw();
    }

    // ── Under the finger ───────────────────────────────────────────────────

    private bool _dragging;

    bool ITouchGrip.Down(SKPoint at)
    {
        if (_rows is not { Most: > 0 } rows || _scroller is not { } scroller) return false;
        var gliding = scroller.Gliding;
        (_dragging, _onThumb) = (false, false);
        // The thumb is wider for the finger than it is painted.
        if (_board?.Page is { } page && at.X - page.E(at.Y) - rows.Right is > -ThumbWide - 10 and < 10 && Held(rows) is var (top, tall)
            && (at.X - page.E(at.Y) > rows.Right - ThumbWide - 1 || at.Y >= top - 4 && at.Y <= top + tall + 4))
        {
            scroller.Stop();
            _onThumb = true;
            // On it, it is held where it was taken; elsewhere on the track it comes under the finger.
            _thumb = at.Y >= top && at.Y <= top + tall ? at.Y - top : tall / 2;
            Slide(rows, at.Y);
            return true;
        }
        scroller.Handle(SKTouchAction.Pressed, at);
        return gliding;
    }

    private void Slide(TouchRows rows, float y)
    {
        var (from, to) = Track(rows);
        var room = to - from - Held(rows).Tall;
        if (room > 0) To(Math.Clamp((y - _thumb - from) / room, 0, 1) * rows.Most);
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to) => _dragging = _onThumb || MathF.Abs(to.Y - from.Y) >= MathF.Abs(to.X - from.X);

    void ITouchGrip.Move(SKPoint to)
    {
        if (_onThumb) { if (_rows is { } rows) Slide(rows, to.Y); }
        else _scroller?.Handle(SKTouchAction.Moved, to);
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_onThumb) _scroller?.Handle(cut ? SKTouchAction.Cancelled : SKTouchAction.Released, at);
        (_dragging, _onThumb) = (false, false);
        _board?.Redraw();
    }
}
