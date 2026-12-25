using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>
/// The save's Hall of Fame, as a horizon: the winning team stands in front, and every older one is a ridge behind
/// it, cut from its own Pokémon, back to the first. Going back in time walks into the landscape. The sky carries one
/// dot per victory, the sun on the one shown: dawn for the first, full day for the latest.
/// Everything shown is what the save holds (<see cref="HallOfFameService"/>); each write is asked for and backed up.
/// </summary>
internal sealed partial class HallPage : IPadHandler
{
    private enum View { Team, See, All, Edit, Ask, None }
    private enum Deed { Add, Remove, Empty, Share }

    /// <summary>Opens over the page and returns when it closes.</summary>
    public static async Task ShowAsync(Grid host, BoxBrowserViewModel viewModel, ISpriteService sprites, ISaveEngineSession session, string game, bool readOnly)
    {
        var page = new HallPage(host, viewModel, sprites, session, game, readOnly);
        IsOpen = true;
        try { await page.RunAsync(); }
        finally { IsOpen = false; }
    }

    /// <summary>The page is on screen: it shows what was written, so the box's own notice stays quiet.</summary>
    internal static bool IsOpen { get; private set; }

    private readonly Grid _host;
    private readonly BoxBrowserViewModel _vm;
    private readonly ISpriteService _sprites;
    private readonly ISaveEngineSession _session;
    private readonly bool _readOnly;
    private readonly TaskCompletionSource _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly GiftCloth _cloth = new();
    private readonly HallStrata _strata = new(), _lowStrata = new();
    private readonly long _openedAt = Environment.TickCount64;
    private readonly string _who, _played, _badges, _game, _trainer;
    private HallOfFameInfo _info;
    private HallHistory _history;
    private IReadOnlyList<HallOfFameMember> _party = [];
    private readonly VsyncLoop _moving;
    private IDispatcherTimer? _beat;
    private GamepadRouter? _router;
    private Grid? _overlay;
    private SecondScreenState? _second;
    private SecondScreenClaim? _claim;
    private View _seen;

    /// <summary>What is on the page. Going into something is heard opening, coming back is heard closing.</summary>
    private View Seen
    {
        get => _seen;
        set
        {
            var (from, to) = (Depth(_seen), Depth(value));
            _seen = value;
            if (_router is null) return;
            if (to > from) MenuSounds.Play(value == View.Ask && _asked != Deed.Add ? MenuSound.Warning : MenuSound.Open);
            else if (to < from) MenuSounds.Closed(value);
        }
    }

    private static int Depth(View view) => view switch { View.Ask => 2, View.Team or View.None => 0, _ => 1 };
    private bool _busy, _closed, _arrived;
    private string _says = "";

    // The victory shown, the Pokémon chosen in it (-1 when none), the choice under the cursor and what is being asked.
    private int _at, _member = -1, _deed;
    private Deed _asked;

    private HallPage(Grid host, BoxBrowserViewModel viewModel, ISpriteService sprites, ISaveEngineSession session, string game, bool readOnly)
    {
        (_host, _vm, _sprites, _session, _readOnly) = (host, viewModel, sprites, session, readOnly);
        _info = HallOfFameService.Get(session);
        _history = new HallHistory(_info.Teams);
        _at = Math.Max(0, _history.Count - 1);
        Seen = _history.Count == 0 ? View.None : View.Team;
        var region = "";
        _badges = "";
        try
        {
            if (TrainerCardService.Get(session) is { SupportsBadges: true } card)
            {
                region = string.Join(", ", card.Badges.Select(b => b.Region).Where(r => !string.IsNullOrEmpty(r)).Distinct());
                _badges = $"{card.BadgeCount} of {card.Badges.Count}";
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { /* the page does without */ }
        _who = string.Join(" · ", new[] { session.GetTrainer().Name, game, region }.Where(t => !string.IsNullOrWhiteSpace(t)));
        (_game, _trainer) = (game, session.GetTrainer().Name ?? "");
        var stats = session.GetTrainerStats();
        _played = stats.SupportsPlayTime ? $"{stats.PlayTimeHours}:{stats.PlayTimeMinutes:00}" : "";
        _moving = new VsyncLoop(Step);
        _art = new HallArt(sprites);
        _figure = new HallFigure(() => _history, _art, TypesOf, ItemOf, HourAt, SeeLand, to => { if (to != _at) Jump(to); });
        ReadParty();
    }

    private void ReadParty() => _party = [.. _session.Snapshot.Slots.Where(s => s is { Box: -1, Species: > 0 }).OrderBy(s => s.Slot)
        .Select(s => new HallOfFameMember(s.Slot, (ushort)s.Species!.Value, _session.ReadEntity(-1, s.Slot).SpeciesName, null, s.Nickname, null, null, null, null, null, null, s.Form, null, s.IsShiny, null, []))];

    private async Task RunAsync()
    {
        _canvas.PaintSurface += PaintGuard.Wrap("HallOfFame.Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap("HallPage.OnTouch", OnTouch);
        _overlay = Kit.AttachOverlay(_host, _canvas);
        _beat = _canvas.Dispatcher.CreateTimer();
        _beat.Interval = TimeSpan.FromMilliseconds(100);
        _beat.Tick += (_, _) => Beat();
        _beat.Start();
        var services = IPlatformApplication.Current?.Services;
        _second = services?.GetService<SecondScreenState>();
        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.HallOfFame);
        _router = services?.GetService<GamepadRouter>();
        _router?.Push(this);
        TouchMode.Changed += OnStyleChanged;
        await _result.Task;
    }

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        TouchMode.Changed -= OnStyleChanged;
        _loading++;
        _beat?.Stop();
        _moving.Stop();
        _router?.Remove(this);
        _host.Remove(_overlay);
        _claim?.Release();
        if (_second is not null) _second.HallLower = null;
        _strata.Dispose();
        _result.TrySetResult();
    }

    private void Repaint()
    {
        if (!_closed) MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface);
    }

    // ── Who stands where ───────────────────────────────────────────────────

    private readonly HallArt _art;
    private readonly HallFigure _figure;
    private readonly Dictionary<int, IReadOnlyList<HallStand>> _teams = [];
    private IReadOnlyList<HallStand> _partyStands = [], _partyFar = [];
    private (float W, float H) _size;
    private int _loading;

    /// <summary>Reads every team's sprites and finds its portrait, the victory shown first, then its neighbours.</summary>
    private async Task LoadTeamsAsync()
    {
        var turn = ++_loading;
        try
        {
            if (_party.Count > 0 && _history.Count == 0) await LoadPartyAsync(turn);
            for (var far = 0; far < _history.Count * 2 && turn == _loading; far++)
                foreach (var at in far == 0 ? new[] { _at } : [_at - far, _at + far])
                {
                    if (at < 0 || at >= _history.Count || _teams.ContainsKey(at)) continue;
                    var stands = await _art.StandAsync(_history.Teams[at].Members, 112 + (_size.W - 640) / 2, _size.W - 8, _touch ? 92 : 70, 302 + _size.H - 360, 1, _size.W - 200, () => turn == _loading);
                    if (turn != _loading) return;
                    _teams[at] = stands;
                    if (!_arrived && at == _at) Arrive();
                    else if (_motion is null) Repaint();
                }
            if (_party.Count > 0 && _history.Count > 0) await LoadPartyAsync(turn);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("hall-of-fame", "The teams' portraits could not be prepared", error);
            if (!_arrived) Arrive();
        }
    }

    private async Task LoadPartyAsync(int turn)
    {
        var low = _size.H - 360;
        var far = await _art.StandAsync(_party, 20, 330, 150 + low, 303 + low, 0.5f, _size.W - 200, () => turn == _loading);
        var near = await _art.StandAsync(_party, 112 + (_size.W - 640) / 2, _size.W - 8, _touch ? 92 : 70, 302 + low, 1, _size.W - 200, () => turn == _loading);
        if (turn != _loading) return;
        (_partyFar, _partyStands) = (far, near);
        if (!_arrived && _history.Count == 0) Arrive();
        else Repaint();
    }

    private IReadOnlyList<HallStand> TeamAt(int at) => _teams.GetValueOrDefault(at) ?? [];

    private (SKImage Sheet, SKRect Cell)? IconOf(HallRunner runner)
    {
        var at = _history.LastOf(runner);
        var look = at < 0 ? new SpriteLook(runner.Species, 0, false) : HallArt.LookOf(_history.Teams[at].Members[_history.MemberOf(at, runner)]);
        if (!_sprites.TryGetShowdownIcon(look, () => { _published = ""; Repaint(); }, out var sheet, out var cell) || sheet is null) return null;
        return (SpriteImages.Of(sheet), new SKRect(cell.Left, cell.Top, cell.Right, cell.Bottom));
    }

    private readonly Dictionary<int, IReadOnlyList<int>> _types = [];

    private IReadOnlyList<int> TypesOf(int species)
    {
        if (_types.TryGetValue(species, out var known)) return known;
        IReadOnlyList<int> types;
        try { types = [.. _session.GetSpeciesTypes(species).Where(TypeFacts.IsValid).Distinct()]; }
        catch (Exception error) when (error is not OutOfMemoryException) { types = []; }
        return _types[species] = types;
    }

    private SKColor EarthOf(HallRunner runner) => Type(TypesOf(runner.Species) is [var first, ..] ? first : 0);

    // ── Motion ─────────────────────────────────────────────────────────────

    private sealed record Motion(long Start, int Ms, Action<GiftCloth, float> Paint, Action? Then);
    private Motion? _motion;
    // While walking: where between two victories, and the one being walked to.
    private bool _walking;
    private float _pos;
    private int _goal;

    private float Drift => MotionSetting.Decorative ? (Environment.TickCount64 - _openedAt) * 0.00012f : 0;

    private void Play(int ms, Action<GiftCloth, float> paint, Action? then = null)
    {
        if (!MotionSetting.Any) { _motion = null; then?.Invoke(); _canvas.InvalidateSurface(); return; }
        _motion = new Motion(Environment.TickCount64, ms, paint, then);
        if (!_closed) _moving.Start();
        _canvas.InvalidateSurface();
    }

    /// <summary>A key pressed during a passage goes straight to its end.</summary>
    private void Finish()
    {
        while (_motion is { } motion)
        {
            _motion = null;
            motion.Then?.Invoke();
        }
    }

    /// <summary>One frame of a passage.</summary>
    private bool Step(float elapsed)
    {
        if (_motion is not { } motion) return false;
        if (Environment.TickCount64 - motion.Start >= motion.Ms)
        {
            _motion = null;
            motion.Then?.Invoke();
        }
        _canvas.InvalidateSurface();
        return _motion is not null;
    }

    private void Beat()
    {
        if (_moving.IsRunning) return;
        // Only the clouds move at rest, and only where there are some.
        if (MotionSetting.Decorative && _arrived && Seen is View.Team or View.Edit or View.Ask or View.None && _router?.IsTop(this) != false) _canvas.InvalidateSurface();
    }

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var g = _cloth;
        args.Surface.Canvas.Clear(SKColors.Black);
        Dress();
        g.Begin(args.Surface.Canvas, args.Info.Width, args.Info.Height, _touch ? TouchPage.Wide : 640);
        if (_size != (g.W, g.H))
        {
            _size = (g.W, g.H);
            _teams.Clear();
            _ = LoadTeamsAsync();
        }
        if (_motion is { } motion)
        {
            motion.Paint(g, Math.Clamp((Environment.TickCount64 - motion.Start) / (float)motion.Ms, 0, 1));
            g.Hits.Clear();
        }
        else if (!_arrived) HallLand.Sky(g, HallHour.Night);
        else if (_held)
        {
            PaintWalk(g, _pos);
            g.Hits.Clear();
        }
        else Still(g);
        g.End();
        Publish();
    }

    private void Still(GiftCloth g)
    {
        switch (Seen)
        {
            case View.Team: PaintTeam(g, _at, _member); break;
            case View.See: PaintSee(g, _at, _member); break;
            case View.All: PaintAll(g, _at); break;
            case View.Edit: PaintEdit(g); break;
            case View.Ask: PaintAsk(g); break;
            case View.None: PaintNone(g); break;
        }
    }

    private void Arrive()
    {
        _arrived = true;
        if (_history.Count == 0) Play(500, (g, u) => { HallLand.Sky(g, HallHour.Night); g.Layer(Ease(u), () => PaintNone(g)); });
        else Play(2900, PaintArrival);
    }

    // ── Going about ────────────────────────────────────────────────────────

    /// <summary>Walks to another victory; pressed again on the way, it goes on from where it is.</summary>
    private void WalkTo(int goal)
    {
        goal = Math.Clamp(goal, 0, _history.Count - 1);
        var from = _walking ? _pos : _at;
        if (goal == from) return;
        var moving = _walking;
        _motion = null;
        (_walking, _pos, _flung) = (true, from, false);
        Reach(goal);
        var far = MathF.Abs(goal - from);
        Play((int)Math.Min(1900, 380 + 170 * far), (g, u) =>
        {
            _pos = from + (goal - from) * (moving ? 1 - MathF.Pow(1 - u, 2.4f) : Ease(u) * 0.75f + u * 0.25f);
            PaintWalk(g, _pos);
        }, () => _walking = false);
    }

    private void Reach(int goal)
    {
        // The Pokémon under the cursor is still the one chosen, when it was there too.
        var runner = _member >= 0 ? _history.RunnerOf(_at, _member) : (HallRunner?)null;
        (_goal, _at, _member) = (goal, goal, runner is { } r ? _history.MemberOf(goal, r) : -1);
    }

    /// <summary>The team from left to right, as the cursor goes through it.</summary>
    private int[] Order(int at)
    {
        var stands = TeamAt(at);
        return stands.Count > 0 ? [.. stands.Select(s => s.Member)] : [.. Enumerable.Range(0, _history.Teams[at].Members.Count)];
    }

    private int Beside(int by)
    {
        var order = Order(_at);
        if (order.Length == 0) return -1;
        var k = Array.IndexOf(order, _member);
        return k < 0 ? order[by > 0 ? 0 : ^1] : order[(k + by + order.Length) % order.Length];
    }

    private void OpenOne(int member)
    {
        if (member < 0) return;
        (_member, Seen) = (member, View.See);
        Play(460, (g, u) => PaintCloser(g, u));
    }

    private void CloseOne()
    {
        Seen = View.Team;
        Play(360, (g, u) => PaintCloser(g, 1 - u), () => { if (_touch && Seen == View.Team) _member = -1; });
    }

    private void Another(int by)
    {
        var (from, to) = (_member, Beside(by));
        if (to == from || to < 0) return;
        _member = to;
        Play(260, (g, u) => PaintBetween(g, _at, from, _at, to, by, u));
    }

    /// <summary>The same Pokémon at its victory before or after this one.</summary>
    private void Earlier(int step)
    {
        var runner = _history.RunnerOf(_at, _member);
        var to = _history.Another(runner, _at, step);
        if (to != _at) Jump(to);
    }

    private void Jump(int to)
    {
        var runner = _history.RunnerOf(_at, _member);
        var (from, member) = (_at, _member);
        (_at, _member) = (to, _history.MemberOf(to, runner));
        Play(280, (g, u) => PaintBetween(g, from, member, to, _member, 0, u));
    }

    private void OpenAll()
    {
        Seen = View.All;
        Play(700, (g, u) => PaintDown(g, u));
    }

    private void CloseAll()
    {
        (Seen, _member) = (View.Team, -1);
        Play(560, (g, u) => PaintDown(g, 1 - u));
    }

    private void Slide(int to)
    {
        to = Math.Clamp(to, 0, _history.Count - 1);
        if (to == _at) return;
        var from = _walking ? _pos : _at;
        (_walking, _at) = (true, to);
        Play(Math.Min(420, 110 + 30 * (int)MathF.Abs(to - from)), (g, u) => PaintAll(g, _pos = from + (to - from) * Ease(u)), () => _walking = false);
    }

    // ── What can be done ───────────────────────────────────────────────────

    private IReadOnlyList<Deed> Deeds()
    {
        var caps = _info.Capabilities;
        var deeds = new List<Deed>();
        if (!_readOnly && caps.CanRecordParty && _party.Count > 0) deeds.Add(Deed.Add);
        if (!_readOnly && caps.CanDeleteTeams && _history.Count > 0) { deeds.Add(Deed.Remove); deeds.Add(Deed.Empty); }
        if (_history.Count > 0) deeds.Add(Deed.Share);
        return deeds;
    }

    private void Ask(Deed deed)
    {
        if (deed == Deed.Share) { _ = ShareAsync(); return; }
        (_asked, Seen, _askedAt) = (deed, View.Ask, Environment.TickCount64);
        Play(220, (g, u) => { PaintBefore(g); g.Layer(Ease(u), () => PaintAsk(g)); });
    }

    /// <summary>One change that was asked for, backed up like every other, then a fresh read.</summary>
    private async Task DoAsync()
    {
        if (_busy || _readOnly) return;
        _busy = true;
        _canvas.InvalidateSurface();
        try
        {
            var (deed, at) = (_asked, _at);
            var first = _history.Count == 0;
            Func<ISaveEngineSession, HallOfFameInfo> change = deed switch
            {
                Deed.Add => s => HallOfFameService.RecordParty(s, DateOnly.FromDateTime(DateTime.Today)),
                Deed.Remove => s => HallOfFameService.DeleteTeam(s, _history.Teams[at].Index),
                _ => HallOfFameService.ClearAll,
            };
            var done = deed switch
            {
                Deed.Add => "Party added to the Hall of Fame.",
                Deed.Remove => $"{_history.TitleOf(at)} removed.",
                _ => "Hall of Fame emptied.",
            };
            var saved = await _vm.RunMutationAsync(s =>
            {
                change(s);
                return new GenerationOutcome(true, done);
            }, Math.Max(0, _vm.SelectedSlot), refreshSlot: false, action: SaveAction.EditTrainer);
            if (!saved)
            {
                // A refused or failed write reopened the save, so this page's session is gone. The save's page says why.
                Close();
                return;
            }
            _info = HallOfFameService.Get(_session);
            _history = new HallHistory(_info.Teams);
            _teams.Clear();
            _published = "";
            _member = -1;
            _at = Math.Clamp(deed == Deed.Add ? _history.Count - 1 : at, 0, Math.Max(0, _history.Count - 1));
            Seen = _history.Count == 0 ? View.None : View.Team;
            // The first victory has its dawn; after that the page goes on from where it was.
            if (deed == Deed.Add && _partyStands.Count > 0) _teams[_at] = _partyStands;
            if (first) _arrived = false;
            _ = LoadTeamsAsync();
            if (first && _teams.ContainsKey(_at)) Arrive();
        }
        catch (Exception error)
        {
            AppLog.Error("hall-of-fame", "A Hall of Fame change failed", error);
            _vm.Status = $"Not changed. {Domain.ErrorText.Plain(error)}";
            Close();
        }
        finally
        {
            _busy = false;
            Repaint();
        }
    }

    /// <summary>The team as it stands, without the keys, to send wherever.</summary>
    private async Task ShareAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var path = Path.Combine(FileSystem.CacheDirectory, "hall-of-fame.png");
            // Laid out for this screen's own shape, then as large as a television.
            var high = (int)MathF.Round(_size.H * 1920 / _size.W);
            using (var sheet = SKSurface.Create(new SKImageInfo(1920, high)))
            {
                var g = new GiftCloth();
                g.Begin(sheet.Canvas, 1920, high, _touch ? TouchPage.Wide : 640);
                // The picture is the same whichever way the app is held.
                var touch = _touch;
                _touch = false;
                try { PaintTeam(g, _at, -1, legend: false); }
                finally { _touch = touch; }
                g.End();
                using var image = sheet.Snapshot();
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                await using var file = File.Create(path);
                data.SaveTo(file);
            }
            await Share.Default.RequestAsync(new ShareFileRequest { Title = _history.TitleOf(_at), File = new ShareFile(path, "image/png") });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("hall-of-fame", "The picture could not be shared", error);
            _says = $"Not shared. {Domain.ErrorText.Plain(error)}";
        }
        finally
        {
            _busy = false;
            Repaint();
        }
    }

    // ── Keys and touch ─────────────────────────────────────────────────────

    public bool OnPadButton(PadButton button)
    {
        var was = (Seen, _at, _member, _deed);
        var taken = Press(button);
        // Taken from a finger at an end, with nowhere further to go.
        if (_motion is null) _walking = false;
        // The cursor is where it was: no tick.
        if ((Seen, _at, _member, _deed) == was) _router?.Still();
        return taken;
    }

    private bool Press(PadButton button)
    {
        if (_busy || _closed) return true;
        if (!_arrived) { if (button == PadButton.B) Close(); return true; }
        _says = "";
        if (_held) { _held = false; _finger.Drop(); }
        // Going on in the same direction never waits for the walk to end.
        var going = _walking && button is PadButton.Up or PadButton.Down or PadButton.L or PadButton.R or PadButton.Left or PadButton.Right && Seen is View.Team or View.All;
        if (!going || Seen == View.Team && button is PadButton.Left or PadButton.Right) { Finish(); _walking = false; }
        switch (Seen)
        {
            case View.Team: OnTeam(button); break;
            case View.See: OnSee(button); break;
            case View.All: OnAll(button); break;
            case View.Edit: OnEdit(button); break;
            case View.Ask:
                if (button == PadButton.A) _ = DoAsync();
                else if (button == PadButton.B) Seen = _history.Count == 0 ? View.None : View.Edit;
                break;
            case View.None:
                if (button == PadButton.B) Close();
                else if (button == PadButton.A && Deeds().Contains(Deed.Add)) Ask(Deed.Add);
                break;
        }
        if (!_closed) _canvas.InvalidateSurface();
        return true; // the page owns the pad while it is open
    }

    private void OnTeam(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: WalkTo((_walking ? _goal : _at) - 1); break;
            case PadButton.Down: WalkTo((_walking ? _goal : _at) + 1); break;
            case PadButton.L: WalkTo(0); break;
            case PadButton.R: WalkTo(_history.Count - 1); break;
            case PadButton.Left: _member = Beside(-1); break;
            case PadButton.Right: _member = Beside(1); break;
            case PadButton.A: OpenOne(_member >= 0 ? _member : _history.Teams[_at].Members.Count > 0 ? 0 : -1); break;
            case PadButton.Select: OpenAll(); break;
            case PadButton.Start when Deeds().Count > 0: (Seen, _deed) = (View.Edit, 0); break;
            case PadButton.B: Close(); break;
        }
    }

    private void OnSee(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left: Another(-1); break;
            case PadButton.Right: Another(1); break;
            case PadButton.Up: Earlier(-1); break;
            case PadButton.Down: Earlier(1); break;
            case PadButton.A or PadButton.B: CloseOne(); break;
        }
    }

    private void OnAll(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left or PadButton.Up: Slide(_at - 1); break;
            case PadButton.Right or PadButton.Down: Slide(_at + 1); break;
            case PadButton.L: Slide(0); break;
            case PadButton.R: Slide(_history.Count - 1); break;
            case PadButton.A or PadButton.B or PadButton.Select: CloseAll(); break;
        }
    }

    private void OnEdit(PadButton button)
    {
        var deeds = Deeds();
        switch (button)
        {
            case PadButton.Left: _deed = (_deed + deeds.Count - 1) % deeds.Count; break;
            case PadButton.Right: _deed = (_deed + 1) % deeds.Count; break;
            case PadButton.A: Ask(deeds[_deed]); break;
            case PadButton.B or PadButton.Start: Seen = View.Team; break;
        }
    }

    private readonly FingerTracker _finger = new();
    // A finger holds the walk where it is; it runs on after one let it go; this touch stopped it.
    private bool _held, _flung, _caught;
    private bool? _sideways;
    // How far a finger pulls for one victory.
    private const float Stride = 90;

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        var down = _finger.Pressed is not null || _finger.Moving;
        var result = _finger.Handle(_canvas, args);
        if (_touch && _plates.Press(_finger.Pressed)) _canvas.InvalidateSurface();
        if (_busy || _closed || !_arrived) return;
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed is not null && (!down || result == FingerResult.Cancelled))
        {
            _sideways = null;
            _caught = Seen == View.Team && _walking && _flung && _motion is not null;
            if (_caught) Pull(0);
        }
        switch (result)
        {
            case FingerResult.Drag when Seen == View.All:
                if (_finger.Start.Y < (_cloth.H - 27) * _cloth.Unit && (!_touch || _finger.Start.Y > 47 * _cloth.Unit)) Slide(_strata.Nearest(_finger.At.X / _cloth.Unit));
                return;
            case FingerResult.Drag:
                // A finger pulls the far ridges closer, as far as it goes.
                _sideways ??= MathF.Abs(_finger.At.X - _finger.Start.X) > MathF.Abs(_finger.At.Y - _finger.Start.Y);
                if (Seen == View.Team && (_sideways == false || _caught)) Pull(_finger.Delta.Y / _cloth.Unit);
                return;
            // Across, it turns to the next Pokémon; up and down, to its other victories.
            case FingerResult.SwipeLeft when Seen == View.See: OnPadButton(PadButton.Right); return;
            case FingerResult.SwipeRight when Seen == View.See: OnPadButton(PadButton.Left); return;
            case FingerResult.SwipeUp when Seen == View.See: OnPadButton(PadButton.Down); return;
            case FingerResult.SwipeDown when Seen == View.See: OnPadButton(PadButton.Up); return;
        }
        if (_finger.Pressed is not null || _finger.Moving) return;
        if (_held) Unhand(result == FingerResult.Cancelled ? 0 : _finger.Speed.Y / _cloth.Unit);
        else if (result == FingerResult.Tap) Tapped(_finger.Start);
    }

    private void Tapped(SKPoint at)
    {
        if (_motion is not null && !(_walking && Seen == View.All))
        {
            Finish();
            _canvas.InvalidateSurface();
            // The question just came up under the finger: its answer is not that same tap.
            if (Seen == View.Ask || _closed) return;
            _cloth.Lay(Still);
        }
        for (var i = _cloth.Hits.Count - 1; i >= 0; i--)
            if (_cloth.Hits[i].Area.Contains(at)) { _cloth.Hits[i].Tap(); _canvas.InvalidateSurface(); return; }
        if (Seen == View.All)
        {
            var layer = _strata.Nearest(at.X / _cloth.Unit);
            if (_touch && layer == _at) OnPadButton(PadButton.A);
            else Slide(layer);
        }
        else if (Seen == View.Edit) OnPadButton(PadButton.B);
    }

    private void Pull(float down)
    {
        if (_history.Count < 2) return;
        if (!_held)
        {
            if (!_walking) { Finish(); _pos = _at; }
            (_motion, _walking, _held, _flung) = (null, true, true, false);
        }
        _pos = Math.Clamp(_pos - down / Stride, 0, _history.Count - 1);
        Reach((int)MathF.Round(_pos));
        _canvas.InvalidateSurface();
    }

    /// <summary>The finger lets go: the walk runs on by its speed, and stops at a victory.</summary>
    private void Unhand(float speed)
    {
        _held = false;
        // As far as the app's lists run on, all their glides added up.
        var goal = Math.Clamp((int)MathF.Round(_pos - speed / Stride * 320), 0, _history.Count - 1);
        var far = MathF.Abs(goal - _pos);
        if (far > 0) { WalkTo(goal); _flung = far > 1; return; }
        Reach(goal);
        _walking = false;
        _canvas.InvalidateSurface();
    }
}
