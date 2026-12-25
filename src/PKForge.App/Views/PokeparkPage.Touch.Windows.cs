using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The park's moments and books under the fingers: the same windows, each thing to do on a plate of its own.</summary>
public sealed partial class PokeparkPage
{
    /// <summary>The white plate that tells, along the bottom.</summary>
    private void ToldPlate(IReadOnlyList<SKImage?> faces, string text, string? when, float wide)
    {
        const float h = 52;
        var y = _pen.H - 64;
        _pen.Plate(-25, y + 3, wide, h, _pen.T.Deep, 0.5f);
        _pen.Plate(-26, y, wide, h, Paper);
        var x = 14f;
        foreach (var face in faces)
        {
            _pen.Rect(x, y + 5, 42, 42, PaperInk);
            if (face is not null) _pen.Picture(face, SKRect.Create(face.Width, face.Height), x + 21, y + 26);
            x += 46;
        }
        x += 6;
        var room = wide - 60 - x;
        var lines = ParkPen.Wrap(text, room - (when is null ? 0 : 20));
        if (lines.Count > 3) lines = [lines[0], lines[1], ParkPen.Cut(string.Join(' ', lines.Skip(2)), room)];
        var top = y + 27 - (lines.Count - 1) * 7;
        for (var i = 0; i < lines.Count; i++) _pen.Text(x + (lines.Count - i) * 3, top + i * 14, lines[i], PaperInk);
        if (when is not null) _pen.Text(wide - 38, y + 40, when, PaperSoft, align: SKTextAlign.Right);
    }

    private sealed partial class AskWindow
    {
        public override bool Still => true;
        public override void DrawTouch() => P.Question(head, text, yes, "art_quit", () => P.PressNow(PadButton.A), no, () => P.PressNow(PadButton.B));
    }

    private sealed partial class EmptyWindow
    {
        public override void DrawTouch()
        {
            foreach (var a in Life.Actors)
            {
                if (!_all.Contains(a.Resident.Id) || !Outside(a) || !P.OnScreen(a)) continue;
                var box = P.BoxU(a);
                if (_bye == 0) { Pen.Rect(box.MidX - 10, box.Top - 18, 20, 18, T.Deep); Pen.Rect(box.MidX - 9, box.Top - 18, 18, 17, Paper); }
                Pen.Glyph(_bye > 0 ? ParkGlyph.Heart : ParkGlyph.Huh, box.MidX, box.Top - 10 - (_bye > 0 ? Math.Min(20, (Pen.Now - _bye) / 40f) : 0));
            }
            if (_bye > 0) return;
            P.Question(_count == 1 ? "Send it home?" : $"Send all {_count} home?", "They go back to their boxes. Nothing happens to the originals.", "Empty the park", "art_quit",
                () => P.PressNow(PadButton.A), _count == 1 ? "Let it stay" : "Let them stay", () => P.PressNow(PadButton.B));
        }
    }

    private sealed partial class EvolveWindow
    {
        public override void DrawTouch()
        {
            if (Age < Shown)
            {
                var say = _wild ? $"What? The wild {_from} is evolving!" : $"What? {_from} is evolving!";
                Pen.Air(24, Pen.H - 40, say[..Math.Clamp((int)(Age / 26), 0, say.Length)], 2);
                P.Answers(new Thumb("Skip", () => P.PressNow(PadButton.B)));
                return;
            }
            var q = ParkPen.Out((Age - Shown) / 260f);
            var (x, y) = (-20 - (1 - q) * (Pen.W + 60), Pen.H - 126);
            Pen.Plate(x, y + 4, Pen.W + 80, 46, T.Deep, 0.5f);
            Pen.Plate(x, y, Pen.W + 80, 46, Paper);
            Pen.Plate(x, y + 41, Pen.W + 80, 3, T.Mid);
            Pen.Text(Pen.MidX - (1 - q) * Pen.W, y + 21, _what.StopsEvolving ? $"Huh? {_from} stopped evolving!" : $"{_from} evolved into {_into}!", PaperInk, 2, SKTextAlign.Center);
            P.Answers(new Thumb("Close", () => P.PressNow(PadButton.B)));
        }
    }

    private sealed partial class OriginWindow
    {
        public override void DrawTouch()
        {
            var face = P._walking.GetPortrait(_caught.Species, 0, _caught.Shiny, "Joyous") is { } p ? SpriteImages.Of(p) : null;
            if (_done is { } done)
            {
                if (done.Length == 0) return;
                P.ToldPlate([face], done, null, Pen.W - 220);
                P.Answers(new Thumb("Close", () => P.PressNow(PadButton.B)));
                return;
            }
            P.Heading(_caught.Name);
            if (_blocked) { P.Answers(new Thumb("Say goodbye", () => P.PressNow(PadButton.A))); return; }
            Pen.Air(63, 44, "It wants to come with you. Which game is it from?");
            void Come(int game) { Sel = game; P.PressNow(PadButton.A); }
            var foot = P.Foot;
            var x = 60f;
            var step = (Pen.W - 72) / (10 - Oldest);
            for (var i = Oldest; i < 10; i++)
            {
                var game = i;
                Pen.Blade(x, foot - 56, step - 3, 56, new ParkBlade(Slope: Slant));
                Pen.Text(x + (step - 3) / 2 + 5, foot - 28, Numerals[i - 1], T.Text, 2, SKTextAlign.Center);
                if (Sel == i) P.Rim(x, foot - 56, step - 3, 56);
                Pen.Hit(x + 4, foot - 57, step, 58, () => Come(game));
                x += step;
            }
            Pen.Air(72, foot - 72, "Generation");
            Pen.Air(Pen.W - 14, foot - 72, "Trainer PKForge, yours to edit", align: SKTextAlign.Right, c: ParkTone.AirSoft);
            var y = foot - 146;
            if (_open is { } save)
            {
                Pen.Card(72, y, 330, 56, T.Lit, 1, Slant);
                Pen.Text(100, y + 20, ParkPen.Cut(save, 280), T.Ink);
                Pen.Text(98, y + 38, "Your open save, with your own trainer's name", T.Low);
                if (Math.Max(Sel, First) == 0) P.Rim(72, y, 330, 56);
                Pen.Hit(76, y, 330, 56, () => Come(0));
            }
            Pen.Blade(Pen.W - 190, y, 230, 56, new ParkBlade(Slope: Slant));
            Pen.Text(Pen.W - 88, y + 28, "Keepsake only", T.Text, align: SKTextAlign.Center);
            Pen.Hit(Pen.W - 186, y, 230, 56, () => P.PressNow(PadButton.B));
        }
    }

    // ── The daycare ────────────────────────────────────────────────────────

    private sealed partial class YardWindow
    {
        private readonly ParkRoll _freeRoll = new();

        public override void DrawTouch()
        {
            P.Heading("Blissey's Daycare");
            var guests = P.Guests;
            for (var k = guests.Count; k < Places.Length; k++)
            {
                var at = P.U(Places[k].X, Places[k].Y - 6);
                Pen.Corners(SKRect.Create(MathF.Round(at.X) - 20, MathF.Round(at.Y) - 16, 40, 32), 10, _hand && k == _at ? ParkTone.Air : T.Soft, 1, 2);
            }
            if (Laid is not null && Keeper(Life) is { } id && Life[id] is { } blissey && P._words is null) { var box = P.BoxU(blissey); Pen.Icon("art_egg", box.MidX, box.Top - 12, ParkTone.Air); }
            for (var i = 0; i < 5; i++)
            {
                var index = i;
                var (y, h) = (P.RowY(46 + i * 60), P.RowH(57));
                var wide = MathF.Round(P.Side(y + h)) + 100;
                var (on, m) = (_at == i, y + h / 2);
                var lean = (h - 57) / 2 * Slant;
                Pen.Blade(-40, y, wide + 40, h, new ParkBlade(On: on ? 1 : 0, Alpha: on ? 1 : 0.94f, Slope: Slant));
                var (ink, soft) = (Pen.On(on ? 1 : 0), on ? T.Low : T.Soft);
                if (i == Egg)
                {
                    Pen.Icon("art_egg", 29, m, on ? T.Low : Laid is null ? T.Soft : ParkTone.Air);
                    Pen.Text(56, m - 8, Laid is null ? "No egg yet" : "An egg", ink);
                    if (Laid is { } egg) Pen.Text(55, m + 9, ParkPen.Cut($"{egg.First.Name} and {egg.Second.Name}", wide - 60), soft);
                }
                else if (i < guests.Count)
                {
                    var (time, growth) = _grown.GetValueOrDefault(guests[i].Id);
                    P.BigIcon(guests[i], 29, m - 1);
                    var level = growth is { } g ? $"Lv. {g.LevelAfter}" : "";
                    Pen.Text(56, m - 8, ParkPen.Cut(guests[i].Name, wide - 68 - ParkPen.Wide(level, 2)), ink);
                    Pen.Text(55, m + 9, $"Here {Stayed(time)}", soft);
                    if (growth is not { } grown) { }
                    else
                    {
                        Pen.Text(wide + 2 + lean, m - 9, level, ink, 2, SKTextAlign.Right);
                        if (grown.LevelAfter > grown.LevelBefore) Pen.Text(wide - 4 + lean, m + 13, $"+{grown.LevelAfter - grown.LevelBefore}", ink, align: SKTextAlign.Right);
                    }
                }
                else
                {
                    Pen.Icon("art_daycare", 29, m, soft);
                    Pen.Text(56, m - 8, "Free place", soft);
                    Pen.Text(55, m + 9, "Leave one", ink);
                }
                Pen.Hit(0, y - 1, wide + 6, h + 3, () =>
                {
                    if (_busy) return;
                    var again = _hand && _at == index;
                    if (_hand) P.PressNow(PadButton.B);
                    if (_at != index) (_at, _atSince) = (index, Clock);
                    // A free place asks at once who takes it.
                    if (index != Egg && index >= P.Guests.Count && !again) P.PressNow(PadButton.A);
                });
            }
            if (_hand) { Hand(); return; }
            P.RightPlate(P.Foot - 127, "art_info", "Ask", null, () => P.PressNow(PadButton.Y));
            var act = _at == Egg ? Laid is null ? null : "Take the egg" : _at < guests.Count ? "Pick up" : "Leave one";
            const float high = 73;
            var top = P.Foot - high + 1;
            var left = Pen.W - (act == "Take the egg" ? 200 : 168);
            P.Setting(left - 265, top, 262, high, "px_level", "Levels and eggs", ["Send to saves", "Keep in the park"], Writes ? 0 : 1, i => { if (Writes != (i == 0)) P.PressNow(PadButton.X); });
            if (act is null) return;
            Pen.Card(left, top, 260, high, T.Lit, 1, Slant);
            Pen.Text((left + 13 + Pen.W) / 2, top + high / 2, _busy ? "One moment…" : act, T.Ink, _busy ? 1 : 2, SKTextAlign.Center);
            Pen.Hit(left + 6, top, 260, high, () => P.PressNow(PadButton.A));
        }

        /// <summary>Everyone who can stay, in reach: one tap leaves it with Blissey.</summary>
        private void Hand()
        {
            var free = Free;
            var foot = P.Foot + 1;
            const float row = 46;
            var rows = Math.Max(1, (free.Count + 9) / 10);
            var fit = Math.Clamp(rows, 1, Pen.H < 420 ? 2 : 4);
            var high = 27 + fit * row;
            var top = foot - high;
            float Edge(float y) => P.Side(y) + 103;
            Pen.Poly(T.Lit, 1, new(Edge(top), top), new(Pen.W, top), new(Pen.W, foot), new(Edge(foot), foot));
            Pen.Hit(Edge(foot), top, Pen.W, high, static () => { });
            Pen.Text(Edge(top + 15) + 14, top + 15, "Who stays with Blissey", PaperSoft);
            var area = new SKRect(Edge(foot), top + 27, Pen.W, foot);
            var left = Edge(top + 27) + 2;
            var step = (Pen.W - 12 - left) / 10;
            P.Rolling(area, _freeRoll, rows * row, hit =>
            {
                for (var i = 0; i < free.Count; i++)
                {
                    var index = i;
                    var y = area.Top + i / 10 * row - _freeRoll.At;
                    if (y + row < area.Top || y > area.Bottom) continue;
                    var x = left + i % 10 * step - (y + row - area.Top) * Slant / 2;
                    P.BigIcon(free[i], x + step / 2, y + row / 2 - 1);
                    if (P._padHand && _pick == i) Pen.Corners(SKRect.Create(x + 2, y + 1, step - 4, row - 4), 10, T.Mid);
                    hit(x, y, step, row, () => { _pick = index; P.PressNow(PadButton.A); });
                }
            });
        }
    }

    // ── While you were away ────────────────────────────────────────────────

    private sealed partial class AwayWindow
    {
        public override void DrawTouch()
        {
            var at = Math.Max(_at, 0);
            var step = Math.Min(146, (Pen.W - 62) / stories.Count);
            for (var i = 0; i < stories.Count; i++)
            {
                var (index, x) = (i, 62 + i * step);
                var fill = i < at ? 1 : i == at && _at >= 0 ? Math.Clamp((Clock - _since) / (float)Stays, 0, 1) : 0;
                P.Gauge(x, 34, step - 5, fill, ParkPen.Lean);
                var faces = stories[i].Faces;
                for (var f = 0; f < Math.Min(faces.Count, step > 80 ? 2 : 1); f++) P.Icon(new SpriteLook(faces[f].Species, faces[f].Form, faces[f].Shiny), x + 22 + f * 28, 21);
                if (Kept(stories[i])) Pen.Glyph(ParkGlyph.Heart, x + step - 16, 24);
                Pen.Hit(x, 0, step, 48, () => To(index));
            }
            Pen.Air(64, 64, "While you were away", 2);
            Pen.Air(62, 84, gone);
            if (_at >= 0)
            {
                var when = stories[at].At.LocalDateTime;
                P.ToldPlate(Faces(stories[at]), stories[at].Text, when.Date == DateTime.Today ? StatusClock.Format(when) : ParkNews.Day(when, DateTime.Now), Pen.W - 360 + 26);
            }
            const float high = 64, each = 106;
            var (left, y) = (Pen.W - 336, Pen.H - high);
            var lean = high * ParkPen.Lean;
            Pen.Poly(T.Body, 0.94f, new(left + lean, y), new(Pen.W, y), new(Pen.W, Pen.H), new(left, Pen.H));
            Pen.Rect(left + lean, y, Pen.W, 1, T.Line);
            var kept = Kept(stories[at]);
            float Mid(int i, float down) => left + each * i + each / 2 + (high - down) * ParkPen.Lean;
            Pen.Icon("art_origin", Mid(0, 21), y + 21, T.Soft);
            Pen.Text(Mid(0, 44), y + 44, "Stay here", T.Text, align: SKTextAlign.Center);
            Pen.Plate(left + each + 10 * ParkPen.Lean, y + 10, 1, high - 20, P.Seam);
            Pen.Glyph(ParkGlyph.Heart, Mid(1, 21), y + 21, 2, 1, kept ? null : T.Soft);
            Pen.Text(Mid(1, 44), y + 44, kept ? "Don't keep" : "Keep", T.Text, align: SKTextAlign.Center);
            Pen.Plate(left + each * 2, y, 220, high, T.Lit);
            Pen.Icon("px_next", Mid(2, 20) + 4, y + 20, T.Ink);
            Pen.Text(Mid(2, 44) + 4, y + 44, at + 1 < stories.Count ? "Next" : "Done", T.Ink, 2, SKTextAlign.Center);
            Pen.Hit(left + lean / 2, y, each, high, () => P.PressNow(PadButton.X));
            Pen.Hit(left + each + lean / 2, y, each, high, () => P.PressNow(PadButton.Y));
            Pen.Hit(left + each * 2 + lean / 2, y, each * 2, high, () => P.PressNow(PadButton.A));
        }
    }

    // ── The week's news ────────────────────────────────────────────────────

    private sealed partial class NewsWindow
    {
        private readonly ParkRoll _roll = new(), _dayRoll = new();
        public override bool Still => true;

        private void ToDay(int day, bool kept)
        {
            if (_keptOnly == kept && (kept || _day == day)) return;
            (_keptOnly, Sel, _since, _roll.At) = (kept, 0, Clock, 0);
            if (!kept) _day = day;
            Look();
        }

        public override void DrawTouch()
        {
            P.Heading(_keptOnly ? "Kept news" : "Park news");
            // The days down the side, and what was kept under them.
            const float tab = 46;
            var foot = P.Foot;
            var side = new SKRect(0, 46, P.Side(46), foot - tab);
            void Tab(float y, string text, bool on, Action tap, Action<float, float, float, float, Action> hit)
            {
                var right = MathF.Round(P.Side(y + tab - 3)) - 10;
                Pen.Blade(-40, y, right + 40, tab - 3, new ParkBlade(On: on ? 1 : 0, Alpha: on ? 1 : 0.94f, Slope: Slant));
                Pen.Text(14, y + (tab - 3) / 2, ParkPen.Cut(text, right - 12), Pen.On(on ? 1 : 0));
                hit(0, y, right + 6, tab, tap);
            }
            P.Rolling(side, _dayRoll, _days.Count * tab, hit =>
            {
                for (var i = 0; i < _days.Count; i++)
                {
                    var index = i;
                    var y = 46 + i * tab - _dayRoll.At;
                    if (y + tab > side.Top && y < side.Bottom) Tab(y, _days[i].Day, !_keptOnly && _day == i, () => ToDay(index, false), hit);
                }
            });
            Tab(foot - tab + 3, "Kept", _keptOnly, () => ToDay(_day, true), Pen.Hit);
            var all = Shown;
            var wide = P.PageWide + 60;
            if (all.Count == 0)
            {
                var x = MathF.Round(P.Side(90)) + 4;
                Pen.Blade(x, 46, wide, 44, new ParkBlade(Slope: Slant));
                Pen.Text(x + 24, 68, _keptOnly ? "Nothing kept yet" : "A quiet week", T.Soft);
                return;
            }
            const float h = 57;
            if (P._padHand) _roll.Show(Sel * (h + 3), (Sel + 1) * (h + 3), foot - 46);
            var area = new SKRect(P.Side(foot), 46, Pen.W, foot);
            P.Rolling(area, _roll, all.Count * (h + 3) - 3, hit =>
            {
                for (var i = 0; i < all.Count; i++)
                {
                    var y = 46 + i * (h + 3) - _roll.At;
                    if (y + h < area.Top || y > area.Bottom) continue;
                    Story(all[i], i, MathF.Round(P.Side(y + h)), y, wide, h, hit);
                }
            });
            P.Grip(P.Side(foot) + wide + 14, 46, foot - 46, (foot - 46) / (all.Count * (h + 3)), _roll);
        }

        private void Story(ParkNewsItem n, int index, float x, float y, float wide, float h, Action<float, float, float, float, Action> hit)
        {
            const float heart = 52;
            Pen.Blade(x, y, wide, h, new ParkBlade(Slope: Slant));
            var faces = Faces(n, 1);
            var left = x + 14 + h * Slant / 2;
            Pen.Rect(left, y + 8, 42, 42, T.Line);
            if (faces.Count > 0 && faces[0] is { } face) Pen.Picture(face, SKRect.Create(face.Width, face.Height), left + 21, y + 29);
            else if (n.Faces.Count > 0) P.Icon(new SpriteLook(n.Faces[0].Species, n.Faces[0].Form, n.Faces[0].Shiny), left + 21, y + 27);
            else Pen.Icon(n.Mark switch { ParkNewsMark.Night => "px_hide", ParkNewsMark.Rain => "px_nature", _ => "art_park" }, left + 21, y + 29, ParkTone.Air, 2);
            var when = _keptOnly ? ParkNews.Day(n.At.LocalDateTime, DateTime.Now) : StatusClock.Format(n.At.LocalDateTime);
            var end = x + wide - heart;
            var room = end - left - 62 - ParkPen.Wide(when);
            var lines = ParkPen.Wrap(n.Text, room);
            if (lines.Count > 3) lines = [lines[0], lines[1], ParkPen.Cut(string.Join(' ', lines.Skip(2)), room)];
            for (var j = 0; j < lines.Count; j++) Pen.Text(left + 52 - j * 2, y + h / 2 + 1 - (lines.Count - 1) * 6.5f + j * 13, lines[j], T.Text);
            Pen.Text(end - 2, y + h - 12, when, T.Soft, align: SKTextAlign.Right);
            // Where it can be seen, a tap goes there.
            if (P.CanSee(n)) Pen.Icon("px_next", end - 2 - ParkPen.Wide(when) / 2, y + 18, T.Soft);
            Pen.Plate(end + 8, y + 10, 1, h - 20, P.Seam, 1, Slant);
            Pen.Glyph(ParkGlyph.Heart, end + 32, y + h / 2, 2, 1, n.Kept ? null : T.Soft);
            if (Sel == index) P.Rim(x, y, wide, h);
            hit(x + h * Slant / 2, y, wide - heart, h, () => { Sel = index; if (P.CanSee(n)) P.PressNow(PadButton.A); else Look(); });
            hit(end + 8, y, heart + 6, h, () => { Sel = index; P.PressNow(PadButton.Y); });
        }
    }

    // ── The album ──────────────────────────────────────────────────────────

    private sealed partial class AlbumWindow
    {
        private const float Pitch = 65, High = 61;
        private readonly ParkRoll _roll = new();
        private int _shown = -1;
        public override bool Still => true;

        private static float Leaf(float y) => 109 + (180 - y) * Slant;

        public override void Swiped(int way) { if (!_asking) To(Sel + way); }

        /// <summary>The photo itself, all over the screen, and the others down the left edge.</summary>
        private void BackdropTouch(SKCanvas canvas, float width, float height)
        {
            using var paint = new SKPaint { IsAntialias = false };
            var unit = MathF.Min(width / ThumbSheet, height / 360f);
            var fine = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
            void Fill(SKImage? image, SKRect at)
            {
                if (image is null) { paint.Color = T.Deep; canvas.DrawRect(at, paint); return; }
                var scale = Math.Max(at.Width / image.Width, at.Height / image.Height);
                var (w, h) = (at.Width / scale, at.Height / scale);
                paint.Color = SKColors.White;
                canvas.DrawImage(image, SKRect.Create((image.Width - w) / 2, (image.Height - h) / 2, w, h), at, fine, paint);
            }
            var q = ParkPen.Out((Clock - _slideAt) / 260f);
            if (q < 1 && _was < _photos.Count) Fill(Picture(_photos[_was], false) ?? Picture(_photos[_was], true), SKRect.Create(-_slideWay * q * width, 0, width, height));
            Fill(Picture(_photos[Sel], false) ?? Picture(_photos[Sel], true), SKRect.Create(_slideWay * (1 - q) * width, 0, width, height));
            _roll.Fit(_photos.Count * Pitch - 4 - (height / unit - 46));
            // A photo reached with « and » is brought into the column.
            if (_shown != Sel) { _shown = Sel; _roll.Show(Sel * Pitch, Sel * Pitch + High, height / unit - 46); }
            using var edge = new SKPath();
            void Leaning(float x, float y, float h, float more)
            {
                edge.Reset();
                edge.AddPoly([new(0, (y - more) * unit), new((Leaf(y - more) + x) * unit, (y - more) * unit), new((Leaf(y + h + more) + x) * unit, (y + h + more) * unit), new(0, (y + h + more) * unit)]);
            }
            canvas.Save();
            canvas.ClipRect(new SKRect(0, 44 * unit, width, height));
            for (var i = 0; i < _photos.Count; i++)
            {
                var y = 46 + i * Pitch - _roll.At;
                if (y + Pitch < 44 || y > height / unit) continue;
                Leaning(3, y, High, 2);
                paint.Color = i == Sel ? T.Lit : T.Deep;
                canvas.DrawPath(edge, paint);
                Leaning(0, y, High, 0);
                canvas.Save();
                canvas.ClipPath(edge);
                var w = Leaf(y);
                Fill(Picture(_photos[i], true), SKRect.Create(0, y * unit, w * unit, High * unit));
                if (i != Sel) { paint.Color = T.Body.WithAlpha(107); canvas.DrawRect(0, y * unit, w * unit, High * unit, paint); }
                canvas.Restore();
            }
            canvas.Restore();
            if (!_asking) return;
            paint.Color = T.Deep.WithAlpha(150);
            canvas.DrawRect(0, 0, width, height, paint);
        }

        public override void DrawTouch()
        {
            if (_photos.Count == 0)
            {
                P.Heading("Photo album");
                Pen.Air(63, 46, "No photo yet.");
                return;
            }
            Sel = Math.Clamp(Sel, 0, _photos.Count - 1);
            var photo = _photos[Sel];
            var when = photo.TakenAt.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture) + ", " + StatusClock.Format(photo.TakenAt);
            if (_asking)
            {
                P.Question("Delete this photo?", "There is no way to get it back.", "Delete it", "px_delete", () => P.PressNow(PadButton.A), "Keep it", () => P.PressNow(PadButton.B));
                return;
            }
            // A long one is written smaller rather than cut.
            var large = ParkPen.Wide(photo.Caption, 2) <= Pen.W - 210;
            Pen.Air(64, 21, large ? photo.Caption : ParkPen.Cut(photo.Caption, Pen.W - 210), large ? 2 : 1);
            Pen.Air(172, 46, when);
            Pen.Air(172, 62, _photos.Count == 1 ? "1 photo" : $"{_photos.Count} photos", c: T.Soft);
            var column = Pen.H - 46;
            P._rolls.Add((new SKRect(0, 46, Leaf(46), Pen.H), _roll, -1));
            for (var i = 0; i < _photos.Count; i++)
            {
                var index = i;
                var y = 46 + i * Pitch - _roll.At;
                var (from, to) = (Math.Max(46, y), Math.Min(Pen.H, y + High + 3));
                if (to - from > 1) Pen.Hit(0, from, Leaf(y + High / 2), to - from, () => { if (index != Sel) To(index); });
            }
            P.Grip(Leaf(Pen.H - 6) + 10, 50, column - 10, column / (_photos.Count * Pitch), _roll);
            Pen.Blade(Pen.W - 124, 8, 200, 48, new ParkBlade(Slope: Slant, Tone: Wine));
            Pen.Icon("px_delete", Pen.W - 94, 32, WineInk);
            Pen.Text(Pen.W - 76, 32, "Delete", ParkTone.Air);
            Pen.Hit(Pen.W - 122, 4, 200, 54, () => P.PressNow(PadButton.X));
            var down = Pen.H - 64;
            var send = Pen.W - (_photos.Count > 1 ? 306 : 163);
            Pen.Blade(send, down, 163, 52, new ParkBlade(Slope: Slant));
            Pen.Icon("px_send", send + 34, down + 26, T.Soft);
            Pen.Text(send + 52, down + 26, "Share", T.Text, 2);
            Pen.Hit(send + 6, down, 163, 52, () => P.PressNow(PadButton.Start));
            if (_photos.Count > 1) P.Chevrons(down, 52, () => P.PressNow(PadButton.L), () => P.PressNow(PadButton.R));
        }
    }

    // ── Treasures ──────────────────────────────────────────────────────────

    private sealed partial class TreasureWindow
    {
        private readonly ParkRoll _roll = new();
        public override bool Still => true;

        public override void DrawTouch()
        {
            // The three layers share the height there is.
            float Down(int k) => 108 + k * (Pen.H - 112) / 3;
            Ground(0, Down);
            P.Heading(_shelf ? "Keepsakes" : "Treasures");
            Pen.Air(63, 44, _shelf ? _keepsakes.Length == 1 ? "1 gift" : $"{_keepsakes.Length} gifts" : Known);
            if (_shelf) Gifts();
            else
                for (var k = 0; k < 3; k++)
                {
                    var step = (Pen.W - 20) / Layers[k].Length;
                    for (var i = 0; i < Layers[k].Length; i++)
                    {
                        var what = Layers[k][i];
                        var count = _found.GetValueOrDefault(what.Name);
                        var (x, y) = (10 + step * (i + 0.5f), (Down(k) + Down(k + 1)) / 2 - 2);
                        Thing(k, what, x, y - 6, 1, count);
                        // Everything found says its name: there is nothing to point at first.
                        if (count > 0) Pen.Air(x, y + 22, ParkPen.Cut(what.Text, step - 4), align: SKTextAlign.Center);
                        if (count > 1) Pen.Air(x + 16, y + 4, "×" + count);
                    }
                }
            var right = Pen.W;
            if (P.AimedResident is not null && !_shelf)
            {
                right -= 158;
                Pen.Card(right, 34, 200, 48, T.Lit, 1, Slant);
                Pen.Glyph(ParkGlyph.Dig, right + 30, 58, 2);
                Pen.Text(right + 48, 58, "Dig here", T.Ink, 2);
                Pen.Hit(right + 4, 32, 200, 52, () => P.PressNow(PadButton.A));
                right -= 3;
            }
            if (_keepsakes.Length == 0) return;
            var text = _shelf ? "The ground" : "Keepsakes";
            var w = ParkPen.Wide(text) + 60;
            Pen.Blade(right - w, 34, w + (right == Pen.W ? 20 : 0), 48, new ParkBlade(Slope: Slant));
            Pen.Text(right - w / 2 + 4, 58, text, T.Text, align: SKTextAlign.Center);
            Pen.Hit(right - w + 4, 32, w, 52, () => { _roll.At = 0; P.PressNow(PadButton.R); });
        }

        private void Gifts()
        {
            const float h = 40;
            var area = new SKRect(0, 92, Pen.W, P.Foot);
            if (P._padHand) _roll.Show(Sel * (h + 3), (Sel + 1) * (h + 3), area.Height);
            P.Rolling(area, _roll, _keepsakes.Length * (h + 3) - 3, _ =>
            {
                for (var i = 0; i < _keepsakes.Length; i++)
                {
                    var y = area.Top + i * (h + 3) - _roll.At;
                    if (y + h < area.Top || y > area.Bottom) continue;
                    Pen.Blade(-40, y, Pen.W - 40, h, new ParkBlade(Slope: Slant));
                    Pen.Text(24, y + h / 2, ParkPen.Cut(Sentence(_keepsakes[i].Name), Pen.W - 160), T.Text);
                    if (_keepsakes[i].Count > 1) Pen.Text(Pen.W - 96, y + h / 2, "×" + _keepsakes[i].Count, T.Soft, align: SKTextAlign.Right);
                    if (Sel == i) P.Rim(-40, y, Pen.W - 40, h);
                }
            });
            P.Grip(Pen.W - 66, area.Top, area.Height, area.Height / (_keepsakes.Length * (h + 3)), _roll);
        }
    }

    // ── Inviting ───────────────────────────────────────────────────────────

    private sealed partial class InviteWindow
    {
        private readonly ParkRoll _boxRoll = new();
        private int _rolledTo = -1;

        public override void Swiped(int way) => P.PressNow(way > 0 ? PadButton.R : PadButton.L);

        public override void DrawTouch()
        {
            P.Heading("Invite", "It stays in its box: the park only welcomes a visit.");
            var foot = P.Foot;
            if (_boxes is not { Count: > 0 } all)
            {
                var x = MathF.Round(P.Side(90));
                Pen.Blade(-40, 46, x + 390, 44, new ParkBlade(Slope: Slant));
                Pen.Text(24, 68, _boxes is null ? "Looking in the boxes…" : "No Pokémon in the Bank or an open save", T.Text);
                return;
            }
            Column(all, foot);
            var wide = 322 + (Pen.W - ThumbSheet) / 2;
            var step = (wide - 4) / 6;
            for (var r = 0; r < 5; r++)
            {
                var y = P.RowY(MathF.Round(46 + 60.5f * r));
                var h = P.RowH(58);
                var x = MathF.Round(P.Side(y + h));
                Pen.Blade(x, y, wide, h, new ParkBlade(Slope: Slant));
                for (var c = 0; c < 6; c++)
                {
                    var i = r * 6 + c;
                    if (Now![i] is not { } mon) continue;
                    var (on, left) = (i == Sel, x + 1 + c * step);
                    if (on) Pen.Plate(left, y, step, h, T.Lit, 1, Slant);
                    var (cx, cy) = (left + step / 2 + h / 2 * Slant, y + h / 2);
                    var here = Here(mon);
                    P.BigIcon(mon, cx, cy, here ? 0.38f : 1);
                    if (here) Pen.Icon("art_park", cx + 15, cy + 16, on ? T.Low : T.Soft);
                    Pen.Hit(cx - step / 2, y, step, h + 3, () => Sel = i);
                }
            }
            About(wide, foot);
            var gate = P.U(Gate.X, Gate.Y);
            if (_joined is { } j && Clock - j.At < 1700) Pen.Air(gate.X, 60, $"{j.Name} moved in", 2, SKTextAlign.Center, Math.Clamp((1700 - Clock + j.At) / 200f, 0, 1));
            else if (Chosen is { } guest && !Here(guest)) Stand(guest, gate);
        }

        private void Column(List<Box> all, float foot)
        {
            const float head = 22, box = 44;
            var tops = new float[all.Count];
            var sum = 0f;
            for (var i = 0; i < all.Count; i++)
            {
                if (i == 0 || all[i].From != all[i - 1].From) sum += head + 3;
                tops[i] = sum;
                sum += box + 3;
            }
            var area = new SKRect(0, 46, P.Side(46), Pen.H);
            _boxRoll.Fit(sum + 11 - area.Height);
            if (_rolledTo != _box) { _rolledTo = _box; _boxRoll.Show(tops[_box] - head - 3, tops[_box] + box + 14, area.Height); }
            P.Rolling(area, _boxRoll, sum + 11, hit =>
            {
                for (var i = 0; i < all.Count; i++)
                {
                    var y = area.Top + tops[i] - _boxRoll.At;
                    if (y - head - 3 > area.Bottom || y + box < area.Top) continue;
                    if (i == 0 || all[i].From != all[i - 1].From)
                    {
                        var up = y - head - 3;
                        var end = MathF.Round(P.Side(up + head)) - 10;
                        Pen.Blade(-40, up, end + 40, head, new ParkBlade(Slope: Slant, Plain: true));
                        Pen.Text(13, up + head / 2, ParkPen.Cut(all[i].From, end - 12), T.Soft);
                    }
                    var (index, on, right) = (i, i == _box, MathF.Round(P.Side(y + box)) - 10);
                    Pen.Blade(-40, y, right + 40, box, new ParkBlade(On: on ? 1 : 0, Alpha: on ? 1 : 0.94f, Slope: Slant));
                    Pen.Text(13, y + box / 2, ParkPen.Cut(all[i].Name, right - 12), Pen.On(on ? 1 : 0));
                    hit(0, y - 1, right + 6, box + 3, () => (_box, _rolledTo) = (index, index));
                }
            });
        }

        private void About(float wide, float foot)
        {
            var (y, h) = (foot - 130, 76f);
            var count = P._scene.Residents.Count;
            if (Chosen is { } mon)
            {
                var x = MathF.Round(P.Side(y + h)) + wide + 8;
                float Q(float at) => x + (y + h - at) * Slant + 14;
                Pen.Blade(x, y, Pen.W, h, new ParkBlade(Slope: Slant));
                var name = ParkPen.Cut(mon.Name, Pen.W - Q(y + 17) - 90, 2);
                Pen.Text(Q(y + 17), y + 17, name, T.Text, 2);
                var after = Q(y + 17) + ParkPen.Wide(name, 2) + 9;
                Pen.Text(after, y + 19, ParkPen.Cut(mon.Source, Pen.W - after - 6), T.Soft);
                List<(string Name, string Value)> facts = [];
                if (P._park.NatureOf(mon) is { } nature) facts.Add(("Nature", P._park.NatureName(nature)));
                facts.Add(("Species", P._park.SpeciesName(mon.Species)));
                if (mon.GameName.Length > 0) facts.Add(("Comes from", mon.GameName.Replace("Gen ", "Generation ")));
                if (mon.Origin.Length > 0) facts.Add(("Game", mon.Origin));
                var second = 12 + facts.Skip(2).Select(f => ParkPen.Wide(f.Name)).DefaultIfEmpty().Max();
                var first = 12 + facts.Take(2).Max(f => ParkPen.Wide(f.Name));
                var room = Math.Clamp(first + 14 + facts.Take(2).Max(f => ParkPen.Wide(f.Value)), 148, 186);
                for (var i = 0; i < Math.Min(4, facts.Count); i++)
                {
                    var at = y + 42 + i % 2 * 18;
                    var left = Q(at) + (i > 1 ? room : 0);
                    var value = left + (i > 1 ? second : first);
                    Pen.Text(left, at, facts[i].Name, T.Soft);
                    Pen.Text(value, at, ParkPen.Cut(facts[i].Value, i > 1 ? Pen.W - value - 4 : room - 6 - first), T.Text);
                }
            }
            (y, h) = (foot - 51, 52);
            var able = Chosen is { } one && !Here(one);
            var from = MathF.Round(P.Side(y + h)) + wide + 8;
            var go = Pen.W - 178;
            Pen.Blade(from, y, go - 3 - from, h, new ParkBlade(Slope: Slant));
            Pen.Text(from + 14 + 34 * Slant, y + 18, $"{count} of {PokeparkService.MaximumResidents} in the park", T.Text);
            P.Gauge(from + 14 + 10 * Slant, y + 33, go - 42 - from, count / (float)PokeparkService.MaximumResidents, h: 6);
            if (able)
            {
                Pen.Card(go, y, 220, h, T.Lit, 1, Slant);
                Pen.Text(go + 98, y + 26, "Invite", T.Ink, 2, SKTextAlign.Center);
                Pen.Hit(go + 4, y, 220, h, () => P.PressNow(PadButton.A));
            }
            else
            {
                Pen.Blade(go, y, 220, h, new ParkBlade(Slope: Slant));
                if (Chosen is not null) Pen.Text(go + 95, y + 26, "Already here", T.Soft, align: SKTextAlign.Center);
            }
        }
    }

    // ── The real weather ───────────────────────────────────────────────────

    private sealed partial class TownWindow
    {
        private readonly ParkRoll _roll = new();
        public override bool Still => true;

        public override void DrawTouch()
        {
            P.Heading("Real weather");
            const float h = 48;
            var wide = Pen.W - 300;
            float End(float y) => wide + (P.Foot - y) * Slant;
            void Act(int index) { if (_busy) return; Sel = index; P.PressNow(PadButton.A); }
            Pen.Card(-40, 46, End(46 + h) + 40, h, Paper, 1, Slant);
            Pen.Icon("art_search", 26, 70, PaperSoft);
            Pen.Text(44, 70, _busy ? "Searching…" : _typed.Length > 0 ? ParkPen.Cut(_typed, wide - 150) : "Search for a town", _typed.Length > 0 ? PaperInk : PaperSoft);
            if (_places.Count > 1) Pen.Text(End(70) - 16, 70, $"{_places.Count} towns", PaperSoft, align: SKTextAlign.Right);
            if (Sel == 0) P.Rim(-40, 46, End(46 + h) + 40, h);
            Pen.Hit(0, 44, End(46 + h), h + 3, () => Act(0));
            var kept = P._weather.Place;
            var area = new SKRect(0, 97, Pen.W, P.Foot - 20);
            var count = 1 + _places.Count;
            if (P._padHand && Sel > 0) _roll.Show((Sel - 1) * (h + 3), Sel * (h + 3), area.Height);
            P.Rolling(area, _roll, count * (h + 3) - 3, hit =>
            {
                for (var i = 0; i < count; i++)
                {
                    var (index, y) = (i + 1, area.Top + i * (h + 3) - _roll.At);
                    if (y + h < area.Top || y > area.Bottom) continue;
                    var place = i == 0 ? null : _places[i - 1];
                    var on = place is not null && kept is not null && place.Coordinates == kept.Coordinates;
                    var right = End(y + h);
                    Pen.Blade(-40, y, right + 40, h, new ParkBlade(On: on ? 1 : 0, Alpha: on ? 1 : 0.94f, Slope: Slant));
                    var soft = on ? T.Low : T.Soft;
                    Pen.Icon(i == 0 ? "px_refresh" : "art_origin", 26, y + h / 2, soft);
                    Pen.Text(46, y + 16, ParkPen.Cut(place is null ? "This device" : _labels[i - 1], right - 56), Pen.On(on ? 1 : 0));
                    Pen.Text(45, y + 33, place is null ? "About a kilometer" : ParkPen.Cut(string.Join("  ·  ", new[] { place.District, place.Population is long people and > 0 ? $"{people:N0} people" : null, place.Coordinates }.Where(s => !string.IsNullOrEmpty(s))), right - 56), soft);
                    if (Sel == index) P.Rim(-40, y, right + 40, h);
                    hit(0, y, right, h + 3, () => Act(index));
                }
            });
            P.Grip(End(area.Bottom) + 12, area.Top, area.Height, area.Height / (count * (h + 3)), _roll);
            Pen.Air(16, P.Foot - 4, "Only the town is sent, to Open-Meteo");
        }
    }

    // ── How to play, and the credits ───────────────────────────────────────

    private sealed partial class HelpWindow
    {
        public override bool Still => true;

        public override void DrawTouch()
        {
            P.Heading("How to play");
            var rows = (Lessons.Length + 1) / 2;
            var (pitch, wide) = ((P.Foot - 46) / rows, (Pen.W - 70) / 2);
            for (var i = 0; i < Lessons.Length; i++)
            {
                var index = i;
                var (y, h) = (MathF.Round(46 + i % rows * pitch), MathF.Floor(pitch) - 3);
                var x = (i < rows ? 0 : wide + 3) + (P.Foot - y - h) * Slant;
                var left = i < rows ? -40 : x;
                Pen.Blade(left, y, x + wide - left, h, new ParkBlade(Slope: Slant));
                Pen.Text(x + 24, y + h / 2, Lessons[i].Name, T.Text);
                if (Sel == i) P.Rim(left, y, x + wide - left, h);
                Pen.Hit(Math.Max(0, x), y - 1, wide, pitch, () => { Sel = index; P.PressNow(PadButton.A); });
            }
        }
    }

    private sealed partial class CreditsWindow
    {
        private readonly ParkRoll _slide = new();

        public override void DrawTouch()
        {
            // The finger takes the roll over; left alone, it goes on by itself.
            if (P._downRoll?.Roll == _slide || P._gliding == _slide) (_roll, _held) = (_slide.At, true);
            _slide.Max = 100_000;
            _slide.At = _roll;
            P._rolls.Add((new SKRect(Pen.W - 340, 0, Pen.W, Pen.H), _slide, -1));
            Draw();
        }
    }
}
