using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

internal sealed partial class SetupWizard
{
    private const float Slant = 0.2f, Close = 3;

    // How far each thing is in: the ground, the box, the two pictures, the emulators, what stands along
    // Home's top, the plates; how close the page is seen; the real page; the box's parts.
    private float _wipe, _box, _shots, _links, _top, _plates, _zoom, _real, _split, _gone;
    // Pictures of 1/30 s since the games started to fall; less than 0 while there are none.
    private float _fall = -1;
    private bool _shelf, _example;
    private int _linkLit, _plateLit;
    private string[] _plateNames = [];
    private DialTone?[]? _plateTones;
    private Func<int> _playLit = static () => 0;

    // ── Motion ─────────────────────────────────────────────────────────────

    private sealed record Tween(float From, float Length, bool Eased, Action<float> Set, TaskCompletionSource Done);
    private readonly List<Tween> _tweens = [];
    private float Now => _pacer?.Now ?? 0;

    private static float Ease(float t) => 1 - MathF.Pow(1 - t, 3);
    // Comes in, passes a little, settles.
    private static float Landing(float t) => 1 - MathF.Pow(1 - t, 3) * MathF.Cos(t * 5);

    /// <summary>Something goes from 0 to 1 in a time; at once when the player wants no motion.</summary>
    private Task MoveAsync(float ms, Action<float> set, bool eased = true)
    {
        if (!MotionSetting.Decorative || _pacer is null)
        {
            set(1);
            Redraw();
            return Task.CompletedTask;
        }
        var tween = new Tween(-1, ms / 1000, eased, set, new(TaskCreationOptions.RunContinuationsAsynchronously));
        set(0);
        _tweens.Add(tween);
        Redraw();
        return tween.Done.Task;
    }

    private void Step()
    {
        for (var i = _tweens.Count - 1; i >= 0; i--)
        {
            var tween = _tweens[i];
            // It starts with the picture that first shows it, not with what made that one late. A canvas made anew counts from 0 again.
            if (tween.From < 0 || tween.From > Now) { _tweens[i] = tween with { From = Now }; continue; }
            var t = MathF.Min(1, (Now - tween.From) / tween.Length);
            tween.Set(tween.Eased ? Ease(t) : t);
            if (t < 1) continue;
            _tweens.RemoveAt(i);
            tween.Done.TrySetResult();
        }
    }

    private async Task WipeAsync()
    {
        await MoveAsync(700, v => _wipe = v);
        _before?.Dispose();
        _before = null;
    }

    private async Task PlatesInAsync(string[] names, int lit, DialTone?[]? tones = null)
    {
        (_plateNames, _plateTones, _plateLit) = (names, tones, Math.Clamp(lit, 0, names.Length - 1));
        MenuSounds.Play(MenuSound.Open);
        await MoveAsync(240, v => _plates = v);
    }

    private async Task PlatesOutAsync()
    {
        MenuSounds.Play(MenuSound.Open);
        await MoveAsync(200, v => _plates = 1 - v);
    }

    /// <summary>Home behind the question: with its games or bare, whole or seen close.</summary>
    private async Task StageAsync(bool shelf, bool close = false)
    {
        if (!close && _zoom > 0)
        {
            await MoveAsync(440, v => _zoom = 1 - v);
            if (_example)
            {
                // It was there to show the two looks; the shelf is still empty.
                await MoveAsync(200, v => _fall = 24 * (1 - v));
                (_example, _fall) = (false, -1);
            }
        }
        if (!shelf && _shelf)
        {
            var top = _top;
            await MoveAsync(260, v => (_fall, _top) = (24 * (1 - v), top * (1 - v)));
            (_shelf, _fall) = (false, -1);
        }
        else if (shelf && (!_shelf || _fall < 0 && Cards.Count > 0))
        {
            Measure();
            var bare = !_shelf;
            _shelf = true;
            MenuSounds.Play(MenuSound.OpenGame);
            var landed = 0;
            await MoveAsync(830, v =>
            {
                _fall = v * 25;
                // By touch, the setup's own corners stand there until the end.
                if (bare && !Fingers) _top = Ease(Math.Clamp((_fall - 12) / 10, 0, 1));
                while (landed < Math.Min(6, Cards.Count) && _fall >= landed * 2.6f + 5)
                {
                    landed++;
                    MenuSounds.Play(MenuSound.Cursor);
                }
            }, eased: false);
        }
        if (close && _zoom < 1)
        {
            MenuSounds.Play(MenuSound.Open);
            await MoveAsync(460, v => _zoom = v);
        }
    }

    // ── The voice ──────────────────────────────────────────────────────────

    private Talk _talk = new("", TalkVoice.Narrator);
    private float _since;
    private int _written;

    private void Say(string line)
    {
        if (_talk.Text == line) return;
        (_talk, _since, _written) = (new(line, TalkVoice.Narrator), Now, 0);
        Redraw();
    }

    private bool Told => _written >= _talk.Text.Length;

    private void Tell()
    {
        _written = _talk.Text.Length;
        Redraw();
    }

    // ── Home's pieces ──────────────────────────────────────────────────────

    private readonly Dictionary<string, (SKImage Image, object Stamp)> _pictures = new(StringComparer.Ordinal);
    private SKImage? _before;
    private SKImageInfo _info;
    private int _pieces;
    private volatile bool _changed;

    private static readonly SaveCard Example = new(new DetectedSave("setup:example", "Black.sav", "Black", EmulatorKind.MelonDS, false, null, 5));

    private IReadOnlyList<SaveCard> Cards => _example && Shelf.Groups.Count == 0 ? [Example] : Shelf.Groups;

    /// <summary>A cover came in, from whichever thread.</summary>
    private void PiecesChanged()
    {
        _changed = true;
        MainThread.BeginInvokeOnMainThread(Redraw);
    }

    private void Measure()
    {
        if (_view is not { IsAttachedToWindow: true } view || _canvas is not { } canvas || _info.Width == 0) return;
        var at = new int[2];
        view.GetLocationInWindow(at);
        if (_home.MeasureStage(_info, new(at[0] + ScreenEdge.Of(canvas, canvas.CanvasSize.Width).Left, at[1]))) _pieces++;
    }

    private SKImage? Picture(string name, SKSizeI size, object key, Action<SKCanvas> paint, bool opaque = false)
    {
        var stamp = (key, size, ColorTheme.Version, PixelArt.On, Fingers, _pieces);
        if (_pictures.TryGetValue(name, out var kept) && kept.Stamp.Equals(stamp)) return kept.Image;
        using var surface = SKSurface.Create(new SKImageInfo(Math.Max(1, size.Width), Math.Max(1, size.Height), SKImageInfo.PlatformColorType, opaque ? SKAlphaType.Opaque : SKAlphaType.Premul));
        if (surface is null) return null;
        surface.Canvas.Clear(opaque ? SKColors.Black : SKColors.Transparent);
        paint(surface.Canvas);
        kept.Image?.Dispose();
        var image = surface.Snapshot();
        _pictures[name] = (image, stamp);
        return image;
    }

    private void FreePictures()
    {
        foreach (var (image, _) in _pictures.Values) image.Dispose();
        _pictures.Clear();
        _before?.Dispose();
        _before = null;
    }

    private SKImage? GroundPicture(SKImageInfo info) => Picture("ground", info.Size, 0, c => _home.StageGround(c, info), opaque: true);

    /// <summary>The ground as it is, to be wiped away by the next one.</summary>
    private void KeepGround()
    {
        if (_info.Width == 0) return;
        _before?.Dispose();
        _before = null;
        using var surface = SKSurface.Create(_info);
        if (surface is null || GroundPicture(_info) is not { } ground) return;
        surface.Canvas.DrawImage(ground, 0, 0);
        _before = surface.Snapshot();
    }

    // A tile's shadow and cursor room, in screen pixels.
    private static int Margin(SKImageInfo info) => Math.Max(4, info.Height / 90);

    private SKImage? TopPicture(SKImageInfo info) =>
        Picture("top", new(info.Width, (int)MathF.Ceiling(HomePage.StageTopHeight(info))), Shelf.Groups.Count, c => _home.StageTop(c, info));

    private void Stage(SKCanvas c, SKImageInfo info)
    {
        if (GroundPicture(info) is not { } ground) return;
        if (_wipe < 1)
        {
            if (_before is not null) c.DrawImage(_before, 0, 0);
            else c.Clear(new SKColor(8, 10, 22));
            using var open = new SKPath();
            var (h, r) = (info.Height, (info.Width / 2f + info.Height * Slant) * _wipe);
            var lean = h * Slant / 2;
            open.AddPoly([new(info.Width / 2f - r + lean, 0), new(info.Width / 2f + r + lean, 0), new(info.Width / 2f + r - lean, h), new(info.Width / 2f - r - lean, h)]);
            c.Save();
            c.ClipPath(open);
            c.DrawImage(ground, 0, 0);
            c.Restore();
            return;
        }
        if (_zoom <= 0) { Pieces(c, info, ground); return; }

        // Closer, on one of the games.
        var z = 1 + (Close - 1) * _zoom;
        var cards = Cards;
        var target = cards.Count >= 3 ? 2 : 0;
        var tile = _home.StageTile(target, cards.Count, info);
        var (atX, atY) = (tile.MidX, tile.Top + tile.Height * 0.4f);
        var (toX, toY) = (atX + (info.Width * 0.323f - atX) * _zoom, atY + (info.Height * (Fingers ? 0.4f : 0.425f) - atY) * _zoom);
        var x = Math.Clamp(atX - toX / z, 0, info.Width - info.Width / z);
        var y = Math.Clamp(atY - toY / z, 0, info.Height - info.Height / z);
        // Smooth edges stay smooth however close; the pixels are the point of the other look.
        if (_zoom >= 1 && !PixelArt.On)
        {
            if (Picture("close", info.Size, (target, cards[target]), p => Sharp(p, info, ground, x, y), opaque: true) is { } sharp) c.DrawImage(sharp, 0, 0);
            return;
        }
        c.Save();
        c.Scale(z);
        c.Translate(-x, -y);
        Pieces(c, info, ground);
        c.Restore();
    }

    private void Pieces(SKCanvas c, SKImageInfo info, SKImage ground)
    {
        var how = _zoom > 0 && !PixelArt.On ? ChipArt.Soft : ChipArt.Nearest;
        c.DrawImage(ground, 0, 0, how);
        if (!_shelf) return;
        if (_top > 0 && TopPicture(info) is { } top) c.DrawImage(top, 0, -MathF.Round(top.Height * (1 - _top)), how);
        if (_fall < 0) return;
        var (cards, margin) = (Cards, Margin(info));
        for (var i = 0; i < cards.Count; i++)
        {
            var at = _home.StageTile(i, cards.Count, info);
            // The page shows no part of a game past its edge: an arrow stands there.
            if ((Fingers ? at.Left : at.Right) > info.Width && i > 0) break;
            var card = cards[i];
            var picture = Picture($"game{i}", new((int)MathF.Ceiling(at.Width) + 2 * margin, (int)MathF.Ceiling(at.Height) + 2 * margin), card, p =>
            {
                p.Translate(margin - at.Left, margin - at.Top);
                _home.StageGame(p, info, card, at);
            });
            var q = Math.Clamp((_fall - i * 2.6f) / 9, 0, 1);
            if (picture is not null && q > 0) c.DrawImage(picture, at.Left - margin, at.Top - margin - MathF.Round((1 - Landing(q)) * (at.Bottom + margin)), how);
        }
    }

    /// <summary>The page three times closer, painted at that size.</summary>
    private void Sharp(SKCanvas c, SKImageInfo info, SKImage ground, float x, float y)
    {
        var cards = Cards;
        if (Fingers)
        {
            c.DrawImage(ground, new SKRect(x, y, x + info.Width / Close, y + info.Height / Close), new SKRect(0, 0, info.Width, info.Height), ChipArt.Nearest);
            c.Translate(-x * Close, -y * Close);
            var large = new SKImageInfo((int)(info.Width * Close), (int)(info.Height * Close), info.ColorType, info.AlphaType);
            Games(large, Close);
            return;
        }
        c.Scale(Close);
        c.Translate(-x, -y);
        _home.StageGround(c, info);
        Games(info, 1);

        void Games(SKImageInfo page, float k)
        {
            for (var i = 0; i < cards.Count; i++)
            {
                var at = _home.StageTile(i, cards.Count, page);
                if (at.Left / k < x + info.Width / Close && at.Right / k > x) _home.StageGame(c, page, cards[i], at);
            }
        }
    }

    // ── The page ───────────────────────────────────────────────────────────

    private readonly List<(SKPath Shape, Action<Ask> Act)> _hits = [];
    private PlayStylePage? _play;

    /// <summary>Where things stand, in art units: up from the foot, whatever the screen's height.</summary>
    private readonly record struct Places(ChipPage Page, float Width, float Head, float Foot, bool Fingers)
    {
        public static Places Of(SKImageInfo info, bool fingers)
        {
            var page = fingers ? ChipPage.Touch(info) : new ChipPage(info);
            return new(page, page.Width, fingers ? 0 : -page.Spare, fingers ? info.Height / page.Unit : 360 + page.Spare, fingers);
        }

        /// <summary>Art units in a dp: Home's key bar is 40 dp tall whatever the screen's density.</summary>
        public float Dp => (float)Math.Max(1, DeviceDisplay.MainDisplayInfo.Density) / Page.Unit;
        public float Bar => 40 * Dp;
        public float BoxTop => Fingers ? Foot - 84 : BoxBottom - 63;
        public float BoxBottom => Foot - (Fingers ? 6 : Bar + 8);
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        HomePage.StageEdge();
        if (_over || _pacer is not { } pacer) return;
        pacer.Advance();
        if (_info.Size != args.Info.Size) _info = args.Info;
        if (_changed) { _changed = false; _pieces++; }
        Step();

        var (c, info) = (args.Surface.Canvas, args.Info);
        c.Clear(SKColors.Transparent);
        if (_real < 1)
        {
            if (_real > 0) c.SaveLayer(new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * (1 - _real))) });
            Stage(c, info);
            if (_real > 0) c.Restore();
        }

        foreach (var (shape, _) in _hits) shape.Dispose();
        _hits.Clear();
        var at = Places.Of(info, ForFingers);
        c.Save();
        at.Page.Enter(c);
        var a = new ChipArt(c, at.Page);
        if (_shots > 0) Shots(a, at);
        if (_links > 0) Links(a, at);
        if (_plates > 0) Plates(a, at);
        if (_ask is { } ask && at.Fingers) Corners(a, at, ask);
        if (_split > 0) { Parts(a, at, info); if (!at.Fingers) Keys(a, at); }
        else if (_box > 0) { Box(a, at); if (!at.Fingers) Keys(a, at); }
        c.Restore();

        var speaking = _split <= 0 && !Told;
        pacer.Continue(_tweens.Count > 0 || speaking || Popping || _split <= 0 && _ask is { Count: 0 } && MotionSetting.Decorative);
    }

    private void Hit(Places at, ReadOnlySpan<DialPoint> shape, Action<Ask> act)
    {
        var path = DialArt.Path(shape);
        path.Transform(SKMatrix.CreateScaleTranslation(at.Page.Unit, at.Page.Unit, 0, (at.Fingers ? 0 : at.Page.Spare) * at.Page.Unit));
        _hits.Add((path, act));
    }

    /// <summary>A plate that leans as everything here does: its left and right where its middle is.</summary>
    private static DialPoint[] Lean(float left, float right, float top, float bottom, float round = 0)
    {
        var half = (bottom - top) / 2 * Slant;
        return [new(left + half, top, round), new(right + half, top, round), new(right - half, bottom, round), new(left - half, bottom, round)];
    }

    // ── How you play ───────────────────────────────────────────────────────

    private void Shots(ChipArt a, Places at)
    {
        var t = DialTone.Current;
        if (_play is null && IPlatformApplication.Current?.Services.GetService<ISpriteService>() is { } sprites)
            _play = new(sprites, () => MainThread.BeginInvokeOnMainThread(() => { _shotTurn++; Redraw(); }));
        var room = at.BoxTop - at.Head;
        var wide = MathF.Min(MathF.Round(at.Width * 0.4125f), MathF.Floor((room - 78) * 16 / 9));
        var tall = wide * 9 / 16;
        var gap = (at.Width - 2 * wide) / 3;
        var top0 = at.Head + (room - tall - 50) / 2 - (at.Fingers ? 2 : 0);
        for (var i = 0; i < 2; i++)
        {
            var on = i == _playLit();
            var x = MathF.Round(gap + i * (wide + gap));
            var y = top0 - (1 - _shots) * (tall + 60 + top0 - at.Head) * (1 + i * 0.3f);
            a.Rect(x - 3, y - 3, x + wide + 3, y + tall + 3, t.Shade);
            a.Rect(x - 2, y - 2, x + wide + 2, y + tall + 2, on ? t.Rim : t.Line);
            Shot(a, i == 0 ? PlayStyle.Handheld : PlayStyle.Touch, SKRect.Create(x, y, wide, tall));
            if (!on) a.Rect(x, y, x + wide, y + tall, PksmPaint.Mix(t.Page, t.Light ? SKColors.White : SKColors.Black, 0.45f).WithAlpha(138));
            var name = PlayStyleScreen.NameOf(i == 0 ? PlayStyle.Handheld : PlayStyle.Touch);
            var half = MathF.Max(65, ChipArt.Measure(name, 24) / 2) + 14;
            var middle = x + wide / 2;
            a.Plate(Lean(middle - half, middle + half, y + tall, y + tall + 50), on ? DialPlate.Gloss with { Width = 2 } : DialPlate.Cold, shadow: true);
            a.Text(name, middle + 1, y + tall + 20, on ? t.Ink : t.ColdInk, 24, SKTextAlign.Center, t.Shade);
            a.Text(i == 0 ? "With buttons" : "With touch", middle - 2, y + tall + 39, on ? t.Ink : t.ColdInk, 12, SKTextAlign.Center);
            var index = i;
            Hit(at, [new(x - 8, y - 8), new(x + wide + 8, y - 8), new(x + wide + 8, y + tall + 54), new(x - 8, y + tall + 54)], ask => Touched(ask, index));
        }
    }

    /// <summary>The save page as it is played that way, whole.</summary>
    private void Shot(ChipArt a, PlayStyle style, SKRect where)
    {
        if (_play is not { } play) return;
        // Painted twice as large as the page's units and laid down smaller: its small text stays clean.
        var info = new SKImageInfo(1280, 720, SKImageInfo.PlatformColorType, SKAlphaType.Premul);
        var page = new ChipPage(info);
        var from = SKRect.Create(0, 0, 1280, 720);
        var name = style.ToString();
        var image = Picture(name, info.Size, (style, _shotTurn), c =>
        {
            page.Enter(c);
            var art = new ChipArt(c, page);
            var whole = new PlayStylePage.Places(page, style);
            SaveDial.Ground(art, page);
            if (style == PlayStyle.Handheld) { play.Handheld(art, whole); PlayStylePage.Keys(art, whole); }
            else { play.Touched(art, whole); PlayStylePage.Actions(art, whole); }
        }, opaque: true);
        if (image is not null) a.Canvas.DrawImage(image, from, where, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    }

    private int _shotTurn;

    // ── The emulators ──────────────────────────────────────────────────────

    private readonly Dictionary<EmulatorEntry, (bool Linked, int Games, SKImage?[] Icons)> _found = [];
    private float _popped = -9;
    private bool Popping => _links > 0 && Now - _popped < 0.6f;

    private (bool Linked, int Games, SKImage?[] Icons) FoundIn(EmulatorEntry entry)
    {
        if (_found.TryGetValue(entry, out var known)) return known;
        var kind = entry.Kind ?? EmulatorKind.LinkedFile;
        // A file is shown by the plate it was chosen on.
        if (entry.Kind is null && entry != (_fileBy ?? InstalledEmulators.File)) return _found[entry] = (false, 0, []);
        var (linked, games, cards) = Shelf.LinkedTo(kind);
        var icons = new SKImage?[Math.Min(3, cards.Count)];
        for (var i = 0; i < icons.Length; i++) _ = ReadAsync(i, cards[i].Save);
        return _found[entry] = (linked, games, icons);

        async Task ReadAsync(int i, DetectedSave save)
        {
            try { icons[i] = await GameIcons.OfAsync(save); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppLog.Warn("art", $"A cover could not be read: {error.Message}"); }
            Redraw();
        }
    }

    private void Links(ChipArt a, Places at)
    {
        var t = DialTone.Current;
        const int Columns = 3;
        var rows = (_emulators.Count + Columns - 1) / Columns;
        var (y0, y1) = (at.Head + (at.Fingers ? 40 : 10), at.BoxTop - (at.Fingers ? 6 : 10));
        // On a tall screen they stay plates, in the middle of the room.
        var pitch = MathF.Min((y1 - y0) / rows, 58);
        y0 += (y1 - y0 - pitch * rows) / 2;
        var middle = y0 + pitch * rows / 2;
        var step = (at.Width - 46) / Columns;
        for (var i = 0; i < _emulators.Count; i++)
        {
            var (column, row) = (i % Columns, i / Columns);
            var (entry, icon) = _emulators[i];
            var k = Math.Clamp(_links * 2.2f - (column + row) * 0.2f, 0, 1);
            var top = y0 + row * pitch;
            var m = top + (pitch - 4) / 2;
            var left = 26 + column * step + (middle - m) * Slant - 3 + (1 - Ease(k)) * (at.Width + 60);
            if (left > at.Width + 40) continue;
            var right = left + step - 5;
            var on = i == _linkLit && (_ask is not null || _looking is not null);
            a.Plate(Lean(left, right, top, top + pitch - 4), on ? DialPlate.Gloss : DialPlate.Cold, shadow: true);
            var (linked, games, icons) = FoundIn(entry);
            var ink = on ? t.Ink : t.ColdInk;
            a.Text(entry.Name, left + 14, m - 8, ink, 24, shade: t.Shade);
            var under = entry == _looking ? "Looking..." : linked ? games > 0 ? SetupPlan.Games(games) : "No games" : entry.Consoles;
            a.Text(under, left + 11, m + 12, linked || on ? ink : t.Value, shade: t.Shade);
            if (icons.Length > 0)
            {
                // They come one after the other on the plate just linked.
                var shown = entry == _linkedLast && MotionSetting.Decorative ? (int)((Now - _popped) / 0.13f) + 1 : icons.Length;
                for (var j = 0; j < Math.Min(shown, icons.Length); j++)
                    if (icons[j] is { } game) SaveDial.GameIcon(a, game, right - 15 - (icons.Length - 1 - j) * 18, m, 16);
            }
            else if (icon is not null) SaveDial.GameIcon(a, icon, right - 16, m, 22);
            var index = i;
            Hit(at, Lean(left, right, top - 2, top + pitch - 2), ask => Touched(ask, index));
        }
    }

    // ── The answers ────────────────────────────────────────────────────────

    /// <summary>Plates that come in from the right edge, one line down their left; the lit one stands out.</summary>
    private void Plates(ChipArt a, Places at)
    {
        var tones = _plateTones;
        var many = tones is not null;
        var (pitch, wide, size) = (many, at.Fingers) switch
        {
            (true, false) => (27f, 196f, 12f), (true, true) => (32.5f, 230f, 24f), (false, false) => (36f, 222f, 24f), _ => (49f, 270f, 24f),
        };
        var end = at.BoxTop - 6;
        for (var i = 0; i < _plateNames.Length; i++)
        {
            var t = tones?[i] ?? DialTone.Current;
            var on = i == _plateLit;
            var bottom = end - (_plateNames.Length - 1 - i) * pitch;
            var top = bottom - pitch + 3;
            var m = (top + bottom) / 2;
            var x = at.Width - wide + (end - m) * Slant - (on ? 16 : 0) + (1 - _plates) * (wide + 60) * (1 + i * 0.1f);
            var plate = on ? new DialPlate(t.GlossTop, t.GlossBottom, t.Rim, 1.5f) : new DialPlate(t.ColdTop, t.ColdBottom, t.Edge, 1);
            a.Plate(Lean(x, at.Width + 40, top, bottom), plate, shadow: true);
            a.Text(_plateNames[i], x + 18, m + (many && at.Fingers ? -2 : 1), on ? t.Ink : t.ColdInk, size, shade: t.Shade);
            var index = i;
            Hit(at, Lean(x, at.Width + 40, top - 1, bottom + 2), ask => Touched(ask, index));
        }
    }

    /// <summary>By touch, what the keys do: back in one corner, going on in the other.</summary>
    private void Corners(ChipArt a, Places at, Ask ask)
    {
        var t = DialTone.Current;
        // At the end Home's own name stands there; the system's back still goes back.
        if (ask.CanGoBack && _step != SetupStep.End)
        {
            a.Plate([new(-2, -2), new(50, -2), new(42, 38), new(-2, 38)], DialPlate.Cold);
            TouchArt.Arrow(a, 12, 18, 21, t.ColdInk);
            Hit(at, [new(0, 0), new(58, 0), new(48, 46), new(0, 46)], q => Reply_(q, Reply.Back));
        }
        // Seen by touching, taken here.
        if ((ask.Done ?? (ask is { Count: > 0, TakesTouch: false } ? "Next" : null)) is not { } next) return;
        var right = at.Width + 10;
        var left = right - ChipArt.Measure(next, 24) - 46;
        a.Plate(Lean(left, right, -2, 36), DialPlate.Gloss, shadow: true);
        a.Text(next, (left + at.Width) / 2, 17, t.Ink, 24, SKTextAlign.Center, t.Shade);
        Hit(at, Lean(left - 4, right, -2, 46), q => Reply_(q, ask.Done is null ? Reply.Pick : Reply.Done));
    }

    // ── The box and the keys ───────────────────────────────────────────────

    private void Box(ChipArt a, Places at)
    {
        var t = DialTone.Current;
        var (top, bottom) = (at.BoxTop + (1 - _box) * 130, at.BoxBottom + (1 - _box) * 130);
        var white = t.Light ? t.Ink : t.Rim;
        a.Plate(Lean(14, at.Width - 14, top, bottom), new DialPlate(t.ColdTop, t.ColdBottom, white, 2), shadow: true);
        var dark = t.Light ? t.Foot : PksmPaint.Mix(t.Foot, SKColors.Black, 0.25f);
        a.Plate(Lean(19, at.Width - 19, top + 5, bottom - 5), DialPlate.Flat(dark));

        // The voice speaks once its box stands.
        if (_box < 1) return;
        if (!Told)
        {
            _written = Math.Max(_written, _talk.Written((long)((Now - _since) * 1000)));
            if (_router?.IsTop(this) != false) MenuSounds.Say(_talk, _written);
        }
        var ink = t.Light ? t.Ink : t.Rim;
        var middle = (top + bottom) / 2;
        var (asked, count) = SetupPlan.Question(_steps, _step);
        var lines = SaveDial.Wrap(_talk.Text, (at.Width - (asked < 0 ? 72 : 122)) / 2).ToList();
        var left = _written;
        for (var i = 0; i < lines.Count; i++)
        {
            var y = middle + (i - (lines.Count - 1) / 2f) * 23 - 1;
            if (left > 0) a.Text(lines[i][..Math.Min(left, lines[i].Length)], 36 + (middle - y) * Slant, y, ink, 24, shade: t.Shade);
            left -= lines[i].Length + 1;
        }

        // How far the questions are.
        for (var i = 0; asked >= 0 && i < count; i++)
        {
            var x = at.Width - 32 - (count - i) * 9;
            a.Plate(Lean(x, x + 6, top + 11, top + 24), DialPlate.Flat(i == asked ? ink : PksmPaint.Mix(dark, ink, i < asked ? 0.55f : 0.2f)));
        }
        if (_ask is { Count: 0 } && Told && (int)(Now / 0.48f) % 2 == 0)
            for (var j = 0; j < 5; j++) a.Rect(at.Width - 44 + j, bottom - 17 + j, at.Width - 35 - j, bottom - 16 + j, ink);
    }

    private IEnumerable<(string Key, string Text, Action<Ask> Act)> Prompts()
    {
        if (_ask is not { } ask) yield break;
        yield return ("A", ask.Count > 0 ? ask.Pick : "Next", Take);
        if (ask.CanGoBack) yield return ("B", "Back", q => Reply_(q, Reply.Back));
        if (ask.Done is { } done) yield return ("+", done, q => Reply_(q, Reply.Done));
    }

    /// <summary>Home's own key bar, with the setup's keys in it.</summary>
    private void Keys(ChipArt a, Places at)
    {
        var t = DialTone.Current;
        var c = a.Canvas;
        var faded = _gone > 0;
        if (faded) c.SaveLayer(new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * (1 - _gone))) });
        // In dp, as Home's is.
        var k = 1 / at.Dp;
        var down = (1 - _box) * (at.Bar + 8);
        c.Save();
        c.Translate(0, at.Foot + down);
        c.Scale(1 / k);
        var bar = new SKRect(1, -40, at.Width * k - 1, -1);
        var (light, body, rim) = Kit.PanelColors;
        using (var fill = new SKPaint { IsAntialias = true, Shader = PixelArt.LinearGradient(new(0, bar.Top), new(0, bar.Bottom), [light, body, body], [0, 0.12f, 1], SKShaderTileMode.Clamp) })
        {
            c.DrawRoundRectPx(bar, 6, 6, fill);
            fill.Shader.Dispose();
        }
        using (var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = rim }) c.DrawRoundRectPx(bar, 6, 6, line);
        c.Restore();
        var y = at.Foot - at.Bar / 2 + down;
        var prompts = Prompts().ToList();
        var x = (at.Width - prompts.Sum(p => 24 + ChipArt.Measure(p.Text)) - 16 * (prompts.Count - 1)) / 2;
        foreach (var (key, text, act) in prompts)
        {
            var wide = 24 + ChipArt.Measure(text);
            a.Key(key, x + 9, y, Theme.UiTokens.BagCyanEdge.ToSKColor());
            a.Text(text, x + 24, y, t.Light ? t.Value : t.Rim);
            Hit(at, [new(x - 8, y - 18), new(x + wide + 8, y - 18), new(x + wide + 8, y + 16), new(x - 8, y + 16)], act);
            x += wide + 16;
        }
        if (faded) c.Restore();
    }

    // ── The box becomes Home's places ──────────────────────────────────────

    private void Parts(ChipArt a, Places at, SKImageInfo info)
    {
        var t = DialTone.Current;
        var places = HomePage.StagePlaces(info);
        var u = at.Page.Unit;
        var spare = at.Fingers ? 0 : at.Page.Spare;
        var box = Lean(14, at.Width - 14, at.BoxTop, at.BoxBottom);
        for (var i = 0; i < places.Length; i++)
        {
            var (from, to) = (i / (float)places.Length, (i + 1) / (float)places.Length);
            DialPoint[] start = [On(box[0], box[1], from), On(box[0], box[1], to), On(box[3], box[2], to), On(box[3], box[2], from)];
            var shape = new DialPoint[4];
            for (var j = 0; j < 4; j++)
            {
                var end = new SKPoint(places[i][j].X / u, places[i][j].Y / u - spare);
                shape[j] = new(start[j].X + (end.X - start[j].X) * _split, start[j].Y + (end.Y - start[j].Y) * _split, 3 * _split);
            }
            // One after the other, from the left.
            var alpha = 1 - Math.Clamp(_gone * 1.6f - i * 0.6f / places.Length, 0, 1);
            if (alpha <= 0) continue;
            var line = PksmPaint.Mix(t.Light ? t.Ink : t.Rim, t.Edge, _split);
            a.Plate(shape, new DialPlate(t.ColdTop, t.ColdBottom, line, 2 - _split), alpha: alpha);
        }

        static DialPoint On(DialPoint a, DialPoint b, float k) => new(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k);
    }
}
