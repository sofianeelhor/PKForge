using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What is done with a Pokémon: the games, the berries, its strips, the photo, and the park left alone.</summary>
public sealed partial class PokeparkPage
{
    // ── Six games, beside the one who plays ────────────────────────────────

    private static readonly (string Id, string Name, ParkGlyph Glyph)[] Games =
        [("fetch", "Ball", ParkGlyph.Ball), ("hide", "Hide and seek", ParkGlyph.Hide), ("race", "Race", ParkGlyph.Race), ("dig", "Dig", ParkGlyph.Dig), ("brush", "Brush", ParkGlyph.Brush), ("spar", "Train", ParkGlyph.Spar)];

    private static bool Fighter(ParkActor a) => a.Resident.Types.Contains(ParkType.Fighting);

    private void PressGames(PadButton button, int way, ParkPokemon? mon)
    {
        if (button == PadButton.B || button == PadButton.Left || mon is null) { Go(ParkMode.Rose); return; }
        if (way is 0 or 2) { _sel = (_sel + (way == 2 ? 1 : 5)) % 6; return; }
        if (button == PadButton.A || way == 1) Play(mon, Games[_sel].Id);
    }

    private void Play(ParkPokemon mon, string game)
    {
        if (_scene.Life[mon.Id] is not { } actor) return;
        if (game == "spar" && !Fighter(actor)) { (_pressed, _pressedAt) = (9, Clock); Refuse("Only Fighting types train."); return; }
        if (game is "fetch" or "dig")
        {
            Go(ParkMode.Throw);
            (_digging, _thrown) = (game == "dig", false);
            _mark = ClearSpot(actor, U(actor.X, 0).X > _pen.MidX + 20 ? -1 : 1);
            return;
        }
        var kind = game switch { "hide" => ParkGameKind.HideAndSeek, "race" => ParkGameKind.Race, "spar" => ParkGameKind.Spar, _ => ParkGameKind.Brush };
        Rise(mon.Id, ParkNeed.Fun);
        var reply = _scene.Life.StartGame(kind, mon.Id);
        if (!reply.Accepted || _scene.Life.Game is not { } started) { Shut(); Say(mon.Id, reply); return; }
        _rises.Clear();
        _seekCursor = -1;
        _scene.SeekCursor = null;
        _overAt = 0;
        _rubbed = -1;
        Go(kind switch { ParkGameKind.HideAndSeek => ParkMode.Hide, ParkGameKind.Race => ParkMode.Race, ParkGameKind.Spar => ParkMode.Spar, _ => ParkMode.Brush });
        _pen.Forget("rail");
        if (kind == ParkGameKind.Race)
        {
            var middle = ParkMap.Park.AtHome(160, 116);
            _scene.Viewport.Frame(middle.X, middle.Y, ScaleFor(6));
        }
        else if (kind == ParkGameKind.HideAndSeek)
        {
            var place = ParkMap.Park.RegionAt(started.Spot.X, started.Spot.Y);
            _scene.Viewport.Frame(place.Center.X, place.Center.Y, ScaleFor(4));
        }
    }

    private void DrawGames(ParkActor a, RoseBox r)
    {
        const float h = 22, gap = 3, wide = 128;
        var right = r.X < _pen.MidX + 52;
        var y0 = Math.Clamp(r.Y - 6 * (h + gap) / 2, 34, _pen.H - 30 - 6 * (h + gap));
        for (var i = 0; i < Games.Length; i++)
        {
            var e = _pen.Go("game" + i, Age > i * 18 ? 1 : 0, 560, 32);
            if (Age < 30) { _pen.Set("game" + i, 0); continue; }
            if (e < 0.05f) continue;
            var on = Math.Clamp(_pen.Go("games" + i, _sel == i ? 1 : 0, 900, 52), 0, 1);
            var off = Games[i].Id == "spar" && !Fighter(a);
            var y = y0 + i * (h + gap);
            var slope = (r.Y - y - h / 2) * ParkPen.Lean;
            var shake = off && _pressed == 9 && _pen.Now - _pressedAt < 260 && _sel == i ? MathF.Sin(_pen.Now / 16f) * 4 : 0;
            var x = (right ? r.X + r.Wide + 6 + on * 9 : r.X - r.Wide - 14 - wide - on * 9) + slope + (right ? -1 : 1) * (1 - e) * 30 + shake;
            _pen.A = Math.Clamp(e, 0, 1);
            _pen.Blade(x, y, wide, h, new ParkBlade(On: on, Chip: off ? 0 : 27));
            _pen.Glyph(Games[i].Glyph, x + 17, y + h / 2, 2, off ? 0.5f : 1);
            _pen.Text(x + 38, y + h / 2, Games[i].Name, _pen.On(on), a: off ? 0.5f : 1);
            _pen.A = 1;
            var index = i;
            _pen.Hit(x, y, wide + 8, h, () => { _sel = index; PressNow(PadButton.A); });
        }
        const float w = 84;
        var gx = right ? r.X - r.Wide - w - 10 : r.X + r.Wide + 10;
        _pen.Blade(gx, r.Y - 9, w, 18, new ParkBlade(Fill: a.Care.Fun / 100, Left: right, Pattern: ParkNeed.Fun));
        _pen.Glyph(ParkGlyph.Fun, right ? gx + w - 10 : gx + 16, r.Y);
        Keys(true, K(KeyA, "Play", PadButton.A), K(KeyB, "Back", PadButton.B));
    }

    // ── A berry in the hand ────────────────────────────────────────────────

    private int _berry;

    private void TakeBerry()
    {
        if (_scene.Residents.Count == 0) return;
        if (_thumbs) _carryTo = _mode == ParkMode.Rose ? _aim : null;
        Go(ParkMode.Carry);
        // A finger picks who gets it: the view stays where it is.
        if (_thumbs) return;
        if (_aim is null || ParkLife.IsVisitor(_aim) || Aimed is null) StepAim(1, true);
    }

    private void PressCarry(PadButton button, int way, ParkPokemon? mon)
    {
        switch (button)
        {
            case PadButton.B: Shut(); return;
            case PadButton.L or PadButton.R: _berry = (_berry + (button == PadButton.R ? 1 : 4)) % 5; return;
            case PadButton.Left or PadButton.Right: StepAim(way == 1 ? 1 : -1, true); return;
            case PadButton.Y: Picnic(); return;
            case PadButton.A when mon is not null: Give(mon, _berry, new SKPoint(_pen.W - 140, _pen.H + 12)); return;
        }
    }

    private void Give(ParkPokemon mon, int flavor, SKPoint from)
    {
        if (_flyers.Count > 0) return;
        _flyers.Add(new ParkFlyer(ParkGlyph.Berries[flavor], from, mon.Id, Clock, () => Feed(mon, flavor)));
    }

    private void Picnic()
    {
        foreach (var mon in _scene.Residents)
            if (Aimable(mon.Id)) Rise(mon.Id, ParkNeed.Hunger);
        for (var i = 0; i < _scene.Residents.Count; i++) _scene.Interact(i, Clock, "snack");
        Shut();
        _scene.Notify("Picnic time! There's enough for everyone.");
        SaveCare();
    }

    private bool Aimable(string id) => _scene.Life[id] is { } a && Outside(a) && OnScreen(a);

    private void DrawCarry()
    {
        var come = ParkPen.Out((Age - 60) / 160f);
        foreach (var a in _scene.Life.Actors)
        {
            var id = a.Resident.Id;
            if (ParkLife.IsVisitor(id) || !Outside(a) || !OnScreen(a) || id == _aim && _words?.Id == id) continue;
            var box = BoxU(a);
            var me = id == _aim;
            if (!me && a.Care.Hunger > 92) continue;
            var (w, h, v) = (me ? 60f : 30f, me ? 11f : 6f, a.Care.Hunger / 100);
            var liking = LookedAt(a);
            _pen.A = Math.Clamp(come * (me ? 1 : 0.95f), 0, 1);
            _pen.Blade(box.MidX - w / 2 - 2, box.Top - h - 7, w, h, new ParkBlade(Fill: v, Pattern: me ? ParkNeed.Hunger : null, Gain: me ? liking > 0 ? 0.23f : liking < 0 ? 0.06f : 0.14f : 0));
            _pen.A = 1;
        }
        if (Aimed is { } aimed && Outside(aimed) && _words is null)
        {
            Tag(aimed);
            var liking = LookedAt(aimed);
            var say = aimed.Care.Hunger > 92 ? "It isn't hungry" : liking == 1 ? "Its favorite" : liking == -1 ? "It hates this" : liking == 0 ? "It eats it" : "Will it like it?";
            var box = BoxU(aimed);
            _pen.Air(box.MidX, Math.Min(box.Bottom + 24, _pen.H - 48), say, align: SKTextAlign.Center);
        }
        // The hand of berries, held up from the corner.
        var e = ParkPen.Out(Age / 180f);
        const float wide = 278, high = 46;
        var (x, y) = (_pen.W - wide * e, _pen.H - 72);
        _pen.Poly(Paper, 1, new(x + 14, y), new(_pen.W, y), new(_pen.W, y + high), new(x, y + high));
        for (var i = 0; i < 5; i++)
        {
            var on = i == _berry;
            var (bx, by) = (x + 34 + i * 27, y + 23 - (on ? 3 + MathF.Abs(_pen.Wave(260)) * 2 : 0));
            if (_heldBerry == i) continue;
            _pen.Glyph(ParkGlyph.Berries[i], bx, by, on ? 3 : 2);
            var index = i;
            _pen.Hit(bx - 13, y, 27, high, () => _berry = index);
        }
        _pen.Plate(x + 160, y + 6, 1, 34, _pen.T.Hi);
        _pen.Text(x + 180, y + 15, ParkTaste.Berries[_berry] + " Berry", PaperInk);
        _pen.Text(x + 176, y + 31, NatureFacts.FlavorNames[_berry], PaperSoft);
        if (_heldBerry is { } held && _touches.Count == 1) { var at = InUnits(_touches.Values.First()); _pen.Glyph(ParkGlyph.Berries[held], at.X, at.Y - 16, 3); }
        Keys(true, K(KeyA, "Give", PadButton.A), K(KeyLr, "Berry", PadButton.R), K(KeyY, "Picnic", PadButton.Y), K(KeyB, "Put away", PadButton.B));
    }

    /// <summary>What is known of its taste for the berry in the hand: 1 its favorite, −1 it hates it, 0 neither, 2 not known.</summary>
    private int LookedAt(ParkActor a)
    {
        if (LookOf(a.Resident.Id) is not { } mon) return 2;
        var (known, taste) = (a.Care.TasteKnown, ParkTaste.Reaction(NatureOf(mon), _berry));
        if (taste > 0 && (known & 1) != 0) return 1;
        if (taste < 0 && (known & 2) != 0) return -1;
        return known == 3 ? 0 : 2;
    }

    // ── Where the ball lands, where to dig ─────────────────────────────────

    private ParkPoint _mark;
    private bool _digging, _thrown;

    private static bool CanLand(ParkPoint p, ParkActor a) => ParkMap.Park.CanOccupy(p.X, p.Y, a.Allowed);

    private static ParkPoint ClearSpot(ParkActor a, int side)
    {
        foreach (var (dx, dy) in new[] { (62, 14), (-62, 14), (40, 30), (-40, 30), (34, 0), (-34, 0), (0, 34), (0, -30) })
            if (CanLand(new(a.X + dx * side, a.Y + dy), a)) return new(a.X + dx * side, a.Y + dy);
        return new(a.X, a.Y);
    }

    private void PressThrow(PadButton button, int way)
    {
        if (button == PadButton.B) { if (_scene.Life.Game is { Kind: ParkGameKind.Dig }) QuitGame(); Shut(); return; }
        if (_thrown || Aimed is not { } a) return;
        if (way >= 0)
        {
            var (dx, dy) = way switch { 0 => (0, -9), 1 => (9, 0), 2 => (0, 9), _ => (-9, 0) };
            MoveMark(_mark.X + dx, _mark.Y + dy);
        }
        else if (button == PadButton.A) Launch(a);
    }

    private void MoveMark(float x, float y)
    {
        // Never out of the view: the ball is aimed at what is seen.
        var (from, to) = (_scene.Camera.ToMap(0, 0), _scene.Camera.ToMap(_canvas.CanvasSize.Width, _canvas.CanvasSize.Height));
        _mark = new(Math.Clamp(x, from.X + 10, to.X - 10), Math.Clamp(y, from.Y + 14, to.Y - 18));
    }

    private void Launch(ParkActor a)
    {
        var id = a.Resident.Id;
        if (!CanLand(_mark, a)) { _whyAt = -1; Refuse(_digging ? "It can't dig there." : "The ball can't land there."); _pressedAt = Clock; return; }
        if (_digging)
        {
            var dig = _scene.Life.StartDig(id, _mark);
            _overAt = 0;
            if (!dig.Accepted) Shut();
            else _thrown = true;
            Say(id, dig);
            return;
        }
        Rise(id, ParkNeed.Fun);
        var fetch = _scene.Life.Fetch(id, _mark);
        if (!fetch.Accepted) { _rises.Clear(); Shut(); Say(id, fetch); return; }
        Deed(ParkDeed.Fetch, id);
        _thrown = true;
        if (fetch.Line is { } line) Refuse(line);
    }

    private void DrawThrow()
    {
        if (Aimed is not { } a) return;
        if (!_thrown)
        {
            var can = CanLand(_mark, a);
            if (!_digging)
            {
                Arc(new(a.X, a.Y - 10), _mark, 34);
                var hand = U(a.X, a.Y - 30);
                _pen.Glyph(ParkGlyph.Ball, hand.X, hand.Y - 14 + _pen.Wave(200) * 2, 3);
            }
            else
            {
                var hole = U(_mark.X, _mark.Y);
                _pen.Glyph(ParkGlyph.Dig, hole.X, hole.Y - 20 - MathF.Abs(_pen.Wave(200)) * 4, 3, can ? 1 : 0.4f);
            }
            GroundMark(_mark, can);
            Keys(true, K([.. Upright, .. Sideways], "Aim"), K(KeyA, _digging ? "Dig here" : "Throw", PadButton.A), K(KeyB, "Stop", PadButton.B));
        }
        else Keys(false, K(KeyB, "Stop", PadButton.B));
    }

    // ── Games with rules: a race, hide and seek, a brush, training ─────────

    private int _rubbed = -1;
    private long _rubbedAt = -10_000, _cheeredAt = -10_000, _flashAt = -10_000, _missedAt = -10_000;
    private int _blocked;
    /// <summary>When the game ended; its result is up until a little after.</summary>
    private long _overAt;

    private void PressPlaying(PadButton button, int way)
    {
        var life = _scene.Life;
        if (button == PadButton.B) { QuitGame(); Shut(); return; }
        if (life.Game is not { Stage: not ParkGameStage.Over } game) return;
        switch (_mode)
        {
            case ParkMode.Race when button == PadButton.A: life.Cheer(game.HostId); _cheeredAt = Clock; break;
            case ParkMode.Hide when EyesShut: break;
            case ParkMode.Hide when way >= 0: MoveSeekCursor(way is 1 or 2 ? 1 : -1); break;
            case ParkMode.Hide when button == PadButton.A && _scene.SeekCursor is { } spot: Seek(game, spot); break;
            case ParkMode.Hide when button == PadButton.A: MoveSeekCursor(1); break;
            case ParkMode.Brush when way is 1 or 3: if (way != _rubbed) { life.Brush(60); (_rubbed, _rubbedAt) = (way, Clock); } break;
            case ParkMode.Brush when button == PadButton.A: life.Brush(25); (_rubbed, _rubbedAt) = (_rubbed == 1 ? 3 : 1, Clock); break;
            case ParkMode.Spar when button == PadButton.A: life.Block(); break;
        }
    }

    private void Seek(ParkGame game, ParkPoint at)
    {
        if (_scene.Life.Seek(at)) Deed(ParkDeed.Found, game.HostId);
        else _missedAt = Clock;
    }

    // With the pad, hide and seek steps through the places one could hide.
    private ParkSpot[] HidingPlaces(ParkGame game)
    {
        var place = ParkMap.Park.RegionAt(game.Spot.X, game.Spot.Y);
        return [.. ParkMap.Park.Spots.Where(s => s.Kind == ParkSpotKind.Hide && place.Contains(s.X, s.Y)).OrderBy(s => s.X)];
    }

    private void MoveSeekCursor(int delta)
    {
        if (_scene.Life.Game is not { Kind: ParkGameKind.HideAndSeek } game || HidingPlaces(game) is not { Length: > 0 } spots) return;
        _seekCursor = ((_seekCursor < 0 && delta < 0 ? 0 : _seekCursor) + delta + spots.Length) % spots.Length;
        _scene.SeekCursor = new ParkPoint(spots[_seekCursor].X, spots[_seekCursor].Y);
    }

    /// <summary>Counting to ten: the park is not seen while it hides.</summary>
    private bool EyesShut => Age < 3400 || _scene.Life.Game is { Kind: ParkGameKind.HideAndSeek, Stage: ParkGameStage.Starting };

    /// <summary>Follows the game being played: its end, its ball come back, its result.</summary>
    private void StepPlaying(long now)
    {
        var game = _scene.Life.Game;
        if (game is { Stage: ParkGameStage.Over })
        {
            if (_overAt == 0) { _overAt = now; Finished(game); }
            // It takes its bow, then the park goes on.
            else if (now - _overAt > 2600 && _words?.Id != game.HostId) { QuitGame(); if (Playing) Shut(); SaveCare(); }
            return;
        }
        if (_mode is ParkMode.Race or ParkMode.Hide or ParkMode.Brush or ParkMode.Spar && game is null) { Shut(); return; }
        if (_mode == ParkMode.Throw && _thrown && !_digging && _scene.Life.Ball is null) { _thrown = false; (_modeAt, _keysAt) = (now, now); }
        if (_mode == ParkMode.Throw && _thrown && _digging && game is null) Shut();
        if (_mode == ParkMode.Spar && game is not null)
        {
            if (game.Blocked > _blocked) _flashAt = now;
            _blocked = game.Blocked;
        }
    }

    private bool Playing => _mode is ParkMode.Race or ParkMode.Hide or ParkMode.Brush or ParkMode.Spar || _mode == ParkMode.Throw && _digging;

    private void Finished(ParkGame game)
    {
        if (game.Treasure is { } treasure) _treasures.Add(treasure);
        if (ParkGoals.DeedOf(game) is { } deed) Deed(deed, game.HostId);
        if (game.Result is { } result) Speak(game.HostId, result, "Joyous");
    }

    private void QuitGame()
    {
        _scene.Life.EndGame();
        _scene.SeekCursor = null;
        _scene.Viewport.Resume();
    }

    /// <summary>The rail is the race: a head's place on it is its place in the run.</summary>
    private void DrawRace()
    {
        if (_scene.Life.Game is not { Kind: ParkGameKind.Race } game) return;
        var now = _pen.Now;
        var (start, finish) = (_scene.Life.RaceStart, _scene.Life.RaceFinish);
        var y = 26 - (1 - ParkPen.Out(Age / 220f)) * 60;
        var (x0, x1) = (92f, _pen.W - 80);
        _pen.Blade(-20, y, _pen.W + 50, 16);
        for (var i = 0; i <= 10; i++) _pen.Rect(ParkPen.Mix(x0, x1, i / 10f) + 4, y + 3, 1, 6, _pen.T.Line);
        _pen.Glyph(ParkGlyph.Race, x1 + 26, y + 4, 3);
        foreach (var id in game.Players.OrderBy(id => id == game.HostId))
        {
            if (_scene.Life[id] is not { } racer || LookOf(id) is not { } look) continue;
            var p = game.Finished.Contains(id) ? 1 : Math.Clamp((racer.X - start.X) / (finish.X - start.X), 0, 1);
            var x = ParkPen.Mix(x0, x1, _pen.Go("rail" + id, p, 120, 24));
            if (id == game.HostId)
            {
                _pen.Poly(ParkTone.Air, 1, new(x + 2, y + 13), new(x - 4, y + 20), new(x + 8, y + 20));
                Icon(look, x + 2, y + 29 - (now - _cheeredAt < 140 ? 4 : 0));
            }
            else { _pen.Plate(x - 1, y - 2, 3, 20, _pen.T.Hi); Icon(look, x + 2, y - 4); }
        }
        var since = _scene.Life.Now - game.StageSince;
        if (game.Stage == ParkGameStage.Countdown) Count(3 - (int)(since / 1000), since % 1000 / 1000f);
        else if (game.Stage == ParkGameStage.Playing && since < 800) _pen.Air(_pen.MidX + 6, _pen.MidY - 12, "Go!", 5, SKTextAlign.Center);
        else if (game.Stage == ParkGameStage.Starting) _pen.Air(_pen.MidX, _pen.MidY - 12, "To the start…", 2, SKTextAlign.Center);
        if (game.Stage == ParkGameStage.Playing && _scene.Life[game.HostId] is { } host && !game.Finished.Contains(game.HostId))
        {
            var box = BoxU(host);
            _pen.Blade(box.MidX - 26, box.Bottom + 6, 50, 9, new ParkBlade(Fill: Math.Clamp((host.BoostUntil - _scene.Life.Now) / 600f, 0, 1)));
        }
        Keys(true, K(KeyA, "Cheer", PadButton.A), K(KeyB, "Stop", PadButton.B));
    }

    private void Count(int number, float part)
    {
        if (number > 0) _pen.Air(_pen.MidX + 6, _pen.MidY - 12, $"{number}", part < 0.25f ? 6 : 5, SKTextAlign.Center);
    }

    /// <summary>The player's own eyelids close while it hides, and open on a park where it is not to be seen.</summary>
    private void DrawHide()
    {
        if (_scene.Life.Game is not { Kind: ParkGameKind.HideAndSeek } game || _scene.Life[game.HostId] is not { } host) return;
        var name = host.Resident.Name;
        var shut = _pen.Go("lids", EyesShut ? 1 : 0, 150, 25);
        if (Age < 30) _pen.Set("lids", 0);
        if (shut > 0.02f)
        {
            var (half, slant) = (_pen.MidY * Math.Min(1, shut), 58 * (1 - Math.Min(1, shut)));
            _pen.Poly(_pen.T.Deep, 1, new(0, -80), new(_pen.W, -80), new(_pen.W, half - slant), new(0, half - slant * 0.3f));
            _pen.Poly(_pen.T.Deep, 1, new(0, _pen.H - half + slant * 0.3f), new(_pen.W, _pen.H - half + slant), new(_pen.W, _pen.H + 80), new(0, _pen.H + 80));
        }
        if (EyesShut)
        {
            if (shut < 0.96f) return;
            _pen.Rect(0, _pen.MidY, _pen.W, 1, _pen.T.Low);
            var count = Age < 3100 ? Math.Clamp(10 - (int)((Age - 260) / 284), 1, 10) : 1;
            _pen.Text(_pen.MidX, _pen.MidY - 24, $"{count}", SKColors.White, 5, SKTextAlign.Center);
            _pen.Text(_pen.MidX, _pen.MidY + 26, $"{name} is hiding", ParkTone.AirSoft, align: SKTextAlign.Center);
            return;
        }
        if (game.Stage == ParkGameStage.Over) return;
        var spots = HidingPlaces(game);
        for (var i = 0; i < spots.Length; i++)
        {
            var spot = new ParkPoint(spots[i].X, spots[i].Y);
            var at = U(spot.X, spot.Y - 8);
            if (at.X < -10 || at.X > _pen.W + 10) continue;
            if (_seekCursor == i)
            {
                var shake = _pen.Now - _missedAt < 300 ? MathF.Sin(_pen.Now / 16f) * 4 : 0;
                GroundMark(new(spot.X, spot.Y - 6), true);
                _pen.Icon("art_search", at.X + shake, at.Y - 30 + _pen.Wave(200) * 2, ParkTone.Air);
            }
            else
            {
                _pen.Plate(at.X - 6, at.Y + 5, 12, 5, ParkTone.AirShade, 0.7f);
                _pen.Plate(at.X - 6, at.Y + 3, 12, 4, ParkTone.Air);
            }
            var index = i;
            _pen.Hit(at.X - 26, at.Y - 26, 52, 52, () => { _seekCursor = index; _scene.SeekCursor = spot; Seek(game, spot); });
        }
        var e = ParkPen.Out((Age - 3400) / 200f);
        var text = $"Find {ParkPen.Cut(name, 120)}";
        var w = ParkPen.Wide(text) + 60;
        if (_thumbs)
        {
            _pen.Blade(60, 9 - (1 - e) * 40, w - 20, 26, new ParkBlade(Fill: Math.Clamp((game.Deadline - _scene.Life.Now) / (float)ParkLife.SeekMilliseconds, 0, 1)));
            _pen.Text(82, 22 - (1 - e) * 40, text, _pen.T.Text, shade: _pen.T.Halo, outline: true);
            if (game.Tries > 0) _pen.Air(w + 66, 22 - (1 - e) * 40, game.Tries == 1 ? "1 look" : $"{game.Tries} looks");
            return;
        }
        _pen.Blade(-20, 14 - (1 - e) * 40, w, 22, new ParkBlade(Fill: Math.Clamp((game.Deadline - _scene.Life.Now) / (float)ParkLife.SeekMilliseconds, 0, 1)));
        _pen.Text(14, 25 - (1 - e) * 40, text, _pen.T.Text, shade: _pen.T.Halo, outline: true);
        if (game.Tries > 0) _pen.Air(w + 4, 25 - (1 - e) * 40, game.Tries == 1 ? "1 look" : $"{game.Tries} looks");
        Keys(true, K(Sideways, "Spot"), K(KeyA, "Look here", PadButton.A), K(KeyB, "Give up", PadButton.B));
    }

    private void DrawBrush()
    {
        if (Aimed is not { } a || _scene.Life.Game is not { Kind: ParkGameKind.Brush } game) return;
        var box = BoxU(a);
        var r = RoseOf(a);
        const float w = 150;
        if (_words is null && game.Stage != ParkGameStage.Over)
        {
            var k = _pen.Go("rub", _rubbed switch { 1 => 1, 3 => -1, _ => 0 }, 300, 20);
            var (x, y) = (box.MidX, box.MidY);
            if (_touches.Count == 1 && _downHit is null) { var at = InUnits(_touches.Values.First()); (x, y) = (at.X - k * 26, at.Y - 10); }
            _pen.Glyph(ParkGlyph.Brush, x + k * 26, y - 4 - MathF.Abs(k) * 4, 4);
            if (_pen.Now - _rubbedAt < 200) for (var i = 0; i < 3; i++) _pen.Rect(x + k * 26 + 12 * (i - 1), y - 22 - i * 3, 2, 2, ParkTone.Air);
        }
        _pen.Blade(r.X - w / 2, r.Y + r.High + 8, w, 20, new ParkBlade(Fill: game.Progress, Pattern: ParkNeed.Fun));
        _pen.Glyph(ParkGlyph.Fun, r.X - w / 2 + 14, r.Y + r.High + 18);
        if (_thumbs) Keys(true, K(KeyA, "Brush", PadButton.A));
        else Keys(true, K(Sideways, "Brush"), K(KeyB, "Stop", PadButton.B));
    }

    /// <summary>Two blades close on it: block when they meet.</summary>
    private void DrawSpar()
    {
        if (Aimed is not { } a || _scene.Life.Game is not { Kind: ParkGameKind.Spar } game) return;
        var r = RoseOf(a);
        const float h = 34, w = 120;
        var now = _pen.Now;
        if (game.Stage == ParkGameStage.Countdown) Count(3 - (int)((_scene.Life.Now - game.StageSince) / 834), (_scene.Life.Now - game.StageSince) % 834 / 834f);
        if (game.Stage != ParkGameStage.Over)
        {
            var flash = now - _flashAt < 260;
            var on = game.Striking && !game.Answered || flash ? 1f : 0;
            var gap = r.Wide + 4 + _pen.Go("strike", game.Striking || flash ? 0 : game.Winding ? 70 : 150, game.Striking ? 1500 : 200, game.Striking ? 70 : 24);
            var shake = game.Winding && !game.Striking ? MathF.Sin(now / 22f) * 3 : 0;
            _pen.Blade(r.X - gap - w - h * ParkPen.Lean + shake, r.Y - h / 2, w, h, new ParkBlade(On: on));
            _pen.Blade(r.X + gap - shake, r.Y - h / 2, w, h, new ParkBlade(On: on));
            if (flash || on > 0) _pen.Air(r.X, r.Y - r.High - 16, flash ? "Blocked!" : "Now!", 2, SKTextAlign.Center);
        }
        for (var i = 0; i < ParkLife.SparRounds; i++)
            _pen.Blade(r.X - 100 + i * 25, r.Y + r.High + 10, 20, 9, new ParkBlade(Fill: i < game.Blocked ? 1 : 0, Alpha: i < game.Round ? 0.5f : 0.94f));
        Keys(true, K(KeyA, "Block", PadButton.A), K(KeyB, "Stop", PadButton.B));
    }

    // ── Everything about one, in strips from the edge ──────────────────────

    private int _tab;
    private long _stripsAt;

    private void OpenAbout()
    {
        Go(ParkMode.About);
        (_tab, _stripsAt) = (0, Clock);
        ZoomTo(ScaleFor(12));
    }

    private sealed record ParkFriend(ParkPokemon Mon, ParkCardPaint.BondRow Bond);

    private ParkFriend[] FriendsOf(ParkPokemon mon) => [.. _scene.Residents.Where(o => o.Id != mon.Id).Select(o =>
    {
        var (friendship, rivalry) = _relations.GetValueOrDefault(ParkRelationship.KeyFor(mon.Id, o.Id));
        return new ParkFriend(o, new ParkCardPaint.BondRow(o.Name, _scene.Life.FeelingOf(mon.Id, o.Id), friendship, rivalry));
    }).OrderByDescending(f => (f.Bond.Kind == ParkPairKind.None ? 0 : 100) + Math.Abs(f.Bond.Friendship) + f.Bond.Rivalry)];

    private ParkCardPaint.AboutRow[] FactsOf(ParkPokemon mon) => _scene.Life[mon.Id] is { } a ? [.. AboutRows(mon, a, a.Care)] : [];

    private void PressAbout(PadButton button, int way, ParkPokemon? mon)
    {
        if (button == PadButton.B || mon is null) { ZoomTo(ScaleFor(6)); Go(ParkMode.Rose); return; }
        if (button is PadButton.L or PadButton.R)
        {
            (_tab, _sel, _stripsAt) = (1 - _tab, 0, Clock);
            ZoomTo(ScaleFor(_tab == 1 ? 5 : 12));
            return;
        }
        if (way is 1 or 3) { StepAim(way == 1 ? 1 : -1, true); (_stripsAt, _sel) = (Clock, 0); return; }
        var count = _tab == 0 ? FactsOf(mon).Length + 2 : _scene.Residents.Count - 1;
        if (way >= 0 && count > 0) { _sel = Math.Clamp(_sel + (way == 2 ? 1 : -1), 0, count - 1); return; }
        if (button != PadButton.A) return;
        if (_tab == 1)
        {
            if (FriendsOf(mon) is { } friends && _sel < friends.Length) { Aim(friends[_sel].Mon.Id, true); (_stripsAt, _sel) = (Clock, 0); }
            return;
        }
        if (_sel == count - 2) { Shut(); MainThread.BeginInvokeOnMainThread(() => _ = FindInBoxAsync(mon)); }
        else if (_sel == count - 1 && _thumbs) SendItHome(mon);
        else if (_sel == count - 1) Go(ParkMode.Window, new AskWindow(this, $"{mon.Name} goes home", "The original never left its box.", "Leave the park", "Stay", () => SendHome(mon)));
    }

    private void SendHome(ParkPokemon mon)
    {
        _park.RemoveVisitor(mon.Id); _care.Remove(mon.Id); _daycare.Forget(mon.Id);
        _aim = null;
        Reload();
        _scene.Notify($"{mon.Name} went back to its box.");
    }

    private void DrawAbout()
    {
        if (AimedResident is not { } mon || Aimed is not { } a) return;
        const float slope = ParkPen.Lean * 0.55f;
        var t = _pen.T;
        float Edge(float y) => _pen.MidX + 10 + (_pen.MidY - y) * slope;
        float Come(int i) => ParkPen.Out((_pen.Now - _stripsAt - i * 26) / 200f);
        void Strip(int i, float y, float h, ParkBlade blade, Action<float, float> paint)
        {
            var x = Edge(y + h / 2) + (1 - Come(i)) * 330;
            _pen.Blade(x, y, _pen.W + 28 - x, h, blade with { Slope = slope });
            paint(x + 18 + (h > 24 ? 4 : 0), y);
        }
        Strip(0, 14, 42, new ParkBlade(), (x, y) =>
        {
            var name = ParkPen.Cut(mon.Name, _pen.W - 100 - x, 2);
            _pen.Text(x + 2, y + 14, name, t.Text, 2);
            if (mon.Shiny) _pen.Glyph(ParkGlyph.Spark, x + 14 + ParkPen.Wide(name, 2), y + 14, 1);
            _pen.Text(x - 2, y + 33, Personality(mon).Trait, t.Soft);
            _pen.Hearts(_pen.W - 94, y + 16, a.Care.Hearts());
        });
        var tx = Edge(68) + 14 + (1 - Come(1)) * 300;
        foreach (var (name, i) in new[] { "About", "Friends" }.Select((n, i) => (n, i)))
        {
            var w = ParkPen.Wide(name) + 22;
            _pen.Blade(tx, 60, w, 18, new ParkBlade(On: _tab == i ? 1 : 0, Slope: slope));
            _pen.Text(tx + 13, 69, name, _tab == i ? t.Ink : t.Soft);
            var index = i;
            _pen.Hit(tx, 58, w, 22, () => { if (_tab != index) PressNow(PadButton.R); });
            tx += w + 3;
        }
        _pen.Key(KeyLr, tx + 20, 69);
        if (_tab == 0) AboutStrips(mon, a, Strip); else FriendStrips(mon, a, Strip, Edge);
        Keys(true, K(Upright, "Read"), K(Sideways, "Pokémon"), K(KeyB, "Back", PadButton.B));
    }

    private void AboutStrips(ParkPokemon mon, ParkActor a, Action<int, float, float, ParkBlade, Action<float, float>> strip)
    {
        var t = _pen.T;
        var facts = FactsOf(mon);
        var count = facts.Length + 2;
        // The line under the hand opens to all its words; the others keep to one.
        var room = _pen.W - (_pen.MidX + 138) - 20;
        var words = _sel < facts.Length ? ParkPen.Wrap(facts[_sel].Text, room) : [];
        float High(int i) => i == _sel && words.Count > 1 ? 24 + (words.Count - 1) * 13 : 24;
        const float top = 84;
        var bottom = _pen.H - 30;
        var first = 0;
        while (first < _sel && Enumerable.Range(first, _sel - first + 1).Sum(i => High(i) + 3) + (_sel < count - 1 ? 27 : 0) > bottom - top) first++;
        var y = top;
        for (var i = first; i < count && y + High(i) <= bottom + 2; i++)
        {
            var (index, h) = (i, High(i));
            var on = i == _sel ? 1f : 0;
            strip(i - first + 2, y, h, new ParkBlade(On: on), (x, y0) =>
            {
                x -= h > 24 ? 4 : 0;
                var (ink, soft) = on > 0 ? (t.Ink, t.Low) : (t.Text, t.Soft);
                if (index < facts.Length)
                {
                    _pen.Text(x, y0 + 12, ParkPen.Cut(facts[index].Title, 90), soft);
                    var lines = index == _sel ? words : [ParkPen.Cut(facts[index].Text, _pen.W - x - 108)];
                    for (var l = 0; l < lines.Count; l++) _pen.Text(x + 94 - l * 2, y0 + 12 + l * 13, lines[l], ink);
                }
                else
                {
                    _pen.Icon(index == count - 2 ? "art_boxes" : "art_quit", x + 8, y0 + 12, soft);
                    _pen.Text(x + 24, y0 + 12, index == count - 2 ? "Find in its box" : "Leave the park", ink);
                }
                _pen.Hit(x - 20, y0, 330, h, () => { if (_sel == index) PressNow(PadButton.A); else { _sel = index; if (index >= facts.Length) PressNow(PadButton.A); } });
            });
            y += h + 3;
        }
        if (first > 0) _pen.Key("▲", _pen.W - 14, 69);
        else if (y < bottom && first + (int)((bottom - top) / 27) < count) _pen.Key("▼", _pen.W - 14, 69);
    }

    private void FriendStrips(ParkPokemon mon, ParkActor a, Action<int, float, float, ParkBlade, Action<float, float>> strip, Func<float, float> edge)
    {
        var t = _pen.T;
        var friends = FriendsOf(mon);
        if (friends.Length == 0) { strip(2, 84, 24, new ParkBlade(), (x, y) => _pen.Text(x, y + 12, "No one else lives here yet.", t.Soft)); return; }
        var fit = Math.Max(1, (int)((_pen.H - 30 - 84) / 31));
        var first = Math.Clamp(_sel - fit + 2, 0, Math.Max(0, friends.Length - fit));
        for (var i = first; i < Math.Min(friends.Length, first + fit); i++)
        {
            var (f, index) = (friends[i], i);
            var against = f.Bond.Rivalry > Math.Max(0, f.Bond.Friendship) || f.Bond.Kind is ParkPairKind.Rivals or ParkPairKind.Fears or ParkPairKind.Hunts;
            var much = Math.Clamp(Math.Max(against ? f.Bond.Rivalry : f.Bond.Friendship, f.Bond.Kind == ParkPairKind.None ? 0 : 60) / 100f, 0, 1);
            var on = i == _sel ? 1f : 0;
            strip(i - first + 2, 84 + (i - first) * 31, 28, new ParkBlade(On: on, Fill: much), (x, y) =>
            {
                Icon(f.Mon, x + 12, y + 10);
                var ink = on > 0 ? t.Ink : t.Text;
                SKColor? shade = on > 0 ? null : t.Halo;
                _pen.Text(x + 36, y + 14, ParkPen.Cut(f.Mon.Name, 110), ink, shade: shade, outline: true);
                _pen.Text(_pen.W - 12, y + 14, Sentence(ParkCardPaint.BondWord(f.Bond)), ink, align: SKTextAlign.Right, shade: shade, outline: true);
                _pen.Hit(x - 20, y, 330, 28, () => { if (_sel == index) PressNow(PadButton.A); else _sel = index; });
            });
        }
        // The same thing over the heads still in sight.
        foreach (var f in friends)
        {
            if (_scene.Life[f.Mon.Id] is not { } other || !Outside(other) || !OnScreen(other)) continue;
            var box = BoxU(other);
            if (box.MidX > edge(box.Top) - 10) continue;
            var hearts = f.Bond.Kind == ParkPairKind.Love || f.Bond.Friendship >= 40 ? 2 : f.Bond.Friendship >= 15 || f.Bond.Kind is ParkPairKind.Family or ParkPairKind.Friends ? 1 : 0;
            if (f.Bond.Rivalry >= 15 || f.Bond.Kind is ParkPairKind.Rivals or ParkPairKind.Hunts) _pen.Glyph(ParkGlyph.Spark, box.MidX, box.Top - 10, 2, 1, ParkTone.Red);
            else for (var i = 0; i < hearts; i++) _pen.Glyph(ParkGlyph.Heart, box.MidX + (i - (hearts - 1) / 2f) * 15, box.Top - 10);
        }
    }

    // ── The photo ──────────────────────────────────────────────────────────

    private long _shotAt = -100_000;
    private SKImage? _print;

    private void PressPhoto(PadButton button, int way)
    {
        switch (button)
        {
            case PadButton.A: if (Clock - _shotAt > 700) { _shotAt = _keysAt = Clock; _ = TakePhotoAsync(); } break;
            case PadButton.B or PadButton.X: Shut(); break;
            case PadButton.Up or PadButton.Down: _scene.Viewport.Zoom(way == 0 ? 1 : -1); break;
            case PadButton.Left or PadButton.Right: StepAim(way == 1 ? 1 : -1); break;
        }
    }

    private void DrawPhoto()
    {
        var e = ParkPen.Out(Age / 200f);
        var s = _pen.Now - _shotAt;
        const float margin = 22;
        var (hw, hh) = ((_pen.MidX - margin) * e, (_pen.MidY - 8 - margin) * e);
        _pen.Corners(new SKRect(_pen.MidX - hw, _pen.MidY - 8 - hh, _pen.MidX + hw, _pen.MidY - 8 + hh), 26, ParkTone.Air, 1, 3);
        var shut = s < 0 ? 0 : s < 90 ? s / 90f : s < 190 ? 1 - (s - 90) / 100f : 0;
        if (shut > 0)
        {
            var half = _pen.MidY * 0.9f * shut;
            _pen.Poly(_pen.T.Deep, 1, new(0, -60), new(_pen.W, -60), new(_pen.W, half), new(0, half * 1.24f));
            _pen.Poly(_pen.T.Deep, 1, new(0, _pen.H - half), new(_pen.W, _pen.H - half * 1.24f), new(_pen.W, _pen.H + 60), new(0, _pen.H + 60));
        }
        if (_print is { } print && s is > 190 and < 2600)
        {
            var q = ParkPen.Ease((s - 190) / 380f);
            var g = Math.Clamp((2600 - s) / 200f, 0, 1);
            var w = ParkPen.Mix(_pen.W - 80, 116, q);
            var h = w * print.Height / print.Width;
            var (x, y) = (ParkPen.Mix(40, _pen.W - 140 + (1 - g) * 160, q), ParkPen.Mix(20, 40, q));
            _pen.Rect(x - 4, y - 4, w + 8, h + 8, Paper);
            _pen.Cloth.Detailed(print, x + w / 2, y + h / 2, w, 1, true);
        }
        else if (BestShot() is { } shot) DrawJudged(shot);
        else _pen.Air(margin + 12, _pen.H - 54, _scene.Region.Name);
        Keys(false, K(KeyA, "Take it", PadButton.A), K(Upright, "Zoom"), K(KeyB, "Close", PadButton.B));
    }

    // ── The park alone ─────────────────────────────────────────────────────

    private (string Text, long At)? _line;

    /// <summary>Nothing but the park, what they are doing over their heads, and a line when something happens.</summary>
    private void DrawWatch()
    {
        // Asleep, one line at a time is enough.
        if (!_asleep) DrawDoings([]);
        if (!_scene.ShowCaptions || Age < 1200) return;
        var now = _pen.Now;
        if (_line is null || now - _line.Value.At > 7000)
        {
            var what = _watching is { } seen && seen.Until > _scene.Life.Now ? seen.Text.Split("! ")[0] : null;
            if (what is null && _asleep)
            {
                var near = _scene.Life.Actors.Where(a => Outside(a) && OnScreen(a) && !ParkLife.IsVisitor(a.Resident.Id)).ToArray();
                if (near.Length > 0 && near[now / 7000 % near.Length] is { } a) what = $"{a.Resident.Name} · {a.Activity}";
            }
            if (what is null) return;
            _line = (what, now);
        }
        var q = now - _line.Value.At;
        _pen.Air(22, _pen.H - 22, ParkPen.Cut(_line.Value.Text, _pen.W - 60), a: Math.Clamp(q / 500f, 0, 1) * Math.Clamp((5200 - q) / 500f, 0, 1));
    }
}
