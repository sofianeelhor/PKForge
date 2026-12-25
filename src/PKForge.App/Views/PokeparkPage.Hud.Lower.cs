using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The lower screen: the park around what the top one shows, or everything about the one you are with.</summary>
public sealed partial class PokeparkPage
{
    private readonly ParkPen _low = new();
    private ParkCamera _lowCamera;
    private bool _lowMap;
    private long _lowAt = -1000;
    private const float LowWide = 413;
    // The map moves with the park, thirty pictures a second; a page only when something on it changes.
    private const int MapEvery = 33, PageEvery = 100;

    private void OpenLower()
    {
        if (IPlatformApplication.Current?.Services.GetService<PokeparkJournalState>() is not { } journal) return;
        journal.Painter = PaintLower;
        journal.Tapped = TapLower;
    }

    private void CloseLower()
    {
        if (IPlatformApplication.Current?.Services.GetService<PokeparkJournalState>() is not { } journal) return;
        journal.Painter = null;
        journal.Tapped = null;
    }

    private void StepLower(long now)
    {
        // Without the GPU a whole map costs too much to redraw that often.
        var every = _lowMap && ParkCanvas.UsesGpu && MotionSetting.Decorative ? MapEvery : PageEvery;
        // As a screensaver, no faster than the park above it.
        if (_asleep) every = Math.Max(every, ParkScreensaver.FrameStride(true, false, (int)MotionSetting.Level) * 1000 / 60);
        if (now - _lowAt < every - 4) return;
        _lowAt = now;
        IPlatformApplication.Current?.Services.GetService<PokeparkJournalState>()?.Repaint();
    }

    private void PaintLower(SKCanvas canvas, int width, int height)
    {
        if (!_active || width <= 0) return;
        var asked = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (_renderGate)
        {
            using var timed = new Timed(_lowTimes, asked);
            var near = _lowerId ?? (_mode is ParkMode.Rose or ParkMode.Games or ParkMode.About or ParkMode.Carry or ParkMode.Brush or ParkMode.Spar ? _aim : null);
            var mon = near is null ? null : _scene.Residents.FirstOrDefault(r => r.Id == near);
            _lowMap = false;
            if (_window is null && mon is null || _window is not null && _lowerId is null && !_window.OwnLower)
            {
                _lowMap = true;
                DrawLowMap(canvas, width, height);
            }
            _low.Begin(canvas, width, height, Clock, LowWide);
            try
            {
                if (_lowMap) DrawLowMarks();
                else if (_window is not { } window || !window.DrawLower(_low))
                    if (mon is not null) DrawLowMon(mon);
            }
            finally { _low.End(); }
        }
    }

    private void TapLower(SKPoint at)
    {
        lock (_renderGate)
        {
            _lastInput = Clock;
            foreach (var (area, tap) in _low.Cloth.Hits.AsEnumerable().Reverse())
                if (area.Contains(at)) { Heard(tap, true); _canvas.InvalidateSurface(); return; }
            if (!_lowMap || _mode is not (ParkMode.Explore or ParkMode.Watch or ParkMode.Photo or ParkMode.Carry)) return;
            var p = _lowCamera.ToMap(at.X, at.Y);
            var who = _scene.Life.Actors.Where(Outside).Select(a => (a.Resident.Id, Far: MathF.Pow(a.X - p.X, 2) + MathF.Pow(a.Y - 11 - p.Y, 2)))
                .Where(a => a.Far < 20 * 20).OrderBy(a => a.Far).Select(a => a.Id).FirstOrDefault();
            if (_mode == ParkMode.Watch) Go(ParkMode.Explore);
            if (who is not null && (_mode != ParkMode.Carry || !ParkLife.IsVisitor(who))) Aim(who, true);
            else _scene.Viewport.FlyTo(p.X, p.Y);
        }
        _canvas.InvalidateSurface();
    }

    // Diagnostic builds: how long each screen waits for the other and draws, every five seconds, to read with adb logcat.
    private sealed class Times { public int Frames; public double Wait, WaitMax, Draw, DrawMax; }
    private readonly Times _topTimes = new(), _lowTimes = new();
    private long _timesAt;

    private readonly struct Timed : IDisposable
    {
        private readonly Times _to;
        private readonly long _at;
        public Timed(Times to, long asked)
        {
            (_to, _at) = (to, System.Diagnostics.Stopwatch.GetTimestamp());
            var wait = System.Diagnostics.Stopwatch.GetElapsedTime(asked, _at).TotalMilliseconds;
            to.Wait += wait; to.WaitMax = Math.Max(to.WaitMax, wait);
        }
        public void Dispose()
        {
            var spent = System.Diagnostics.Stopwatch.GetElapsedTime(_at).TotalMilliseconds;
            _to.Frames++; _to.Draw += spent; _to.DrawMax = Math.Max(_to.DrawMax, spent);
        }
    }

    [System.Diagnostics.Conditional("DEBUG"), System.Diagnostics.Conditional("DIAGNOSTIC")]
    private void TraceScreens(long now)
    {
        if (now - _timesAt < 5000) return;
        var seconds = (now - _timesAt) / 1000.0;
        _timesAt = now;
        static string Of(string name, Times t, double seconds)
        {
            var n = Math.Max(1, t.Frames);
            var line = $"{name} {t.Frames / seconds:0} fps wait {t.Wait / n:0.0}/{t.WaitMax:0.0} draw {t.Draw / n:0.0}/{t.DrawMax:0.0}";
            (t.Frames, t.Wait, t.WaitMax, t.Draw, t.DrawMax) = (0, 0, 0, 0, 0);
            return line;
        }
        PerfTrace.Park($"screens (avg/max ms): {Of("top", _topTimes, seconds)} · {Of("lower", _lowTimes, seconds)}");
    }

    // ── The park around you ────────────────────────────────────────────────

    private void DrawLowMap(SKCanvas canvas, int width, int height)
    {
        var scale = Math.Max(1, (int)MathF.Round(width / 620f));
        var (w, h) = (width / (float)scale, height / (float)scale);
        var map = ParkMap.Park;
        var viewport = _scene.Viewport;
        var (left, top) = (Math.Clamp(viewport.CenterX - w / 2, 0, Math.Max(0, map.Width - w)), Math.Clamp(viewport.CenterY - h / 2, 0, Math.Max(0, map.Height - h)));
        _lowCamera = new ParkCamera(scale, MathF.Round(left), MathF.Round(top));
        _scene.DrawMap(canvas, width, height, _lowCamera, Clock);
    }

    private void DrawLowMarks()
    {
        var unit = Math.Max(0.1f, _low.Cloth.Unit);
        SKPoint At(float x, float y) => new((x - _lowCamera.Left) * _lowCamera.Scale / unit, (y - _lowCamera.Top) * _lowCamera.Scale / unit);
        var (from, to) = (_scene.Camera.ToMap(0, 0), _scene.Camera.ToMap(_canvas.CanvasSize.Width, _canvas.CanvasSize.Height));
        var (a, b) = (At(from.X, from.Y), At(to.X, to.Y));
        if (_canvas.CanvasSize.Width > 0) _low.Corners(new SKRect(a.X, a.Y, b.X, b.Y), 12, ParkTone.Air);
        // The one just pointed at is named; the others with something going on are told by their emote.
        if (HandShown && Aimed is { } who && Outside(who))
        {
            var at = At(who.X, who.Y);
            var name = ParkPen.Cut(who.Resident.Name, 150);
            var w = ParkPen.Wide(name);
            if (at.X > -20 && at.X < _low.W + 20 && at.Y > -20 && at.Y < _low.H + 10)
            {
                _low.Air(Math.Clamp(at.X - w / 2, 4, _low.W - 4 - w), at.Y + 11, name);
            }
        }
        var goals = Goals();
        if (goals.Goals.Count == 0 || _scene.Residents.Count == 0) return;
        var next = Math.Max(0, Enumerable.Range(0, goals.Goals.Count).FirstOrDefault(i => !goals.Done(i), 0));
        var goal = goals.Goals[next];
        var text = goals.AllDone ? "All of today's goals are done" : goal.Text;
        var wide = ParkPen.Wide(text) + (goals.AllDone ? 34 : 70);
        _low.Blade(-12, _low.H - 34, wide, 22, new ParkBlade(Fill: goals.AllDone ? 1 : goals.Progress[next] / (float)goal.Count));
        _low.Text(12, _low.H - 23, text, _low.T.Text, shade: _low.T.Halo, outline: true);
        if (!goals.AllDone) _low.Text(wide - 14, _low.H - 23, $"{goals.Progress[next]}/{goal.Count}", _low.T.Text, align: SKTextAlign.Right, shade: _low.T.Halo, outline: true);
    }

    // ── The one you are with ───────────────────────────────────────────────

    private static void LowerGround(ParkPen pen)
    {
        pen.Rect(0, 0, pen.W, pen.H, pen.T.Deep);
        for (var x = 0f; x < pen.W; x += 16) pen.Rect(x, 0, 1, pen.H, pen.T.Line, 0.16f);
        for (var y = 0f; y < pen.H; y += 16) pen.Rect(0, y, pen.W, 1, pen.T.Line, 0.16f);
    }

    private void LowerIcon(ParkPen pen, ParkPokemon mon, float x, float y, float k, float a = 1)
    {
        var look = new SpriteLook(mon.Species, mon.Form, mon.Shiny);
        if (!_sprites.TryGetShowdownIcon(look, static () => { }, out var sheet, out var cell)) return;
        if (sheet is not null) pen.Picture(SpriteImages.Of(sheet), cell, x, y, k, a: a);
        else if (_sprites.GetSprite(look) is not { } own) _sprites.Warm(look, static () => { });
        else pen.Picture(SpriteImages.Of(own), SKRect.Create(own.Width, own.Height), x, y, MathF.Max(1, MathF.Floor(k * 30f / own.Height)), a: a);
    }

    private void DrawLowMon(ParkPokemon mon)
    {
        LowerGround(_low);
        if (_scene.Life[mon.Id] is not { } a) return;
        var t = _low.T;
        var care = a.Care;
        var face = Portrait(mon.Id, ParkLife.PortraitFor(a.Mood)) ?? Portrait(mon.Id, "Normal");
        _low.Rect(0, 14, 98, 84, Paper);
        _low.Rect(15, 16, 80, 80, PaperInk);
        _low.Rect(0, 16, 15, 80, t.Mid);
        if (face is not null) _low.Picture(face, SKRect.Create(face.Width, face.Height), 55, 56, 2);
        var p = ParkPen.Wide(mon.Name, 2) > _low.W - 130 ? 1 : 2;
        _low.Text(112, 28, ParkPen.Cut(mon.Name, _low.W - 124, p), t.Text, p);
        if (mon.Shiny) _low.Glyph(ParkGlyph.Spark, 124 + ParkPen.Wide(mon.Name, p), 28, 1);
        _low.Hearts(114, 53, care.Hearts());
        _low.Text(112, 74, a.Mood, t.Soft);
        _low.Text(112, 90, ParkPen.Cut(ActivityOf(mon), _low.W - 122), t.Text);
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = (i % 2 == 0 ? 12f : MathF.Round(_low.W / 2) + 6, 112 + i / 2 * 27f);
            _low.Blade(x, y, MathF.Round(_low.W / 2) - 28, 22, new ParkBlade(Fill: care.Get(Needs[i]) / 100, Pattern: Needs[i]));
            _low.Glyph(ParkGlyph.Of(Needs[i]), x + 18, y + 11);
            _low.Text(x + 32, y + 11, NeedNames[i], t.Text, shade: t.Halo, outline: true);
        }
        var personality = Personality(mon);
        var top = 178f;
        void Line(string label, string text, int most = 1)
        {
            _low.Text(14, top, label, t.Soft);
            var lines = ParkPen.Wrap(text, _low.W - 112);
            for (var i = 0; i < Math.Min(most, lines.Count); i++)
                _low.Text(100, top + i * 14, i == most - 1 && lines.Count > most ? ParkPen.Cut(lines[i] + " " + lines[i + 1], _low.W - 112) : lines[i], t.Text);
            top += 2 + 15 * Math.Clamp(lines.Count, 1, most);
        }
        Line("Likes", Sentence(personality.Likes));
        Line("Taste", Sentence(ParkTaste.Describe(NatureOf(mon), care.TasteKnown)));
        Line("Bonds", Sentence(BondsOf(mon)));
        Line("Remembers", MemoryOf(mon, personality.Story), 2);
        top = Math.Max(top, 256);
        _low.Rect(0, top - 6, _low.W, 1, t.Line, 0.5f);
        foreach (var item in _log)
        {
            if (top + 30 > _low.H) break;
            if (item.Faces.Count > 0) { var f = item.Faces[0]; LowerIcon(_low, new ParkPokemon("", f.Species, f.Form, f.Shiny, "", ""), 28, top + 13, 1); }
            var when = StatusClock.Format(item.At.LocalDateTime);
            _low.Text(56, top + 15, ParkPen.Cut(item.Text, _low.W - 74 - ParkPen.Wide(when)), t.Text);
            _low.Text(_low.W - 11, top + 15, when, t.Soft, align: SKTextAlign.Right);
            top += 32;
        }
    }
}
