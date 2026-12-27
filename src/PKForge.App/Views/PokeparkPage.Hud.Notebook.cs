using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The park notebook's own screens: a photo as it develops, the rolls of film, the statue's ranks.</summary>
public sealed partial class PokeparkPage
{
    private static string DayAndTime(DateTime at) => at.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture) + ", " + StatusClock.Format(at);

    private void StatueAlone(ParkPen pen, ParkRank rank, float x, float foot, float k = 1, SKColor? flat = null)
    {
        if (_scene.StatueArt is { } art) pen.Picture(art.Alone(rank), PokeparkStatue.Covers, x, foot, k, feet: true, tint: flat);
    }

    // ── The lower screens they share ───────────────────────────────────────

    private readonly Dictionary<(SKBitmap, SKRect), SKRect> _iconBounds = [];

    /// <summary>A box icon cut to what fits a tile: itself, or its shape alone.</summary>
    private void TileIcon(ParkPen pen, int species, float x, float y, float w, float h, SKColor? shape)
    {
        var look = new SpriteLook(species, 0, false);
        if (!_sprites.TryGetShowdownIcon(look, static () => { }, out var sheet, out var cell)) return;
        var bitmap = sheet ?? _sprites.GetSprite(look);
        if (bitmap is null) { _sprites.Warm(look, static () => { }); return; }
        if (sheet is null) cell = SKRectI.Create(bitmap.Width, bitmap.Height);
        if (!_iconBounds.TryGetValue((bitmap, cell), out var own))
        {
            var (l, t, r, b) = (cell.Right, cell.Bottom, cell.Left, cell.Top);
            for (var py = (int)cell.Top; py < (int)cell.Bottom; py++)
                for (var px = (int)cell.Left; px < (int)cell.Right; px++)
                    if (bitmap.GetPixel(px, py).Alpha > 40) (l, t, r, b) = (Math.Min(l, px), Math.Min(t, py), Math.Max(r, px + 1), Math.Max(b, py + 1));
            _iconBounds[(bitmap, cell)] = own = r > l ? new SKRect(l, t, r, b) : cell;
        }
        var k = sheet is null ? Math.Min(1, 30f / own.Height) : 1;
        var (cw, ch) = (MathF.Min(own.Width, MathF.Floor(w / k)), MathF.Min(own.Height, MathF.Floor(h / k)));
        pen.Picture(SpriteImages.Of(bitmap), SKRect.Create(MathF.Floor(own.MidX - cw / 2), own.Top, cw, ch), x, y, k, tint: shape);
    }

    /// <summary>Every page at a glance, the way a photographer reads a whole shoot.</summary>
    private void ContactSheet(ParkPen pen, int film, int at, Action<int, int>? go)
    {
        PageGround(pen);
        var t = pen.T;
        pen.Blade(-20, 6, 176, 32, new ParkBlade(On: 1, Alpha: 1));
        pen.Text(12, 22, "Notebook", t.Ink, 2);
        pen.Text(pen.W - 11, 16, $"{_notebook.Filled} of {ParkNotebook.Scenes.Count}", t.Text, align: SKTextAlign.Right);
        pen.Text(pen.W - 11, 30, _notebook.Stars == 1 ? "1 star" : $"{_notebook.Stars} stars", t.Soft, align: SKTextAlign.Right);
        var (dark, holes, never) = (Film(t), Holes(t), GiftInk.Mix(t.Low, t.Mid, 0.45f));
        var (blank, seenShape) = (GiftInk.Mix(t.Hi, never, 0.1f), Shape(t));
        void Tile(ParkScene scene, float x, float y, float w, float h, bool on)
        {
            var page = _notebook.Page(scene.Id);
            var taken = page?.Photo is not null;
            var back = taken ? new SKColor(38, 110, 82) : never;
            if (on) pen.Plate(x - 1.5f, y - 1.5f, w + 3, h + 3, ParkTone.Air, 1, 0.2f);
            pen.Plate(x, y, w, h, back, 1, 0.2f);
            var icon = taken && page!.Faces.Count > 0 && scene.Needs.Count == 0 ? page.Faces[0].Species : scene.Icon;
            TileIcon(pen, icon, x + w / 2 + h * 0.1f, y + h / 2, w - 1, h, taken ? null : page is null ? blank : seenShape);
        }
        var y = 44f;
        for (var r = 0; r < ParkNotebook.Films.Count; r++)
        {
            var (roll, index) = (ParkNotebook.Films[r], r);
            var have = roll.Scenes.Count(s => _notebook.Page(s.Id)?.Photo is not null);
            if (r == film)
            {
                pen.Rect(0, y, pen.W, 92, dark);
                pen.Rect(0, y, pen.W, 1, t.Line);
                pen.Rect(0, y + 91, pen.W, 1, t.Line);
                pen.Text(10, y + 11, roll.Name, ParkTone.Air);
                pen.Text(pen.W - 11, y + 11, $"{have} of {roll.Scenes.Count}", ParkTone.Air, align: SKTextAlign.Right);
                var columns = Math.Max(4, (roll.Scenes.Count + 1) / 2);
                var pitch = MathF.Min(67.5f, (pen.W - 8) / columns);
                for (var i = 0; i < roll.Scenes.Count; i++)
                {
                    var (x, top, scene) = (4 + i % columns * pitch, y + 21 + i / columns * 35, i);
                    Tile(roll.Scenes[i], x, top, pitch - 5.5f, 32, i == at);
                    if (go is not null) pen.Hit(x, top - 1, pitch, 35, () => go(index, scene));
                }
                y += 94;
                continue;
            }
            pen.Rect(0, y, pen.W, 30, dark);
            for (var x = 0f; x < pen.W; x += 12) { pen.Plate(x, y + 1, 5, 2, holes); pen.Plate(x, y + 27, 5, 2, holes); }
            pen.Text(8, y + 15, roll.Name, ParkTone.AirSoft);
            pen.Text(pen.W - 9, y + 15, have.ToString(), have > 0 ? ParkTone.Air : holes, align: SKTextAlign.Right);
            for (var i = 0; i < roll.Scenes.Count; i++)
            {
                var scene = i;
                Tile(roll.Scenes[i], 94 + i * 24, y + 5, 22, 20, r == film && i == at);
                if (go is not null) pen.Hit(94 + i * 24, y, 24, 30, () => go(index, scene));
            }
            if (go is not null) pen.Hit(0, y, 92, 30, () => go(index, 0));
            y += 32;
        }
    }

    /// <summary>The ranks as steps, the statue on each.</summary>
    private void RankStairs(ParkPen pen, ParkRank reached)
    {
        PageGround(pen);
        var t = pen.T;
        var stars = _notebook.Stars;
        var next = (int)reached + 1;
        var title = $"{reached} Park";
        pen.Blade(-20, 8, ParkPen.Wide(title, 2) + 50, 34, new ParkBlade(On: 1, Alpha: 1));
        pen.Text(12, 25, title, t.Ink, 2);
        pen.Text(pen.W - 13, 20, stars == 1 ? "1 star" : $"{stars} stars", t.Text, align: SKTextAlign.Right);
        if (next < ParkNotebook.StarsFor.Count) pen.Text(pen.W - 13, 34, $"{Math.Max(0, ParkNotebook.StarsFor[next] - stars)} to {(ParkRank)next}", t.Soft, align: SKTextAlign.Right);
        var foot = pen.H - 8;
        var pitch = (pen.W - 11) / 6;
        for (var i = 0; i < ParkNotebook.StarsFor.Count; i++)
        {
            var (x, h, have, now) = (MathF.Round(6 + i * pitch), 40 + i * 32, i <= (int)reached, i == (int)reached);
            var (y, w) = (foot - h, MathF.Round(pitch) - 9);
            pen.Rect(x, y, w, pen.H - y, t.Body);
            pen.Rect(x, y, w, 1, t.Line);
            if (have)
            {
                pen.Rect(x, y + 1, w, pen.H - y, now ? t.Mid : t.Low);
                pen.Rect(x, y + 1, w, 8, t.Hi, now ? 0.5f : 0.2f);
            }
            else if (i == next)
            {
                var f = Math.Clamp((stars - ParkNotebook.StarsFor[i - 1]) / (float)(ParkNotebook.StarsFor[i] - ParkNotebook.StarsFor[i - 1]), 0, 1) * (pen.H - y);
                pen.Rect(x, pen.H - f, w, f, t.Mid);
            }
            StatueAlone(pen, (ParkRank)i, x + w / 2, y, flat: have ? null : GiftInk.Mix(t.Low, Page(t), 0.4f));
            var ink = have ? t.Text : t.Soft;
            pen.Text(x + w / 2, y + 18, ((ParkRank)i).ToString(), ink, align: SKTextAlign.Center, shade: have ? t.Halo : null, outline: have);
            Star(pen, x + w / 2 - 9, y + 33, have, 1, have ? t.Text : t.Line);
            pen.Text(x + w / 2 - 1, y + 34, ParkNotebook.StarsFor[i].ToString(), ink, shade: have ? t.Halo : null, outline: have);
        }
    }

    // ── A photo of a scene, as it develops ─────────────────────────────────

    private sealed class PrintWindow(PokeparkPage page, ParkShot shot, SKImage print, ParkPage? before, bool kept) : ParkWindow(page)
    {
        private readonly long _at = page._shotAt;
        private readonly int _had = page._notebook.Stars;
        private readonly ParkRank _rank = (ParkRank)Math.Max((int)page._notebook.Rank, (int)ParkNotebook.RankOf(page._notebook.Stars));
        private readonly bool _first = before?.Photo is null;
        private byte[]? _jpeg;
        private ParkPage? _made;
        private bool _swapped, _swapping;
        private long _skip;

        private int Gain => Math.Max(0, ParkNotebook.Count(shot.Stars) - ParkNotebook.Count(before?.Stars ?? ParkStars.None));
        private float Time => MotionSetting.Level == MotionLevel.Off ? 9 : (Clock - _at + _skip - 90) / 1000f;
        public override bool Moving => Time < 4;
        public override bool Covers => Time >= 0;
        public override bool OwnLower => true;

        /// <summary>The photo is on the disk: another page than the one kept can now be made of it.</summary>
        public void Saved(byte[] jpeg, ParkPage made) => (_jpeg, _made) = (jpeg, made);

        public override void Press(PadButton button, int way)
        {
            if (Time < 0.3f) return;
            if (button is PadButton.A or PadButton.B)
            {
                // The first press brings the picture to its end.
                if (Time < 2.6f && button == PadButton.A) _skip += (long)((2.7f - Time) * 1000);
                else P.Shut();
            }
            else if (button == PadButton.Y) { P._shotAt = -100_000; P.Go(ParkMode.Photo); }
            else if (button == PadButton.X && !kept && !_swapped && !_swapping && _jpeg is { } bytes && _made is { } page)
            {
                _swapping = true;
                Later(() => Task.Run(() => P._notebook.Keep(page, bytes)), _ => (_swapped, _swapping) = (true, false), () => _swapping = false);
            }
        }

        private float Low => P._thumbs ? 22 : 0;

        public override void Backdrop(SKCanvas canvas, float width, float height)
        {
            var t = Time;
            if (t < 0) return;
            var unit = MathF.Min(width / (P._thumbs ? ThumbSheet : 640f), height / 360f);
            var (w, h) = (width / unit, height / unit);
            canvas.Clear(Page(T));
            using var easel = new ParkEasel(canvas, unit);
            for (var x = 8f; x < w; x += 20) easel.Fill(x, 0, 1, h, T.Line.WithAlpha(40), 0);
            for (var y = 10f; y < h; y += 20) easel.Fill(0, y, w, 1, T.Line.WithAlpha(40), 0);
            var slide = (1 - ParkPen.Out(t / 0.4f)) * 520;
            var (left, top, tall) = (214 + slide, 24f, h - 124);
            easel.Fill(left - 6 - 6 * ParkPen.Lean, top - 6, w, tall + 12, Paper);
            var scale = 1.02f * w / print.Width;
            var d = Math.Clamp((t - 0.55f) / 0.8f, 0, 1);
            d = d * d * (3 - 2 * d);
            if (d < 1)
            {
                using var negative = Negative(T, 1.6f);
                easel.Picture(print, shot.Focus, scale, left, top, w - 214, tall, true, filter: negative);
            }
            if (d <= 0) return;
            // The colour comes up behind a leaning edge.
            canvas.Save();
            var front = left + tall * ParkPen.Lean * 0.5f + d * (w - left + 60);
            using var part = new SKPath();
            part.AddPoly([new(0, 0), new((front + tall * ParkPen.Half) * unit, top * unit), new((front - tall * ParkPen.Half) * unit, (top + tall) * unit), new(0, (top + tall) * unit)]);
            if (d < 1) canvas.ClipPath(part);
            easel.Picture(print, shot.Focus, scale, left, top, w - 214, tall, true);
            canvas.Restore();
            if (d < 1) easel.Fill(front - tall * ParkPen.Half, top, 4, tall, SKColors.White);
        }

        public override void Draw()
        {
            var s = Clock - _at;
            var t = Time;
            if (t >= 0) Page1(t);
            // The shutter that took it opens on the page.
            var shut = s < 0 ? 0 : s < 90 ? s / 90f : s < 220 ? 1 - (s - 90) / 130f : 0;
            if (shut <= 0) return;
            var half = Pen.MidY * 0.96f * shut;
            Pen.Poly(T.Deep, 1, new(0, -60), new(Pen.W, -60), new(Pen.W, half), new(0, half * 1.24f));
            Pen.Poly(T.Deep, 1, new(0, Pen.H - half), new(Pen.W, Pen.H - half * 1.24f), new(Pen.W, Pen.H + 60), new(0, Pen.H + 60));
        }

        private void Page1(float t)
        {
            var slide = (1 - ParkPen.Out((t - 0.1f) / 0.35f)) * 340;
            var p = ParkPen.Wide(shot.Scene.Name, 2) > 226 ? 1 : 2;
            Pen.Blade(-20 - slide, 24 + Low, 288, 40, new ParkBlade(On: 1, Alpha: 1));
            Pen.Text(22 - slide, 45 + Low, shot.Scene.Name, T.Ink, p);
            var line = !kept && !_swapped ? $"Your page has {ParkNotebook.Count(before!.Stars)} stars" : _first ? "A new page in your notebook" : Gain > 0 ? "A better photo" : "A new photo for its page";
            if (t > 1.2f) Pen.Text(24, 76 + Low, line, T.Text, a: Math.Clamp((t - 1.2f) / 0.2f, 0, 1));
            for (var i = 0; i < 4; i++)
            {
                var on = shot.Stars.HasFlag(Judged[i].Star);
                var y = 94 + Low + i * 36;
                var x = -20 - (1 - ParkPen.Out((t - 0.3f - i * 0.07f) / 0.3f)) * 300;
                var full = on ? ParkPen.Out((t - 1.5f - i * 0.2f) / 0.22f) : 0;
                Pen.Blade(x, y, 254 - i * 11.5f, 30, new ParkBlade(Fill: full > 0 ? full : null, Alpha: 1));
                Star(Pen, 30 + x + 20, y + 15, full >= 1);
                Pen.Text(52 + x + 20, y + 16, Judged[i].Text, full >= 1 ? T.Text : T.Soft, shade: full >= 1 ? T.Halo : null, outline: full >= 1);
            }
            Gauge(t);
            if (t < 0.45f) return;
            List<ParkKey> keys = [Key(KeyA, kept || _swapped ? "Keep" : "Keep the old one", PadButton.A)];
            if (!kept && !_swapped) keys.Add(Key(KeyX, "Use this one", PadButton.X));
            keys.Add(Key(KeyY, "Try again", PadButton.Y));
            P.Keys(true, [.. keys]);
        }

        // How far the park is from its next statue, and what this photo adds.
        private void Gauge(float t)
        {
            var next = (int)_rank + 1;
            var last = next >= ParkNotebook.StarsFor.Count;
            var (from, to) = (ParkNotebook.StarsFor[(int)_rank], last ? _had : ParkNotebook.StarsFor[next]);
            float Part(float stars) => last ? 1 : Math.Clamp((stars - from) / (to - from), 0, 1);
            var rise = (1 - ParkPen.Out((t - 0.5f) / 0.35f)) * 100;
            var foot = Pen.H - 30 + rise;
            var (x, w) = (78f, P._thumbs ? 250f : 352f);
            var filled = Math.Clamp((t - 1.5f) / 0.8f, 0, 1) * Gain;
            var (a, b) = (Part(_had), Part(_had + filled));
            P.StatueAlone(Pen, _rank, 40, foot);
            if (!last) P.StatueAlone(Pen, (ParkRank)next, x + w + 36, foot, flat: _had + filled >= to ? null : GiftInk.Mix(T.Low, Page(T), 0.4f));
            var y = foot - 24;
            Pen.Blade(x, y, w, 14, new ParkBlade(Alpha: 1));
            Pen.Plate(x, y + 1, w * a, 13, T.Low);
            if (b > a)
            {
                Pen.Plate(x + w * a, y + 1, w * (b - a), 13, T.Mid);
                Pen.Plate(x + w * a + 7 * ParkPen.Lean, y + 1, w * (b - a), 6, T.Hi, 0.7f);
                if (filled >= Gain && w * (b - a) > 24) Pen.Text(x + w * (a + b) / 2 + 2, y + 7, "+" + Gain, T.Text, align: SKTextAlign.Center, shade: T.Halo, outline: true);
            }
            Pen.Text(x + 4, y - 12, _rank.ToString(), T.Soft);
            if (last) Pen.Text(x + w, y - 12, $"{_had + Gain} stars", T.Text, align: SKTextAlign.Right);
            else
            {
                var there = _had + filled >= to;
                Pen.Text(x + w, y - 12, there ? $"{(ParkRank)next}!" : $"{to - _had - (int)filled} to {(ParkRank)next}", there ? T.Text : T.Soft, align: SKTextAlign.Right);
            }
        }

        public override bool DrawLower(ParkPen pen)
        {
            for (var f = 0; f < ParkNotebook.Films.Count; f++)
                for (var i = 0; i < ParkNotebook.Films[f].Scenes.Count; i++)
                    if (ParkNotebook.Films[f].Scenes[i] == shot.Scene) { P.ContactSheet(pen, f, i, null); return true; }
            return false;
        }
    }

    // ── The notebook ───────────────────────────────────────────────────────

    private sealed class NotebookWindow : ParkWindow
    {
        private readonly ParkPictures _photos;
        private readonly Dictionary<string, (SKImage Image, bool Whole, SKPoint Focus, SKPoint Near, long At)> _negatives = [];
        private readonly ParkRoll _slide = new();
        private readonly int[] _places = new int[ParkNotebook.Films.Count];
        private int _film, _tones = ColorTheme.Version;
        private float _seen;
        private long _madeAt, _turnedAt = -10_000;
        private ParkScene? _was;
        private bool _looking;
        private IReadOnlyList<ParkPokemon>? _others;

        public NotebookWindow(PokeparkPage page) : base(page)
        {
            _photos = new(page);
            // It opens on what is newest.
            if (ParkNotebook.Scenes.Select(s => page._notebook.Page(s.Id)).OfType<ParkPage>().MaxBy(p => p.TakenAt ?? p.SeenAt) is { } last)
                for (var f = 0; f < ParkNotebook.Films.Count; f++)
                    for (var i = 0; i < ParkNotebook.Films[f].Scenes.Count; i++)
                        if (ParkNotebook.Films[f].Scenes[i].Id == last.Scene) (_film, _places[f], _seen) = (f, i, i);
            Ask();
        }

        // Who else could come: the open save and the Bank.
        private void Ask() => Later(() => Task.Run(P._park.GetCandidates), all => _others = all);

        private ParkFilm Roll => ParkNotebook.Films[_film];
        private ParkScene Scene => Roll.Scenes[Math.Clamp(Sel, 0, Roll.Scenes.Count - 1)];
        private ParkPage? Page0 => P._notebook.Page(Scene.Id);
        private string? PhotoOf(ParkScene scene) => P._notebook.Page(scene.Id) is { Photo: not null } page ? P._notebook.PhotoPath(page) : null;

        public override int Opens => _places[_film];
        public override bool Covers => true;
        public override bool OwnLower => true;
        public override bool Moving => Age < 900 || Clock - _turnedAt < 500 || MathF.Abs(_seen - Sel) > 0.01f;
        public override object? Cursor => (_film, Sel);
        public override int Inside => _looking ? 1 : 0;

        public override void Closed()
        {
            _photos.Dispose();
            foreach (var (image, _, _, _, _) in _negatives.Values) image.Dispose();
            _negatives.Clear();
        }

        // ── Turning it ─────────────────────────────────────────────────────

        private void To(int film, int index)
        {
            if (film == _film && index == Sel) return;
            _was = Scene;
            _places[_film] = Sel;
            if (film != _film) (_film, _seen) = (film, index);
            Sel = index;
            _turnedAt = Clock;
        }

        private void StepRoll(int by)
        {
            var n = Roll.Scenes.Count;
            var to = Sel + by;
            // Past the end the roll goes round.
            if (to < 0) _seen += n; else if (to >= n) _seen -= n;
            To(_film, (to + n) % n);
        }

        private void StepFilm(int by)
        {
            var to = (_film + by + ParkNotebook.Films.Count) % ParkNotebook.Films.Count;
            To(to, _places[to]);
        }

        public override void Swiped(int way) { if (!_looking) StepFilm(way); }
        public override void Tapped(string? actor) { if (_looking) _looking = false; }

        public override void Press(PadButton button, int way)
        {
            if (_looking)
            {
                if (button is PadButton.A or PadButton.B) _looking = false;
                else if (button == PadButton.X) Share();
                return;
            }
            if (button == PadButton.B) { P.OpenPark(PageToday, P.Goals().Goals.Count + 1); return; }
            if (button is PadButton.L or PadButton.R || way is 1 or 3) { StepFilm(way == 1 || button == PadButton.R ? 1 : -1); return; }
            if (way is 0 or 2) { StepRoll(way == 2 ? 1 : -1); return; }
            var photo = PhotoOf(Scene);
            if (button == PadButton.X && photo is not null) Share();
            else if (button == PadButton.Y && CanHint) P._notebook.Hint(Scene.Id);
            else if (button == PadButton.A && photo is not null) _looking = true;
            else if (button == PadButton.A && Guest() is { } guest) Invite(guest);
        }

        private bool CanHint => Page0 is null && !P._notebook.Hinted(Scene.Id);
        private bool Explained => Page0 is not null || P._notebook.Hinted(Scene.Id);

        private void Share()
        {
            if (Page0 is { TakenAt: { } at } page && PhotoOf(Scene) is { } path) P.SharePhoto(path, Scene.Name, at);
        }

        private void Invite(ParkPokemon guest)
        {
            // Its place in the cast then reads "In the park".
            if (P.Welcome(guest) is not null) Ask();
        }

        // ── Who it takes ───────────────────────────────────────────────────

        private enum Whereabouts { Here, Bank, Save, Unknown }

        private List<(int Species, ParkPokemon? Who, Whereabouts At)> CastOf(ParkScene scene)
        {
            var taken = new HashSet<string>();
            var living = P._scene.Residents.Select(r => r.Identity).ToHashSet();
            var cast = new List<(int, ParkPokemon?, Whereabouts)>();
            foreach (var need in scene.Needs)
            {
                if (P._scene.Residents.FirstOrDefault(r => need.Contains(r.Species) && !taken.Contains(r.Identity)) is { } here)
                {
                    taken.Add(here.Identity);
                    cast.Add((here.Species, here, Whereabouts.Here));
                }
                else if (_others?.FirstOrDefault(o => need.Contains(o.Species) && !living.Contains(o.Identity) && !taken.Contains(o.Identity)) is { } other)
                {
                    taken.Add(other.Identity);
                    cast.Add((other.Species, other, other.Id.StartsWith("bank:", StringComparison.Ordinal) ? Whereabouts.Bank : Whereabouts.Save));
                }
                else cast.Add((need[0], null, Whereabouts.Unknown));
            }
            return cast;
        }

        /// <summary>The first one missing that could be asked to come.</summary>
        private ParkPokemon? Guest() => Explained && PhotoOf(Scene) is null ? CastOf(Scene).FirstOrDefault(c => c.At is Whereabouts.Bank or Whereabouts.Save).Who : null;

        // ── The negatives ──────────────────────────────────────────────────

        private const int NegativeWide = 340, NegativeHigh = 180;

        /// <summary>The place turned inside out, and only the shape of who stood there.</summary>
        private (SKImage Image, SKPoint Focus, SKPoint Near)? NegativeOf(ParkScene scene)
        {
            if (_tones != ColorTheme.Version) { foreach (var old in _negatives.Values) old.Image.Dispose(); _negatives.Clear(); _tones = ColorTheme.Version; }
            var known = _negatives.TryGetValue(scene.Id, out var kept);
            if (known && (kept.Whole || Clock - kept.At < 900 || Age > 15_000) || Pen.Now == _madeAt) return known ? (kept.Image, kept.Focus, kept.Near) : null;
            _madeAt = Pen.Now;
            var map = ParkMap.Park;
            var area = SKRectI.Create((int)Math.Clamp(scene.At.X - NegativeWide / 2, 0, map.Width - NegativeWide), (int)Math.Clamp(scene.At.Y - NegativeHigh / 2, 0, map.Height - NegativeHigh), NegativeWide, NegativeHigh);
            using var place = P._scene.Crop(area);
            if (place is null) return null;
            using var surface = SKSurface.Create(new SKImageInfo(NegativeWide, NegativeHigh));
            using var paint = new SKPaint { IsAntialias = false };
            using (var negative = Negative(T))
            {
                paint.ColorFilter = negative;
                surface.Canvas.DrawBitmap(place, 0, 0, paint);
            }
            using var flat = SKColorFilter.CreateBlendMode(Shape(T), SKBlendMode.SrcIn);
            paint.ColorFilter = flat;
            var whole = true;
            var most = SKRect.Empty;
            var (left, top, right, bottom) = (float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
            foreach (var f in scene.Figures.OrderBy(f => f.Y))
            {
                var way = f.X < scene.At.X - 4 ? 2 : f.X > scene.At.X + 4 ? 6 : 0;
                var (x, y) = (f.X - area.Left, f.Y - f.Up - area.Top);
                SKRect at;
                if (P._walking.GetFrame(f.Species, 0, false, ParkPose.Idle, way, 0) is { } frame)
                {
                    var k = P._walking.GetScale(f.Species, 0, false);
                    var (mx, my) = (x - frame.Feet.X * k, y - frame.Feet.Y * k);
                    surface.Canvas.DrawBitmap(frame.Bitmap, frame.Source, SKRect.Create(MathF.Round(mx - frame.Source.Width * k / 2), MathF.Round(my - frame.Source.Height * k / 2), MathF.Round(frame.Source.Width * k), MathF.Round(frame.Source.Height * k)), paint);
                    at = new SKRect(mx + frame.Bounds.Left * k, my + frame.Bounds.Top * k, mx + frame.Bounds.Right * k, my + frame.Bounds.Bottom * k);
                }
                else
                {
                    whole = false;
                    P._walking.Warm(f.Species, 0, false, static () => { });
                    if (P._sprites.GetSprite(f.Species, 0, false) is not { } still) { P._sprites.Warm(f.Species, 0, false, static () => { }); continue; }
                    var (picture, drawn) = P._scene.Standing(still);
                    at = SKRect.Create(MathF.Round(x - drawn.Width / 2), MathF.Round(y - drawn.Height), drawn.Width, drawn.Height);
                    surface.Canvas.DrawBitmap(picture, drawn, at, paint);
                }
                if (at.Width * at.Height > most.Width * most.Height) most = at;
                (left, top, right, bottom) = (Math.Min(left, at.Left), Math.Min(top, at.Top), Math.Max(right, at.Right), Math.Max(bottom, at.Bottom));
            }
            var focus = left < right ? new SKPoint((left + right) / 2 / NegativeWide, (top + bottom) / 2 / NegativeHigh) : new SKPoint(0.5f, 0.5f);
            // Too far apart for a frame of the roll, it keeps to the largest.
            var near = bottom - top > FrameHigh - 6 && !most.IsEmpty ? new SKPoint(most.MidX / NegativeWide, most.MidY / NegativeHigh) : focus;
            if (known) kept.Image.Dispose();
            var made = surface.Snapshot();
            _negatives[scene.Id] = (made, whole, focus, near, Clock);
            return (made, focus, near);
        }

        // ── The page ───────────────────────────────────────────────────────

        private bool Touch => P._thumbs;
        private float Foot => Pen.H - (Touch ? 154 : 128);
        private float RollX => Touch ? 126 : 104;
        private float PictureX => Touch ? 196 : 172;
        private float FrameWide => Touch ? 92 : 78;
        private float FrameHigh => Touch ? 58 : 48;
        private float Pitch => Touch ? 70 : 60;
        /// <summary>The roll's axis: everything on the page leans with it.</summary>
        private float Axis(float y, float x) => x + (Pen.H / 2 - y) * ParkPen.Lean;
        private float RollY => Pen.H / 2 - 30;

        public override void Step(long now)
        {
            if (Touch) return;
            _seen = MotionSetting.Level == MotionLevel.Off ? Sel : _seen + (Sel - _seen) * 0.24f;
            if (MathF.Abs(_seen - Sel) < 0.004f) _seen = Sel;
        }

        // The film under the finger: whichever frame comes to the middle is the page.
        private void SlideFilm()
        {
            _slide.Max = (Roll.Scenes.Count - 1) * Pitch;
            var held = P._downRoll?.Roll == _slide && P._dragging || P._gliding == _slide;
            if (held)
            {
                _seen = _slide.At / Pitch;
                var near = (int)MathF.Round(_seen);
                if (near != Sel) { _was = Scene; Sel = near; _turnedAt = Clock; }
                return;
            }
            _seen = MotionSetting.Level == MotionLevel.Off ? Sel : _seen + (Sel - _seen) * 0.24f;
            _slide.At = Math.Clamp(_seen * Pitch, 0, _slide.Max);
        }

        public override void Backdrop(SKCanvas canvas, float width, float height)
        {
            var unit = MathF.Min(width / (Touch ? ThumbSheet : 640f), height / 360f);
            var (w, h) = (width / unit, height / unit);
            if (Pen.H <= 0) return;
            canvas.Clear(Page(T));
            using var easel = new ParkEasel(canvas, unit);
            if (_looking && PhotoOf(Scene) is { } path)
            {
                if ((_photos.Get(path, false) ?? _photos.Get(path, true)) is { } all) easel.Picture(all, new(0.5f, 0.5f), 0, 0, 0, w, h, true, slope: 0);
                return;
            }
            for (var x = 8f; x < w; x += 20) easel.Fill(x, 0, 1, h, T.Line.WithAlpha(40), 0);
            for (var y = 10f; y < h; y += 20) easel.Fill(0, y, w, 1, T.Line.WithAlpha(40), 0);
            // The picture, cut along the roll, out to the screen's edges.
            var (foot, left) = (Foot, Axis(Foot, PictureX));
            void Big(ParkScene scene, float from)
            {
                if (from >= w) return;
                if (PhotoOf(scene) is { } photo)
                {
                    var page = P._notebook.Page(scene.Id)!;
                    if ((_photos.Get(photo, false) ?? _photos.Get(photo, true)) is { } image) easel.Picture(image, new(page.FocusX, page.FocusY), w / image.Width, from, 0, w - from, foot, true);
                    else easel.Fill(from, 0, w, foot, T.Well);
                }
                else if (NegativeOf(scene) is { } negative) easel.Picture(negative.Image, negative.Focus, 2, from, 0, w - from, foot, false);
                else easel.Fill(from, 0, w, foot, T.Well);
            }
            var turn = MotionSetting.Level == MotionLevel.Off ? 1 : ParkPen.Out((Clock - _turnedAt) / 260f);
            if (turn < 1 && _was is { } was) Big(was, left);
            Big(Scene, left);
            if (turn < 1)
            {
                // The one before is wiped away along the same slope.
                var edge = left + turn * (w - left + 40);
                if (_was is { } gone && edge < w)
                {
                    canvas.Save();
                    using var part = new SKPath();
                    part.AddPoly([new((edge + foot * ParkPen.Lean) * unit, 0), new(width * 2, 0), new(width * 2, foot * unit), new(edge * unit, foot * unit)]);
                    canvas.ClipPath(part);
                    Big(gone, left);
                    canvas.Restore();
                    easel.Fill(edge - 2, 0, 4, foot, SKColors.White);
                }
            }
            easel.Fill(left - 2, foot, w, 1, T.Line, 0);
            Strip(easel, h);
        }

        private void Strip(ParkEasel easel, float h)
        {
            var (fw, fh, half) = (FrameWide, FrameHigh, FrameWide / 2 + 13);
            var bottom = Axis(h, RollX);
            easel.Fill(bottom - half, 0, half * 2, h, Film(T));
            foreach (var side in new[] { -1, 1 })
            {
                easel.Fill(bottom + side * half, 0, 1, h, T.Line.WithAlpha(180));
                var shift = _seen * Pitch % 15;
                for (var y = -shift - 15; y < h; y += 15) easel.Fill(Axis(y + 7, RollX) + side * (fw / 2 + 6.5f) - 3, y, 6, 7, Holes(T));
            }
            var n = Roll.Scenes.Count;
            var middle = (int)MathF.Round(_seen);
            for (var j = -4; j <= 4; j++)
            {
                var k = middle + j;
                if (Touch && (k < 0 || k >= n)) continue;
                var y = RollY + (k - _seen) * Pitch;
                if (y < -fh || y > h + fh) continue;
                var scene = Roll.Scenes[(k % n + n) % n];
                var on = scene == Scene && MathF.Abs(k - _seen) < 0.6f;
                var x = Axis(y + fh / 2, RollX) - fw / 2;
                if (on) easel.Fill(x - 2 - 2 * ParkPen.Lean, y - fh / 2 - 2, fw + 4, fh + 4, SKColors.White);
                if (PhotoOf(scene) is { } photo)
                {
                    var page = P._notebook.Page(scene.Id)!;
                    if (_photos.Get(photo, true) is { } small) easel.Picture(small, new(page.FocusX, page.FocusY), 0.62f, x, y - fh / 2, fw, fh, true, on ? 1 : 0.62f);
                    else easel.Fill(x, y - fh / 2, fw, fh, T.Well);
                }
                else if (NegativeOf(scene) is { } negative) easel.Picture(negative.Image, negative.Near, 1, x, y - fh / 2, fw, fh, false, on ? 1 : 0.62f);
                else easel.Fill(x, y - fh / 2, fw, fh, T.Well);
            }
        }

        private void Frames()
        {
            var n = Roll.Scenes.Count;
            for (var j = -4; j <= 4; j++)
            {
                var k = (int)MathF.Round(_seen) + j;
                if (Touch && (k < 0 || k >= n)) continue;
                var y = RollY + (k - _seen) * Pitch;
                var by = k - Sel;
                if (by == 0) continue;
                var index = (k % n + n) % n;
                Pen.Hit(Axis(y, RollX) - FrameWide / 2 - 10, y - Pitch / 2, FrameWide + 20, Pitch, () => { if (Touch) To(_film, index); else for (var i = 0; i < Math.Abs(by); i++) StepRoll(Math.Sign(by)); });
            }
        }

        public override void Draw()
        {
            if (_looking) { Looked(); return; }
            Frames();
            // The name of the roll, over the film's top corner.
            Pen.Blade(-20, 8, 104, 34, new ParkBlade(Alpha: 1));
            Pen.Text(10, 18, Roll.Name, T.Text);
            Pen.Text(10, 32, $"{Sel + 1} of {Roll.Scenes.Count}", T.Soft);
            Pen.Key(KeyLr, 98, 25);
            Pen.Hit(0, 4, 112, 42, () => P.PressNow(PadButton.R));
            Words();
        }

        public override void DrawTouch()
        {
            SlideFilm();
            if (_looking) { Looked(); return; }
            P._rolls.Add((new SKRect(Axis(Pen.H, RollX) - 60, 44, Axis(0, RollX) + 60, Pen.H), _slide, -1));
            Frames();
            var x = 236f;
            var total = ParkNotebook.Films.Sum(f => ParkPen.Wide(f.Name));
            var more = Math.Clamp((Pen.W - 10 - x - total) / ParkNotebook.Films.Count, 14, 40);
            for (var i = 0; i < ParkNotebook.Films.Count; i++)
            {
                var (index, w, on) = (i, ParkPen.Wide(ParkNotebook.Films[i].Name) + more, i == _film);
                Pen.Blade(x, 0, w - 3, 36, new ParkBlade(On: on ? 1 : 0, Alpha: on ? 1 : 0.95f));
                Pen.Text(x + (w - 3) / 2 + 6, 18, ParkNotebook.Films[i].Name, on ? T.Ink : T.Text, align: SKTextAlign.Center);
                Pen.Hit(x + 4, 0, w, 44, () => To(index, _places[index]));
                x += w;
            }
            Words();
        }

        private void Words()
        {
            var (scene, page, foot) = (Scene, Page0, Foot);
            var taken = page?.Photo is not null;
            var title = page is null ? "?????" : scene.Name;
            var wide = ParkPen.Wide(title, 2) + 44;
            var x = Axis(foot + 16, PictureX) - 4;
            Pen.Blade(x, foot - 16, wide, 32, new ParkBlade(On: 1, Alpha: 1));
            Pen.Text(x + 26, foot, title, T.Ink, 2);
            var beside = x + wide + 18;
            if (taken)
            {
                Stars(Pen, beside + 6, foot + 11, ParkNotebook.Count(page!.Stars));
                Pen.Text(beside + 80, foot + 12, DayAndTime(page.TakenAt ?? page.SeenAt), T.Soft);
            }
            else Pen.Text(beside, foot + 11, page is null ? "Never seen" : $"Seen {page.SeenAt.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture)}, no photo yet", T.Soft);
            var text = taken && page!.Text.Length > 0 ? page.Text : Explained ? scene.How : scene.Hint;
            x = Axis(foot + 30, PictureX) + 8;
            var lines = ParkPen.Wrap(text, Math.Min(Pen.W - x - 24, 470));
            for (var i = 0; i < Math.Min(lines.Count, 3); i++) Pen.Text(x - i * 15 * ParkPen.Lean, foot + 35 + i * 15, lines[i], taken ? T.Soft : T.Text);
            var y = foot + (Touch ? 86 : 68);
            if (lines.Count > 2 && !Touch) y += 2;
            if (taken) Row(y, [.. page!.Faces.Select(f => (new SpriteLook(f.Species, f.Form, f.Shiny), f.Name, true, false))]);
            else if (Explained) Row(y, [.. CastOf(scene).Select(c => (c.Who is { } who ? new SpriteLook(who.Species, who.Form, who.Shiny) : new SpriteLook(c.Species, 0, false),
                c.At switch { Whereabouts.Here => "In the park", Whereabouts.Bank => "Bank", Whereabouts.Save => "Save", _ => "?" }, c.At == Whereabouts.Here, c.At == Whereabouts.Unknown))]);
            List<ParkKey> keys = [];
            if (taken) keys.AddRange([Key(KeyA, "Look", PadButton.A), Key(KeyX, "Share", PadButton.X)]);
            else if (CanHint) keys.Add(Key(KeyY, "Another hint", PadButton.Y));
            else if (Guest() is { } guest) keys.Add(Key(KeyA, "Invite " + ParkPen.Cut(guest.Name, 90), PadButton.A));
            keys.Add(Key(KeyB, "Back", PadButton.B));
            P.Keys(true, [.. keys]);
        }

        private void Row(float y, IReadOnlyList<(SpriteLook Look, string Text, bool Strong, bool Shape)> all)
        {
            if (all.Count == 0) return;
            var x = Axis(y + 14, PictureX) - 14;
            var pitch = MathF.Floor(Math.Min(124, ((Touch ? Pen.W - 320 : Pen.W - 16) - x) / all.Count));
            for (var i = 0; i < all.Count; i++)
            {
                var (at, one) = (x + i * pitch, all[i]);
                Pen.Blade(at, y, pitch - 4, 28, new ParkBlade(Alpha: 1));
                if (one.Shape) P.TileIcon(Pen, one.Look.Species, at + 28, y + 14, 40, 28, GiftInk.Mix(T.Mid, T.Hi, 0.35f));
                else P.Icon(one.Look, at + 28, y + 11);
                if (pitch > 70) Pen.Text(at + 50, y + 14, ParkPen.Cut(one.Text, pitch - 60), one.Strong ? T.Text : T.Soft);
            }
        }

        private void Looked()
        {
            var page = Page0;
            Pen.Air(18 + Pen.Margin, 26, Scene.Name, 2);
            if (page?.TakenAt is { } at) Pen.Air(16 + Pen.Margin, 46, DayAndTime(at));
            P.Keys(true, Key(KeyX, "Share", PadButton.X), Key(KeyB, "Back", PadButton.B));
        }

        public override bool DrawLower(ParkPen pen)
        {
            P.ContactSheet(pen, _film, Sel, (film, index) => { _looking = false; To(film, index); });
            return true;
        }
    }

    // ── A new rank: everyone comes to see ──────────────────────────────────

    private sealed class RankWindow : ParkWindow
    {
        private readonly ParkRank _from, _to;

        public RankWindow(PokeparkPage page, ParkRank from, ParkRank to) : base(page)
        {
            (_from, _to) = (from, to);
            Look(504, 880, 9);
            Life.CheerAt(504, 886);
        }

        public override bool Moving => true;
        public override bool OwnLower => true;
        public override void Closed() => (P._scene.StatueTurn, P._scene.Statue) = (null, P._notebook.Statue);
        public override void Step(long now)
        {
            var d = MotionSetting.Level == MotionLevel.Off ? 1 : Math.Clamp((Age - 900) / 700f, 0, 1);
            P._scene.StatueTurn = (_from, _to, d * d * (3 - 2 * d));
        }

        public override void Press(PadButton button, int way)
        {
            if (Age < 700) return;
            if (button is PadButton.A or PadButton.B) { P.Shut(); P._scene.Viewport.Resume(); }
            else if (button == PadButton.X) { P.Go(ParkMode.Photo); }
        }

        public override void Draw()
        {
            var q = ParkPen.Out((Age - 1500) / 350f);
            if (q <= 0) return;
            var (y, title) = (P._thumbs ? 48f : 20f, $"{_to} Park");
            Pen.Blade(-20 - (1 - q) * 320, y, ParkPen.Wide(title, 2) + 100, 44, new ParkBlade(On: 1, Alpha: 1));
            Pen.Text(24 - (1 - q) * 320, y + 22, title, T.Ink, 2);
            Pen.Air(24, y + 58, $"{P._notebook.Stars} stars in the notebook", a: q);
            P.Keys(true, Key(KeyA, "Close", PadButton.A), Key(KeyX, "Photo", PadButton.X));
        }

        public override bool DrawLower(ParkPen pen) { P.RankStairs(pen, _to); return true; }
    }

    // ── The statue: its ranks, and the one that stands ─────────────────────

    private sealed class StatueWindow : ParkWindow
    {
        private readonly bool _menu;

        /// <param name="menu">Opened from the park's menu, where it goes back to.</param>
        public StatueWindow(PokeparkPage page, bool menu) : base(page) { _menu = menu; Look(540, 880, 12); }

        public override int Opens => (int)P._notebook.Statue;
        public override float Dim => 0.35f;
        public override bool OwnLower => true;
        public override void Closed() => P._scene.Statue = P._notebook.Statue;
        private bool Has(int rank) => rank <= (int)P._notebook.Rank;
        public override void Step(long now) => P._scene.Statue = Has(Sel) ? (ParkRank)Sel : P._notebook.Statue;

        public override void Press(PadButton button, int way)
        {
            if (button == PadButton.B) { if (_menu) P.OpenPark(PageMore, 2); else P.LeavePark(); }
            else if (button == PadButton.X) P.Go(ParkMode.Window, new CreditsWindow(P, false, _menu));
            else if (way is 0 or 2) Sel = (Sel + (way == 2 ? 1 : ParkNotebook.StarsFor.Count - 1)) % ParkNotebook.StarsFor.Count;
            else if (button == PadButton.A && Has(Sel) && (ParkRank)Sel != P._notebook.Statue)
            {
                P._notebook.SetStatue((ParkRank)Sel);
                P._scene.Notify($"The {(ParkRank)Sel} statue stands on the plaza");
            }
        }

        public override void Draw()
        {
            const float slope = 0.3f, high = 29;
            float Edge(float y) => Pen.W - 268 + (180 - y) * slope;
            var stars = P._notebook.Stars;
            Pen.Air(Edge(24) + 14, 24, "Statue", 2);
            Pen.Air(Pen.W - 14, 26, stars == 1 ? "1 star" : $"{stars} stars", align: SKTextAlign.Right);
            for (var i = 0; i < ParkNotebook.StarsFor.Count; i++)
            {
                var (y, index, have) = (44f + i * 33, i, Has(i));
                var on = On("rank" + i, Sel == i);
                var x = Edge(y + high) - on * 10 + (1 - Come(i)) * 300;
                Pen.Blade(x, y, Pen.W + 60 - x, high, new ParkBlade(On: on, Alpha: 0.96f, Slope: slope));
                if (P._scene.StatueArt is { } art)
                    Pen.Picture(art.Alone((ParkRank)i), new SKRect(12, 6, 48, 34), x + 34, y + high / 2 + 0.5f, 1, tint: have ? null : on > 0.5f ? T.Hi : GiftInk.Mix(T.Low, T.Body, 0.35f));
                Pen.Text(x + 62, y + 15, ((ParkRank)i).ToString(), on > 0.5f ? T.Ink : have ? T.Text : T.Soft);
                var note = (ParkRank)i == P._notebook.Statue ? "Standing" : i == 0 ? "Day one" : $"{ParkNotebook.StarsFor[i]} stars";
                Pen.Text(Pen.W - 14 + (1 - Come(i)) * 300, y + 15, note, on > 0.5f ? T.Low : T.Soft, align: SKTextAlign.Right);
                Pen.Hit(x, y, Pen.W - x, 33, () => Sel = index);
            }
            List<ParkKey> keys = [];
            if (Has(Sel) && (ParkRank)Sel != P._notebook.Statue) keys.Add(Key(KeyA, "Set this one", PadButton.A));
            keys.AddRange([Key(KeyX, "Credits", PadButton.X), Key(KeyB, "Close", PadButton.B)]);
            P.Keys(true, [.. keys]);
        }

        public override bool DrawLower(ParkPen pen) { P.RankStairs(pen, P._notebook.Rank); return true; }
    }
}
