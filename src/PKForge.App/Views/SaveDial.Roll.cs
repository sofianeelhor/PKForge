using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A window's list on the move: where it stands on the page, and how far down it is by now.</summary>
/// <param name="Rows">How many rows it has, in sight or not.</param>
/// <param name="Sight">How many stand in sight.</param>
/// <param name="Rail">The left edge of its rail.</param>
/// <param name="Row">The cells of one of its rows, with their top at a height.</param>
internal sealed record EditRoll(float Top, float Bottom, float Pitch, int Rows, int Sight, float Rail, Func<int, float, IReadOnlyList<EditCell>> Row)
{
    public float Offset { get; set; }
    public float Most => (Rows - Sight) * Pitch;

    /// <summary>The rail's thumb: how tall it is, and where it stands.</summary>
    public float Thumb => (Bottom - Top) * Sight / Rows;
    public float ThumbTop => Top + (Bottom - Top) * Offset / (Rows * Pitch);
}

/// <summary>
/// A window's list under a finger. The page around it is laid down as one picture and the rows are slid over it,
/// each a picture of its own: laying the page out and painting it at every step is what a finger would feel.
/// </summary>
internal sealed partial class SaveDial
{
    private sealed class RollRow
    {
        public SKImage? Image;
        public SKRectI Area;
        /// <summary>The height it was painted for: the page bends around the disc, so a row leans as it goes.</summary>
        public float Top;
        public bool Stale, Lacks, On;
    }

    private readonly Dictionary<int, RollRow> _strips = [];
    private SKImage? _around;
    private EditScene? _aroundOf;
    private (SKImageInfo Info, int Theme, bool Pixels) _rolled;

    /// <param name="around">The page without the list's cells and its rail.</param>
    public void PaintRoll(SKCanvas c, SKImageInfo info, EditScene around, EditRoll roll)
    {
        var made = (info, ColorTheme.Version, PixelArt.On);
        if (_rolled != made) EndRoll();
        _rolled = made;
        if (_arrived)
        {
            foreach (var strip in _strips.Values) strip.Stale |= strip.Lacks;
            if (_lacking.Count > 0) _aroundOf = null;
            Arrived();
        }
        // The disc may still be turning to this page.
        if (Moved(_turnedAt, TurnMs) < 1 || Moved(_litAt, LitMs) < 1 || Moved(_pagedAt, PageMs) < 1)
        {
            _aroundOf = null;
            PaintEdit(c, info, around);
        }
        else
        {
            if (!ReferenceEquals(_aroundOf, around))
            {
                using var surface = SKSurface.Create(new SKImageInfo(info.Width, info.Height, info.ColorType, SKAlphaType.Premul));
                if (surface is null) return;
                PaintEdit(surface.Canvas, info, around);
                _around?.Dispose();
                (_around, _aroundOf) = (surface.Snapshot(), around);
            }
            c.DrawImage(_around, 0, 0);
        }
        if (_at is { } at) Rows(c, info, at, around, roll);
    }

    private void Rows(SKCanvas c, SKImageInfo info, Dial at, EditScene s, EditRoll roll)
    {
        var page = at.Page;
        var u = page.Unit;
        float Y(int row) => roll.Top + row * roll.Pitch - roll.Offset;
        var first = Math.Clamp((int)(roll.Offset / roll.Pitch), 0, roll.Rows - 1);
        var last = Math.Clamp((int)((roll.Offset + roll.Bottom - roll.Top) / roll.Pitch), first, roll.Rows - 1);
        foreach (var gone in _strips.Keys.Where(row => row < first - 1 || row > last + 1).ToList())
        {
            _strips[gone].Image?.Dispose();
            _strips.Remove(gone);
        }
        for (var row = first; row <= last; row++)
            if (!_strips.ContainsKey(row)) _strips[row] = Painted(info, at, s, roll, row, Y(row));
        // Two a frame are painted for the lean they have by now, the furthest off first.
        float Off(int row) => _strips[row].Stale ? 1000 : MathF.Abs(_strips[row].Top - Y(row));
        var late = Enumerable.Range(first, last - first + 1).Where(row => Off(row) > 10).OrderByDescending(Off).ToList();
        foreach (var row in late.Take(2))
        {
            _strips[row].Image?.Dispose();
            _strips[row] = Painted(info, at, s, roll, row, Y(row));
        }
        if (late.Count > 2) redraw();

        c.Save();
        c.ClipRect(new SKRect(0, (roll.Top - 2 + page.Spare) * u, info.Width, (roll.Bottom + 3 + page.Spare) * u));
        // The one with the cursor over its neighbours, for its shadow.
        foreach (var row in Enumerable.Range(first, last - first + 1).OrderBy(row => _strips[row].On))
        {
            if (_strips[row] is not { Image: { } image } strip) continue;
            // By whole screen pixels, or its letters would shiver.
            var (y, half) = (Y(row), roll.Pitch / 2);
            c.DrawImage(image, strip.Area.Left + MathF.Round((Dial.E(y + half) - Dial.E(strip.Top + half)) * u), strip.Area.Top + MathF.Round((y - strip.Top) * u));
        }
        c.Restore();
        c.Save();
        page.Enter(c);
        Rail(new ChipArt(c, page), y => K(at, roll.Rail) + Dial.E(y), roll.Top, roll.Bottom, roll.Offset / (roll.Rows * roll.Pitch), roll.Sight / (float)roll.Rows);
        c.Restore();
    }

    private RollRow Painted(SKImageInfo info, Dial at, EditScene s, EditRoll roll, int row, float y)
    {
        var strip = new RollRow { Top = y };
        var cells = roll.Row(row, y);
        if (cells.Count == 0) return strip;
        // Room for the shadow, and for what stands a little over its cell.
        const float edge = 8;
        var (page, bottom) = (at.Page, y + roll.Pitch);
        var u = page.Unit;
        var (a, b, m) = (Dial.E(y), Dial.E(bottom), Dial.E((y + bottom) / 2));
        strip.Area = new((int)MathF.Floor((K(at, cells.Min(x => x.Left)) + MathF.Min(a, b) - edge) * u), (int)MathF.Floor((y - edge + page.Spare) * u),
            (int)MathF.Ceiling((K(at, cells.Max(x => x.Right)) + MathF.Max(m, MathF.Max(a, b)) + edge) * u), (int)MathF.Ceiling((bottom + edge + page.Spare) * u));
        using var surface = SKSurface.Create(new SKImageInfo(strip.Area.Width, strip.Area.Height, info.ColorType, SKAlphaType.Premul));
        if (surface is null) return strip;
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.Translate(-strip.Area.Left, -strip.Area.Top);
        page.Enter(surface.Canvas);
        var art = new ChipArt(surface.Canvas, page);
        (_keeping, _lacks) = (true, false);
        bool On(EditCell x) => !x.Still && x.Key == s.Cursor;
        foreach (var x in cells.OrderBy(On)) Cell(art, at, s, x, On(x));
        _keeping = false;
        (strip.On, strip.Lacks, strip.Image) = (cells.Any(On), _lacks, surface.Snapshot());
        return strip;
    }

    /// <summary>What its rows show changed: they are painted again.</summary>
    public void Reroll()
    {
        foreach (var strip in _strips.Values) strip.Stale = true;
    }

    /// <summary>The list stands still: its pictures go.</summary>
    public void EndRoll()
    {
        foreach (var strip in _strips.Values) strip.Image?.Dispose();
        _strips.Clear();
        _around?.Dispose();
        (_around, _aroundOf) = (null, null);
    }

    /// <summary>A touch in the page's units; null before anything was painted.</summary>
    public SKPoint? EditPoint(SKPoint device) => _at?.Page.ToArt(device);

    /// <summary>Screen pixels to one of the page's units.</summary>
    public float EditUnit => _at?.Page.Unit ?? 3;

    /// <summary>Whether a touch is on a list's rail, thinner than a finger as it is.</summary>
    public bool OnRail(SKPoint device, EditRoll roll)
    {
        if (_at is not { } at) return false;
        var p = at.Page.ToArt(device);
        return p.Y > roll.Top - 6 && p.Y < roll.Bottom + 6 && p.X - K(at, roll.Rail) - Dial.E(p.Y) is > -6 and < 14;
    }
}
