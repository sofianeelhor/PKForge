using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The lower screen of a trip to another game: one leaning frame per game, dark until the Pokémon
/// gets there, then opened in step with the page above on that game's own drawing of it.
/// </summary>
internal sealed class TripLower(TripScene scene) : ILowerPage
{
    private const float Lean = 22, Top = 46, Foot = 318, Name = 276, Gap = 5, Margin = 8;
    private readonly ChipLayer _base = new(), _bar = new();
    private readonly ChipLayer[] _frames = [.. scene.Stops.Select(_ => new ChipLayer())];
    private readonly float[] _open = new float[scene.Stops.Count];
    private bool _arrived;

    public event Action? Changed;

    /// <summary>The page above is at this moment.</summary>
    public void Follow(float seconds)
    {
        var m = scene.Time.At(MathF.Min(seconds * TripTimeline.PerSecond, scene.Time.Length));
        var moved = false;
        for (var i = 0; i < _open.Length; i++)
        {
            var open = i == 0 ? m.Place > 0 ? 1 : m.Grown : Math.Clamp(m.Place - i + 1, 0, 1);
            moved |= open != _open[i];
            _open[i] = open;
        }
        var arrived = m.Landed >= scene.Members.Count;
        moved |= arrived != _arrived;
        _arrived = arrived;
        if (moved) Changed?.Invoke();
    }

    public void Touch(SKTouchEventArgs args) => args.Handled = true;

    public void Free()
    {
        foreach (var layer in (ChipLayer[])[_base, _bar, .. _frames]) layer.Free();
    }

    private (float Left, float Right) Frame(ChipPage page, int i)
    {
        var n = scene.Stops.Count;
        var wide = (page.Width - Margin * 2 + Lean - (n - 1) * Gap) / n;
        return (Margin + i * (wide + Gap), Margin + i * (wide + Gap) + wide);
    }

    private static float Aside(float y) => Lean * (y - Top) / (Foot - Top);

    /// <summary>A piece of a leaning frame between two heights, kept inside the page.</summary>
    private static SKPath Piece(ChipPage page, float left, float right, float top, float bottom)
    {
        var path = new SKPath();
        float In(float x) => Math.Clamp(x, Margin, page.Width - Margin);
        // The outer edges stand upright where the page ends.
        const int steps = 12;
        for (var i = 0; i <= steps; i++) { var y = top + (bottom - top) * i / steps; var p = new SKPoint(In(right - Aside(y)), y); if (i == 0) path.MoveTo(p); else path.LineTo(p); }
        for (var i = steps; i >= 0; i--) { var y = top + (bottom - top) * i / steps; path.LineTo(In(left - Aside(y)), y); }
        path.Close();
        return path;
    }

    public void Paint(SKCanvas canvas, SKImageInfo info)
    {
        var page = ChipPage.Lower(info);
        var u = page.Unit;
        _base.Draw(canvas, info, page, new SKRectI(0, 0, info.Width, info.Height), 0, a => Dark(a, page));
        for (var i = 0; i < _frames.Length; i++)
        {
            var stop = i;
            var (left, right) = Frame(page, i);
            var area = new SKRectI((int)MathF.Max(0, MathF.Floor((left - Lean - 4) * u)), 0, (int)MathF.Min(info.Width, MathF.Ceiling((right + 4) * u)), info.Height);
            void Lay() => _frames[stop].Draw(canvas, info, page, area, 0, a => Open(a, page, stop, left, right));
            if (_open[i] >= 1) { Lay(); continue; }
            canvas.Save();
            using (var wipe = new SKPath())
            {
                var edge = left + (right - left) * _open[i];
                var (y0, y1) = (Top - 2, Foot + 2);
                SKPoint P(float x, float y) => new(x * u, (y + page.Spare) * u);
                wipe.AddPoly(_open[i] <= 0 ? [new(-9, -9), new(-8, -9), new(-8, -8)] : [P(left - Lean - 8, y0), P(edge - Aside(y0), y0), P(edge - Aside(y1), y1), P(left - Lean - 8, y1)]);
                canvas.ClipPath(wipe, SKClipOperation.Intersect, !PixelArt.On);
            }
            // Painted even while closed: opening one never waits.
            Lay();
            canvas.Restore();
        }
        _bar.Draw(canvas, info, page, new SKRectI(0, (int)((328 + page.Spare) * u), info.Width, info.Height), _arrived, a =>
        {
            var t = DialTone.Current;
            a.Rect(0, 328, page.Width + 1, 361 + page.Spare, t.Foot);
            var quiet = PksmPaint.Mix(t.Label, t.Value, 0.45f);
            var box = ChipArt.Fit(scene.There.Title, page.Width / 2);
            a.Text(box, 14, 344, _arrived ? t.Rim : quiet);
            a.Text(ChipArt.Fit(scene.Game, page.Width / 2 - 40), 22 + ChipArt.Measure(box), 344, quiet);
        });
    }

    /// <summary>The lower screen while a send is being written: who goes, before the frames are known.</summary>
    internal sealed class Waiting(string who, MonSummary? one) : ILowerPage
    {
        // Nothing on it moves.
        public event Action? Changed { add { } remove { } }

        public void Touch(SKTouchEventArgs args) => args.Handled = true;

        public void Paint(SKCanvas canvas, SKImageInfo info)
        {
            var page = ChipPage.Lower(info);
            canvas.Save();
            page.Enter(canvas);
            var a = new ChipArt(canvas, page);
            Ground(a, page);
            Title(a, page, who, one);
            a.Rect(0, 328, page.Width + 1, 361 + page.Spare, DialTone.Current.Foot);
            canvas.Restore();
        }
    }

    private static void Ground(ChipArt a, ChipPage page)
    {
        var t = DialTone.Current;
        a.Rect(0, -page.Spare - 1, page.Width + 1, 361 + page.Spare, t.Page);
        for (var x = 4f; x < page.Width; x += 11) a.Rect(x, -page.Spare - 1, x + 1, 361 + page.Spare, t.Grid);
        for (var y = -MathF.Ceiling(page.Spare / 11) * 11 + 4; y < 360 + page.Spare; y += 11) a.Rect(0, y, page.Width + 1, y + 1, t.Grid);
    }

    private void Dark(ChipArt a, ChipPage page)
    {
        var t = DialTone.Current;
        Ground(a, page);
        for (var i = 0; i < scene.Stops.Count; i++)
        {
            var (left, right) = Frame(page, i);
            using var frame = Piece(page, left, right, Top, Foot);
            a.Plate(frame, new(t.Dark, t.Dark, t.Line, 1));
            if (scene.Stops[i].Icon is { } icon) Icon(a, icon, frame.Bounds.MidX, 182, 28, 0.45f);
        }
        Title(a, page, scene.Who, scene.Count == 1 ? scene.Shown : null);
    }

    private static void Title(ChipArt a, ChipPage page, string who, MonSummary? one)
    {
        var t = DialTone.Current;
        var under = t.Light ? SKColors.White.WithAlpha(0x70) : PksmPaint.Mix(t.GlossBottom, SKColors.Black, 0.35f);
        var name = ChipArt.Fit(who, page.Width - 130, 24);
        var end = 14 + ChipArt.Measure(name, 24) + 6;
        a.Plate([new(-8, 7), new(end, 7, 4), new(end + 8, 35, 4), new(-8, 35)], DialPlate.Gloss, shadow: true);
        a.Text(name, 14, 21, t.Ink, 24, shade: under);
        if (one is not { IsEgg: false }) return;
        var level = $"Lv. {one.Level}";
        a.Say(level, end + 20, 21, PksmPaint.Mix(t.ColdInk, t.Edge, 0.35f));
        if (one.Gender is 0 or 1) SymbolArt.Draw(a.Canvas, one.Gender == 1 ? '♀' : '♂', end + 32 + ChipArt.Measure(level), 21, 11, one.Gender == 1 ? Pksm.Female : Pksm.SignalBlue);
    }

    private void Open(ChipArt a, ChipPage page, int i, float left, float right)
    {
        var t = DialTone.Current;
        var stop = scene.Stops[i];
        using var frame = Piece(page, left, right, Top, Foot);
        var bounds = frame.Bounds;
        a.Plate(frame, DialPlate.Flat(t.Panel));
        a.Canvas.Save();
        a.Canvas.ClipPath(frame, SKClipOperation.Intersect, !PixelArt.On);
        if (stop.Wall is { } wall)
        {
            var u = page.Unit;
            var k = MathF.Max(bounds.Width * u / wall.Art.Width, bounds.Height * u / (wall.Art.Height - 8));
            var small = wall.Art.Width < 200;
            if (small) k = MathF.Ceiling(k);
            var (w, h) = (wall.Art.Width * k / u, wall.Art.Height * k / u);
            a.Canvas.DrawImage(wall.Art, SKRect.Create(MathF.Round((bounds.MidX - w / 2) * u) / u, MathF.Round((bounds.MidY - h / 2) * u) / u, w, h), small ? ChipArt.Nearest : ChipArt.Soft);
        }
        // Kept inside its frame: with many games a frame is narrower than what stands in it.
        var few = scene.Stops.Count <= 3;
        var middle = (left + right) / 2 - Aside(200);
        middle = Math.Clamp(middle, bounds.Left + 4, bounds.Right - 4);
        if (scene.Members is [{ } only])
        {
            if (only.Art[i] is { } art) a.Picture(art.Image, art.Drawn, middle, 258, MathF.Max(2, scene.FrameStep((right - left) * 3 * 0.94f, 520)), standing: true);
        }
        else
        {
            // Two rows at most, each spread from one edge of the frame to the other.
            foreach (var (row, foot) in new[] { (Back, 190f), (Front, 258f) })
            {
                var arts = row.Where(j => j < scene.Members.Count).Select(j => scene.Members[j].Art[i]).OfType<TripArt>().ToArray();
                if (arts.Length == 0) continue;
                var (from1, to1) = (MathF.Max(Margin, left - Aside(foot - 30)) + 3, MathF.Min(page.Width - Margin, right - Aside(foot - 30)) - 3);
                var step = Crowd(to1 - from1);
                float Half(TripArt art) => art.Drawn.Width * step / 6;
                var (first, last) = (from1 + Half(arts[0]), to1 - Half(arts[^1]));
                for (var n = 0; n < arts.Length; n++)
                    a.Picture(arts[n].Image, arts[n].Drawn, arts.Length == 1 || last <= first ? (from1 + to1) / 2 : first + (last - first) * n / (arts.Length - 1), foot, step, standing: true);
            }
        }
        a.Canvas.Restore();

        using (var plate = Piece(page, left, right, Name, Foot)) a.Plate(plate, DialPlate.Gloss with { Line = null });
        a.Outline(frame, new SKColor(214, 228, 250), 1);
        var under = t.Light ? SKColors.White.WithAlpha(0x70) : PksmPaint.Mix(t.GlossBottom, SKColors.Black, 0.35f);
        var quiet = PksmPaint.Mix(t.Ink, t.GlossBottom, 0.2f);
        var from = MathF.Max(Margin, left - Aside(Foot)) + 6;
        var room = MathF.Min(page.Width - Margin, right - Aside(Foot)) - from - 4;
        if (few)
        {
            if (stop.Icon is { } icon) Icon(a, icon, from + 16, 297, 24, 1);
            // One size for every game's name.
            var size = new[] { 20f, 16f, 12f }.FirstOrDefault(size => scene.Stops.All(x => ChipArt.Measure(x.Name, size) <= room - 34), 12f);
            var y = stop.Year is null ? 297 : 289;
            a.Text(ChipArt.Fit(stop.Name, room - 34, size), from + 34, y, t.Ink, size, shade: under);
            if (stop.Year is { } since) a.Text(since.ToString(System.Globalization.CultureInfo.InvariantCulture), from + 34, 308, quiet);
            return;
        }
        var center = from + room / 2;
        var large = ChipArt.Measure(stop.Name, 16) <= room ? 16f : 12f;
        var label = ChipArt.Measure(stop.Name, large) <= room ? stop.Name : stop.Short;
        a.Text(ChipArt.Fit(label, room, large), center, stop.Year is null ? 297 : 290, t.Ink, large, SKTextAlign.Center, under);
        if (stop.Year is { } year) a.Text(year.ToString(System.Globalization.CultureInfo.InvariantCulture), center, 308, quiet, align: SKTextAlign.Center);
    }

    // Who stands in front and behind, from left to right.
    private static readonly int[] Front = [1, 0, 2], Back = [3, 5, 4];

    /// <summary>Screen pixels to one of a drawing's for several in a frame: the same in every game.</summary>
    private float Crowd(float wide)
    {
        var most = 1f;
        foreach (var row in new[] { Front, Back })
            for (var i = 0; i < scene.Stops.Count; i++)
                most = MathF.Max(most, row.Where(j => j < scene.Members.Count).Sum(j => scene.Members[j].Art[i]?.Drawn.Width ?? 0));
        return Math.Clamp(MathF.Floor(wide * 3 / (most * 0.72f)), 1, 4);
    }

    private static void Icon(ChipArt a, SKImage icon, float x, float y, float side, float strength)
    {
        using var ink = strength < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * strength)) } : null;
        a.Canvas.DrawImage(icon, SKRect.Create(ChipArt.Round(x - side / 2), ChipArt.Round(y - side / 2), side, side), ChipArt.Soft, ink);
    }
}
