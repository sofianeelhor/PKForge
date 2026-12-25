using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// Pieces that slide under the finger: each is painted once where it stands at home, and its picture is laid
/// down where it is now, with what it does. Only what changed is painted again.
/// </summary>
internal sealed class TouchStrips<TName> where TName : notnull
{
    private sealed class Strip
    {
        public required SKImage Image;
        public required SKRectI Area;
        public required object Key;
        public int Stirred, Used;
        public bool Waits;
        public List<TouchHit> Hits = [];
    }

    private readonly Dictionary<TName, Strip> _strips = [];
    private (float Unit, int Theme, bool Pixels) _made;
    private int _turn;

    /// <summary>A new picture of the page begins: what the last one had no use for is let go.</summary>
    public void Begin(TouchArt a)
    {
        var made = (a.P.Unit, ColorTheme.Version, PixelArt.On);
        if (_made != made) Free();
        _made = made;
        foreach (var (name, strip) in _strips.Where(s => s.Value.Used < _turn).ToList())
        {
            Gone(strip);
            _strips.Remove(name);
        }
        _turn++;
    }

    /// <param name="home">Where it is painted, in units.</param>
    /// <param name="by">How far from there it stands now.</param>
    /// <param name="within">What it can be seen and touched in.</param>
    public void Lay(TouchArt a, TName name, object key, SKRect home, SKPoint by, SKRect within, Action<TouchArt> paint)
    {
        var (c, u) = (a.A.Canvas, a.P.Unit);
        if (!_strips.TryGetValue(name, out var strip) || !strip.Key.Equals(key) || strip.Waits && strip.Stirred != a.Board.Stirred)
        {
            if (Made(a, key, home, paint) is not { } made) return;
            if (strip is not null) Gone(strip);
            _strips[name] = strip = made;
        }
        strip.Used = _turn;
        // By whole screen pixels, or its letters would shiver.
        var (dx, dy) = (MathF.Round(by.X * u), MathF.Round(by.Y * u));
        c.Save();
        c.ClipRect(within);
        c.SetMatrix(a.Board.Base);
        c.DrawImage(strip.Image, strip.Area.Left + dx, strip.Area.Top + dy);
        c.Restore();
        foreach (var hit in strip.Hits) a.Add(hit.Moved(dx / u, dy / u, within));
    }

    private static Strip? Made(TouchArt a, object key, SKRect home, Action<TouchArt> paint)
    {
        var u = a.P.Unit;
        var area = new SKRectI((int)MathF.Floor(home.Left * u), (int)MathF.Floor(home.Top * u), (int)MathF.Ceiling(home.Right * u), (int)MathF.Ceiling(home.Bottom * u));
        using var surface = SKSurface.Create(new SKImageInfo(area.Width, area.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
        if (surface is null) return null;
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.Translate(-area.Left, -area.Top);
        a.P.Chip.Enter(surface.Canvas);
        var hits = new List<TouchHit>();
        a.Board.Waiting = false;
        a.Board.PaintsRow = true;
        try { paint(new TouchArt(a.Board, new ChipArt(surface.Canvas, a.P.Chip), a.P, hits, null)); }
        finally { a.Board.PaintsRow = false; }
        return new Strip { Image = surface.Snapshot(), Area = area, Key = key, Hits = hits, Waits = a.Board.Waiting, Stirred = a.Board.Stirred };
    }

    private static void Gone(Strip strip)
    {
        strip.Image.Dispose();
        foreach (var hit in strip.Hits) hit.Shape.Dispose();
    }

    public void Free()
    {
        foreach (var strip in _strips.Values) Gone(strip);
        _strips.Clear();
    }
}

/// <summary>What a list beside a straight slanted cut shows.</summary>
/// <param name="Edge">The cut at a height: the thumb rides along it.</param>
/// <param name="Top">Where its rows are seen from; they run out of sight at the screen's foot.</param>
/// <param name="Pitch">From one row's top to the next one's.</param>
/// <param name="Row">Paints a row with its top at a height.</param>
internal sealed record CutRows(Func<float, float> Edge, float Top, float Bottom, int Count, float Pitch, Action<int, float> Row)
{
    /// <summary>A row with more room under it than the others, and how much.</summary>
    public (int Row, float Room) Apart { get; init; } = (int.MaxValue, 0);

    public float At(int row) => row * Pitch + (row > Apart.Row ? Apart.Room : 0);
    public float Tall => At(Count) + 6;
    public float Most => MathF.Max(0, Tall - (Bottom - Top));
}

/// <summary>
/// A list as long as it needs beside a slanted cut: the finger turns it unit by unit, it flies on, and the thumb
/// that rides along the cut is wide enough to be held.
/// </summary>
internal sealed class CutList(IDispatcher dispatcher) : ITouchGrip
{
    /// <summary>What the thumb takes before the cut; the rows end there.</summary>
    public const float Room = 36;
    private const float From = 31, To = 9;

    private TouchScroller? _scroller;
    private TouchBoard? _board;
    private CutRows? _rows;
    private float _offset, _thumb;
    private bool _onThumb;

    public float Offset => _offset;

    /// <summary>The finger moved it.</summary>
    public Action? Moved { get; set; }

    public void Set(float offset)
    {
        _scroller?.Stop();
        _offset = Math.Max(0, offset);
    }

    /// <summary>Brings a whole row in sight, by the shortest way.</summary>
    public void Reveal(CutRows rows, int row) =>
        Set(Math.Clamp(_offset, MathF.Min(rows.At(row), rows.At(row + 1) + 6 - (rows.Bottom - rows.Top)), MathF.Max(0, rows.At(row))));

    public void Stop() => _scroller?.Stop();

    public void Paint(TouchArt a, CutRows rows)
    {
        (_board, _rows) = (a.Board, rows);
        _scroller ??= new TouchScroller(dispatcher, () => _offset, Go, () => _rows?.Most ?? 0, () => _rows is { } r ? r.Bottom - r.Top : 1,
            static () => new SKRect(1e6f, 0, 1e6f, 1), Math.Max(4, FingerTracker.Slop() / a.P.Unit), 0);
        _offset = Math.Clamp(_offset, 0, rows.Most);
        for (var row = 0; row < rows.Count; row++)
        {
            var y = rows.Top + rows.At(row) - _offset;
            if (y > rows.Bottom) break;
            if (y + rows.Pitch > rows.Top) rows.Row(row, y);
        }
        if (rows.Most <= 0) return;
        Thumb(a, rows);
        a.Grip([new(-4, rows.Top), new(rows.Edge(rows.Top) + 2, rows.Top), new(rows.Edge(rows.Bottom) + 2, rows.Bottom), new(-4, rows.Bottom)], this);
    }

    private float Foot(CutRows rows) => MathF.Min(rows.Bottom, (_board?.Page?.Height ?? rows.Bottom) - 5);

    private (float Top, float Tall) Held(CutRows rows)
    {
        var room = Foot(rows) - rows.Top;
        var tall = MathF.Max(54, room * (rows.Bottom - rows.Top) / rows.Tall);
        return (rows.Top + (room - tall) * Math.Clamp(_offset / rows.Most, 0, 1), tall);
    }

    private void Thumb(TouchArt a, CutRows rows)
    {
        var t = DialTone.Current;
        var (top, tall) = Held(rows);
        var foot = Foot(rows);
        DialPoint[] Along(float from, float to, float y0, float y1, float round) =>
            [new(rows.Edge(y0) - from, y0, round), new(rows.Edge(y0) - to, y0, round), new(rows.Edge(y1) - to, y1, round), new(rows.Edge(y1) - from, y1, round)];
        a.A.Plate(Along(25, 15, rows.Top, foot, 0), new DialPlate(t.Dark, t.Dark, t.Line, 1));
        a.A.Plate(Along(From, To, top, top + tall, 2), DialPlate.Gloss, shadow: true);
        for (var i = -1; i <= 1; i++)
        {
            var y = top + tall / 2 + i * 5;
            a.A.Rect(rows.Edge(y) - 26, y, rows.Edge(y) - 14, y + 2, t.Ink);
        }
    }

    private void Go(float offset)
    {
        _offset = offset;
        Moved?.Invoke();
        _board?.Redraw();
    }

    bool ITouchGrip.Down(SKPoint at)
    {
        if (_rows is not { Most: > 0 } rows || _scroller is not { } scroller) return false;
        var gliding = scroller.Gliding;
        _onThumb = false;
        // The thumb is wider for the finger than it is painted.
        if (at.X > rows.Edge(at.Y) - Room - 2)
        {
            scroller.Stop();
            _onThumb = true;
            var (top, tall) = Held(rows);
            // On it, it is held where it was taken; elsewhere on the track it comes under the finger.
            _thumb = at.Y >= top && at.Y <= top + tall ? at.Y - top : tall / 2;
            Slide(rows, at.Y);
            return true;
        }
        scroller.Handle(SKTouchAction.Pressed, at);
        return gliding;
    }

    private void Slide(CutRows rows, float y)
    {
        var room = Foot(rows) - rows.Top - Held(rows).Tall;
        if (room > 0) Go(Math.Clamp((y - _thumb - rows.Top) / room, 0, 1) * rows.Most);
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to) => _onThumb || MathF.Abs(to.Y - from.Y) >= MathF.Abs(to.X - from.X);

    void ITouchGrip.Move(SKPoint to)
    {
        if (!_onThumb) _scroller?.Handle(SKTouchAction.Moved, to);
        else if (_rows is { } rows) Slide(rows, to.Y);
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_onThumb) _scroller?.Handle(cut ? SKTouchAction.Cancelled : SKTouchAction.Released, at);
        _onThumb = false;
        _board?.Redraw();
    }
}

/// <summary>A row of things as long as it needs, that the finger pushes sideways and that flies on.</summary>
internal sealed class SideGrip(IDispatcher dispatcher, Func<float> most, Func<float> room, Action moved) : ITouchGrip
{
    private TouchScroller? _scroller;

    public float Offset { get; private set; }

    /// <summary>Goes straight to a place; it stops there.</summary>
    public void Set(float offset)
    {
        _scroller?.Stop();
        Offset = Math.Clamp(offset, 0, most());
    }

    public void Stop() => _scroller?.Stop();

    // The scroller knows up and down only: it is told of a finger as if the row stood upright.
    private static SKPoint Upright(SKPoint at) => new(0, at.X);

    bool ITouchGrip.Down(SKPoint at)
    {
        _scroller ??= new TouchScroller(dispatcher, () => Offset, offset => { Offset = offset; moved(); }, most, room, static () => new SKRect(1e6f, 0, 1e6f, 1), 4, 0);
        var gliding = _scroller.Gliding;
        _scroller.Handle(SKTouchAction.Pressed, Upright(at));
        return gliding;
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to) => MathF.Abs(to.X - from.X) >= MathF.Abs(to.Y - from.Y);
    void ITouchGrip.Move(SKPoint to) => _scroller?.Handle(SKTouchAction.Moved, Upright(to));
    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut) => _scroller?.Handle(cut ? SKTouchAction.Cancelled : SKTouchAction.Released, Upright(at));
}

/// <summary>A hold that already did its work: the finger that lifts after it does nothing more.</summary>
internal sealed class DoneGrip : ITouchGrip
{
    public static readonly DoneGrip One = new();
    public bool Down(SKPoint at) => false;
    public bool Take(SKPoint from, SKPoint to) => true;
    public void Move(SKPoint to) { }
    public void Let(SKPoint at, SKPoint speed, bool cut) { }
}

/// <summary>The games' covers for a painted page, each asked for once: the player's own, else the game's.</summary>
internal sealed class TouchCovers
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Save, string? Art, string? Own), (SKImage? Image, bool Known)> _covers = new();

    /// <summary>Null while it is read; <paramref name="none"/> when the game has none.</summary>
    public SKImage? Of(TouchArt a, DetectedSave save, out bool none)
    {
        var key = (save.DocumentId, save.ArtLabel, save.CustomArtKey);
        if (!_covers.TryGetValue(key, out var known))
        {
            _covers[key] = known = (null, false);
            _ = ReadAsync(key, save, a.Board.Arrived);
        }
        else if (!known.Known) _ = a.Board.Arrived;
        none = known is { Known: true, Image: null };
        return known.Image;
    }

    /// <summary>The player changed one: they are asked for again.</summary>
    public void Forget() => _covers.Clear();

    private async Task ReadAsync((string, string?, string?) key, DetectedSave save, Action ready)
    {
        SKImage? image = null;
        try { image = await GameIcons.OfAsync(save); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppLog.Warn("art", $"A cover could not be read: {error.Message}"); }
        _covers[key] = (image, true);
        ready();
    }

    /// <summary>A save's cover in a square, its middle on a point; the number of its generation for a game without one.</summary>
    public void Paint(TouchArt a, DetectedSave save, float x, float y, float side, SKColor? number = null, float strength = 1)
    {
        if (Of(a, save, out var none) is { } cover)
        {
            var k = side / Math.Max(cover.Width, cover.Height);
            var (w, h, u) = (cover.Width * k, cover.Height * k, a.P.Unit);
            using var ink = strength < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * strength)) } : null;
            a.A.Canvas.DrawImage(cover, SKRect.Create(MathF.Round((x - w / 2) * u) / u, MathF.Round((y - h / 2) * u) / u, w, h), ChipArt.Soft, ink);
        }
        else if (none) a.A.Text(HowToGetPaint.Roman(save.Generation), x, y, number ?? DialTone.Current.Best, side >= 32 ? 24 : 12, SKTextAlign.Center);
    }
}
