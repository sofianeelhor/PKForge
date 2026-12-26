using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The park played with the fingers alone: the same life, the same actions, on a sheet 800 units wide made for the
/// thumbs. A finger on the ground moves the park, a tap acts at once, and everything a key does has its own plate.
/// </summary>
public sealed partial class PokeparkPage
{
    private const float ThumbSheet = 800, Slant = 0.176f;
    private static readonly SKColor Wine = new(92, 24, 40), WineInk = new(255, 190, 184);

    /// <summary>The pieces on screen are the ones made for the fingers.</summary>
    private bool _thumbs = TouchMode.On;
    /// <summary>A pad was used last: what it is on is rimmed. A finger puts the rim away.</summary>
    private bool _padHand;

    // The style can change under an open park (Settings, or a test build): it is laid out again at the next frame.
    private void AskThumbs()
    {
        if (_thumbs == TouchMode.On) return;
        _thumbs = TouchMode.On;
        _pen.Margin = 0;
        DropSheet();
        _rolls.Clear();
        _pen.Cloth.Hits.Clear();
        (_finger, _pinching, _heldBerry) = (null, false, null);
        if (_mode == ParkMode.Map) Shut();
        else if (_thumbs && _mode == ParkMode.Park && _page is null) OpenPark(PageResidents);
    }

    /// <summary>Where the one spoken with stands: in reach of the right thumb, or beside its page.</summary>
    private SKPoint ThumbShift => _window is { } w ? w.Shift ?? SKPoint.Empty : _mode switch
    {
        ParkMode.Rose or ParkMode.Games => new(0.2f, 0), ParkMode.About => new(-0.215f, 0), _ => SKPoint.Empty,
    };

    // ── The sheet, kept while nothing on it moves ──────────────────────────

    private readonly record struct SheetKey(ParkMode Mode, string? Page, object? Window, object? Cursor, long ModeAt, object Folk, bool Bare, int Width, int Height, bool Pixel, int Theme, bool Pad, bool Teach);
    private SheetKey _sheetKey;
    private SKPicture? _sheet;
    private long _sheetAt, _sheetUntil;
    private const long SheetStays = 300;

    private void DropSheet() { _sheet?.Dispose(); _sheet = null; }

    private void PaintThumbs(SKCanvas canvas, int width, int height, long now)
    {
        var key = new SheetKey(_mode, _page, _window, MenuCursor, _modeAt, _scene.Residents, _asleep || _menuOpen, width, height, PixelArt.On, ColorTheme.Version, _padHand, _lesson is not null);
        if (key != _sheetKey) (_sheetKey, _sheetUntil) = (key, now + 400);
        if (now < _sheetUntil || ThumbsLive(now))
        {
            DropSheet();
            LayThumbs(canvas, width, height, now);
            return;
        }
        if (_sheet is null || now - _sheetAt > SheetStays || now < _sheetAt)
        {
            using var recorder = new SKPictureRecorder();
            LayThumbs(recorder.BeginRecording(SKRect.Create(width, height)), width, height, now);
            DropSheet();
            (_sheet, _sheetAt) = (recorder.EndRecording(), now);
        }
        canvas.DrawPicture(_sheet);
    }

    // The two plates that lean on the screen's sides go on beside a phone's camera: how solid, and how high.
    private float? _backStands;
    private (float Solid, float Top)? _cornerStands;

    private void CarryOnPlates(SKCanvas canvas, int left, int width, int right)
    {
        if (left + right == 0) return;
        var unit = _pen.Cloth.Unit;
        using var ink = new SKPaint { IsAntialias = false };
        if (left > 0 && _backStands is { } back)
        {
            ink.Color = _pen.T.Body.WithAlpha((byte)(255 * back));
            canvas.DrawRect(new SKRect(-left, 0, 0, MathF.Round(38 * unit)), ink);
            ink.Color = _pen.T.Line;
            canvas.DrawRect(new SKRect(-left, MathF.Round(38 * unit), 0, MathF.Round(39 * unit)), ink);
        }
        if (right > 0 && _cornerStands is { } corner)
        {
            ink.Color = _pen.T.Body.WithAlpha((byte)(255 * corner.Solid));
            canvas.DrawRect(new SKRect(width, MathF.Round(corner.Top * unit), width + right, _pen.H * unit), ink);
            ink.Color = _pen.T.Line;
            canvas.DrawRect(new SKRect(width, MathF.Round(corner.Top * unit), width + right, MathF.Round((corner.Top + 1) * unit)), ink);
        }
    }

    private void LayThumbs(SKCanvas canvas, int width, int height, long now)
    {
        _rolls.Clear();
        (_backStands, _cornerStands) = (null, null);
        _pen.Begin(canvas, width, height, now, ThumbSheet);
        _pen.Margin = 46;
        try { if (_asleep) DrawAsleep(); else if (!_menuOpen) DrawThumbs(); }
        finally { _pen.End(); }
    }

    /// <summary>Whether something on the sheet moves, or follows a Pokémon that does.</summary>
    private bool ThumbsLive(long now) => _pen.Moving || HudMoves || _words is not null || _notes.Count > 0 || _tell is not null || _goalShown is not null
        || _lesson is not null || _gliding is not null || _newFriend is not null || now - _titleAt < 3000 || now - _whyAt < 1600
        || _mode switch
        {
            ParkMode.Explore => _called is { } call && now - call.At < 1100 || _padHand && HandShown || Doing,
            ParkMode.About or ParkMode.Photo or ParkMode.Park => false,
            ParkMode.Window => _window?.Still != true,
            _ => true,
        };

    /// <summary>Someone in view has just begun something, told over its head.</summary>
    private bool Doing
    {
        get
        {
            if (!_scene.ShowCaptions) return false;
            var now = _scene.Life.Now;
            return _scene.Life.Actors.Any(a => a.Caption is not null && now - a.CaptionSince is >= 0 and < DoingFor + 100);
        }
    }

    private void DrawThumbs()
    {
        DrawNotes();
        DrawTitle();
        switch (_mode)
        {
            case ParkMode.Explore: ThumbExplore(); break;
            case ParkMode.Rose or ParkMode.Games: ThumbRoseMode(); break;
            case ParkMode.Carry: ThumbCarry(); break;
            case ParkMode.Throw: DrawThrow(); break;
            case ParkMode.Race: DrawRace(); break;
            case ParkMode.Hide: DrawHide(); break;
            case ParkMode.Brush: DrawBrush(); break;
            case ParkMode.Spar: DrawSpar(); break;
            case ParkMode.About: ThumbAbout(); break;
            case ParkMode.Photo: ThumbPhoto(); break;
            case ParkMode.Watch: DrawWatch(); break;
            case ParkMode.Park: ThumbPark(); break;
            case ParkMode.Map: ThumbMap(); break;
            case ParkMode.Window: DrawNewFriend(); _window?.DrawTouch(); break;
        }
        DrawTells();
        DrawFlyers();
        DrawRises();
        if (_mode != ParkMode.Window) DrawNewFriend();
        DrawWords();
        if (_mode != ParkMode.Watch) BackPlate(_mode == ParkMode.Explore ? 0.8f : 0.94f);
        ThumbLesson();
        ThumbWhy();
    }

    // ── What everything is made of ─────────────────────────────────────────

    /// <summary>The line the pages stand on.</summary>
    private float Foot => _pen.H - 14;
    /// <summary>The leaning edge between the left column and the page, at this height.</summary>
    private float Side(float y) => 94 + (Foot - y) * Slant;
    // The pages are drawn for a sheet 360 high: on a taller one their rows share what it gains.
    private float RowY(float y) => MathF.Round(46 + (y - 46) * (Foot - 46) / 300);
    private float RowH(float h) => MathF.Round((h + 3) * (Foot - 46) / 300) - 3;
    private SKColor Seam => GiftInk.Mix(_pen.T.Line, _pen.T.Body, 0.3f);

    private sealed record Thumb(string Text, Action Tap, string? Icon = null, ParkGlyph? Glyph = null);

    private void BackPlate(float a)
    {
        if (_lesson is not null || _window is EvolveWindow) return;
        var t = _pen.T;
        _backStands = a;
        _pen.Poly(t.Body, a, new(0, 0), new(50, 0), new(44, 38), new(0, 38));
        _pen.Rect(0, 38, 44, 1, t.Line);
        _pen.Poly(t.Text, 1, new(12, 19), new(22, 9), new(22, 15), new(33, 15), new(33, 23), new(22, 23), new(22, 29));
        _pen.Hit(0, 0, 60, 45, () => PressNow(PadButton.B));
    }

    private void Heading(string text, string? beside = null)
    {
        _pen.Air(64, 21, text, 2);
        if (beside is not null) _pen.Air(76 + ParkPen.Wide(text, 2), 24, beside);
    }

    /// <summary>The bottom right corner: what the right thumb does most.</summary>
    private void Corner(float a, params ReadOnlySpan<Thumb> all)
    {
        const float wide = 57, high = 52;
        var t = _pen.T;
        var (x, y) = (_pen.W - wide * all.Length - 9, _pen.H - high);
        _cornerStands = (a, y);
        _pen.Poly(t.Body, a, new(x - 5 + high * ParkPen.Lean, y), new(_pen.W, y), new(_pen.W, _pen.H), new(x - 5, _pen.H));
        _pen.Rect(x - 5 + high * ParkPen.Lean, y, _pen.W, 1, t.Line);
        for (var i = 0; i < all.Length; i++)
        {
            var left = x + wide * i;
            float Mid(float down) => left + 27.5f + (high - down) * ParkPen.Lean;
            if (i > 0) _pen.Plate(left + 10 * ParkPen.Lean, y + 10, 1, high - 20, Seam);
            if (all[i].Glyph is { } glyph) _pen.Glyph(glyph, Mid(16), y + 16);
            else if (all[i].Icon is { } icon) _pen.Icon(icon, Mid(17), y + 17, t.Soft);
            _pen.Text(Mid(37), y + 37, all[i].Text, t.Text, align: SKTextAlign.Center);
            _pen.Hit(left + 8, y - 2, i == all.Length - 1 ? _pen.W : wide, high + 2, all[i].Tap);
        }
    }

    /// <summary>The thing to do here, iced, under the right thumb; what else can be done on its left.</summary>
    private void Answers(params ReadOnlySpan<Thumb> all)
    {
        const float high = 52;
        var (t, y, edge) = (_pen.T, _pen.H - 65, _pen.W);
        for (var i = 0; i < all.Length; i++)
        {
            var wide = MathF.Round(Math.Max(i == 0 ? 178 : 110, ParkPen.Wide(all[i].Text, 2) + (all[i].Icon is null ? 56 : 76)));
            var x = edge - wide;
            if (i == 0) { _pen.Card(x, y, wide + 20, high, t.Lit, 1, Slant); }
            else _pen.Blade(x, y, wide, high, new ParkBlade(Slope: Slant));
            var ink = i == 0 ? t.Ink : t.Text;
            var mid = x + wide / 2 + high * Slant / 2;
            if (all[i].Icon is { } icon)
            {
                var text = ParkPen.Wide(all[i].Text, 2);
                _pen.Icon(icon, mid - text / 2 - 4, y + 26, i == 0 ? t.Ink : t.Soft);
                _pen.Text(mid + 10, y + 25, all[i].Text, ink, 2, SKTextAlign.Center);
            }
            else _pen.Text(mid, y + 25, all[i].Text, ink, 2, SKTextAlign.Center);
            _pen.Hit(x + 4, y, wide, high, all[i].Tap);
            edge = x - 3;
        }
    }

    /// <summary>The keys of a page as plates: the first is what one came to do. Back has its own place, and a key that only moves the cursor has nothing to press.</summary>
    private void ThumbKeys(IReadOnlyList<ParkKey> keys)
    {
        Thumb[] all = [.. keys.Where(k => k.Tap is not null && (k.Glyphs[0] != KeyB || _window is EvolveWindow)).Select(k => new Thumb(k.Text, k.Tap!))];
        if (_lesson is null && all.Length > 0) Answers(all);
    }

    /// <summary>A plate in the right thumb's column, from a height above the page's foot.</summary>
    private void RightPlate(float y, string icon, string text, string? value, Action tap, bool red = false, bool on = false, bool pad = false)
    {
        const float high = 52;
        var t = _pen.T;
        var x = MathF.Round(_pen.W - 168 + (Foot - y - high) * Slant) - (red ? 28 : 0);
        _pen.Blade(x, y, _pen.W, high, new ParkBlade(On: on ? 1 : 0, Alpha: on ? 1 : 0.94f, Slope: Slant, Tone: red ? Wine : null));
        var ink = red ? ParkTone.Air : _pen.On(on ? 1 : 0);
        _pen.Icon(icon, x + 28, y + 26, red ? WineInk : on ? t.Low : t.Soft);
        _pen.Text(x + 45, y + (value is null ? 26 : 18), text, ink);
        if (value is not null) _pen.Text(x + 43, y + 35, ParkPen.Cut(value, _pen.W - x - 47), on ? t.Low : t.Soft);
        if (pad) Rim(x, y, _pen.W - x + 10, high);
        _pen.Hit(x + 2, y, _pen.W - x, high, tap);
    }

    /// <summary>Where the pad's cursor is; nothing while the fingers play.</summary>
    private void Rim(float x, float y, float w, float h, float slope = Slant)
    {
        if (!_padHand) return;
        var c = _pen.T.Lit;
        _pen.Plate(x + (h - 2) * slope, y, w, 2, c, 1, slope);
        _pen.Plate(x, y + h - 2, w, 2, c, 1, slope);
        _pen.Plate(x, y, 2, h, c, 1, slope);
        _pen.Plate(x + w - 2, y, 2, h, c, 1, slope);
    }

    /// <summary>One setting: its name, and all its values in reach.</summary>
    private void Setting(float x, float y, float w, float h, string icon, string title, IReadOnlyList<string> values, int chosen, Action<int> pick, bool pad = false)
    {
        var t = _pen.T;
        _pen.Blade(x, y, w, h, new ParkBlade(Slope: Slant));
        float Q(float down) => x + (h - down) * Slant;
        _pen.Icon(icon, Q(13) + 18, y + 13, t.Soft);
        _pen.Text(Q(13) + 32, y + 13, title, t.Soft);
        var (top, high, cell) = (y + 23, h - 23, w / values.Count);
        _pen.Rect(Q(23), top, w, 1, GiftInk.Mix(t.Line, t.Body, 0.45f));
        for (var i = 0; i < values.Count; i++)
        {
            var (index, left) = (i, MathF.Round(x + cell * i));
            if (i == chosen) _pen.Plate(left, top, MathF.Round(x + cell * (i + 1)) - left, high, t.Lit, 1, Slant);
            else if (i > 0 && i - 1 != chosen) _pen.Plate(left + 10 * Slant, top + 10, 1, high - 20, Seam);
            var mid = left + cell / 2 + high * Slant / 2;
            _pen.Text(mid, top + high / 2 + 1, values[i], i == chosen ? t.Ink : t.Text, align: SKTextAlign.Center);
            _pen.Hit(mid - cell / 2, top, cell, high, () => pick(index));
        }
        if (pad) Rim(x, y, w, h);
    }

    /// <summary>On or off: the row is touched anywhere, its chip says which.</summary>
    private void Switch(float x, float y, float w, float h, string icon, string title, bool on, Action tap, bool pad = false)
    {
        var t = _pen.T;
        _pen.Blade(x, y, w, h, new ParkBlade(Slope: Slant));
        var (mid, left) = (y + h / 2, x + h / 2 * Slant);
        _pen.Icon(icon, left + 20, mid, t.Soft);
        _pen.Text(left + 36, mid, title, t.Text);
        const float wide = 46, high = 24;
        var (cx, cy) = (x + w - 60, MathF.Round(mid - high / 2));
        _pen.Plate(cx, cy, wide, high, on ? t.Lit : t.Soft, 1, Slant);
        if (!on) _pen.Plate(cx + 1.2f, cy + 1, wide - 2, high - 2, t.Body, 1, Slant);
        _pen.Text(cx + wide / 2 + high * Slant / 2, mid, on ? "On" : "Off", on ? t.Ink : t.Soft, align: SKTextAlign.Center);
        if (pad) Rim(x, y, w, h);
        _pen.Hit(x + 4, y, w, h, tap);
    }

    /// <summary>How far along: a thin gauge, never a plate to press.</summary>
    private void Gauge(float x, float y, float w, float part, float slope = Slant, float h = 9) =>
        _pen.Blade(x, y, w, h, new ParkBlade(Fill: part, Alpha: 1, Slope: slope, Bare: true, Plain: true, Tone: _pen.T.Well));

    /// <summary>To the one before and the one after.</summary>
    private void Chevrons(float y, float h, Action before, Action after)
    {
        for (var i = 0; i < 2; i++)
        {
            var (x, way) = (_pen.W - 140 + i * 67f, i == 0 ? -1 : 1);
            _pen.Blade(x, y, i == 0 ? 64 : 90, h, new ParkBlade(Slope: Slant));
            var (cx, cy) = (x + 36, MathF.Round(y + h / 2));
            foreach (var j in new[] { -5, 4 })
                for (var q = -7; q <= 7; q++) _pen.Rect(cx + way * (7 - Math.Abs(q)) + j - 2, cy + q, 3, 1, _pen.T.Text);
            _pen.Hit(x + 3, y, i == 0 ? 67 : 80, h, i == 0 ? before : after);
        }
    }

    /// <summary>A question asked before something is lost: the red answer, and the safe one under the thumb.</summary>
    /// <param name="head">The question.</param>
    /// <param name="line">What it changes.</param>
    /// <param name="yes">The answer that does it.</param>
    /// <param name="go">What it does.</param>
    /// <param name="no">The answer that changes nothing.</param>
    /// <param name="stay">Back to where one was.</param>
    /// <param name="icon">What the answer loses; null when it loses nothing, and the answer itself is then under the thumb.</param>
    private void Question(string head, string line, string yes, string? icon, Action go, string no, Action stay)
    {
        const float high = 164, low = 82, lean = ParkPen.Lean;
        var t = _pen.T;
        var (top, w) = (_pen.H - high, _pen.W);
        float Edge(float y) => 96 + (_pen.H - y) * lean;
        _pen.Poly(t.Body, 0.957f, new(Edge(top), top), new(w, top), new(w, _pen.H), new(96, _pen.H));
        _pen.Rect(Edge(top), top, w, 1, t.Line);
        _pen.Hit(100, top, w, high, static () => { });
        var p = ParkPen.Wide(head, 3) > w - Edge(top) - 40 ? 2 : 3;
        _pen.Text(Edge(top + 22) + 24, top + 22, ParkPen.Cut(head, w - Edge(top) - 40, p), t.Text, p);
        _pen.Text(Edge(top + 54) + 24, top + 54, ParkPen.Cut(line, w - Edge(top) - 40), t.Soft);
        var y = _pen.H - 96;
        var x = MathF.Round(Edge(y + low)) + 22;
        var lean2 = low / 2 * lean;
        if (icon is null) (yes, no, go, stay) = (no, yes, stay, go);
        var wide = MathF.Round(Math.Max(312, 170 + ParkPen.Wide(yes, 2)));
        _pen.Plate(x, y, wide, low, icon is null ? t.Low : new SKColor(116, 30, 46), 1);
        _pen.Rect(x + low * lean, y, wide, 1, icon is null ? t.Line : new SKColor(236, 112, 112));
        if (icon is not null) _pen.Icon(icon, x + lean2 + 62, y + low / 2, WineInk, 2);
        if (icon is null) _pen.Text(x + lean2 + wide / 2, y + low / 2, yes, ParkTone.Air, 2, SKTextAlign.Center);
        else _pen.Text(x + lean2 + 88, y + low / 2, yes, ParkTone.Air, 2);
        _pen.Hit(x + lean2, y, wide, low, go);
        x += wide + 4;
        _pen.Plate(x, y, w, low, t.Lit, 1);
        _pen.Text((x + lean2 + w) / 2, y + low / 2, no, t.Ink, 2, SKTextAlign.Center);
        _pen.Hit(x + lean2, y, w, low, stay);
    }

    /// <summary>A Pokémon's box icon at the size a finger picks it: its own pixels, whole ones of the screen.</summary>
    private void BigIcon(ParkPokemon mon, float x, float y, float a = 1)
    {
        var look = new SpriteLook(mon.Species, mon.Form, mon.Shiny);
        if (!_sprites.TryGetShowdownIcon(look, static () => { }, out var sheet, out var cell)) return;
        if (sheet is null) { Icon(look, x, y, a); return; }
        if (!_bigIcons.TryGetValue(look, out var one))
        {
            if (_bigIcons.Count > 400) { foreach (var old in _bigIcons.Values) old.Dispose(); _bigIcons.Clear(); }
            if (SpriteImages.Of(sheet).Subset(cell) is not { } cut) return;
            _bigIcons[look] = one = cut;
        }
        var unit = _pen.Cloth.Unit;
        _pen.Cloth.Detailed(one, x, y, one.Width * MathF.Max(1, MathF.Round(unit * 4 / 3)) / unit, a);
    }

    private readonly Dictionary<SpriteLook, SKImage> _bigIcons = [];

    /// <summary>Why nothing happened, where the eye already is.</summary>
    private void ThumbWhy()
    {
        var at = _pen.Now - _whyAt;
        if (at is < 0 or >= 1600 || _why.Length == 0) return;
        var w = ParkPen.Wide(_why) + 44;
        _pen.A = Math.Clamp(Math.Min(at / 90f, (1600 - at) / 160f), 0, 1);
        _pen.Card(MathF.Round(_pen.MidX - w / 2), 50, w, 30, Paper, 1, Slant);
        _pen.Text(_pen.MidX + 3, 65, _why, PaperInk, align: SKTextAlign.Center);
        _pen.A = 1;
    }

    /// <summary>What has just been done, over a page: at the top, where nothing is pressed.</summary>
    private void ThumbTells()
    {
        var (text, at, stays) = _tell is { } t ? (t.Text, t.At, 3400) : _goalShown is { } g ? ($"{g.Text}  {(g.To >= g.Of ? "Done" : $"{g.To}/{g.Of}")}", g.At, 3200) : ("", 0L, 0);
        if (text.Length == 0) return;
        var q = (_pen.Now - at) / (float)stays;
        text = ParkPen.Cut(text, _pen.W - 420);
        var w = ParkPen.Wide(text) + 44;
        _pen.A = Math.Clamp(Math.Min(q * 20, (1 - q) * 14), 0, 1);
        _pen.Card(MathF.Round(_pen.MidX - w / 2), 7, w, 30, Paper, 1, Slant);
        _pen.Text(_pen.MidX + 3, 22, text, PaperInk, align: SKTextAlign.Center);
        _pen.A = 1;
    }

    // ── Lists that follow the finger ───────────────────────────────────────

    /// <summary>How far a list or the map is slid, in units.</summary>
    private sealed class ParkRoll
    {
        public float At, Max;
        public void Fit(float max) => (Max, At) = (Math.Max(0, max), Math.Clamp(At, 0, Math.Max(0, max)));
        /// <summary>Brings a row into view.</summary>
        public void Show(float from, float to, float room) => At = Math.Clamp(At, Math.Max(0, Math.Min(to - room, Max)), Math.Clamp(from, 0, Max));
    }

    private readonly List<(SKRect Area, ParkRoll Roll, float Gain)> _rolls = [];
    private ParkRoll? _gliding;
    private float _glide;
    private long _glideAt;

    /// <summary>What is in this area slides with the finger, and is seen and touched only inside it.</summary>
    private void Rolling(SKRect area, ParkRoll roll, float all, Action<Action<float, float, float, float, Action>> paint)
    {
        roll.Fit(all - area.Height);
        _rolls.Add((area, roll, -1));
        _pen.Cloth.Clip(area, () => paint((x, y, w, h, tap) =>
        {
            var seen = SKRect.Intersect(area, SKRect.Create(x, y, w, h));
            if (seen is { Width: > 1, Height: > 1 }) _pen.Hit(seen.Left, seen.Top, seen.Width, seen.Height, tap);
        }));
    }

    /// <summary>What the thumb takes hold of to slide: three lines, and the length of what is seen.</summary>
    private void Grip(float x, float y, float track, float part, ParkRoll roll, float slope = Slant)
    {
        if (roll.Max < 1) return;
        var h = MathF.Round(Math.Clamp(track * part, 48, Math.Max(48, track - 12)));
        var free = track - h;
        var at = MathF.Round(y + free * roll.At / roll.Max);
        x += (track - (at - y) - h) * slope;
        x = MathF.Round(x);
        var t = _pen.T;
        _pen.Plate(x, at, 22, h, t.Lit, 1, slope);
        _pen.Blade(x + 1, at + 1, 20, h - 2, new ParkBlade(Fill: 1, Alpha: 1, Slope: slope, Bare: true, Plain: true));
        var k = MathF.Floor(h / 2);
        foreach (var j in new[] { -6, 0, 6 }) _pen.Rect(x + (h - 1 - k - j) * slope + 5, at + k + j - 1, 12, 2, t.Lit);
        _rolls.Add((new SKRect(x - 10, y, x + 32 + h * slope, y + track), roll, roll.Max / Math.Max(1, free)));
    }

    // ── The fingers ────────────────────────────────────────────────────────

    private long? _finger;
    private bool _pinching;
    private (SKRect Area, ParkRoll Roll, float Gain)? _downRoll;
    private (ParkMode, string?, object?) _downIn;
    private readonly SKRect[] _berryAts = new SKRect[5];

    private void OnThumb(SKTouchEventArgs e)
    {
        var now = Clock;
        var viewport = _scene.Viewport;
        _padHand = false;
        // A finger moving the park leaves the sheet as it is; what a tap or a slide changes shows at once.
        if (e.ActionType != SKTouchAction.Moved && e.ActionType != SKTouchAction.Pressed || _downRoll is not null || _heldBerry is not null) _sheetUntil = now + 500;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                // It is still down as far as the park knows: the end of that touch was never heard.
                if (_touches.ContainsKey(e.Id)) DropThumbs();
                _touches[e.Id] = e.Location;
                if (_mode == ParkMode.Watch) Go(ParkMode.Explore);
                if (_finger is null) { _finger = e.Id; ThumbDown(e.Location, now); }
                // Two fingers on the ground zoom; a second one never takes over what the first holds.
                else if (!_pinching && _touches.Count == 2 && _downHit is null && _downRoll is null && _heldBerry is null && !_longPressed && (CameraFree || _mode is ParkMode.Throw or ParkMode.Hide))
                {
                    (_pinching, _dragging, _downActor) = (true, true, null);
                    BeginPinch();
                }
                break;
            case SKTouchAction.Moved:
                if (!_touches.TryGetValue(e.Id, out var last)) break;
                _touches[e.Id] = e.Location;
                if (_pinching)
                {
                    var (middle, spread) = Pinch();
                    viewport.Drag(middle.X - _pinchMiddle.X, middle.Y - _pinchMiddle.Y);
                    if (_pinchSpread > 0) viewport.Pinch(spread / _pinchSpread, middle.X + _edge, middle.Y);
                    _pinchMiddle = middle;
                }
                else if (e.Id == _finger) ThumbMoved(last, e.Location, now);
                break;
            // Android takes a whole gesture back at once, and names one finger only.
            case SKTouchAction.Cancelled:
                DropThumbs();
                _lastInput = now;
                break;
            case SKTouchAction.Released:
                if (!_touches.Remove(e.Id)) break;
                if (_pinching)
                {
                    if (_touches.Count >= 2) { BeginPinch(); break; }
                    viewport.EndPinch();
                    // The finger that stays goes on moving the park; it is no tap any more.
                    (_pinching, _finger, _dragging) = (false, _touches.Count == 1 ? _touches.Keys.First() : null, true);
                    (_speedX, _speedY, _downHit, _downActor) = (0, 0, null, null);
                }
                else if (e.Id == _finger)
                {
                    _finger = null;
                    Heard(() => ThumbUp(e.Location, now), true);
                }
                break;
        }
    }

    private void ThumbDown(SKPoint at, long now)
    {
        if (CameraFree) _scene.Viewport.Stop();
        _slop = FingerTracker.Slop();
        _touchStart = at;
        _touchStartTime = _lastMoveTime = now;
        _dragging = _longPressed = false;
        _speedX = _speedY = 0;
        (_heldBerry, _downRoll) = (null, null);
        _downIn = (_mode, _page, _window);
        var u = InUnits(at);
        for (var i = _rolls.Count - 1; i >= 0 && _downRoll is null; i--) if (_rolls[i].Area.Contains(u) && _rolls[i].Roll.Max > 0) _downRoll = _rolls[i];
        // A finger on a list still running stops it, and chooses nothing.
        (_stopped, _gliding) = (_gliding is { } run && _downRoll?.Roll == run, null);
        _downHit = _pen.Cloth.Hits.AsEnumerable().Reverse().Where(h => h.Area.Contains(at)).Select(h => h.Tap).FirstOrDefault();
        _downActor = _downHit is null && _downRoll is null && _mode != ParkMode.Map ? ActorAt(at) : null;
        if (_mode != ParkMode.Carry) return;
        // A berry leaves the hand with the finger that takes it.
        var berry = Array.FindIndex(_berryAts, b => b.Contains(u));
        if (berry < 0) return;
        _berry = berry;
        (_heldBerry, _downHit, _downActor) = (berry, null, null);
    }

    private void ThumbMoved(SKPoint last, SKPoint at, long now)
    {
        if (_mode == ParkMode.Brush && _downHit is null) { Brushing(last, at); _dragging = true; return; }
        if (!_dragging)
        {
            if (SKPoint.Distance(at, _touchStart) < _slop) return;
            (_dragging, last) = (true, at);
            if (_downIn != (_mode, _page, _window)) _downRoll = null;
        }
        if (_longPressed || _heldBerry is not null) return;
        var unit = _pen.Cloth.Unit;
        float dx = at.X - last.X, dy = at.Y - last.Y;
        var dt = Math.Max(1, now - _lastMoveTime);
        (_speedX, _speedY, _lastMoveTime) = (_speedX * .3f + dx / dt * .7f, _speedY * .3f + dy / dt * .7f, now);
        if (_downRoll is { } held)
        {
            // The grip slides under the finger, the list with it.
            held.Roll.At = Math.Clamp(held.Roll.At + dy / unit * held.Gain, 0, held.Roll.Max);
            return;
        }
        if (_downHit is not null) return;
        if (_mode == ParkMode.Map) { SlideMap(dx, dy); return; }
        if (_mode == ParkMode.Throw && !_thrown) { var p = OnMap(at); MoveMark(p.X, p.Y); return; }
        if (CameraFree) _scene.Viewport.Drag(dx, dy);
    }

    private void ThumbUp(SKPoint at, long now)
    {
        var (hit, actor, berry, roll) = (_downHit, _downActor, _heldBerry, _downRoll);
        (_downHit, _downActor, _heldBerry, _downRoll) = (null, null, null, null);
        _lastInput = now;
        // What was under the finger is gone with its page.
        if (_longPressed || _downIn != (_mode, _page, _window)) return;
        if (berry is { } held)
        {
            if (_dragging && ActorAt(new SKPoint(at.X, at.Y - 10 * _pen.Cloth.Unit), 28) is { } id && _scene.Residents.FirstOrDefault(r => r.Id == id) is { } mon) HandOver(mon, held, InUnits(at));
            return;
        }
        if (_dragging)
        {
            var moving = now - _lastMoveTime < 80;
            if (roll is { } list) { if (moving && MathF.Abs(_speedY) > 0.1f) (_gliding, _glide, _glideAt) = (list.Roll, _speedY / _pen.Cloth.Unit * list.Gain, now); }
            else if (_mode == ParkMode.Throw) { if (!_thrown && hit is null) PressNow(PadButton.A); }
            else if (_mode == ParkMode.Map) { if (moving && hit is null && MathF.Abs(_speedY) > 0.1f) (_gliding, _glide, _glideAt) = (_mapRoll, -_speedY / _pen.Cloth.Unit, now); }
            else if (CameraFree) { if (moving && hit is null) _scene.Viewport.Fling(_speedX, _speedY); }
            else if (at.X - _touchStart.X is var far && MathF.Abs(far) > 60 * _pen.Cloth.Unit && MathF.Abs(far) > 1.6f * MathF.Abs(at.Y - _touchStart.Y)) Swiped(far > 0 ? -1 : 1);
            return;
        }
        if (_stopped) return;
        if (hit is not null) hit();
        else if (now - _touchStartTime < 500) ThumbTap(at, actor, now);
    }

    /// <summary>A swipe across a page turns to the one beside, as its « and » do.</summary>
    private void Swiped(int way)
    {
        if (_mode == ParkMode.About) NextAbout(way);
        else if (_mode == ParkMode.Window) _window?.Swiped(way);
    }

    private void ThumbTap(SKPoint at, string? actor, long now)
    {
        switch (_mode)
        {
            case ParkMode.Explore or ParkMode.Rose or ParkMode.Race or ParkMode.Spar: Tap(at, actor, now); break;
            case ParkMode.Throw: if (!_thrown) Tap(at, actor, now); break;
            case ParkMode.Carry: if (actor is not null && _scene.Residents.FirstOrDefault(r => r.Id == actor) is { } mon) HandOver(mon, _berry, new SKPoint(_berryAts[_berry].MidX, _berryAts[_berry].MidY)); break;
            case ParkMode.Games: PressNow(PadButton.B); break;
            case ParkMode.Map: TapMap(at); break;
            case ParkMode.Park: if (actor is not null && _scene.Residents.Any(r => r.Id == actor)) { ApplyFill(); Shut(); Open(actor); } break;
            case ParkMode.Window: _window?.Tapped(actor); break;
        }
    }

    /// <summary>Whatever the fingers held or pressed is let go, and does nothing.</summary>
    private void DropThumbs()
    {
        _touches.Clear();
        (_finger, _pinching, _downHit, _downActor, _heldBerry, _downRoll) = (null, false, null, null, null, null);
        _scene.Viewport.EndPinch();
    }

    private void StepGlide(long now)
    {
        // A window of the app over the park keeps the end of the gesture that was going on: it is over.
        if (_thumbs && _menuOpen && (_finger is not null || _touches.Count > 0)) DropThumbs();
        if (_gliding is not { } roll) return;
        var passed = Math.Clamp(now - _glideAt, 0, 50);
        _glideAt = now;
        roll.At = Math.Clamp(roll.At + _glide * passed, 0, roll.Max);
        _glide *= MathF.Pow(0.95f, passed / 16f);
        if (_menuOpen || MathF.Abs(_glide) < 0.02f || roll.At <= 0 || roll.At >= roll.Max) _gliding = null;
    }
}
