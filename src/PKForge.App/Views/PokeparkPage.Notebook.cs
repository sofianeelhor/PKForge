using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The park notebook in the park itself: which scenes were seen, what a photo of one is worth, and the park's rank.</summary>
public sealed partial class PokeparkPage
{
    private readonly ParkNotebookStore _notebook = new(Path.Combine(FileSystem.AppDataDirectory, "pokepark-notebook"), text => AppLog.Warn("pokepark", text));
    private static readonly (ParkStars Star, string Text)[] Judged =
        [(ParkStars.Everyone, "Everyone in"), (ParkStars.Close, "Close enough"), (ParkStars.Middle, "In the middle"), (ParkStars.Moment, "The right moment")];

    /// <summary>The rank just reached, told once the player is back in the park.</summary>
    private (ParkRank From, ParkRank To)? _rankDue;

    // A new notebook knows what the week's news still tells.
    private void OpenNotebook()
    {
        if (!_notebook.Started)
            _notebook.Start(_news.Book.Where(n => n.Id.StartsWith("event:", StringComparison.Ordinal))
                .Select(n => (Scene: ParkNotebook.FromNews(n.Text), n.At, n.Text)).Where(n => n.Scene is not null)
                .Select(n => new ParkPage(n.Scene!.Id, n.At.LocalDateTime)));
        _scene.Statue = _notebook.Statue;
    }

    private IReadOnlyList<ParkPageFace> FacesOf(ParkHighlight what) =>
        [.. what.Cast.Select(id => LookOf(id)).OfType<ParkPokemon>().Select(l => new ParkPageFace(l.Species, l.Form, l.Shiny, l.Name))];

    /// <param name="told">Its name was just on the screen.</param>
    private void See(ParkHighlight what, bool told = false, bool quiet = false)
    {
        if (ParkNotebook.Find(what.Scene) is not { } scene || _notebook.Page(scene.Id) is not null) return;
        if (_notebook.See(scene.Id, DateTime.Now, what.Text, FacesOf(what)) && !_asleep && !quiet) _scene.Notify(told ? "A new scene for the notebook" : $"New scene: {scene.Name}");
    }

    // What nobody announces counts once it is on the screen.
    private void WatchScenes()
    {
        if (_window is not null || _menuOpen || _mode is ParkMode.Park or ParkMode.Map) return;
        foreach (var what in _scene.Life.Highlights)
            if (what.Scene is { } id && _notebook.Page(id) is null && what.Cast.Any(c => _scene.Life[c] is { Indoors: false } a && OnScreen(a))) See(what);
    }

    // ── What a photo is worth ──────────────────────────────────────────────

    private sealed record ParkShot(ParkScene Scene, ParkHighlight What, ParkStars Stars, SKPoint Focus);

    /// <summary>What the viewfinder frames.</summary>
    private SKRect PhotoFrame => _thumbs ? new SKRect(66, 14, _pen.W - 138, _pen.H - 14) : new SKRect(22, 14, _pen.W - 22, _pen.H - 30);

    /// <summary>The scene the camera is on, and what a photo of it would be worth right now.</summary>
    private ParkShot? BestShot()
    {
        var f = PhotoFrame;
        var frame = new ParkBox(f.Left, f.Top, f.Right, f.Bottom);
        ParkShot? best = null;
        foreach (var what in _scene.Life.Highlights)
        {
            if (ParkNotebook.Find(what.Scene) is not { } scene) continue;
            ParkBox[] cast = [.. what.Cast.Select(id => _scene.Life[id]).OfType<ParkActor>().Where(a => !a.Indoors && !a.Hidden).Select(BoxU).Select(b => new ParkBox(b.Left, b.Top, b.Right, b.Bottom))];
            if (cast.Length == 0) continue;
            var stars = ParkNotebook.Judge(cast, frame, _scene.Life.InTheMoment(what));
            if (!cast.Any(b => b.Right > frame.Left && b.Left < frame.Right && b.Bottom > frame.Top && b.Top < frame.Bottom)) continue;
            if (best is not null && ParkNotebook.Count(stars) <= ParkNotebook.Count(best.Stars)) continue;
            var unit = _pen.Cloth.Unit;
            var (x, y) = ((cast.Min(b => b.Left) + cast.Max(b => b.Right)) / 2, (cast.Min(b => b.Top) + cast.Max(b => b.Bottom)) / 2);
            best = new ParkShot(scene, what, stars, new SKPoint(Math.Clamp((x * unit + _edge) / Math.Max(1, _canvas.CanvasSize.Width), 0, 1), Math.Clamp(y * unit / Math.Max(1, _canvas.CanvasSize.Height), 0, 1)));
        }
        return best;
    }

    private static readonly float[] JudgedWide = [108, 118, 116, 142];

    /// <summary>The four stars, lit as the picture earns them.</summary>
    private void DrawJudged(ParkShot shot)
    {
        var t = _pen.T;
        var (x, y) = (_thumbs ? PhotoFrame.Left + 14 : 48f, _thumbs ? PhotoFrame.Bottom - 96f : _pen.H - 72f);
        for (var i = 0; i < 4; i++)
        {
            var on = shot.Stars.HasFlag(Judged[i].Star);
            var flash = Math.Clamp(1 - _pen.Go("judged" + i, on ? 1 : 0, 220, 30), 0, 1);
            var lit = on ? flash : 0;
            var ink = on ? lit > 0.5f ? t.Ink : t.Text : t.Soft;
            _pen.Blade(x, y, JudgedWide[i], 20, new ParkBlade(On: lit, Slope: ParkPen.Lean));
            Star(_pen, x + 18, y + 10, on, 1, on ? ink : t.Line);
            _pen.Text(x + 30, y + 10, Judged[i].Text, ink);
            if (_thumbs) y += 22; else x += JudgedWide[i] + 4;
        }
    }

    private static readonly ParkGlyph StarShape = new("...#.../...#.../#######/.#####./.#####./.##.##./#.....#", ('#', SKColors.White));
    private static void Star(ParkPen pen, float x, float y, bool on, float k = 2, SKColor? c = null, float a = 1) => pen.Glyph(StarShape, x, y, k, a, c ?? (on ? pen.T.Text : pen.T.Low));
    private static void Stars(ParkPen pen, float x, float y, int count, float k = 2)
    {
        for (var i = 0; i < 4; i++) Star(pen, x + i * 9 * k, y, i < count, k);
    }

    // ── Pictures ───────────────────────────────────────────────────────────

    /// <summary>A picture turned to its negative, in the theme's blues.</summary>
    /// <param name="strength">More for a dark picture, whose own tones are close together.</param>
    private static SKColorFilter Negative(ParkTone t, float strength = 1)
    {
        var (lo, hi) = (GiftInk.Mix(t.Low, SKColors.Black, 0.45f), GiftInk.Mix(t.Mid, t.Hi, 0.35f));
        float[] m = new float[20];
        foreach (var (row, from, to) in new[] { (0, lo.Red, hi.Red), (1, lo.Green, hi.Green), (2, lo.Blue, hi.Blue) })
        {
            var d = strength * (to - from) / 255f;
            (m[row * 5], m[row * 5 + 1], m[row * 5 + 2], m[row * 5 + 4]) = (-0.3f * d, -0.59f * d, -0.11f * d, to / 255f);
        }
        m[18] = 1;
        return SKColorFilter.CreateColorMatrix(m);
    }

    private static SKColor Shape(ParkTone t) => GiftInk.Mix(t.Hi, SKColors.White, 0.75f);
    private static SKColor Film(ParkTone t) => GiftInk.Mix(t.Deep, SKColors.Black, 0.55f);
    private static SKColor Holes(ParkTone t) => GiftInk.Mix(t.Line, SKColors.Black, 0.25f);
    /// <summary>What the notebook's pages are printed on: dark under light writing, light under dark.</summary>
    private static SKColor Page(ParkTone t) => t.Text.Red + t.Text.Green + t.Text.Blue < 380 ? t.Body : t.Deep;

    private static void PageGround(ParkPen pen)
    {
        pen.Rect(0, 0, pen.W, pen.H, Page(pen.T));
        for (var x = 8f; x < pen.W; x += 20) pen.Rect(x, 0, 1, pen.H, pen.T.Line, 0.16f);
        for (var y = 10f; y < pen.H; y += 20) pen.Rect(0, y, pen.W, 1, pen.T.Line, 0.16f);
    }

    /// <summary>Draws pictures at the screen's own size, in the interface's units, under it.</summary>
    private sealed class ParkEasel(SKCanvas canvas, float unit) : IDisposable
    {
        private readonly SKPaint _paint = new() { IsAntialias = !PixelArt.On };
        private readonly SKPath _path = new();
        private static readonly SKSamplingOptions Fine = new(SKFilterMode.Linear, SKMipmapMode.Linear), Sharp = new(SKFilterMode.Nearest);

        /// <summary>A leaning cut: its left foot, its size. In the pixel look its sides are steps.</summary>
        private void Lean(float x, float y, float w, float h, float slope)
        {
            _path.Rewind();
            if (!PixelArt.On)
            {
                _path.AddPoly([new((x + h * slope) * unit, y * unit), new((x + w + h * slope) * unit, y * unit), new((x + w) * unit, (y + h) * unit), new(x * unit, (y + h) * unit)]);
                return;
            }
            float At(float row) => MathF.Round((MathF.Round(x + (h - row - 0.5f) * slope)) * unit);
            var rows = (int)MathF.Ceiling(h);
            _path.MoveTo(At(0), y * unit);
            for (var r = 0; r < rows; r++) { _path.LineTo(At(r), (y + r) * unit); _path.LineTo(At(r), (y + r + 1) * unit); }
            var wide = MathF.Round(w * unit);
            for (var r = rows - 1; r >= 0; r--) { _path.LineTo(At(r) + wide, (y + r + 1) * unit); _path.LineTo(At(r) + wide, (y + r) * unit); }
            _path.Close();
        }

        public void Fill(float x, float y, float w, float h, SKColor c, float slope = ParkPen.Lean)
        {
            Lean(x, y, w, h, slope);
            _paint.Color = c;
            _paint.ColorFilter = null;
            canvas.DrawPath(_path, _paint);
        }

        /// <param name="focus">What of the picture goes in the middle of the cut, 0 to 1.</param>
        /// <param name="scale">Units to one of its pixels; more when the cut would not be filled.</param>
        /// <param name="dim">0 hidden in the dark, 1 as it is.</param>
        public void Picture(SKImage image, SKPoint focus, float scale, float x, float y, float w, float h, bool fine, float dim = 1, SKColorFilter? filter = null, float slope = ParkPen.Lean)
        {
            var (left, wide) = (x, w + h * slope);
            scale = Math.Max(scale, Math.Max(wide / image.Width, h / image.Height));
            var (sw, sh) = (wide / scale, h / scale);
            var from = SKRect.Create(Math.Clamp(focus.X * image.Width - sw / 2, 0, image.Width - sw), Math.Clamp(focus.Y * image.Height - sh / 2, 0, image.Height - sh), sw, sh);
            canvas.Save();
            Lean(x, y, w, h, slope);
            canvas.ClipPath(_path, SKClipOperation.Intersect, _paint.IsAntialias);
            _paint.Color = SKColors.White;
            _paint.ColorFilter = filter;
            canvas.DrawImage(image, from, new SKRect(left * unit, y * unit, (left + wide) * unit, (y + h) * unit), fine ? Fine : Sharp, _paint);
            _paint.ColorFilter = null;
            if (dim < 1) { _paint.Color = SKColors.Black.WithAlpha((byte)(255 * (1 - dim))); canvas.DrawPath(_path, _paint); }
            canvas.Restore();
        }

        public void Dispose() { _paint.Dispose(); _path.Dispose(); }
    }

    /// <summary>Photos read from the disk away from the drawing, small and whole, as long as a window shows them.</summary>
    private sealed class ParkPictures(PokeparkPage page) : IDisposable
    {
        private readonly Dictionary<string, SKImage> _kept = [];
        private readonly List<string> _wholes = [];
        private readonly HashSet<string> _asked = [];
        private bool _closed;

        public SKImage? Get(string path, bool small)
        {
            var key = (small ? "s" : "w") + path;
            if (_kept.TryGetValue(key, out var known)) return known;
            if (_closed || !_asked.Add(key)) return null;
            _ = Task.Run(() =>
            {
                SKImage? made = null;
                try
                {
                    using var whole = SKBitmap.Decode(path);
                    if (whole is not null)
                    {
                        using var less = small ? whole.Resize(new SKImageInfo(480, Math.Max(1, 480 * whole.Height / Math.Max(1, whole.Width))), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) : null;
                        made = SKImage.FromBitmap(less ?? whole);
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppLog.Warn("pokepark", error.Message); }
                lock (page._renderGate)
                {
                    if (made is null) return;
                    if (_closed) { made.Dispose(); return; }
                    _kept[key] = made;
                    if (small) return;
                    _wholes.Add(key);
                    if (_wholes.Count <= 3) return;
                    _kept.Remove(_wholes[0], out var old);
                    old?.Dispose();
                    _asked.Remove(_wholes[0]);
                    _wholes.RemoveAt(0);
                }
            });
            return null;
        }

        public void Dispose()
        {
            _closed = true;
            foreach (var image in _kept.Values) image.Dispose();
            _kept.Clear();
        }
    }

    // ── Sharing and inviting, from wherever it is asked ────────────────────

    private bool _sharing;

    // A copy with a readable name goes to Android's share sheet, its caption as the message.
    private void SharePhoto(string path, string caption, DateTime takenAt)
    {
        if (_sharing) return;
        _sharing = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                var copy = Path.Combine(FileSystem.CacheDirectory, $"Poképark {takenAt:yyyy-MM-dd HH-mm-ss}.jpg");
                File.Copy(path, copy, overwrite: true);
                await Share.Default.RequestAsync(new ShareFileRequest { Title = caption, File = new ShareFile(copy, "image/jpeg") });
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Warn("album", $"Sharing a photo: {error.Message}");
                Failed(error);
            }
            finally { _sharing = false; }
        });
    }

    /// <summary>One of a save or of the Bank comes to the park; its id there, or null when it could not (and why is said).</summary>
    private string? Welcome(ParkPokemon mon)
    {
        var parts = mon.Id.Split(':');
        var sent = parts is ["bank", var guid, ..] && Guid.TryParse(guid, out var id) ? _park.AddBankVisitors([id])
            : parts is ["save", _, var box, var slot, ..] && int.TryParse(box, out var b) && int.TryParse(slot, out var s) ? _park.AddSaveVisitors([(b, s)]) : null;
        if (sent is null) return null;
        if (sent.Joined.Count == 0) { Refuse(sent.Message); return null; }
        Reload();
        return sent.Joined[0].Id;
    }
}
