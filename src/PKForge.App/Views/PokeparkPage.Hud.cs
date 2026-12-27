using System.Collections.Concurrent;
using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The park's own interface, drawn over it. A Pokémon has four needs and the player four gestures, and they are the
/// same four blades: each says how the need is and is the button that answers it. What is not of use now is not there.
/// </summary>
public sealed partial class PokeparkPage
{
    private enum ParkMode { Explore, Rose, Games, Carry, Throw, Race, Hide, Brush, Spar, About, Photo, Watch, Park, Map, Window }

    private const string KeyA = "A", KeyB = "B", KeyX = "X", KeyY = "Y", KeyLr = "LR", KeyPlus = "+", KeyMinus = "−";
    private static readonly string[] Sideways = ["◀", "▶"], Upright = ["▲", "▼"];

    private readonly ParkPen _pen = new();
    private ParkMode _mode = ParkMode.Explore;
    private long _modeAt, _keysAt, _aimAt, _titleAt = -100_000;
    private string? _aim;
    private string _title = "";
    private int _sel;
    // The blade just used, and the one a finger is leaning toward.
    private int _pressed = -1, _over = -1;
    private long _pressedAt;
    private string _why = "";
    private long _whyAt = -100_000;
    /// <summary>The camera's scale before a Pokémon was opened or the park's menu came: it is given back after.</summary>
    private int? _awayScale;

    private long Age => _pen.Now - _modeAt;
    private int ScaleFor(float s) => Math.Max(1, (int)MathF.Round(s * Math.Max(1, _pen.Cloth.Unit) / 3));
    private void ZoomTo(int scale) { if (_scene.Viewport.Target != scale) _scene.Viewport.Zoom(scale - _scene.Viewport.Target); }

    private void Go(ParkMode mode, ParkWindow? window = null)
    {
        if (_mode == ParkMode.Explore && mode is not (ParkMode.Explore or ParkMode.Watch)) _awayScale ??= _scene.Viewport.Target;
        if (mode == ParkMode.Explore && _awayScale is { } before) { ZoomTo(before); _awayScale = null; }
        if (_mode == ParkMode.Watch && mode != ParkMode.Watch) { _spectating = false; _watching = null; }
        if (_window is { } left && left != window) { left.Closed(); _scene.Guise = null; }
        _window = mode == ParkMode.Window ? window : null;
        (_mode, _modeAt, _keysAt, _lastInput) = (mode, Clock, Clock, Clock);
        (_sel, _over, _pressed) = (_window?.Opens ?? 0, -1, -1);
    }

    private long Clock => _clock.ElapsedMilliseconds;

    // ── Who the hand is on ─────────────────────────────────────────────────

    private ParkActor? Aimed => _aim is { } id ? _scene.Life[id] : null;
    private ParkPokemon? AimedResident => _aim is { } id ? _scene.Residents.FirstOrDefault(r => r.Id == id) : null;
    private static bool Wild(string id) => ParkLife.IsVisitor(id) && !ParkLife.IsKeeper(id);

    // The park shows no hand: who is pointed at is said for a moment, then the park is left alone.
    private const long HandStays = 3400, RingStays = 1100;
    private long _handAt = -100_000;
    private (string Id, long At)? _ring;
    private bool HandShown => Clock - _handAt < HandStays;

    /// <summary>Who A opens in the park: what is happening, else the one pointed at or followed, else whoever in view is
    /// up to something, nearest the middle.</summary>
    private string? Subject()
    {
        if (_notes.Count > 0 && _notes[0].Seen > 0 && _scene.Life[_notes[0].What.ActorId] is not null) return _notes[0].What.ActorId;
        if (Aimed is { } aimed && Outside(aimed) && OnScreen(aimed) && (HandShown || _scene.Viewport.Following)) return _aim;
        var now = _scene.Life.Now;
        return _scene.Life.Actors.Where(a => Outside(a) && OnScreen(a))
            .OrderByDescending(a => a.Caption is not null && now - a.CaptionSince is >= 0 and < DoingFor)
            .ThenBy(a => { var p = U(a.X, a.Y - 11); return MathF.Pow(p.X - _pen.MidX, 2) + MathF.Pow(p.Y - _pen.MidY, 2); })
            .FirstOrDefault()?.Resident.Id ?? _aim;
    }

    /// <summary>Pointed at with the pad: outlined for an instant, named a little longer.</summary>
    private void Point(string id) { Aim(id, true); _ring = (id, Clock); }

    /// <param name="hand">The player pointed at it; false when the park goes to it by itself.</param>
    private void Aim(string? id, bool follow, bool hand = true)
    {
        if (id != _aim) { _aim = id; _aimAt = Clock; }
        if (hand) _handAt = Clock;
        _scene.FollowId = id;
        for (var i = 0; i < _scene.Residents.Count; i++)
            if (_scene.Residents[i].Id == id) _selected = i;
        if (follow) _scene.Viewport.Resume();
    }

    private static bool Outside(ParkActor a) => !a.Indoors && !a.Hidden && !a.InShadow && !a.Submerged;

    private ParkPokemon? LookOf(string id) => _scene.LookOf(id);

    /// <summary>The next one on screen that way; past the last, the camera goes and gets the next of the park.</summary>
    private void StepAim(int by, bool residents = false)
    {
        var all = _scene.Life.Actors.Where(a => Outside(a) && (!residents || !ParkLife.IsVisitor(a.Resident.Id))).OrderBy(a => a.X).ToArray();
        if (all.Length == 0) return;
        // The first press only shows who one is on.
        if (!residents && !HandShown && Subject() is { } here) { Point(here); return; }
        var seen = all.Where(a => OnScreen(a)).ToArray();
        var at = Array.FindIndex(seen, a => a.Resident.Id == _aim);
        if (at >= 0 && at + by >= 0 && at + by < seen.Length) { Point(seen[at + by].Resident.Id); return; }
        at = Array.FindIndex(all, a => a.Resident.Id == _aim);
        Point(all[((Math.Max(at, 0) + (at < 0 ? 0 : by)) % all.Length + all.Length) % all.Length].Resident.Id);
    }

    private bool OnScreen(ParkActor a)
    {
        var p = U(a.X, a.Y);
        return p.X > 12 && p.X < _pen.W - 12 && p.Y > 24 && p.Y < _pen.H;
    }

    /// <summary>The nearest one under a point of the screen, in pixels.</summary>
    private string? ActorAt(SKPoint at, float reach = 24)
    {
        var p = _scene.Camera.ToMap(at.X + _edge, at.Y);
        return _scene.Life.Actors.Where(Outside)
            .Select(a => (a.Resident.Id, Far: MathF.Pow(a.X - p.X, 2) + MathF.Pow(a.Y - a.Altitude - 11 - p.Y, 2)))
            .Where(a => a.Far < reach * reach).OrderBy(a => a.Far).Select(a => a.Id).FirstOrDefault();
    }

    // ── From the map to the interface ──────────────────────────────────────

    private SKPoint U(float x, float y)
    {
        var c = _scene.Camera;
        return new(((x - c.Left) * c.Scale - _edge) / _pen.Cloth.Unit, (y - c.Top) * c.Scale / _pen.Cloth.Unit);
    }

    /// <summary>What a Pokémon covers of the interface.</summary>
    private SKRect BoxU(ParkActor a)
    {
        var b = _scene.BoxOf(a.Resident.Id) ?? new SKRect(a.X - 8, a.Y - 24 - a.Altitude, a.X + 8, a.Y - a.Altitude);
        var (from, to) = (U(b.Left, b.Top), U(b.Right, b.Bottom));
        return new SKRect(from.X, from.Y, to.X, to.Y);
    }

    // ── Opening one ────────────────────────────────────────────────────────

    private void Open(string id)
    {
        if (_scene.Life[id] is not { } actor) return;
        // A friend back from the Wilds has nothing to be won: it says what it came to say.
        if (Wild(id) && _scene.Life.CatchTarget(id) is null) { Aim(id, true); MeetOldFriend(id); return; }
        Aim(id, true);
        if (_awayScale is null) _awayScale = _scene.Viewport.Target;
        if (_scene.Viewport.Target < ScaleFor(6)) ZoomTo(ScaleFor(6));
        _pen.Forget("rose");
        Go(ParkMode.Rose);
        _words = null;
        if (LookOf(id) is { } look) IPlatformApplication.Current?.Services.GetService<CryService>()?.Play(look.Species, look.Form, 0);
        // The two that wait for the player's hand open on what they need.
        if (actor.Blocking) Go(ParkMode.Window, new FluteWindow(this, id));
        else if (actor.RescueShore is not null && actor.Activity == "Forgot it cannot swim") Go(ParkMode.Window, new PullWindow(this, id));
    }

    private void Shut() => Go(ParkMode.Explore);

    /// <summary>The gesture its lowest need asks for, among the four (up, right, down, left); −1 for a visitor.</summary>
    private static int Lowest(ParkActor a)
    {
        var low = 0;
        for (var i = 1; i < 4; i++) if (a.Care.Get(Needs[i]) < a.Care.Get(Needs[low])) low = i;
        return low;
    }

    private static readonly ParkNeed[] Needs = [ParkNeed.Social, ParkNeed.Fun, ParkNeed.Energy, ParkNeed.Hunger];
    private static readonly string[] Gestures = ["Talk", "Play", "Relax", "Snack"], NeedNames = ["Friends", "Fun", "Energy", "Food"];

    // ── The four gestures ──────────────────────────────────────────────────

    /// <summary>Talk or relax: the Pokémon acts it out and its words show beside it.</summary>
    private void Spend(ParkPokemon mon, string action)
    {
        var index = _scene.Residents.ToList().FindIndex(r => r.Id == mon.Id);
        if (index < 0) return;
        var need = action == "relax" ? ParkNeed.Energy : ParkNeed.Social;
        var state = _scene.GetResidentState(index, Clock);
        var nearby = _scene.Residents.Where(r => r.Id != mon.Id).OrderBy(_ => Random.Shared.Next()).FirstOrDefault()?.Name;
        var dialogue = ParkDialogueGenerator.Generate(new ParkDialogueContext(mon.Species, mon.Name, HabitatCatalog.TypesFor(mon.Species, mon.Form), _scene.Habitat,
            state.Activity, state.Mood, ParkLife.PersonalityFor(mon.Id), action, nearby), _narrativeMemory.Recent(mon.Id));
        _narrativeMemory.Remember(mon.Id, dialogue.Id);
        Rise(mon.Id, need);
        var reply = _scene.Interact(index, Clock, action);
        if (reply.Accepted && action == "talk") Deed(ParkDeed.Talked, mon.Id);
        Speak(mon.Id, reply.Line ?? dialogue.Text, reply.Line is null ? action == "relax" ? "Normal" : "Happy" : reply.Emotion);
        SaveCare();
    }

    private void Pat(string id)
    {
        Rise(id, ParkNeed.Social);
        var pat = _scene.Life.Pet(id);
        if (pat.Accepted) Deed(ParkDeed.Pat, id);
        Say(id, pat);
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); }
        catch (FeatureNotSupportedException) { }
    }

    /// <summary>One of the five berries from the hand to the Pokémon.</summary>
    private void Feed(ParkPokemon mon, int flavor)
    {
        Rise(mon.Id, ParkNeed.Hunger);
        var reply = _scene.Life.Feed(mon.Id, flavor, NatureOf(mon));
        if (reply.Accepted && reply.Taste > 0) Deed(ParkDeed.LovedBerry, mon.Id);
        var berry = ParkTaste.Berries[Math.Clamp(flavor, 0, 4)];
        var taste = NatureFacts.FlavorNames[Math.Clamp(flavor, 0, 4)].ToLowerInvariant();
        var (line, emotion) = reply.Line is { } own ? (own, reply.Emotion) : reply.Taste switch
        {
            > 0 => ($"{mon.Name} gobbles the {berry} Berry and does a little happy dance. {char.ToUpperInvariant(taste[0])}{taste[1..]} things are its favorite!", "Joyous"),
            < 0 => ($"{mon.Name} takes one bite of the {berry} Berry and makes a face. It stays polite about it, but {taste} flavors are not for it.", "Sigh"),
            _ => ($"{mon.Name} munches the {berry} Berry happily, down to the last crumb.", "Happy")
        };
        Speak(mon.Id, line, emotion);
        SaveCare();
    }

    private int NatureOf(ParkPokemon mon) => ParkTaste.NatureOrGuess(_park.NatureOf(mon), mon.Id);

    /// <summary>A reaction with its own line (a refusal, an accident) is said beside the Pokémon.</summary>
    private void Say(string id, ParkReply reply)
    {
        if (reply.Line is { } line) Speak(id, line, reply.Emotion);
    }

    private void MeetOldFriend(string id)
    {
        var reply = _scene.Life.Befriend(id);
        if (reply.Gift is { } gift) _treasures.Add(gift);
        if (reply.Accepted && _scene.Life.OldFriendOf(id) is null) AchievementService.Current?.RecordBefriend(_scene.Life[id]?.Resident.Shiny == true);
        Say(id, reply);
    }

    // ── A wild visitor ─────────────────────────────────────────────────────

    private void MeetWild(string id, int way)
    {
        if (_scene.Life.CatchTarget(id) is not { } target) { Shut(); return; }
        if (way == 0)
        {
            var reply = _scene.Life.Befriend(id);
            if (reply.Gift is { } gift) _treasures.Add(gift);
            if (reply.Accepted) AchievementService.Current?.RecordBefriend(target.Shiny);
            Say(id, reply);
            return;
        }
        var stood = _scene.Life[id] is { } there ? new SKPoint(there.X, there.Y) : SKPoint.Empty;
        var result = _scene.Life.TryCatch(id, way switch { 1 => ParkApproach.Ball, 2 => ParkApproach.Wait, _ => ParkApproach.Berry });
        if (result.Outcome == ParkCatchOutcome.Caught && result.Target is { } caught)
        {
            AchievementService.Current?.RecordBefriend(caught.Shiny);
            _newFriend = (caught, _scene.LookOf(id)?.Form ?? 0, stood);
            Speak(id, result.Line, "Joyous", () => Go(ParkMode.Window, new OriginWindow(this, caught)), stay: true);
            return;
        }
        Speak(id, result.Line, "Normal", result.Outcome == ParkCatchOutcome.Fled ? Shut : null);
    }

    // The one that chose to come along, no longer of the park's life: it still stands where it was until it is settled where it goes.
    private (ParkCatchTarget Who, int Form, SKPoint At)? _newFriend;

    private void DrawNewFriend()
    {
        if (_newFriend is not { } friend) return;
        if (_words?.Id != friend.Who.Id && _window is not OriginWindow) { _newFriend = null; return; }
        if (_window is OriginWindow { Gone: true }) return;
        var who = friend.Who;
        if (_walking.GetFrame(who.Species, friend.Form, who.Shiny, ParkPose.Hop, 0, Clock) is not { } frame) return;
        var at = U(friend.At.X, friend.At.Y);
        var (cx, cy) = (frame.Source.MidX, frame.Source.MidY);
        var seen = new SKRect(cx + frame.Bounds.Left, cy + frame.Bounds.Top, cx + frame.Bounds.Right, cy + frame.Bounds.Bottom);
        var one = _scene.Camera.Scale / Math.Max(1, _pen.Cloth.Unit);
        var k = one * _walking.GetScale(who.Species, friend.Form, who.Shiny);
        var image = SpriteImages.Of(frame.Bitmap);
        foreach (var (dx, dy) in new[] { (-one, 0f), (one, 0f), (0f, -one), (0f, one) }) _pen.Picture(image, seen, at.X + dx, at.Y + dy, k, feet: true, tint: SKColors.White);
        _pen.Picture(image, seen, at.X, at.Y, k, feet: true);
    }

    // ── Buttons ────────────────────────────────────────────────────────────

    private void Press(PadButton button)
    {
        lock (_renderGate)
        {
            _runs = 0;
            PressNow(button);
        }
        if (_active) _canvas.InvalidateSurface();
    }

    // ── What is heard ──────────────────────────────────────────────────────

    /// <summary>How deep in the menus: 0 is the park, a game or an evolution.</summary>
    private int MenuDepth => _mode switch
    {
        ParkMode.Rose => 1,
        ParkMode.Games or ParkMode.About => 2,
        ParkMode.Park => _page is null ? 1 : 2,
        ParkMode.Map => 1,
        ParkMode.Window when _window is { } window and not EvolveWindow => 3 + window.Inside,
        _ => 0,
    };

    /// <summary>All a direction can move or change in a menu; null in the park, where it moves the camera.</summary>
    private object? MenuCursor => _mode switch
    {
        ParkMode.Games or ParkMode.About or ParkMode.Park or ParkMode.Map => (_sel, _aim, _turnedAt),
        ParkMode.Window => _window?.Cursor,
        _ => null,
    };

    private bool _hearing, _ticks;

    /// <summary>The park's menus are not the router's, so they sound here: once for a press or a tap, whatever it sets off.</summary>
    /// <param name="ticks">Whether moving the cursor is heard: for a direction or a tap, not for L, R or A.</param>
    private void Heard(Action act, bool ticks)
    {
        _ticks = ticks;
        if (_hearing) { act(); return; }
        var (depth, page, cursor) = (MenuDepth, _mode == ParkMode.Park, MenuCursor);
        _hearing = true;
        try { act(); }
        finally { _hearing = false; }
        var now = MenuDepth;
        // From the park's list of residents to one of them: that one opens.
        if (now > depth || page && _mode == ParkMode.Rose) MenuSounds.Play(MenuSound.Open);
        else if (now < depth) MenuSounds.Closed(this);
        else if (_ticks && now > 0 && !Equals(cursor, MenuCursor)) MenuSounds.Play(MenuSound.Cursor);
    }

    private static int WayOf(PadButton button) => button switch { PadButton.Up => 0, PadButton.Right => 1, PadButton.Down => 2, PadButton.Left => 3, _ => -1 };

    private void PressNow(PadButton button) => Heard(() => Answer(button), WayOf(button) >= 0);

    private void Answer(PadButton button)
    {
        _lastInput = Clock;
        if (_lesson is not null) { EndLesson(); return; }
        var way = WayOf(button);
        if (_mode == ParkMode.Watch)
        {
            Go(ParkMode.Explore);
            if (button is not (PadButton.A or PadButton.Y) && way < 0) return;
        }
        // Its words: A hurries them, then puts them away.
        if (_words is { } said && button is PadButton.A or PadButton.B && (_words!.Stay || _words.Shown(_pen.Now) || button == PadButton.B))
        {
            var typed = said.Typed(_pen.Now);
            if (typed < said.Text.Length) { said.Hurry(_pen.Now); return; }
            EndWords();
            return;
        }
        if (_window is { } window) { window.Press(button, way); return; }
        var id = _aim;
        var mon = AimedResident;
        switch (_mode)
        {
            case ParkMode.Explore:
                switch (button)
                {
                    case PadButton.A: if (Subject() is { } who && _scene.Life[who] is not null) Open(who); else Speak(null, _scene.Residents.Count == 0 && _thumbs ? "The park is empty. Invite a Pokémon." : _scene.Residents.Count == 0 ? "In a box or the Bank, press X on a Pokémon and send it to the Poképark. Or press + here and invite one." : "Nobody is here.", "Normal"); break;
                    case PadButton.B: _ = Navigation.PopAsync(); break;
                    case PadButton.L or PadButton.R: FlyToPlace(button == PadButton.R ? 1 : -1); break;
                    case PadButton.Left or PadButton.Right: StepAim(button == PadButton.Right ? 1 : -1); break;
                    case PadButton.Up or PadButton.Down: _scene.Viewport.Zoom(button == PadButton.Up ? 1 : -1); _keysAt = Clock; break;
                    case PadButton.Y: TakeBerry(); break;
                    case PadButton.X: if (NoteLive) GoSee(); else Go(ParkMode.Photo); break;
                    case PadButton.Start: OpenPark(null); break;
                    case PadButton.Select: Contemplate(); break;
                }
                break;
            case ParkMode.Rose: PressRose(button, way, id, mon); break;
            case ParkMode.Games: PressGames(button, way, mon); break;
            case ParkMode.Carry: PressCarry(button, way, mon); break;
            case ParkMode.Throw: PressThrow(button, way); break;
            case ParkMode.Race or ParkMode.Hide or ParkMode.Brush or ParkMode.Spar: PressPlaying(button, way); break;
            case ParkMode.About: PressAbout(button, way, mon); break;
            case ParkMode.Photo: PressPhoto(button, way); break;
            case ParkMode.Park: PressPark(button, way); break;
            case ParkMode.Map: PressMap(button, way); break;
        }
    }

    private void PressRose(PadButton button, int way, string? id, ParkPokemon? mon)
    {
        if (id is null) { Shut(); return; }
        var keeper = ParkLife.IsKeeper(id);
        if (button == PadButton.B) { Shut(); return; }
        if (mon is not null)
        {
            if (button == PadButton.X) { OpenAbout(); return; }
            if (button == PadButton.Y) { TakeBerry(); return; }
            if (button == PadButton.A) { Pat(id); return; }
        }
        if (way < 0) return;
        (_pressed, _pressedAt) = (way, Clock);
        if (keeper) PressKeeper(id, way);
        else if (mon is null) MeetWild(id, way);
        else
            switch (way)
            {
                case 0: Spend(mon, "talk"); break;
                case 1: Go(ParkMode.Games); break;
                case 2: Spend(mon, "relax"); break;
                default: TakeBerry(); break;
            }
    }

    private void PressKeeper(string id, int way)
    {
        switch (way)
        {
            case 0:
                Speak(id, "Leave up to four Pokémon with Blissey. Those from Sun and Moon or earlier gain EXP every hour. Two that can breed may leave an egg. " +
                    "With Send to saves on, the EXP goes to the real Pokémon when you pick it up, unless you changed it since, and the egg goes to your Bank.", "Normal");
                break;
            case 1: Go(ParkMode.Window, new YardWindow(this, 0)); break;
            case 2:
                if (_daycare.Egg is null) Speak(id, "No egg yet.", "Normal");
                else Go(ParkMode.Window, new YardWindow(this, 2));
                break;
            default: Go(ParkMode.Window, new YardWindow(this, -1)); break;
        }
    }

    private void Refuse(string why) => (_why, _whyAt) = (why, Clock);

    /// <summary>Something went wrong: said in the box of words, which holds a whole sentence.</summary>
    internal void Failed(Exception error)
    {
        // What the words on screen lead to still comes: after a catch, the choice of its game.
        lock (_renderGate) Speak(null, ErrorText.Plain(error), "Normal", _words?.Then);
        _canvas.InvalidateSurface();
    }

    /// <summary>A place's name crosses the corner when the camera goes there.</summary>
    private void FlyToPlace(int delta)
    {
        ShowPlace(_scene.FlyToRegion(delta).Name);
        _keysAt = Clock;
        if (_active) _canvas.InvalidateSurface();
    }

    private void ShowPlace(string name) => (_title, _titleAt) = (name, Clock);

    /// <summary>The park alone: everything steps back, the camera goes where something happens.</summary>
    private void Contemplate()
    {
        Go(ParkMode.Watch);
        _spectating = true;
        _watching = null;
        _watchingSince = Clock;
        _line = null;
    }

    // ── What is said ───────────────────────────────────────────────────────

    /// <summary>A Pokémon's words, typed beside it.</summary>
    private sealed class ParkWords(string? id, string text, string emotion, Action? then, bool stay, long at, TalkVoice voice)
    {
        public Talk Said { get; } = new(text, voice);
        public string? Id => id;
        public string Text => text;
        public string Emotion => emotion;
        public Action? Then => then;
        public bool Stay => stay;
        public long At { get; private set; } = at;
        public int Typed(long now) => MotionSetting.Level == MotionLevel.Off ? text.Length : Said.Written(now - At);
        public void Hurry(long now) => At = Math.Min(At, now - Said.LengthMs);
        /// <summary>1 while it stands, then folding away; 0 when done.</summary>
        public float Left(long now)
        {
            if (stay) return 1;
            var over = now - At - Said.LengthMs - 1700 - text.Length * 24;
            return over <= 0 ? 1 : Math.Clamp(1 - over / 170f, 0, 1);
        }
        public bool Shown(long now) => Left(now) >= 1;
    }

    private const float WordsRoom = 236;
    private ParkWords? _words;

    private void Speak(string? id, string text, string emotion, Action? then = null, bool stay = false)
    {
        text = text.Trim();
        if (text.Length == 0) { then?.Invoke(); return; }
        // More than three lines are said a few at a time, a sentence kept whole when one ends there.
        var lines = ParkPen.Wrap(text, WordsRoom);
        if (lines.Count > 3)
        {
            var page = string.Join(' ', lines.Take(3));
            var end = page.LastIndexOfAny(['.', '!', '?']);
            if (end > page.Length / 3 && end + 1 < text.Length && text[end + 1] == ' ') page = page[..(end + 1)];
            var (rest, last) = (text[page.Length..], then);
            (text, then) = (page.TrimEnd(), () => Speak(id, rest, emotion, last, stay));
            stay = false;
        }
        var speaks = id is null ? null : LookOf(id);
        _words = new ParkWords(id, text, emotion, then, stay, Clock, speaks is { } who ? MenuSounds.VoiceOf(who.Species, emotion) : TalkVoice.Narrator);
        if (speaks is { } look) _walking.GetPortrait(look.Species, look.Form, look.Shiny, emotion);
    }

    private void EndWords()
    {
        var then = _words?.Then;
        _words = null;
        _keysAt = Clock;
        then?.Invoke();
    }

    // ── Short news in the corner: a goal, something done ───────────────────

    private readonly ConcurrentQueue<string> _tells = new();
    private (string Text, long At)? _tell;
    private (string Text, int From, int To, int Of, long At)? _goalShown;

    // ── Every frame ────────────────────────────────────────────────────────

    /// <summary>On the UI thread, before the park moves on.</summary>
    private void StepHud()
    {
        var now = Clock;
        StepStick(now);
        StepRun(now);
        StepGlide(now);
        StepLower(now);
        StepLesson(now);
        // One that just left with the player: nobody else is looked for before its words are read.
        if ((_aim is null || _scene.Life[_aim] is null) && _newFriend is null)
        {
            var next = _selected >= 0 && _selected < _scene.Residents.Count ? _scene.Residents[_selected].Id : null;
            if (next != _aim)
            {
                Aim(next, _scene.Viewport.Following, false);
                if (_mode is ParkMode.Rose or ParkMode.Games or ParkMode.About or ParkMode.Throw or ParkMode.Carry) Shut();
            }
        }
        _scene.Life.Attend(_mode is ParkMode.Rose or ParkMode.Games or ParkMode.About ? _aim : null);
        if (_words is { } words && words.Left(now) <= 0) EndWords();
        if (_tell is { } told && now - told.At > 3400) _tell = null;
        if (_tell is null && _tells.TryDequeue(out var next2)) _tell = (next2, now);
        if (_goalShown is { } goal && now - goal.At > 3200) _goalShown = null;
        StepPlaying(now);
        _window?.Step(now);
        if (_rankDue is { } due && _mode == ParkMode.Explore && !_menuOpen && !_asleep && _words is null && _lesson is null)
        {
            _rankDue = null;
            Go(ParkMode.Window, new RankWindow(this, due.From, due.To));
        }
        // Something happens out of sight and nobody is at the pad: the camera goes and looks.
        if (_mode == ParkMode.Explore && NoteLive && !_menuOpen && !_asleep && _touches.Count == 0 && _words is null && _lesson is null
            && now - _lastInput > 4500 && now - _notes[0].At > (_notes[0].Big ? BandStays : 0) + 2600 && _aim != _notes[0].What.ActorId)
            Aim(_notes[0].What.ActorId, true, false);
        if (_mode == ParkMode.Explore && !_menuOpen && !_asleep && _touches.Count == 0 && _words is null && _lesson is null && _notes.Count == 0 && _scene.Life.Game is null
            && _scene.Residents.Count > 0 && now - _lastInput > 9000) Contemplate();
    }

    /// <summary>Whether something of the interface still moves: the park then draws at the screen's full rate.</summary>
    private bool HudMoves => _pen.Moving || _words is { } w && w.Typed(Clock) < w.Text.Length || Clock - _modeAt < 700 || Clock - _keysAt < 400 || _rises.Count > 0 || _flyers.Count > 0
        || _notes.Count > 0 && Clock - _notes[0].At < 2200 || _mode is ParkMode.Throw or ParkMode.Race or ParkMode.Hide or ParkMode.Brush or ParkMode.Spar
        || _mode == ParkMode.Photo && Clock - _shotAt < 2800 || _window?.Moving == true || _runs != 0;

    // The strip beside a phone's camera, at the left: the park is there too, nothing of the interface.
    private int _edge;

    private void PaintPark(SKCanvas canvas, int width, int height)
    {
        var asked = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (_renderGate)
        {
            using var timed = new Timed(_topTimes, asked);
            var now = Clock;
            TraceScreens(now);
            AskThumbs();
            var bare = _asleep || _menuOpen;
            var want = bare ? 0 : _window is { } w ? w.Dim : _mode switch
            {
                ParkMode.Rose or ParkMode.Games or ParkMode.Spar => 1, ParkMode.About => 0.55f, ParkMode.Brush => 0.8f,
                ParkMode.Park => ParkDim, _ => 0f,
            };
            _scene.Dim = Math.Clamp(_pen.Go("dim", want, 360, 38), 0, 1);
            var shift = _thumbs ? ThumbShift : _window?.Shift ?? (_mode == ParkMode.About ? new SKPoint(-0.25f, 0) : SKPoint.Empty);
            _scene.Shift = new SKPoint(_pen.Go("shift.x", shift.X, 90, 19), _pen.Go("shift.y", shift.Y, 90, 19));
            _scene.Lit = bare ? NoOne : _window is { } own ? own.Lit : _mode switch
            {
                // Nobody is marked in the park as it is, but the one just pointed at or that something happens to, for a moment.
                ParkMode.Explore or ParkMode.Watch => _ring is { } ring && now - ring.At < RingStays ? new HashSet<string> { ring.Id } : NoOne,
                ParkMode.Photo or ParkMode.Race or ParkMode.Hide => NoOne,
                ParkMode.Park => ParkLit,
                ParkMode.Carry when _thumbs => _carryTo is { } fed ? new HashSet<string> { fed } : NoOne,
                _ => _aim is null ? NoOne : new HashSet<string> { _aim },
            };
            var (left, right) = _canvas.Edges(width);
            var room = width - left - right;
            _edge = left;
            var map = _thumbs && _mode == ParkMode.Map && !bare;
            if (map || !bare && _window?.Covers == true) _scene.Pass(width, height, now);
            else _scene.Draw(canvas, width, height, now);
            canvas.Save();
            canvas.Translate(left, 0);
            try
            {
                if (map) PaintMap(canvas, room, height, right, now);
                if (!_menuOpen && !_asleep) _window?.Backdrop(canvas, room, height);
                if (_thumbs) { PaintThumbs(canvas, room, height, now); CarryOnPlates(canvas, left, room, right); return; }
                _pen.Begin(canvas, room, height, now);
                try { if (_asleep) DrawAsleep(); else if (!_menuOpen) DrawHud(); }
                finally { _pen.End(); }
            }
            finally { canvas.Restore(); }
        }
    }

    private static readonly IReadOnlySet<string> NoOne = new HashSet<string>();

    private void DrawAsleep() => DrawWatch();

    private void DrawHud()
    {
        DrawNotes();
        DrawTitle();
        DrawTells();
        switch (_mode)
        {
            case ParkMode.Explore: DrawExplore(); break;
            case ParkMode.Rose or ParkMode.Games: DrawRoseMode(); break;
            case ParkMode.Carry: DrawCarry(); break;
            case ParkMode.Throw: DrawThrow(); break;
            case ParkMode.Race: DrawRace(); break;
            case ParkMode.Hide: DrawHide(); break;
            case ParkMode.Brush: DrawBrush(); break;
            case ParkMode.Spar: DrawSpar(); break;
            case ParkMode.About: DrawAbout(); break;
            case ParkMode.Photo: DrawPhoto(); break;
            case ParkMode.Watch: DrawWatch(); break;
            case ParkMode.Park: DrawPark(); break;
            case ParkMode.Window: DrawNewFriend(); _window?.Draw(); break;
        }
        DrawFlyers();
        DrawRises();
        if (_mode != ParkMode.Window) DrawNewFriend();
        DrawWords();
        DrawLesson();
        if (_pen.Now - _whyAt is >= 0 and < 1500) _pen.Air(_pen.MidX, _pen.H - 42, _why, align: SKTextAlign.Center);
    }
    private ParkKey K(string glyph, string text, PadButton button) => new([glyph], text, () => PressNow(button));
    private static ParkKey K(string[] glyphs, string text) => new(glyphs, text);

    /// <summary>The corner's keys: there while they are new, then under the edge until something changes.</summary>
    private void Keys(bool stay, params ParkKey[] keys)
    {
        if (_thumbs) { ThumbKeys(keys); return; }
        // A lesson has its own line down there.
        if (_lesson is null) _pen.Keys(keys, _pen.Go("keys", stay || Age < 260 || _pen.Now - _keysAt < 4200 ? 1 : 0, 300, 30));
    }

    private void DrawExplore()
    {
        var told = _notes.Count > 0 && _notes[0].Seen > 0 ? _notes[0].What.Cast : null;
        var hand = told is null && HandShown && Aimed is { } a && Outside(a) ? a : null;
        DrawDoings(told ?? (hand is null ? [] : [hand.Resident.Id]));
        if (hand is not null) Tag(hand, true, Math.Clamp((HandStays - (Clock - _handAt)) / 300f, 0, 1));
        if (_scene.Residents.Count == 0 && _words is null)
            _pen.Air(_pen.MidX, _pen.MidY, "Press + and invite a Pokémon.", align: SKTextAlign.Center);
        if (_called is { } call && _pen.Now - call.At < 1100) GroundMark(call.At0, true);
        Keys(false, K(KeyA, "Open", PadButton.A), K(KeyY, "Hand out", PadButton.Y), K(KeyX, NoteLive ? "Go see" : "Photo", PadButton.X), K(KeyPlus, "Park", PadButton.Start));
    }

    private void DrawTitle()
    {
        var at = _pen.Now - _titleAt;
        if (at is < 0 or >= 3000) return;
        var q = at / 3000f;
        var e = ParkPen.Out(q * 7);
        var see = Math.Clamp((1 - q) * 6, 0, 1) * e;
        var x = (_thumbs ? 60 : 16) - (1 - e) * 60;
        _pen.Air(x + 4, 26, _title, 2, a: see);
        _pen.Air(x, 45, $"{HourText} · {_scene.Life.Weather}", a: see);
    }

    /// <summary>The clock when the park follows it, else the part of the day chosen.</summary>
    private string HourText => _scene.PhaseOverride is { } phase ? phase.ToString() : StatusClock.Format(DateTime.Now);

    private void DrawTells()
    {
        // A photo has the whole screen while it develops.
        if (_window is PrintWindow) { if (_goalShown is { } waiting) _goalShown = waiting with { At = _pen.Now }; return; }
        if (_thumbs && (_window is not null || _mode is ParkMode.Park or ParkMode.Map or ParkMode.About)) { ThumbTells(); return; }
        var y = _pen.H - (_thumbs ? 44 : 68);
        if (_goalShown is { } g)
        {
            var q = (_pen.Now - g.At) / 3200f;
            var e = ParkPen.Out(q * 9) * Math.Clamp((1 - q) * 8, 0, 1);
            var w = ParkPen.Wide(g.Text) + 64;
            var dx = (e - 1) * w;
            _pen.Blade(-12 + dx, y, w, 22, new ParkBlade(Fill: ParkPen.Mix(g.From, g.To, ParkPen.Out((q - 0.1f) * 5)) / g.Of));
            _pen.Text(12 + dx, y + 11, g.Text, _pen.T.Text, shade: _pen.T.Halo, outline: true);
            _pen.Text(w - 10 + dx, y + 11, g.To >= g.Of ? "Done" : $"{g.To}/{g.Of}", _pen.T.Text, align: SKTextAlign.Right, shade: _pen.T.Halo, outline: true);
            y -= 28;
        }
        if (_tell is { } t)
        {
            if (_mode == ParkMode.Photo) y = 54; // Clear of the frame's lower corner.
            var q = (_pen.Now - t.At) / 3400f;
            var e = ParkPen.Out(q * 9) * Math.Clamp((1 - q) * 8, 0, 1);
            var text = ParkPen.Cut(t.Text, _pen.W - 80);
            var w = ParkPen.Wide(text) + 34;
            _pen.Blade(-12 + (e - 1) * w, y, w, 22);
            _pen.Text(12 + (e - 1) * w, y + 11, text, _pen.T.Text);
        }
    }

    // ── Pieces round a Pokémon ─────────────────────────────────────────────

    /// <summary>Its name under it, straight on the park.</summary>
    /// <param name="doing">With what it is doing, and what it lacks.</param>
    private void Tag(ParkActor a, bool doing = false, float see = 1)
    {
        var box = BoxU(a);
        var y = Math.Min(box.Bottom + 9, _pen.H - (doing ? 54 : 40));
        see *= Math.Clamp((_pen.Now - _aimAt) / 120f, 0, 1);
        void Line(string text, float at)
        {
            var half = ParkPen.Wide(text) / 2 + 6;
            _pen.Air(Math.Clamp(box.MidX, half, _pen.W - half), at, text, align: SKTextAlign.Center, a: see);
        }
        Line(ParkPen.Cut(a.Resident.Name, 170), y);
        if (!doing) return;
        var need = Lowest(a);
        var lacks = ParkLife.IsVisitor(a.Resident.Id) || a.Care.Get(Needs[need]) >= 45 ? "" : " · " + Needs[need] switch
        {
            ParkNeed.Hunger => "hungry", ParkNeed.Energy => "tired", ParkNeed.Fun => "bored", _ => "lonely",
        };
        Line(ParkPen.Cut(a.Activity, 230) + lacks, y + 15);
    }

    private const long DoingFor = 4000;

    // What a Pokémon has just begun to do, in a few words over its head: the newest first, four at
    // most, a group doing the same thing once, nudged up so they never cover each other. Not for one
    // that cannot be seen (a ghost faded out, Kecleon blended in), nor the one whose name tag says it.
    private void DrawDoings(IReadOnlyList<string> but)
    {
        if (!_scene.ShowCaptions) return;
        var now = _scene.Life.Now;
        var placed = new List<SKRect>();
        if (!_moment.IsEmpty) placed.Add(_moment);
        foreach (var a in _scene.Life.Actors
            .Where(a => a.Caption is not null && now - a.CaptionSince is >= 0 and < DoingFor && !but.Contains(a.Resident.Id) && Outside(a) && OnScreen(a) && !a.Camouflaged && a.OpacityAt(now) > 0.5f)
            .OrderByDescending(a => a.CaptionSince).DistinctBy(a => a.Caption).Take(4))
        {
            var text = ParkPen.Cut(a.Caption!, 210);
            var box = BoxU(a);
            var w = ParkPen.Wide(text) + 18;
            // Over its emote or its Zs when it has one.
            var over = a.Emote != ParkEmote.None || a.IsAsleep ? 48 : 22;
            var at = SKRect.Create(Math.Clamp(box.MidX - w / 2, 4, Math.Max(4, _pen.W - 12 - w)), box.Top - over, w + 6, 17);
            while (placed.Any(p => p.IntersectsWith(at))) at.Offset(0, -19);
            if (at.Top < 4) continue;
            placed.Add(at);
            var t = now - a.CaptionSince;
            _pen.A = Math.Clamp(t / 180f, 0, 1) * Math.Clamp((DoingFor - t) / 350f, 0, 1);
            _pen.Blade(at.Left, at.Top, w, 17, new ParkBlade(Alpha: 0.85f));
            _pen.Text(at.Left + 11, at.Top + 9, text, _pen.T.Text);
            _pen.A = 1;
        }
    }

    /// <summary>The space the four blades leave round what they are about.</summary>
    private readonly record struct RoseBox(float X, float Y, float Wide, float High);

    private RoseBox RoseOf(ParkActor a)
    {
        var b = BoxU(a);
        return new(b.MidX, b.MidY, Math.Clamp(b.Width / 2 + 9, 32, 52), Math.Clamp(b.Height / 2 + 8, 30, 46));
    }

    /// <summary>One of the four blades.</summary>
    private sealed record RoseItem(string Text, ParkGlyph? Glyph = null, string? Icon = null, float? Fill = null, ParkNeed? Pattern = null, int Cuts = 0, string? Sub = null, int Big = 1, bool Off = false);

    private void Rose(RoseBox r, IReadOnlyList<RoseItem?> items, string key, float bw = 104, float bh = 30, int call = -1, Func<int, bool>? shut = null)
    {
        const float lean = ParkPen.Lean;
        var t = _pen.T;
        for (var i = 0; i < 4; i++)
        {
            if (items[i] is not { } q) continue;
            var side = i;
            var k = _pen.Go(key + i, Age > i * 22 && shut?.Invoke(i) != true ? 1 : 0, 520, 30);
            if (k < 0.03f) continue;
            var lit = Math.Clamp(_pen.Go(key + "on" + i, _pressed == i && _pen.Now - _pressedAt < 170 || _over == i ? 1 : 0, 900, 50), 0, 1);
            var push = _pen.Go(key + "o" + i, call == i ? 7 + _pen.Wave(240) * 1.5f : 0, 200, 18) + lit * 8;
            var left = i > 1;
            var (x, y) = i switch
            {
                0 => (r.X - r.Wide + 4, r.Y - r.High - bh),
                1 => (r.X + r.Wide + 1, r.Y - r.High + 3),
                2 => (r.X + r.Wide - 4 - bw - bh * lean, r.Y + r.High),
                _ => (r.X - r.Wide - 1 - bw - bh * lean, r.Y + r.High - bh - 3),
            };
            var w = bw * Math.Min(k, 1.06f);
            if (left) x += bw - w;
            x += (left ? -1 : 1) * push;
            if (q.Off && _pressed == i && _pen.Now - _pressedAt < 260) x += MathF.Sin(_pen.Now / 16f) * 4;
            // Never past the edges of the screen: a blade there is shorter, not cut.
            if (x < -8) { w += x + 8; x = -8; }
            if (x + w + bh * lean > _pen.W + 8) w = _pen.W + 8 - x - bh * lean;
            _pen.Blade(x, y, w, bh, new ParkBlade(On: lit, Fill: q.Fill, Left: left, Pattern: q.Pattern, Cuts: q.Cuts));
            if (k < 0.55f) continue;
            var ink = _pen.On(lit);
            SKColor? shade = lit > 0.5f ? null : t.Halo;
            var m = y + bh / 2;
            var a = q.Off ? 0.5f : 1;
            var ix = left ? x + w - 12 : x + 19;
            var bob = call == i ? -MathF.Abs(_pen.Wave(240)) * 2 : 0;
            if (q.Glyph is { } g) _pen.Glyph(g, ix, m + bob, 2, a);
            else if (q.Icon is { } icon) _pen.Icon(icon, ix + (q.Big > 1 ? left ? -6 : 6 : 0), m, ink, q.Big, a);
            if (w > 62)
            {
                var room = q.Big > 1 ? 28f : 13;
                var tx = left ? ix - room : ix + room;
                var align = left ? SKTextAlign.Right : SKTextAlign.Left;
                _pen.Text(tx, m - (q.Sub is null ? 0 : 7), q.Text, ink, 1, align, shade, true, a);
                if (q.Sub is { } sub) _pen.Text(tx, m + 8, sub, lit > 0.5f ? t.Low : t.Text, 1, align, shade, true);
            }
            _pen.Hit(x, y, w + bh * lean, bh, () => PressNow(side switch { 0 => PadButton.Up, 1 => PadButton.Right, 2 => PadButton.Down, _ => PadButton.Left }));
        }
    }

    private void DrawRoseMode()
    {
        if (Aimed is not { } a || _aim is not { } id) return;
        var r = RoseOf(a);
        var (wild, keeper) = (Wild(id), ParkLife.IsKeeper(id));
        var target = wild ? _scene.Life.CatchTarget(id) : null;
        RoseItem?[] items = wild ? [new("Say hello", Icon: "art_cry"), new("Roll a ball", Icon: "px_ball"), new("Wait", Icon: "px_generation"), new("Offer a berry", ParkGlyph.Food)]
            : keeper ? [new("How it works", Icon: "art_info"), new("Pick up", Icon: "px_download", Fill: Guests.Count / (float)PokeparkDaycareService.Capacity, Cuts: PokeparkDaycareService.Capacity, Off: Guests.Count == 0),
                new("The egg", Icon: "art_egg", Off: _daycare.Egg is null), new("Leave one", Icon: "art_daycare", Off: Guests.Count >= PokeparkDaycareService.Capacity)]
            : [.. Enumerable.Range(0, 4).Select(i => new RoseItem(Gestures[i], ParkGlyph.Of(Needs[i]), Fill: a.Care.Get(Needs[i]) / 100, Pattern: Needs[i]))];
        var words = _words is { } said && said.Id == id;
        Rose(r, items, "rose", wild || keeper ? 122 : 104, call: _mode == ParkMode.Rose && !wild && !keeper && a.Care.Get(Needs[Lowest(a)]) < 60 && _pressed < 0 ? Lowest(a) : -1, shut: _ => words || _mode == ParkMode.Games);
        if (_mode == ParkMode.Games) { DrawGames(a, r); return; }
        if (!words) RoseName(a, r, Math.Min(1, Age / 160f), wild ? $"Wild · Lv. {target?.Level}" : keeper ? "Daycare" : a.Mood, !wild && !keeper);
        if (wild && !words && target is not null)
        {
            for (var i = 0; i < ParkCatch.Tries; i++) _pen.Glyph(ParkGlyph.Paw, r.X + r.Wide + 16 + i * 18, r.Y + r.High + 15, 2, i < target.TriesLeft ? 1 : 0.35f);
            _pen.Air(_pen.MidX, _pen.H - 42, target.Hint, align: SKTextAlign.Center);
        }
        if (wild) Keys(!words, K(KeyB, "Leave it", PadButton.B));
        else if (keeper) Keys(!words, K(KeyB, "Close", PadButton.B));
        else Keys(!words, K(KeyA, "Pat", PadButton.A), K(KeyX, "About", PadButton.X), K(KeyB, "Close", PadButton.B));
    }

    /// <summary>Its name and mood in the free corner above, its hearts in the free corner below.</summary>
    private void RoseName(ParkActor a, RoseBox r, float k, string mood, bool hearts)
    {
        if (k < 0.1f) return;
        var name = a.Resident.Name;
        var p = ParkPen.Wide(name, 2) > 130 ? 1 : 2;
        var (x, y, align) = (r.X - r.Wide - 6, r.Y - r.High - 10, SKTextAlign.Right);
        // At the edge of the map there is no corner on the left: it goes above the blades, or past them under the top edge.
        if (x - ParkPen.Wide(name, p) - (a.Resident.Shiny ? 18 : 0) < 6)
            (x, y, align) = y - 48 > 14 ? (Math.Max(10, r.X - r.Wide + 14), y - 48, SKTextAlign.Left) : (r.X + r.Wide + 132, Math.Max(18, y), SKTextAlign.Left);
        _pen.Air(x, y, name, p, align, k);
        _pen.Air(x, y + 17, mood, 1, align, k, ParkTone.AirSoft);
        if (a.Resident.Shiny) _pen.Glyph(ParkGlyph.Spark, align == SKTextAlign.Right ? x - ParkPen.Wide(name, p) - 9 : x + ParkPen.Wide(name, p) + 9, y, 1, k);
        if (hearts) _pen.Hearts(r.X + r.Wide + 8, r.Y + r.High + 14, a.Care.Hearts());
    }

    // ── Words, gauges rising, things thrown ────────────────────────────────

    private SKImage? Portrait(string? id, string emotion) =>
        id is not null && LookOf(id) is { } look ? Portrait(look.Species, look.Form, look.Shiny, emotion) : null;

    /// <summary>Its portrait; while there is none, the picture it has in the boxes, in a portrait's square.</summary>
    private SKImage? Portrait(int species, int form, bool shiny, string emotion)
    {
        if (_walking.GetPortrait(species, form, shiny, emotion) is { } face) return SpriteImages.Of(face);
        if (_sprites.GetSprite(species, form, shiny) is not { } still) { _sprites.Warm(species, form, shiny, AssetsLoaded); return null; }
        return SpriteImages.Of(_faces.GetValue(still, Squared));
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SKBitmap, SKBitmap> _faces = [];

    private SKBitmap Squared(SKBitmap still)
    {
        const int side = 40;
        var (picture, drawn) = _scene.Standing(still);
        var k = Math.Min(1, side / Math.Max(drawn.Width, drawn.Height));
        var (wide, high) = (MathF.Round(drawn.Width * k), MathF.Round(drawn.Height * k));
        var square = new SKBitmap(new SKImageInfo(side, side, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(square);
        canvas.Clear(SKColors.Transparent);
        using var image = SKImage.FromBitmap(picture);
        canvas.DrawImage(image, drawn, SKRect.Create(MathF.Floor((side - wide) / 2), MathF.Floor((side - high) / 2), wide, high),
            k < 1 ? new SKSamplingOptions(SKCubicResampler.Mitchell) : SKSamplingOptions.Default);
        canvas.Flush();
        square.SetImmutable();
        return square;
    }

    private static readonly SKColor Paper = SKColors.White, PaperInk = new(14, 24, 64), PaperSoft = new(40, 74, 152);

    private void DrawWords()
    {
        if (_words is not { } w) return;
        const float room = WordsRoom;
        var now = _pen.Now;
        var face = Portrait(w.Id, w.Emotion);
        var lines = ParkPen.Wrap(w.Text, room);
        var typed = w.Typed(now);
        var k = Math.Min(ParkPen.Out((now - w.At) / 150f), w.Left(now));
        if (typed >= w.Text.Length && k > 0 && now - w.At > 400) k = w.Left(now);
        var high = Math.Max(14 + lines.Count * 14, face is null ? 0 : 50);
        var wide = room + (face is null ? 26 : 76);
        var speaker = w.Id is { } who ? _scene.Life[who] : null;
        var box = speaker is { } there && Outside(there) ? BoxU(there) : (SKRect?)null;
        float x, y;
        bool? above = null;
        if (box is { } b && b.MidX > -20 && b.MidX < _pen.W + 20 && b.MidY > -20 && b.MidY < _pen.H + 20)
        {
            above = b.Top - high - 16 >= 20;
            y = above == true ? b.Top - high - 16 : Math.Min(b.Bottom + 16, _pen.H - high - 34);
            x = Math.Clamp(b.MidX - wide / 2, 8, _pen.W - 18 - wide);
        }
        else (x, y) = (_pen.MidX - wide / 2, _pen.H - high - 44);
        _pen.A = Math.Clamp(k, 0, 1);
        if (above is { } up && box is { } at)
        {
            var tx = Math.Clamp(at.MidX, x + 20, x + wide - 10);
            if (up) _pen.Poly(Paper, 1, new(tx - 5, y + high), new(tx + 7, y + high), new(tx - 1, y + high + 10));
            else if (y >= at.Bottom) _pen.Poly(Paper, 1, new(tx - 5, y), new(tx + 7, y), new(tx + 4, y - 10));
        }
        _pen.Plate(x + 1, y + 3, wide * k, high, _pen.T.Deep, 0.5f, ParkPen.Half);
        _pen.Plate(x, y, wide * k, high, Paper, 1, ParkPen.Half);
        if (k > 0.9f)
        {
            if (face is not null)
            {
                _pen.Rect(x + 11, y + high - 46, 42, 42, PaperInk);
                _pen.Picture(face, SKRect.Create(face.Width, face.Height), x + 32, y + high - 25);
            }
            if (w.Said is { } said) MenuSounds.Say(said, typed);
            var left = typed;
            var top = y + (high - lines.Count * 14) / 2 + 7;
            for (var i = 0; i < lines.Count && left > 0; i++)
            {
                _pen.Text(x + (face is null ? 12 : 62) + (lines.Count - i) * 2, top + i * 14, lines[i][..Math.Min(lines[i].Length, left)], PaperInk);
                left -= lines[i].Length + 1;
            }
            if (typed >= w.Text.Length && _pen.Blink(420)) _pen.Poly(PaperSoft, 1, new(x + wide - 14, y + high - 9), new(x + wide - 6, y + high - 9), new(x + wide - 10, y + high - 5));
        }
        _pen.A = 1;
        _pen.Hit(x, y, wide, high, () => PressNow(PadButton.A));
    }

    private sealed record ParkRise(string Id, ParkNeed Need, float From, long At);
    private readonly List<ParkRise> _rises = [];

    /// <summary>The gauge a gesture fills shows under the Pokémon while it rises.</summary>
    private void Rise(string id, ParkNeed need)
    {
        if (_scene.Life[id] is { } a) _rises.Add(new(id, need, a.Care.Get(need), Clock));
    }

    private void DrawRises()
    {
        _rises.RemoveAll(p => _pen.Now - p.At > 1900);
        foreach (var p in _rises)
        {
            if (_scene.Life[p.Id] is not { } a || !Outside(a)) continue;
            var t = (_pen.Now - p.At) / 1900f;
            var box = BoxU(a);
            var y = box.Bottom + (_mode == ParkMode.Carry ? 40 : 6);
            _pen.A = Math.Clamp(Math.Min(t * 8, (1 - t) * 6), 0, 1);
            _pen.Blade(box.MidX - 34, y, 60, 10, new ParkBlade(Fill: a.Care.Get(p.Need) / 100, Pattern: p.Need));
            _pen.Glyph(ParkGlyph.Of(p.Need), box.MidX - 38, y + 5);
            _pen.A = 1;
        }
    }

    private sealed record ParkFlyer(ParkGlyph Glyph, SKPoint From, string To, long At, Action Done);
    private readonly List<ParkFlyer> _flyers = [];

    private void DrawFlyers()
    {
        foreach (var f in _flyers.ToArray())
        {
            var q = Math.Clamp((_pen.Now - f.At) / 420f, 0, 1);
            if (_scene.Life[f.To] is not { } a) { _flyers.Remove(f); continue; }
            var box = BoxU(a);
            _pen.Glyph(f.Glyph, ParkPen.Mix(f.From.X, box.MidX, q), ParkPen.Mix(f.From.Y, box.Top + 16, q) - MathF.Sin(q * MathF.PI) * 60, 3);
            if (q < 1) continue;
            _flyers.Remove(f);
            MainThread.BeginInvokeOnMainThread(() => { lock (_renderGate) f.Done(); });
        }
    }

    // ── The ground: where the ball lands, where one is called ──────────────

    private (ParkPoint At0, long At)? _called;

    private void GroundMark(ParkPoint at, bool can, SKColor? colour = null)
    {
        var p = U(at.X, at.Y);
        var (x, y) = (MathF.Round(p.X), MathF.Round(p.Y));
        if (!can)
        {
            for (var i = -5; i <= 5; i++)
            {
                _pen.Rect(x + i - 1, y + i * 0.7f - 1, 3, 2, ParkTone.Red);
                _pen.Rect(x - i - 1, y + i * 0.7f - 1, 3, 2, ParkTone.Red);
            }
            return;
        }
        var c = colour ?? ParkTone.Air;
        var g = 11 + _pen.Wave(170) * 1.6f;
        foreach (var (a, b) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            var (cx, cy) = (x + a * g * 1.5f, y + b * g * 0.8f);
            _pen.Rect(a < 0 ? cx : cx - 7, cy, 7, 2, ParkTone.AirShade, 0.5f);
            _pen.Rect(a < 0 ? cx : cx - 7, cy - 1, 7, 2, c);
            _pen.Rect(a < 0 ? cx : cx - 2, b < 0 ? cy - 1 : cy - 4, 2, 5, c);
        }
    }

    private void Arc(ParkPoint from, ParkPoint to, float top)
    {
        const int dots = 13;
        for (var i = 1; i < dots; i++)
        {
            var t = (i + _pen.Now / 160f % 1) / dots;
            if (t >= 1) continue;
            var p = U(ParkPen.Mix(from.X, to.X, t), ParkPen.Mix(from.Y, to.Y, t) - MathF.Sin(t * MathF.PI) * top);
            _pen.Rect(p.X - 1, p.Y - 1, 3, 3, ParkTone.AirShade, 0.6f);
            _pen.Rect(p.X - 1, p.Y - 1, 2, 2, ParkTone.Air);
        }
    }

    /// <summary>A Pokémon's box icon.</summary>
    private void Icon(ParkPokemon mon, float x, float y, float a = 1, float dark = 0) => Icon(new SpriteLook(mon.Species, mon.Form, mon.Shiny), x, y, a, dark);

    private void Icon(SpriteLook look, float x, float y, float a = 1, float dark = 0)
    {
        if (!_sprites.TryGetShowdownIcon(look, static () => { }, out var sheet, out var cell)) return;
        if (sheet is not null) { _pen.Picture(SpriteImages.Of(sheet), cell, x, y, 1, a: a, dark: dark); return; }
        if (_sprites.GetSprite(look) is not { } own) { _sprites.Warm(look, static () => { }); return; }
        _pen.Picture(SpriteImages.Of(own), SKRect.Create(own.Width, own.Height), x, y, Math.Min(1, 30f / own.Height), a: a, dark: dark);
    }
}
