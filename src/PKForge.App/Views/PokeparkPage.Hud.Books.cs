using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What the park keeps and tells: the time away, its news, the photos, the finds, who may come, and how it works.</summary>
public sealed partial class PokeparkPage
{
    // ── While you were away: the park shows you round ──────────────────────

    private sealed partial class AwayWindow(PokeparkPage page, string gone, IReadOnlyList<ParkNewsItem> stories) : ParkWindow(page)
    {
        private const int Stays = 5600;
        private int _at = -1;
        private long _since;

        public override bool Moving => Age < 900;
        public override object? Cursor => _at;

        private void To(int index)
        {
            (_at, _since) = (index, Clock);
            var (x, y, n) = (0f, 0f, 0);
            foreach (var face in stories[index].Faces)
                if (face.Id is { } id && Life[id] is { } a && Outside(a)) { x += a.X; y += a.Y; n++; }
            // Those of the story are apart by now: the camera goes to the first, and to both when they are close.
            var first = stories[index].Faces.Select(f => f.Id is { } id ? Life[id] : null).FirstOrDefault(a => a is not null && Outside(a));
            if (first is null) return;
            var together = n > 1 && MathF.Abs(x / n - first.X) < 40 && MathF.Abs(y / n - first.Y) < 30;
            Look(together ? x / n : first.X, (together ? y / n : first.Y) + 2, 6);
            P.Aim(first.Resident.Id, false);
        }

        private void End()
        {
            P.Shut();
            P._scene.Viewport.Resume();
            P.RefreshRecent();
        }

        private bool Kept(ParkNewsItem item) => P._news.Book.FirstOrDefault(n => n.Id == item.Id)?.Kept == true;

        public override void Press(PadButton button, int way)
        {
            var at = Math.Max(_at, 0);
            if (button is PadButton.B or PadButton.X) End();
            else if (button == PadButton.Y) P._news.Keep(stories[at], !Kept(stories[at]));
            else if (button == PadButton.A || way == 1) { if (at + 1 < stories.Count) To(at + 1); else End(); }
            else if (way == 3 && at > 0) To(at - 1);
        }

        public override void Step(long now)
        {
            if (_at < 0) { if (Age > 900) To(0); return; }
            if (now - _since < Stays) return;
            if (_at + 1 < stories.Count) To(_at + 1); else End();
        }

        public override void Draw()
        {
            var at = Math.Max(_at, 0);
            var w = Math.Min(118, (Pen.W - 40) / stories.Count - 5);
            for (var i = 0; i < stories.Count; i++)
            {
                var x = 14 + i * (w + 5);
                var y = 34 - (1 - Come(i, 40, 260)) * 70;
                var fill = i < at ? 1 : i == at && _at >= 0 ? Math.Clamp((Clock - _since) / (float)Stays, 0, 1) : 0;
                Pen.Blade(x, y, w, 9, new ParkBlade(Fill: fill));
                var faces = stories[i].Faces;
                for (var f = 0; f < Math.Min(faces.Count, w > 70 ? 2 : 1); f++)
                    P.Icon(new SpriteLook(faces[f].Species, faces[f].Form, faces[f].Shiny), x + 20 + f * 26, y - 10 - (i == at && f == 0 ? MathF.Abs(Pen.Wave(200)) * 3 : 0));
                if (Kept(stories[i])) Pen.Glyph(ParkGlyph.Heart, x + w - 8, y - 6);
                var index = i;
                Pen.Hit(x, 0, w, 46, () => To(index));
            }
            Pen.Headline("While you were away", gone, Come(0, time: 260), 66);
            if (_at >= 0) Plate(_since, Faces(stories[at]), null, stories[at].Text, stories[at].At.LocalDateTime is var when && when.Date == DateTime.Today ? StatusClock.Format(when) : ParkNews.Day(when, DateTime.Now), 430);
            P.Keys(true, Key(KeyA, "Next", PadButton.A), Key(KeyY, Kept(stories[at]) ? "Don't keep" : "Keep", PadButton.Y), Key(KeyX, "Stay here", PadButton.X), Key(KeyB, "Skip", PadButton.B));
        }
    }

    // ── The week's news: days across, stories down, the camera already there ─

    private sealed partial class NewsWindow : ParkWindow
    {
        private readonly List<(string Day, List<ParkNewsItem> Items)> _days = [];
        private List<ParkNewsItem> _kept = [];
        private bool _keptOnly;
        private int _day;
        private long _since;

        public NewsWindow(PokeparkPage page) : base(page)
        {
            Read();
            Look();
        }

        private void Read()
        {
            var (now, book) = (DateTime.Now, P._news.Book);
            _days.Clear();
            foreach (var group in ParkNews.ThisWeek(book, P.JournalNews(book), DateTimeOffset.Now).GroupBy(n => ParkNews.Day(n.At.LocalDateTime, now)))
                _days.Add((group.Key, [.. group]));
            _kept = [.. ParkNews.KeptOnes(book)];
        }

        private List<ParkNewsItem> Shown => _keptOnly ? _kept : _day < _days.Count ? _days[_day].Items : [];
        private ParkNewsItem? Chosen => Shown is var all && Sel >= 0 && Sel < all.Count ? all[Sel] : null;

        private void Look()
        {
            var who = Chosen?.Faces.Select(f => f.Id).FirstOrDefault(id => id is not null && Life[id] is not null);
            P._lowerId = who;
            if (who is null || Life[who] is not { } a) return;
            P.Aim(who, false);
            Look(a.X - 52, a.Y - 4, 6);
        }

        public override void Closed() => P._lowerId = null;
        public override object? Cursor => (_day, Sel);

        public override IReadOnlySet<string> Lit => P._lowerId is { } id ? new HashSet<string> { id } : NoOne;

        public override void Press(PadButton button, int way)
        {
            if (button == PadButton.B) { P.OpenPark(PageToday, P.Goals().Goals.Count); return; }
            if (button is PadButton.L or PadButton.R) (_keptOnly, Sel, _since) = (!_keptOnly, 0, Clock);
            else if (way is 0 or 2) Sel = Math.Clamp(Sel + (way == 2 ? 1 : -1), 0, Math.Max(0, Shown.Count - 1));
            else if (way is 1 or 3 && !_keptOnly) (_day, Sel, _since) = (Math.Clamp(_day + (way == 1 ? 1 : -1), 0, Math.Max(0, _days.Count - 1)), 0, Clock);
            else if (button == PadButton.Y && Chosen is { } item)
            {
                P._news.Keep(item, !item.Kept);
                Read();
                Sel = Math.Clamp(Sel, 0, Math.Max(0, Shown.Count - 1));
            }
            else if (button == PadButton.A && Chosen is { } see && P.CanSee(see))
            {
                var id = see.Faces.Select(f => f.Id).First(f => f is not null && P._scene.Residents.Any(r => r.Id == f));
                P.Shut();
                P.Aim(id, true);
                return;
            }
            Look();
        }

        public override void Draw()
        {
            Pen.Headline(_keptOnly ? "Kept news" : "Park news", null, Come(0));
            var y = 50f;
            if (!_keptOnly && _days.Count > 0)
            {
                var x = -20 - (1 - Come(1)) * 300;
                for (var i = 0; i < _days.Count; i++)
                {
                    var on = On("day" + i, _day == i);
                    var w = ParkPen.Mix(33, ParkPen.Wide(_days[i].Day) + 24, on) + (i == 0 ? 14 : 0);
                    Pen.Blade(x, y, w, 20, new ParkBlade(On: on));
                    var middle = x + w / 2 + (i == 0 ? 10 : 4);
                    if (on > 0.6f) Pen.Text(middle, y + 10, _days[i].Day, T.Ink, align: SKTextAlign.Center);
                    else
                    {
                        var dots = Math.Min(4, _days[i].Items.Count);
                        for (var k = 0; k < dots; k++) Pen.Rect(middle - dots * 2.5f + k * 5, y + 9, 3, 3, T.Soft);
                    }
                    var index = i;
                    Pen.Hit(x, y, w, 20, () => { (_day, Sel, _since) = (index, 0, Clock); Look(); });
                    x += w + 3;
                }
                y += 26;
            }
            var all = Shown;
            const float h = 44;
            var fit = (int)((Pen.H - 34 - y) / (h + 3));
            var first = Math.Clamp(Sel - fit + 2, 0, Math.Max(0, all.Count - fit));
            for (var i = first; i < Math.Min(all.Count, first + fit); i++)
            {
                var (n, row, index) = (all[i], i - first, i);
                var k = ParkPen.Out((Pen.Now - Math.Max(P._modeAt, _since) - row * 24) / 190f);
                var on = On("news" + row, Sel == i);
                var (w, dx) = (340 - row * 14 + on * 12, -(1 - k) * 370);
                var ink = Pen.On(on);
                Pen.Blade(-30 + dx, y, w, h, new ParkBlade(On: on));
                var faces = Faces(n, 1);
                var icon = n.Faces.Count > 0 ? n.Faces[0] : null;
                Pen.Rect(12 + dx, y + 1, 42, 42, on > 0.5f ? T.Ink : T.Line);
                if (faces.Count > 0 && faces[0] is { } face) Pen.Picture(face, SKRect.Create(face.Width, face.Height), 33 + dx, y + 22);
                else if (icon is not null) P.Icon(new SpriteLook(icon.Species, icon.Form, icon.Shiny), 33 + dx, y + 20);
                else Pen.Icon(n.Mark switch { ParkNewsMark.Night => "px_hide", ParkNewsMark.Rain => "px_nature", _ => "art_park" }, 33 + dx, y + 22, ParkTone.Air, 2);
                var when = _keptOnly ? ParkNews.Day(n.At.LocalDateTime, DateTime.Now) : StatusClock.Format(n.At.LocalDateTime);
                var lines = ParkPen.Wrap(n.Text, w - 74 - ParkPen.Wide(when));
                if (lines.Count > 2) lines = ParkPen.Wrap(n.Text, w - 112);
                for (var j = 0; j < Math.Min(3, lines.Count); j++)
                    Pen.Text(64 + (Math.Min(3, lines.Count) - j) * 2 + dx, y + 22 - (Math.Min(3, lines.Count) - 1) * 6.5f + j * 13, j == 2 && lines.Count > 3 ? ParkPen.Cut(lines[j] + "…", w - 112) : lines[j], ink);
                Pen.Text(-30 + dx + w - 4, y + h - 9, when, on > 0.5f ? T.Low : T.Soft, align: SKTextAlign.Right);
                if (n.Kept) Pen.Glyph(ParkGlyph.Heart, -30 + dx + w + 2, y + 9, 1);
                Pen.Hit(-30, y, w, h, () => { if (Sel == index) P.PressNow(PadButton.A); else { Sel = index; Look(); } });
                y += h + 3;
            }
            if (first > 0) Pen.Key("▲", 336, 62);
            if (first + fit < all.Count) Pen.Key("▼", 290, Pen.H - 46);
            if (all.Count == 0) Pen.Air(20, y + 16, _keptOnly ? "Nothing kept yet" : "A quiet week");
            List<ParkKey> keys = [];
            if (Chosen is { } now)
            {
                if (P.CanSee(now)) keys.Add(Key(KeyA, "Go see", PadButton.A));
                keys.Add(Key(KeyY, now.Kept ? "Don't keep" : "Keep", PadButton.Y));
            }
            keys.AddRange([Key(KeyLr, _keptOnly ? "This week" : "Kept", PadButton.R), Key(KeyB, "Back", PadButton.B)]);
            P.Keys(true, [.. keys]);
        }
    }

    // ── The album: looking through the same camera again ───────────────────

    private sealed partial class AlbumWindow : ParkWindow
    {
        private const float Small = 58, Tall = 33;
        private readonly Dictionary<string, SKImage> _whole = [], _thumbs = [];
        private readonly HashSet<string> _reading = [];
        private List<ParkAlbumStore.Photo> _photos;
        private bool _asking, _closed, _sharing;
        private long _slideAt = -10_000;
        private int _slideWay = 1, _was;

        public AlbumWindow(PokeparkPage page) : base(page) => _photos = [.. PokeparkAlbum.List()];

        public override bool Moving => Clock - _slideAt < 400 || Age < 900;
        public override int Inside => _asking ? 1 : 0;

        public override void Closed()
        {
            _closed = true;
            foreach (var image in _whole.Values.Concat(_thumbs.Values)) image.Dispose();
            _whole.Clear();
            _thumbs.Clear();
        }

        private SKImage? Picture(ParkAlbumStore.Photo photo, bool thumb)
        {
            var kept = thumb ? _thumbs : _whole;
            if (kept.TryGetValue(photo.Path, out var known)) return known;
            var key = (thumb ? "s" : "w") + photo.Path;
            if (!_reading.Add(key)) return null;
            _ = Task.Run(() =>
            {
                SKImage? made = null;
                try
                {
                    using var whole = SKBitmap.Decode(photo.Path);
                    if (whole is not null && thumb)
                    {
                        using var small = whole.Resize(new SKImageInfo(256, 256 * whole.Height / Math.Max(1, whole.Width)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                        made = SKImage.FromBitmap(small);
                    }
                    else if (whole is not null) made = SKImage.FromBitmap(whole);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppLog.Warn("album", error.Message); }
                lock (P._renderGate)
                {
                    _reading.Remove(key);
                    if (made is null) return;
                    if (_closed) { made.Dispose(); return; }
                    // The one looked at and those beside it; the others are read again when they come back.
                    if (!thumb && _whole.Count > 4)
                    {
                        var near = Enumerable.Range(-1, 3).Select(i => _photos[(Sel + i + _photos.Count) % _photos.Count].Path).Append(photo.Path).ToHashSet();
                        foreach (var far in _whole.Keys.Where(k => !near.Contains(k)).ToArray()) { _whole[far].Dispose(); _whole.Remove(far); }
                    }
                    kept[photo.Path] = made;
                }
                P._canvas.InvalidateSurface();
            });
            return null;
        }

        private void To(int index)
        {
            if (_photos.Count == 0) return;
            _was = Sel;
            _slideWay = index >= Sel ? 1 : -1;
            Sel = (index + _photos.Count) % _photos.Count;
            _slideAt = Clock;
            _asking = false;
        }

        public override void Press(PadButton button, int way)
        {
            if (button == PadButton.B)
            {
                if (_asking) _asking = false;
                else P.OpenPark(PageToday, P.Goals().Goals.Count + 1);
                return;
            }
            if (_photos.Count == 0) return;
            if (way is 1 or 3 || button is PadButton.L or PadButton.R) To(Sel + (way == 1 || button == PadButton.R ? 1 : -1));
            else if (button == PadButton.Start && !_asking) Share();
            else if (button == (_asking ? PadButton.A : PadButton.X))
            {
                if (!_asking) { _asking = true; return; }
                _asking = false;
                PokeparkAlbum.Delete(_photos[Sel]);
                _photos = [.. PokeparkAlbum.List()];
                Sel = Math.Clamp(Sel, 0, Math.Max(0, _photos.Count - 1));
            }
        }

        // A copy with a readable name goes to Android's share sheet, its caption as the message.
        private void Share()
        {
            if (_sharing) return;
            _sharing = true;
            var photo = _photos[Sel];
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    var copy = Path.Combine(FileSystem.CacheDirectory, $"Poképark {photo.TakenAt:yyyy-MM-dd HH-mm-ss}.jpg");
                    File.Copy(photo.Path, copy, overwrite: true);
                    await Microsoft.Maui.ApplicationModel.DataTransfer.Share.Default.RequestAsync(new ShareFileRequest { Title = photo.Caption, File = new ShareFile(copy, "image/jpeg") });
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    AppLog.Warn("album", $"Sharing a photo: {error.Message}");
                    P.Failed(error);
                }
                finally { _sharing = false; }
            });
        }

        private int First(int fit) => Math.Clamp(Sel - fit / 2, 0, Math.Max(0, _photos.Count - fit));
        private static int Fit(float wide) => Math.Max(1, (int)((wide - 40) / (Small + 9)));

        public override void Backdrop(SKCanvas canvas, float width, float height)
        {
            if (_photos.Count == 0) return;
            if (P._thumbs) { BackdropTouch(canvas, width, height); return; }
            using var paint = new SKPaint { IsAntialias = false };
            // As the page over it is laid out, whatever the screen's shape: a tap lands on the photo it shows.
            var unit = MathF.Min(width / 640f, height / 360f);
            var fine = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
            var q = ParkPen.Out((Clock - _slideAt) / 260f);
            var ask = Pen.Go("ask", _asking ? 1 : 0, 300, 24);
            void Whole(int index, float dx)
            {
                var image = Picture(_photos[index], false) ?? Picture(_photos[index], true);
                var at = SKRect.Create(dx, ask * 46 * unit, width, height);
                if (image is null) { paint.Color = T.Deep; canvas.DrawRect(at, paint); return; }
                // Filled like the park itself, whatever the screen the photo was taken on.
                var scale = Math.Max(width / image.Width, height / image.Height);
                var (w, h) = (width / scale, height / scale);
                paint.Color = SKColors.White;
                canvas.DrawImage(image, SKRect.Create((image.Width - w) / 2, (image.Height - h) / 2, w, h), at, fine, paint);
            }
            if (q < 1 && _was < _photos.Count) Whole(_was, -_slideWay * q * width);
            else if (ask > 0.01f) { paint.Color = T.Deep; canvas.DrawRect(0, 0, width, 46 * unit, paint); }
            Whole(Sel, _slideWay * (1 - q) * width);
            if (ask > 0.02f) { paint.Color = T.Deep.WithAlpha((byte)(128 * Math.Clamp(ask, 0, 1))); canvas.DrawRect(0, 0, width, height, paint); }
            var fit = Fit(width / unit);
            var first = First(fit);
            var y = (height / unit - 69 + (1 - Come(0, time: 240)) * 90) * unit;
            for (var i = first; i < Math.Min(_photos.Count, first + fit); i++)
            {
                var at = SKRect.Create((26 + (i - first) * (Small + 9)) * unit, y, Small * unit, Tall * unit);
                paint.Color = T.Deep.WithAlpha(128);
                canvas.DrawRect(SKRect.Create(at.Left + unit, at.Top + 2 * unit, at.Width, at.Height), paint);
                if (Picture(_photos[i], true) is { } small) { paint.Color = SKColors.White; canvas.DrawImage(small, at, fine, paint); }
                if (i != Sel) { paint.Color = T.Body.WithAlpha(107); canvas.DrawRect(at, paint); }
            }
        }

        public override void Draw()
        {
            if (_photos.Count == 0)
            {
                Pen.Headline("Photo album", "No photo yet. In the park, X takes one.", Come(0));
                P.Keys(true, Key(KeyB, "Close", PadButton.B));
                return;
            }
            Sel = Math.Clamp(Sel, 0, _photos.Count - 1);
            var photo = _photos[Sel];
            // A long one is written smaller rather than cut.
            var large = ParkPen.Wide(photo.Caption, 2) <= Pen.W - 60;
            Pen.Air(large ? 20 : 18, large ? 28 : 32, large ? photo.Caption : ParkPen.Cut(photo.Caption, Pen.W - 60), large ? 2 : 1);
            Pen.Air(18, 47, photo.TakenAt.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture) + ", " + StatusClock.Format(photo.TakenAt));
            if (_asking)
            {
                Pen.Air(Pen.MidX, 170, "Delete this photo", 2, SKTextAlign.Center);
                Pen.Air(Pen.MidX, 192, "There is no way to get it back", align: SKTextAlign.Center);
            }
            var fit = Fit(Pen.W);
            var first = First(fit);
            var y = Pen.H - 69;
            for (var i = first; i < Math.Min(_photos.Count, first + fit); i++)
            {
                var index = i;
                Pen.Hit(26 + (i - first) * (Small + 9), y, Small, Tall, () => To(index));
            }
            var x = Pen.Go("album", 26 + (Sel - first) * (Small + 9), 600, 40, 26);
            Pen.Corners(new SKRect(x - 4, y - 4, x + Small + 4, y + Tall + 4), 11, ParkTone.Air);
            if (_asking) P.Keys(true, Key(KeyA, "Delete", PadButton.A), Key(KeyB, "Keep it", PadButton.B));
            else P.Keys(true, Key(KeyX, "Delete", PadButton.X), Key(KeyPlus, "Share", PadButton.Start), Key(KeyB, "Close", PadButton.B));
        }

        public override bool OwnLower => true;

        public override bool DrawLower(ParkPen pen)
        {
            pen.Rect(0, 0, pen.W, pen.H, pen.T.Deep);
            const float w = 128, h = 72;
            var first = Math.Clamp(Sel / 3 - 2, 0, Math.Max(0, (_photos.Count + 2) / 3 - 4)) * 3;
            for (var i = first; i < Math.Min(_photos.Count, first + 12); i++)
            {
                var (x, y) = (7 + (i - first) % 3 * 136f, 8 + (i - first) / 3 * 82f);
                if (Picture(_photos[i], true) is { } small) pen.Cloth.Detailed(small, x + w / 2, y + h / 2, w, i == Sel ? 1 : 0.55f, true);
                if (i == Sel) pen.Corners(new SKRect(x - 3, y - 3, x + w + 3, y + h + 3), 14, ParkTone.Air);
                var index = i;
                pen.Hit(x, y, w, h, () => To(index));
            }
            pen.Text(8, pen.H - 16, _photos.Count == 1 ? "1 photo" : $"{_photos.Count} photos", pen.T.Soft);
            return true;
        }
    }

    // ── Treasures: the ground cut open, the rarer the deeper ───────────────

    private sealed partial class TreasureWindow : ParkWindow
    {
        private static readonly SKColor[] Soil = [new(140, 108, 66), new(112, 82, 54), new(84, 60, 48)];
        private static readonly float[] Edge = [98, 180, 262, 352];
        // The name it is found under, how it is written here, and the item it looks like.
        private static readonly (string Name, string Text, string Item)[][] Layers =
        [
            [("an Oran Berry", "Oran Berry", "Oran Berry"), ("a Pecha Berry", "Pecha Berry", "Pecha Berry"), ("a shiny coin", "Shiny coin", "Relic Copper"), ("a Pearl", "Pearl", "Pearl"),
                ("a Stardust", "Stardust", "Stardust"), ("a Big Mushroom", "Big Mushroom", "Big Mushroom"), ("a Heart Scale", "Heart Scale", "Heart Scale")],
            [("an old Poké Ball, empty", "Old Poké Ball", "Poké Ball"), ("a Fire Stone", "Fire Stone", "Fire Stone"), ("a Water Stone", "Water Stone", "Water Stone"), ("a Thunder Stone", "Thunder Stone", "Thunder Stone"),
                ("a Leaf Stone", "Leaf Stone", "Leaf Stone"), ("a Moon Stone", "Moon Stone", "Moon Stone")],
            [("a Nugget", "Nugget", "Nugget"), ("a Helix Fossil", "Helix Fossil", "Helix Fossil"), ("a Dome Fossil", "Dome Fossil", "Dome Fossil"), ("an Old Amber", "Old Amber", "Old Amber"),
                ("a Star Piece", "Star Piece", "Star Piece"), ("a Shiny Stone", "Shiny Stone", "Shiny Stone"), ("a Dusk Stone", "Dusk Stone", "Dusk Stone"), ("a Rare Bone", "Rare Bone", "Rare Bone")],
        ];

        private readonly IReadOnlyDictionary<string, int> _found;
        private readonly (string Name, int Count)[] _keepsakes;
        private int _row, _col = 2;
        private bool _shelf;
        private long _since;

        public TreasureWindow(PokeparkPage page) : base(page)
        {
            _found = page._treasures.Load();
            var known = Layers.SelectMany(l => l).Select(t => t.Name).ToHashSet();
            _keepsakes = [.. _found.Where(f => !known.Contains(f.Key)).OrderByDescending(f => f.Value).Select(f => (f.Key, f.Value))];
            if (page.AimedResident is null) page.StepAim(1, true);
            if (page.Aimed is { } a) Look(a.X, a.Y + 34, 6);
        }

        public override IReadOnlySet<string> Lit => P._aim is { } id ? new HashSet<string> { id } : NoOne;
        public override object? Cursor => (_row, _col, Sel);

        public override void Press(PadButton button, int way)
        {
            if (button == PadButton.B) { P.OpenPark(PageToday, P.Goals().Goals.Count + 2); return; }
            if (button is PadButton.L or PadButton.R && _keepsakes.Length > 0) { (_shelf, Sel, _since) = (!_shelf, 0, Clock); return; }
            if (_shelf) { if (way is 0 or 2) Sel = Math.Clamp(Sel + (way == 2 ? 1 : -1), 0, _keepsakes.Length - 1); return; }
            if (way is 0 or 2)
            {
                var part = (_col + 0.5f) / Layers[_row].Length;
                _row = Math.Clamp(_row + (way == 2 ? 1 : -1), 0, 2);
                _col = Math.Clamp((int)(part * Layers[_row].Length), 0, Layers[_row].Length - 1);
            }
            else if (way is 1 or 3) _col = (_col + (way == 1 ? 1 : Layers[_row].Length - 1)) % Layers[_row].Length;
            else if (button == PadButton.A && P.AimedResident is { } mon)
            {
                P.Shut();
                P._scene.Viewport.Resume();
                P.Play(mon, "dig");
            }
        }

        private void Thing(int layer, (string Name, string Text, string Item) what, float x, float y, int k, int count)
        {
            if (GiftArt.Item(what.Item, P._canvas.InvalidateSurface) is not { } art) return;
            var size = art.Large ? k * 24f / Math.Max(art.Drawn.Width, art.Drawn.Height) : k;
            Pen.Picture(art.Image, art.Drawn, x, y, size, tint: count > 0 ? null : GiftInk.Mix(Soil[layer], ParkTone.AirShade, 0.45f));
        }

        public override void Draw()
        {
            var e = ParkPen.Out(Age / 340f);
            var dy = (1 - e) * 270;
            Ground(dy, static k => Edge[k]);
            if (_shelf) { Shelf(); return; }
            Finds(dy);
            Pen.Headline("Treasures", Known, e, 24);
            List<ParkKey> keys = [];
            if (P.AimedResident is not null) keys.Add(Key(KeyA, "Dig here", PadButton.A));
            if (_keepsakes.Length > 0) keys.Add(Key(KeyLr, "Keepsakes", PadButton.R));
            keys.Add(Key(KeyB, "Back", PadButton.B));
            P.Keys(true, [.. keys]);
        }

        private string Known => $"{Layers.SelectMany(l => l).Count(t => _found.GetValueOrDefault(t.Name) > 0)} of {Layers.Sum(l => l.Length)} kinds";

        private void Ground(float dy, Func<int, float> edge)
        {
            var seed = 11L;
            float Next() => (seed = seed * 16807 % 2147483647) / 2147483647f;
            for (var k = 0; k < 3; k++)
            {
                List<SKPoint> top = [new(0, Pen.H)];
                var x = 0f;
                while (x < Pen.W)
                {
                    var w = 14 + Next() * 26;
                    var y = edge(k) + dy + MathF.Round((Next() - 0.5f) * 9);
                    top.Add(new(x, y));
                    top.Add(new(x + w, y));
                    x += w;
                }
                top.Add(new(Pen.W, Pen.H));
                var points = top.ToArray();
                Pen.Poly(GiftInk.Mix(Soil[k], ParkTone.AirShade, 0.55f), 1, [.. points.Select(p => new SKPoint(p.X, p.Y - 3))]);
                Pen.Poly(Soil[k], 1, points);
                for (var i = 0; i < 26; i++)
                {
                    var (px, py) = (Next() * Pen.W, edge(k) + 14 + Next() * 62 + dy);
                    Pen.Rect(px, py, 2 + Next() * 4, 2, GiftInk.Mix(Soil[k], i % 2 == 1 ? SKColors.White : ParkTone.AirShade, 0.16f));
                }
            }
        }

        private void Finds(float dy)
        {
            for (var k = 0; k < 3; k++)
            {
                var step = Pen.W / Layers[k].Length;
                for (var i = 0; i < Layers[k].Length; i++)
                {
                    var (row, col, what) = (k, i, Layers[k][i]);
                    var count = _found.GetValueOrDefault(what.Name);
                    var on = _row == k && _col == i;
                    var (x, y) = (step * (i + 0.5f), (Edge[k] + Edge[k + 1]) / 2 + 1 + (i % 2 == 1 ? 7 : -5) + dy);
                    Pen.Hit(x - step / 2, Edge[k], step, 78, () => (_row, _col) = (row, col));
                    if (!on)
                    {
                        Thing(k, what, x, y, 1, count);
                        if (count > 1) Pen.Air(x + 18, y + 14, "×" + count);
                        continue;
                    }
                    Thing(k, what, x, y - 6 - MathF.Abs(Pen.Wave(260)) * 2, 2, count);
                    var text = count > 0 ? what.Text + (count > 1 ? "  ×" + count : "") : "Not found yet";
                    var w = ParkPen.Wide(text) + 22;
                    var (px, py) = (Math.Clamp(x - w / 2, 4, Pen.W - 10 - w), Math.Min(y + 24, 312));
                    Pen.Blade(px, py, w, 17, new ParkBlade(On: 1));
                    Pen.Text(px + 13, py + 9, text, T.Ink);
                }
            }
        }

        // What the wild ones and the park's guests left: no item of the games, so their names.
        private void Shelf()
        {
            Pen.Headline("Keepsakes", _keepsakes.Length == 1 ? "1 gift" : $"{_keepsakes.Length} gifts", 1, 24);
            const int fit = 9;
            var first = Math.Clamp(Sel - fit + 2, 0, Math.Max(0, _keepsakes.Length - fit));
            for (var i = first; i < Math.Min(_keepsakes.Length, first + fit); i++)
            {
                var (y, index) = (62 + (i - first) * 29f, i);
                var on = On("shelf" + (i - first), Sel == i);
                var x = -30 - (1 - ParkPen.Out((Clock - _since - (i - first) * 24) / 190f)) * 500;
                Pen.Blade(x, y, 500 - (i - first) * 8 + on * 12, 26, new ParkBlade(On: on));
                Pen.Text(x + 48, y + 13, ParkPen.Cut(Sentence(_keepsakes[i].Name), 380), Pen.On(on));
                if (_keepsakes[i].Count > 1) Pen.Text(x + 480 - (i - first) * 8, y + 13, "×" + _keepsakes[i].Count, on > 0.5f ? T.Low : T.Soft, align: SKTextAlign.Right);
                Pen.Hit(0, y, 480, 28, () => Sel = index);
            }
            P.Keys(true, Key(KeyLr, "The ground", PadButton.R), Key(KeyB, "Back", PadButton.B));
        }
    }

    // ── Inviting: the box beside the gate; the one pointed at stands under it ─

    private sealed partial class InviteWindow : ParkWindow
    {
        private sealed record Box(string From, string Name, ParkPokemon?[] Slots);

        private const float Slope = ParkPen.Lean * 0.5f;
        private static readonly ParkPoint Gate = new(505, 838);
        private readonly HashSet<string> _here;
        private List<Box>? _boxes;
        private int _box;
        private (string Name, long At)? _joined;

        public InviteWindow(PokeparkPage page) : base(page)
        {
            _here = Living();
            if (page._thumbs) Look(386, 842, 6); else Look(Gate.X + 74, Gate.Y - 8, 6);
            Later(() => Task.Run(page._park.GetCandidates), all =>
            {
                _boxes = Sort(all);
                Sel = Math.Max(0, Array.FindIndex(Now ?? [], m => m is not null));
            });
        }

        private HashSet<string> Living() => [.. P._scene.Residents.Select(r => r.Identity)];

        // Each Pokémon back in the box and the slot its source names.
        private static List<Box> Sort(IReadOnlyList<ParkPokemon> all)
        {
            var boxes = new Dictionary<(string From, string Name), ParkPokemon?[]>();
            foreach (var mon in all)
            {
                var parts = mon.Source.Split(" · ");
                if (parts.Length < 3 || !int.TryParse(parts[^1].AsSpan(parts[^1].LastIndexOf(' ') + 1), out var slot)) continue;
                var key = (string.Join(" · ", parts[..^2]), parts[^2]);
                if (!boxes.TryGetValue(key, out var slots)) boxes[key] = slots = new ParkPokemon?[30];
                if (slot is >= 1 and <= 30) slots[slot - 1] = mon;
            }
            return [.. boxes.Select(b => new Box(b.Key.From, b.Key.Name, b.Value))];
        }

        private ParkPokemon?[]? Now => _boxes is { Count: > 0 } all ? all[_box].Slots : null;
        private ParkPokemon? Chosen => Now is { } slots && Sel is >= 0 and < 30 ? slots[Sel] : null;
        private bool Here(ParkPokemon mon) => _here.Contains(mon.Identity);

        public override bool Moving => Chosen is not null;

        public override void Press(PadButton button, int way)
        {
            if (button == PadButton.B) { P.OpenPark(PageResidents); return; }
            if (_boxes is not { Count: > 0 } all) return;
            var (c, r) = (Sel % 6, Sel / 6);
            if (way >= 0) Sel = way switch { 1 => r * 6 + (c + 1) % 6, 3 => r * 6 + (c + 5) % 6, 0 => (r + 4) % 5 * 6 + c, _ => (r + 1) % 5 * 6 + c };
            else if (button is PadButton.L or PadButton.R) _box = (_box + (button == PadButton.R ? 1 : all.Count - 1)) % all.Count;
            else if (button == PadButton.A && Chosen is { } mon && !Here(mon)) Invite(mon);
        }

        private void Invite(ParkPokemon mon)
        {
            var parts = mon.Id.Split(':');
            var sent = parts is ["bank", var guid, ..] && Guid.TryParse(guid, out var id) ? P._park.AddBankVisitors([id])
                : parts is ["save", _, var box, var slot, ..] && int.TryParse(box, out var b) && int.TryParse(slot, out var s) ? P._park.AddSaveVisitors([(b, s)]) : null;
            if (sent is null) return;
            if (sent.Joined.Count == 0) { P.Refuse(sent.Message); return; }
            _joined = (mon.Name, Clock);
            P.Reload();
            _here.UnionWith(Living());
            P.Aim(sent.Joined[0].Id, false);
        }

        public override void Draw()
        {
            Pen.Headline("Invite", null, Come(0));
            float Edge(float y) => Pen.W - 324 + (330 - y) * Slope;
            var y = 16f;
            var x = Edge(y) + (1 - Come(0)) * 300;
            Pen.Blade(x, y, 370, 34, new ParkBlade(Slope: Slope));
            if (_boxes is not { Count: > 0 } all)
            {
                Pen.Text(x + 20, y + 17, _boxes is null ? "Looking in the boxes…" : "No Pokémon in the Bank or an open save", T.Text);
                P.Keys(true, Key(KeyB, "Back", PadButton.B));
                return;
            }
            var from = ParkPen.Cut(all[_box].From, 170, 2);
            Pen.Text(x + 20, y + 17, from, T.Text, 2);
            Pen.Text(x + 28 + ParkPen.Wide(from, 2), y + 20, all[_box].Name, T.Soft);
            Pen.Key(KeyLr, Pen.W - 24 + (1 - Come(0)) * 300, y + 17);
            Pen.Hit(x, y, 370, 34, () => P.PressNow(PadButton.R));
            y += 38;
            for (var r = 0; r < 5; r++)
            {
                x = Edge(y + 19) + (1 - Come(r + 1)) * 320;
                Pen.Blade(x, y, 370, 38, new ParkBlade(Alpha: 0.92f, Slope: Slope));
                for (var c = 0; c < 6; c++)
                {
                    var i = r * 6 + c;
                    var (mon, on, cx) = (Now![i], i == Sel, x + 28 + c * 43);
                    if (on) Pen.Blade(cx - 23, y - 1, 41, 40, new ParkBlade(On: 1, Slope: Slope));
                    if (mon is not null)
                    {
                        var here = Here(mon);
                        P.Icon(mon, cx, y + 17 - (on ? 2 : 0), here ? 0.38f : 1);
                        if (here) Pen.Icon("art_park", cx + 12, y + 28, on ? T.Low : T.Soft);
                    }
                    Pen.Hit(cx - 21, y, 42, 38, () => { if (Sel == i) P.PressNow(PadButton.A); else Sel = i; });
                }
                y += 41;
            }
            var count = P._scene.Residents.Count;
            x = Edge(y + 14) + (1 - Come(7)) * 320;
            Pen.Blade(x, y + 2, 370, 24, new ParkBlade(Slope: Slope, Fill: count / (float)PokeparkService.MaximumResidents * (Pen.W - x) / 370));
            Pen.Text(x + 20, y + 14, $"{count} of {PokeparkService.MaximumResidents} in the park", T.Text, shade: T.Halo, outline: true);
            var gate = P.U(Gate.X, Gate.Y);
            if (_joined is { } j && Clock - j.At < 1700) Pen.Air(gate.X, 60, $"{j.Name} moved in", 2, SKTextAlign.Center, Math.Clamp((1700 - Clock + j.At) / 200f, 0, 1));
            else if (Chosen is { } mon && Here(mon)) Pen.Air(gate.X, gate.Y + 16, $"{mon.Name} already lives here", align: SKTextAlign.Center);
            else if (Chosen is { } guest) Stand(guest, gate);
            if (Chosen is { } able && !Here(able)) P.Keys(true, Key(KeyA, "Invite", PadButton.A), Key(KeyB, "Back", PadButton.B));
            else P.Keys(true, Key(KeyB, "Back", PadButton.B));
        }

        private void Stand(ParkPokemon mon, SKPoint gate)
        {
            P._walking.Warm(mon.Species, mon.Form, mon.Shiny, static () => { });
            if (P._walking.GetFrame(mon.Species, mon.Form, mon.Shiny, ParkPose.Idle, 0, Clock) is { } frame)
            {
                var (cx, cy) = (frame.Source.MidX, frame.Source.MidY);
                var seen = new SKRect(cx + frame.Bounds.Left, cy + frame.Bounds.Top, cx + frame.Bounds.Right, cy + frame.Bounds.Bottom);
                Pen.Picture(SpriteImages.Of(frame.Bitmap), seen, gate.X, gate.Y, P._scene.Camera.Scale / Math.Max(1, Pen.Cloth.Unit) * P._walking.GetScale(mon.Species, mon.Form, mon.Shiny), feet: true);
            }
            else P.Icon(mon, gate.X, gate.Y - 16);
            if (P._thumbs) return;
            var name = ParkPen.Cut(mon.Name, 150);
            var w = ParkPen.Wide(name) + 20;
            Pen.Blade(gate.X - w / 2 - 3, gate.Y + 7, w, 17);
            Pen.Text(gate.X - w / 2 + 8, gate.Y + 16, name, T.Text);
        }

        public override bool OwnLower => true;

        public override bool DrawLower(ParkPen pen)
        {
            LowerGround(pen);
            if (Chosen is not { } mon) return true;
            P.LowerIcon(pen, mon, 86, 78, 4);
            pen.Text(178, 46, ParkPen.Cut(mon.Name, pen.W - 190, 3), pen.T.Text, 3);
            pen.Text(178, 76, mon.Source, pen.T.Soft);
            var rows = new List<(string, string)>();
            if (P._park.NatureOf(mon) is { } nature) rows.Add(("Nature", P._park.NatureName(nature)));
            rows.Add(("Species", P._park.SpeciesName(mon.Species)));
            if (mon.GameName.Length > 0) rows.Add(("Comes from", mon.GameName.Replace("Gen ", "Generation ")));
            if (mon.Origin.Length > 0) rows.Add(("Game", mon.Origin));
            if (mon.TrainerName.Length > 0) rows.Add(("Trainer", mon.TrainerName));
            for (var i = 0; i < rows.Count; i++)
            {
                pen.Rect(24, 168 + i * 30, pen.W - 48, 1, pen.T.Line, 0.5f);
                pen.Text(28, 153 + i * 30, rows[i].Item1, pen.T.Soft);
                pen.Text(178, 153 + i * 30, ParkPen.Cut(rows[i].Item2, pen.W - 200), pen.T.Text);
            }
            pen.Text(28, 330, "It stays in its box: the park only welcomes a visit.", pen.T.Soft);
            return true;
        }
    }

    // ── The real weather ───────────────────────────────────────────────────

    private sealed partial class TownWindow : ParkWindow
    {
        private IReadOnlyList<ParkPlace> _places = [];
        private IReadOnlyList<string> _labels = [];
        private string _typed;
        private bool _busy;

        public TownWindow(PokeparkPage page) : base(page)
        {
            _typed = page._weather.Place is { Name: not ParkRealWeather.DeviceLocationName } kept ? kept.Name : "";
            if (page._weather.Place is { } now) (_places, _labels) = ([now], [now.Label]);
            Sel = _places.Count > 0 ? 2 : 0;
            Look(560, 868, 5);
        }

        public override void Press(PadButton button, int way)
        {
            if (_busy) return;
            if (button == PadButton.B) { P.OpenPark(PageSky, 1); return; }
            var count = 2 + _places.Count;
            if (way is 0 or 2) Sel = (Sel + (way == 2 ? 1 : count - 1)) % count;
            else if (button == PadButton.A)
                switch (Sel)
                {
                    case 0: Search(); break;
                    case 1: Here(); break;
                    default: Use(_places[Sel - 2]); break;
                }
        }

        private void Search()
        {
            P._menuOpen = true;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                string? typed;
                try { typed = await TextPopup.ShowLineAsync(P._host, "Real weather", "Town, like Lyon", _typed, confirm: "Search"); }
                finally { P._menuOpen = false; }
                if (string.IsNullOrWhiteSpace(typed)) return;
                _busy = true;
                IReadOnlyList<ParkPlace>? found = null;
                try { found = await P._weather.SearchAsync(typed); }
                catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Error("pokepark", "The search for a town failed", error); }
                lock (P._renderGate)
                {
                    (_busy, _typed) = (false, typed.Trim());
                    if (found is null) { P.Refuse("Could not search right now: are you online?"); return; }
                    if (found.Count == 0) { P.Refuse($"No town called {_typed} was found"); return; }
                    (_places, _labels, Sel) = (found, [.. ParkRealWeather.PlaceLabels(found)], 2);
                }
            });
        }

        private void Here()
        {
            _busy = true;
            Later(PokeparkWeatherService.LocateAsync, place =>
            {
                _busy = false;
                if (place is null) P.Refuse("Allow the location, or search for your town");
                else Use(place);
            }, () => _busy = false);
        }

        private void Use(ParkPlace place)
        {
            P._weather.SetPlace(place);
            P._town = place;
            P.KeepSky(P._scene.PhaseOverride, null);
            var city = P._weather.City;
            P.OpenPark(PageSky, 1);
            Later(P.RefreshWeatherAsync, reading => P._scene.Notify(reading is null ? $"No weather from {city} right now" : $"{city}: {reading.Weather}"));
        }

        public override void Draw()
        {
            Pen.Headline("Real weather", null, Come(0));
            var y = 48f;
            var dx = -(1 - Come(1)) * 340;
            var field = On("town0", Sel == 0);
            Pen.Plate(-29 + dx, y + 3, 330 + field * 12, 28, T.Deep, 0.5f);
            Pen.Plate(-30 + dx, y, 330 + field * 12, 28, field > 0.5f ? T.Lit : Paper);
            Pen.Icon("art_search", 26 + dx, y + 14, PaperSoft);
            Pen.Text(42 + dx, y + 14, _busy ? "Searching…" : _typed.Length > 0 ? ParkPen.Cut(_typed, 170) : "Search for a town", _typed.Length > 0 ? PaperInk : PaperSoft);
            if (_places.Count > 1) Pen.Text(286 + dx, y + 14, $"{_places.Count} towns", PaperSoft, align: SKTextAlign.Right);
            Pen.Hit(0, y, 320, 28, () => { if (Sel == 0) P.PressNow(PadButton.A); else Sel = 0; });
            y += 36;
            var count = 1 + _places.Count;
            const int fit = 5;
            var first = Math.Clamp(Sel - fit + 1, 0, Math.Max(0, count - fit));
            for (var i = first; i < Math.Min(count, first + fit); i++)
            {
                var (row, index) = (i - first, i + 1);
                var on = On("town" + (row + 1), Sel == index);
                var (w, x) = (322 - row * 12 + on * 14, -30 - (1 - Come(row + 2)) * 340);
                const float h = 38;
                Pen.Blade(x, y, w, h, new ParkBlade(On: on));
                var soft = on > 0.5f ? T.Low : T.Soft;
                Pen.Icon(i == 0 ? "px_refresh" : "art_origin", x + 56, y + 19, soft);
                var place = i == 0 ? null : _places[i - 1];
                Pen.Text(x + 74, y + 12, ParkPen.Cut(place is null ? "This device" : _labels[i - 1], w - 84), Pen.On(on));
                Pen.Text(x + 71, y + 27, place is null ? "About a kilometer" : ParkPen.Cut(string.Join("  ·  ", new[] { place.District, place.Population is long people and > 0 ? $"{people:N0} people" : null, place.Coordinates }.Where(s => !string.IsNullOrEmpty(s))), w - 84), soft);
                Pen.Hit(0, y, w - 20, h, () => { if (Sel == index) P.PressNow(PadButton.A); else Sel = index; });
                y += h + 3;
            }
            Pen.Air(16, Pen.H - 44, "Only the town is sent, to Open-Meteo", a: Come(8));
            P.Keys(true, Key(KeyA, Sel == 0 ? "Search" : "Use this sky", PadButton.A), Key(KeyB, "Back", PadButton.B));
        }
    }

    // ── How to play: the park plays it in front of you ─────────────────────

    private sealed record ParkLesson(string Name, string Text, ParkMode Mode, long Lasts, Action<PokeparkPage, long>? Play = null, params (long At, string Key)[] Keys);

    private static readonly ParkLesson[] Lessons =
    [
        new("Meet a Pokémon", "Press A, or tap it: its four needs open around it. A again, or a finger held on it, pats it.", ParkMode.Rose, 4200, null, (300, KeyA)),
        new("Give it what it needs", "One direction, one gesture. Food, energy, fun and friends fall with time. Left hungry and tired too long, it falls unwell: a berry cures it.", ParkMode.Rose, 5600,
            (p, t) => { if (t is > 1500 and < 1800) (p._pressed, p._pressedAt) = (Lowest(p.Aimed!), p.Clock); }, (1500, "▲")),
        new("Feed it", "The hungry ones show it. Its nature decides which berry it likes.", ParkMode.Carry, 5200, (p, t) => p._berry = (int)(t / 900 % 5), (900, KeyLr), (1800, KeyLr), (2700, KeyLr), (3600, KeyLr)),
        new("Play", "Six games. Whether it plays depends on its temperament and your bond.", ParkMode.Games, 5400, (p, t) => p._sel = (int)(t / 900 % 6), (900, "▼"), (1800, "▼"), (2700, "▼"), (3600, "▼"), (4500, "▼")),
        new("Look around", "Left stick or a finger moves the park, right stick or a pinch zooms. L and R go to the next place, ◀ ▶ to the next Pokémon.", ParkMode.Explore, 5600, null, (900, KeyLr), (3000, KeyLr)),
        new("Go where it happens", "When something happens, it waits on the edge: X goes there. Leave the pad alone and the camera goes by itself.", ParkMode.Explore, 5200, null, (2200, KeyX)),
        new("Take a photo", "X lines it up, A takes it. The photos are in +, Today, Photo album.", ParkMode.Photo, 4600, null, (400, KeyX), (2300, KeyA)),
        new("Call it over", "Hold your finger on the grass. The Pokémon you picked comes if it trusts you.", ParkMode.Explore, 4200,
            (p, t) => { if (p.Aimed is { } a && t is > 1000 and < 1040) p._called = (new ParkPoint(a.X + 44, a.Y + 6), p.Clock); }),
        new("Know it", "X opens everything about it and its friends. Talk, Snack and Relax raise your bond a little each day, up to five hearts.", ParkMode.About, 5200, null, (300, KeyX)),
        new("Wild visitors", "Say hello, or befriend one with a berry, a ball or patience, and bring it to your Bank.", ParkMode.Rose, 5200, null, (900, KeyA)),
        new("They need you", "A Snorlax asleep in the way: open it and play the Poké Flute. A Psyduck in trouble in the water: pull it out.", ParkMode.Explore, 5600),
        new("Every day", "+, Today gives three things to do. Do all three to find something rare.", ParkMode.Park, 4600, null, (300, KeyPlus)),
        new("While you are away", "Residents partly look after themselves, and the park tells you what happened when you come back.", ParkMode.Explore, 4600),
    ];

    private (int Index, long At)? _lesson;
    private bool WildLesson => _lesson is { } l && Lessons[l.Index].Name == "Wild visitors";

    private sealed partial class HelpWindow : ParkWindow
    {
        public HelpWindow(PokeparkPage page, int sel = 0) : base(page) => (Sel, _) = (sel, page._lesson = null);

        public override float Dim => 0.35f;

        public override void Press(PadButton button, int way)
        {
            if (button == PadButton.B) P.OpenPark(PageMore, 2);
            else if (way is 0 or 2) Sel = (Sel + (way == 2 ? 1 : Lessons.Length - 1)) % Lessons.Length;
            else if (button == PadButton.A) P.Teach(Sel);
        }

        public override void Draw()
        {
            Pen.Headline("How to play", null, Come(0));
            const int fit = 9;
            var first = Math.Clamp(Sel - fit + 2, 0, Lessons.Length - fit);
            var y = 48f;
            for (var i = first; i < first + fit; i++)
            {
                var (row, index) = (i - first, i);
                var on = On("help" + row, Sel == i);
                var (w, x) = (262 - row * 7 + on * 14, -30 - (1 - Come(row + 1)) * 300);
                Pen.Blade(x, y, w, 28, new ParkBlade(On: on));
                Pen.Text(x + 46, y + 14, Lessons[i].Name, Pen.On(on));
                Pen.Hit(0, y, w - 20, 28, () => { if (Sel == index) P.PressNow(PadButton.A); else Sel = index; });
                y += 31;
            }
            if (first > 0) Pen.Key("▲", 256, 40);
            if (first + fit < Lessons.Length) Pen.Key("▼", 200, Pen.H - 20);
            P.Keys(true, Key(KeyA, "Show me", PadButton.A), Key(KeyB, "Back", PadButton.B));
        }
    }

    /// <summary>The lesson plays on the real park and changes nothing in it.</summary>
    private void Teach(int index)
    {
        if (AimedResident is null || Aimed is not { } a || !Outside(a)) StepAim(1, true);
        var lesson = Lessons[index];
        _lesson = (index, Clock);
        if (lesson.Mode != ParkMode.Explore && AimedResident is null) { Go(ParkMode.Explore); return; }
        if (lesson.Mode == ParkMode.Park) { OpenPark(PageToday); return; }
        _scene.Viewport.Resume();
        Go(lesson.Mode);
        (_tab, _stripsAt) = (0, Clock);
        ZoomTo(ScaleFor(6));
        _pen.Forget("rose");
        _shotAt = -100_000;
        if (lesson.Name == "Look around") _titleAt = -100_000;
    }

    private void StepLesson(long now)
    {
        if (_lesson is not { } l) return;
        var (lesson, t) = (Lessons[l.Index], now - l.At);
        _lastInput = now;
        if (t > lesson.Lasts) { Teach(l.Index); return; }
        if (Aimed is not null) lesson.Play?.Invoke(this, t);
        if (lesson.Name == "Take a photo" && t > 2300 && _shotAt < l.At) _shotAt = now;
        if (lesson.Name == "Look around" && (t > 900 && _titleAt < l.At || t > 3000 && _titleAt < l.At + 2900)) ShowPlace(_scene.FlyToRegion(1).Name);
    }

    private void EndLesson()
    {
        var at = _lesson?.Index ?? 0;
        _lesson = null;
        Go(ParkMode.Window, new HelpWindow(this, at));
    }

    private void DrawLesson()
    {
        if (_lesson is not { } l) return;
        var lesson = Lessons[l.Index];
        var t = _pen.T;
        _pen.Cloth.Hits.Clear();
        var got = ParkPen.Wide("Got it") + 34;
        var lines = ParkPen.Wrap(lesson.Text, _pen.W - 40 - got);
        var high = 12 + lines.Count * 14;
        _pen.Rect(0, _pen.H - high, _pen.W, high, t.Body);
        _pen.Rect(0, _pen.H - high, _pen.W, 1, t.Line);
        for (var i = 0; i < lines.Count; i++) _pen.Text(16, _pen.H - high + 13 + i * 14, lines[i], t.Text);
        _pen.Key(KeyB, _pen.W - got + 6, _pen.H - high / 2);
        _pen.Text(_pen.W - got + 20, _pen.H - high / 2, "Got it", t.Text);
        var w = ParkPen.Wide(lesson.Name) + 58;
        _pen.Blade(-20, 12, w, 22, new ParkBlade(On: 1));
        _pen.Text(20, 23, lesson.Name, t.Ink);
        foreach (var (at, key) in lesson.Keys)
        {
            var q = _pen.Now - l.At - at;
            if (q is < 0 or > 620) continue;
            _pen.Blade(_pen.W - 58, 14, 40, 28, new ParkBlade(On: q < 160 ? 1 : 0));
            _pen.Key(key, _pen.W - 34, 28, q < 160 ? t.Ink : ParkTone.Air);
        }
        _pen.Hit(0, 0, _pen.W, _pen.H, EndLesson);
    }

    // ── Credits: at the statue, in front of everyone ───────────────────────

    private sealed partial class CreditsWindow : ParkWindow
    {
        private readonly bool _menu;
        private IReadOnlyList<ParkCreditsPaint.Section> _sections = [];
        private float _roll;
        private long _last;
        private bool _held;

        /// <param name="page">The park.</param>
        /// <param name="menu">Opened from the menu, where B goes back; otherwise from the statue itself.</param>
        public CreditsWindow(PokeparkPage page, bool menu) : base(page)
        {
            _menu = menu;
            Look(545, 872, 6);
            Later(page.CreditsAsync, made => _sections = made);
        }

        public override float Dim => 0.3f;
        public override bool Moving => true;
        public override object? Cursor => _roll;

        public override void Press(PadButton button, int way)
        {
            if (button is PadButton.A or PadButton.B) { if (_menu) P.OpenPark(PageMore, 3); else P.LeavePark(); }
            else if (way is 0 or 2) (_roll, _held) = (Math.Max(0, _roll + (way == 2 ? 40 : -40)), true);
        }

        public override void Step(long now)
        {
            if (_last > 0 && !_held && _sections.Count > 0 && MotionSetting.Level != MotionLevel.Off) _roll += (now - _last) * 0.022f;
            _last = now;
        }

        public override void Draw()
        {
            const float slope = ParkPen.Lean * 0.3f;
            var left = Pen.W - 310;
            Pen.Poly(T.Body, 0.92f * ParkPen.Out(Age / 260f), new(left, 0), new(Pen.W, 0), new(Pen.W, Pen.H), new(left - Pen.H * slope, Pen.H));
            float X(float v) => left + 26 - v * slope;
            var y = 150 - _roll;
            foreach (var section in _sections)
            {
                y += 22;
                if (y > -20 && y < Pen.H + 20) Pen.Text(X(y), y, section.Heading, T.Hi);
                y += 22;
                foreach (var entry in section.Entries)
                {
                    var lines = ParkPen.Wrap(entry.Role ?? "", 250);
                    if (y > -20 - lines.Count * 13 && y < Pen.H + 20)
                    {
                        var x = X(y) + (entry.Sprite is null ? 0 : 30);
                        if (entry.Sprite is { } s) P.Icon(new SpriteLook(s.Species, s.Form, s.Shiny), X(y) + 8, y + 4);
                        Pen.Text(x, y, entry.Name, T.Text, entry.Sprite is null && ParkPen.Wide(entry.Name, 2) < 250 ? 2 : 1);
                        for (var i = 0; i < lines.Count; i++) Pen.Text(X(y + 18 + i * 13) + (entry.Sprite is null ? 0 : 30), y + 18 + i * 13, lines[i], T.Soft);
                    }
                    y += 30 + lines.Count * 13;
                }
            }
            if (y < 0) _roll = 0;
            P.Keys(true, K(Upright, "Read"), Key(KeyB, _menu ? "Back" : "Close", PadButton.B));
        }
    }
}
