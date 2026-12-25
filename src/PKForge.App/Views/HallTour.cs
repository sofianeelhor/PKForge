using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>
/// The Hall of Fame of every save on the Home shelf, opened from Saves: a journey. Each playthrough is a land in its
/// region's own light, with the team that won there; left and right travel from one to the next along the road in the
/// sky, up and down walk back through a save's victories. Stepping back shows all of them as mountains, as high as
/// the time spent there. Every save is only read.
/// </summary>
internal sealed partial class HallTour : IPadHandler
{
    private enum View { Land, Team, See, All, None }

    /// <summary>One save on the road: its hall, its victories (the party of today when it keeps none) and its land.</summary>
    private sealed class Stop(SaveLibraryRow row, MuseumHall hall, SKImage? icon)
    {
        public SaveLibraryRow Row { get; } = row;
        public MuseumHall Hall { get; } = hall;
        public SKImage? Icon { get; } = icon;
        /// <summary>The game keeps no team, so it is today's party that stands there.</summary>
        public bool Parted { get; } = hall.Teams.Count == 0;
        public HallHistory History { get; } = new(hall.Teams.Count > 0 ? hall.Teams : [new HallOfFameTeam(0, "Party today", hall.Party, null, null)]);
        /// <summary>The game's name; on this road, that it is a Pokémon game goes without saying.</summary>
        public string Game { get; } = hall.Game.StartsWith("Pokémon ", StringComparison.Ordinal) ? hall.Game[8..] : hall.Game;
        public HallCountry Country { get; } = HallCountry.Of(hall.Region, hall.IsChampion || hall.Reading.Unknown);
        /// <summary>The League still stands there; false too when the game does not let it be told.</summary>
        public bool Unwon => !Hall.IsChampion && !Hall.Reading.Unknown;
        public int Won { get; set; } = Math.Max(0, hall.Teams.Count - 1);
        public int Minutes { get; } = hall.Clock is { } clock ? clock.Hours * 60 + clock.Minutes : hall.Reading.PlayHours * 60 + hall.Reading.PlayMinutes;
        public string Time => Minutes > 0 ? $"{Museum.Count(Minutes / 60)}:{Minutes % 60:00}" : "";
        public int? Year => Hall.Reading.FirstClearDate?.Year ?? Hall.LastPlayed?.Year;
    }

    /// <summary>Opens over the page; the save to open when the player pressed A, else null.</summary>
    public static async Task<SaveLibraryRow?> ShowAsync(Grid host, SaveLibraryViewModel viewModel, ISpriteService sprites)
    {
        // The loading overlay holds the pad (B cancels) until the journey takes it: nothing reaches the page beneath.
        var overlay = LoadingOverlay.Show(host, "Reading your saves…");
        List<Stop> stops = [];
        try
        {
            var halls = await viewModel.MuseumAsync();
            var icons = await GameIcons.OfAllAsync(halls.Select(h => (DetectedSave?)h.Row.Entry.Save));
            stops = [.. halls.Select((h, i) => new Stop(h.Row, h.Hall, icons[i]))];
        }
        finally { overlay.Close(); }
        // Cancelled, or the page left meanwhile: nothing opens over a page that is gone.
        if (overlay.Cancellation.IsCancellationRequested || host.Window is null) return null;
        AchievementsScreen.Prewarm();
        return await new HallTour(host, sprites, stops).RunAsync();
    }

    private readonly Grid _host;
    private readonly ISpriteService _sprites;
    private readonly IReadOnlyList<Stop> _stops;
    private readonly List<(string What, string Value)> _totals;
    private readonly HallArt _art;
    private readonly HallFigure _figure;
    private readonly TaskCompletionSource<SaveLibraryRow?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly GiftCloth _cloth = new();
    private readonly long _openedAt = Environment.TickCount64;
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
            if (to > from) MenuSounds.Play(MenuSound.Open);
            else if (to < from) MenuSounds.Closed(value);
        }
    }

    private static int Depth(View view) => view switch { View.See => 2, View.Land or View.None => 0, _ => 1 };
    private bool _closed, _arrived;

    // The save shown, the Pokémon chosen in its team (-1 when none), and the save left to look at all of them.
    private int _at, _member = -1, _from;

    private HallTour(Grid host, ISpriteService sprites, IReadOnlyList<Stop> stops)
    {
        (_host, _sprites, _stops) = (host, sprites, stops);
        _totals = Totals(stops);
        _moving = new VsyncLoop(Step);
        _art = new HallArt(sprites);
        _figure = new HallFigure(() => Here.History, _art, species => Here.Hall.Types.GetValueOrDefault(species) ?? [], item => Here.Hall.Items.GetValueOrDefault(item, ""),
            _ => Here.Country.Hour, SeeLand, to => { if (to != Here.Won) Jump(to); });
        // The latest champion of the road, else its first save.
        _at = Math.Max(0, stops.ToList().FindLastIndex(s => s.Hall.IsChampion));
        Seen = stops.Count == 0 ? View.None : View.Land;
    }

    private Stop Here => _stops[_at];
    private HallOfFameTeam Team => Here.History.Teams[Here.Won];

    private async Task<SaveLibraryRow?> RunAsync()
    {
        _canvas.PaintSurface += PaintGuard.Wrap("HallTour.Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap("HallTour.OnTouch", OnTouch);
        _overlay = Kit.AttachOverlay(_host, _canvas);
        _beat = _canvas.Dispatcher.CreateTimer();
        _beat.Interval = TimeSpan.FromMilliseconds(100);
        _beat.Tick += (_, _) => Beat();
        _beat.Start();
        var services = IPlatformApplication.Current?.Services;
        _second = services?.GetService<SecondScreenState>();
        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.Museum);
        _router = services?.GetService<GamepadRouter>();
        _router?.Push(this);
        TouchMode.Changed += OnStyleChanged;
        return await _result.Task;
    }

    private void Close(SaveLibraryRow? chosen = null)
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
        if (_second is not null) _second.MuseumLower = null;
        _result.TrySetResult(chosen);
    }

    private void Repaint()
    {
        if (!_closed) MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface);
    }

    // ── Who stands where ───────────────────────────────────────────────────

    private readonly Dictionary<(int Stop, int Won), IReadOnlyList<HallStand>> _teams = [];
    private (float W, float H) _size;
    private int _loading;

    private IReadOnlyList<HallStand> TeamAt(int stop, int won) => _teams.GetValueOrDefault((stop, won)) ?? [];

    /// <summary>The team shown first, then the saves beside it, then the older victories of this one.</summary>
    private IEnumerable<(int Stop, int Won)> Wanted()
    {
        var (at, won) = (_at, Here.Won);
        yield return (at, won);
        for (var d = 1; d <= HallLand.Ridges && d <= Far; d++)
            if (won - d >= 0) yield return (at, won - d);
        for (var d = 1; d <= 3; d++)
        {
            if (at + d < _stops.Count) yield return (at + d, _stops[at + d].Won);
            if (at - d >= 0) yield return (at - d, _stops[at - d].Won);
        }
        for (var d = 1; d < Here.History.Count; d++)
        {
            if (won - d >= 0) yield return (at, won - d);
            if (won + d < Here.History.Count) yield return (at, won + d);
        }
    }

    /// <summary>Reads the sprites and finds the portraits of what is shown and what is next to it.</summary>
    private async Task LoadAsync()
    {
        if (_stops.Count == 0) { if (!_arrived) Arrive(); return; }
        var turn = ++_loading;
        try
        {
            var low = _size.H - 360;
            foreach (var (stop, won) in Wanted().Distinct().ToList())
            {
                if (_teams.ContainsKey((stop, won))) { if (!_arrived) Arrive(); continue; }
                var stands = await _art.StandAsync(_stops[stop].History.Teams[won].Members, 122 + (_size.W - 640) / 2, _size.W - 8, 92, 302 + low, 1, _size.W - 200, () => turn == _loading);
                if (turn != _loading) return;
                _teams[(stop, won)] = stands;
                var shown = stop == _at && won == Here.Won;
                if (!_arrived) Arrive();
                else if (shown && Seen == View.Land && _motion is null && _held == Hold.None) Play(420, PaintRise);
                else if (_motion is null) Repaint();
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("museum", "The teams' portraits could not be prepared", error);
            if (!_arrived) Arrive();
        }
    }

    // ── Motion ─────────────────────────────────────────────────────────────

    private sealed record Motion(long Start, int Ms, Action<GiftCloth, float> Paint, Action? Then);
    private Motion? _motion;
    // While travelling: where between two saves, and where from. The same between two victories.
    private bool _going, _walking;
    private float _pos, _wonPos;
    private int _start;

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
        // Only the clouds move at rest.
        if (MotionSetting.Decorative && _arrived && Seen is View.Land or View.Team or View.None && _router?.IsTop(this) != false) _canvas.InvalidateSurface();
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
            _ = LoadAsync();
        }
        if (_motion is { } motion)
        {
            motion.Paint(g, Math.Clamp((Environment.TickCount64 - motion.Start) / (float)motion.Ms, 0, 1));
            g.Hits.Clear();
        }
        else if (!_arrived) HallLand.Sky(g, HallHour.Night);
        else if (_held != Hold.None)
        {
            if (_held == Hold.Save) PaintTravel(g, _pos);
            else if (_held == Hold.Peaks) PaintAll(g, _pos);
            else PaintWalk(g, _wonPos);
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
            case View.Land or View.Team: PaintLand(g); break;
            case View.See: PaintSee(g); break;
            case View.All: PaintAll(g, _at); break;
            case View.None: PaintNone(g); break;
        }
    }

    private void Arrive()
    {
        _arrived = true;
        if (_stops.Count == 0) Play(500, (g, u) => { HallLand.Sky(g, HallHour.Night); g.Layer(Ease(u), () => PaintNone(g)); });
        else Play(1900, PaintArrival);
    }

    // ── Going about ────────────────────────────────────────────────────────

    /// <summary>Travels to another save; pressed again on the way, it goes on from where it is.</summary>
    private void TravelTo(int to)
    {
        to = Math.Clamp(to, 0, _stops.Count - 1);
        var from = _going ? _pos : _at;
        if (to == from) return;
        var moving = _going;
        _motion = null;
        // Let go by a finger, it leaves the save it was pulled from.
        _start = moving && !_pulled ? -1 : _at;
        _pulled = false;
        (_going, _walking, _pos, _at, _member) = (true, false, from, to, -1);
        _ = LoadAsync();
        var far = MathF.Abs(to - from);
        Play((int)Math.Min(1700, 420 + 190 * far), (g, u) =>
        {
            _pos = from + (to - from) * (moving ? 1 - MathF.Pow(1 - u, 2.4f) : Ease(u) * 0.75f + u * 0.25f);
            PaintTravel(g, _pos);
        }, () => { _going = false; Repaint(); });
    }

    /// <summary>Walks to another victory of this save.</summary>
    private void WalkTo(int to)
    {
        to = Math.Clamp(to, 0, Here.History.Count - 1);
        var from = _walking ? _wonPos : Here.Won;
        if (to == from) return;
        var moving = _walking;
        _motion = null;
        (_walking, _wonPos, Here.Won, _member) = (true, from, to, -1);
        _ = LoadAsync();
        Play((int)Math.Min(1700, 420 + 170 * MathF.Abs(to - from)), (g, u) =>
        {
            _wonPos = from + (to - from) * (moving ? 1 - MathF.Pow(1 - u, 2.4f) : Ease(u) * 0.75f + u * 0.25f);
            PaintWalk(g, _wonPos);
        }, () => _walking = false);
    }

    private int Beside(int by)
    {
        var stands = TeamAt(_at, Here.Won);
        int[] order = stands.Count > 0 ? [.. stands.OrderBy(s => s.X).Select(s => s.Member)] : [.. Enumerable.Range(0, Team.Members.Count)];
        if (order.Length == 0) return -1;
        var k = Array.IndexOf(order, _member);
        return k < 0 ? order[by > 0 ? 0 : ^1] : order[(k + by + order.Length) % order.Length];
    }

    private void OpenOne(int member)
    {
        if (member < 0 || member >= Team.Members.Count) return;
        (_member, Seen) = (member, View.See);
        Play(460, PaintCloser);
    }

    private void CloseOne()
    {
        // A finger opens one straight from the land, so it's the land it goes back to.
        Seen = _touch ? View.Land : View.Team;
        Play(360, (g, u) => PaintCloser(g, 1 - u), () => { if (Seen == View.Land) _member = -1; });
    }

    private void Another(int by)
    {
        var (from, to, won) = (_member, Beside(by), Here.Won);
        if (to == from || to < 0) return;
        _member = to;
        Play(260, (g, u) => PaintBetween(g, won, from, won, to, by, u));
    }

    /// <summary>The same Pokémon at another of the save's victories.</summary>
    private void Jump(int to)
    {
        var runner = Here.History.RunnerOf(Here.Won, _member);
        var (from, member) = (Here.Won, _member);
        (Here.Won, _member) = (to, Here.History.MemberOf(to, runner));
        _ = LoadAsync();
        Play(280, (g, u) => PaintBetween(g, from, member, to, _member, 0, u));
    }

    private void OpenAll()
    {
        (Seen, _from, _member) = (View.All, _at, -1);
        Play(760, (g, u) => PaintAway(g, u, _at));
    }

    /// <summary>Back in the land: the chosen one, or the one it was left from.</summary>
    private void CloseAll(int to)
    {
        (Seen, _at) = (View.Land, to);
        _ = LoadAsync();
        Play(640, (g, u) => PaintAway(g, 1 - u, to));
    }

    private void Slide(int to)
    {
        to = Math.Clamp(to, 0, _stops.Count - 1);
        if (to == _at) return;
        var from = _going ? _pos : _at;
        (_going, _at) = (true, to);
        Play(Math.Min(460, 130 + 30 * (int)MathF.Abs(to - from)), (g, u) => PaintAll(g, _pos = from + (to - from) * Ease(u)), () => _going = false);
    }

    // ── Keys and touch ─────────────────────────────────────────────────────

    /// <summary>Where the cursor is, whichever the view.</summary>
    private (View, int, int, int) Spot => (Seen, _at, _member, _stops.Count == 0 ? 0 : Here.Won);

    public bool OnPadButton(PadButton button)
    {
        var was = Spot;
        var taken = Press(button);
        // Taken from a finger at an end, with nowhere further to go.
        if (_motion is null) (_going, _walking) = (false, false);
        // The cursor is where it was: no tick.
        if (Spot == was) _router?.Still();
        return taken;
    }

    private bool Press(PadButton button)
    {
        if (_closed) return true;
        if (!_arrived) { if (button == PadButton.B) Close(); return true; }
        if (_held != Hold.None) { _held = Hold.None; _finger.Drop(); }
        // Going on in the same direction never waits for the passage to end.
        var onward = Seen is View.Land or View.All && _going && button is PadButton.Left or PadButton.Right or PadButton.L or PadButton.R
            || Seen == View.Land && _walking && button is PadButton.Up or PadButton.Down;
        if (!onward) { Finish(); (_going, _walking) = (false, false); }
        switch (Seen)
        {
            case View.Land: OnLand(button); break;
            case View.Team: OnTeam(button); break;
            case View.See: OnSee(button); break;
            case View.All: OnAll(button); break;
            case View.None when button == PadButton.B: Close(); break;
            case View.None when button == PadButton.Y: _ = AchievementsScreen.ShowAsync(_host); break;
        }
        if (!_closed) _canvas.InvalidateSurface();
        return true; // the page owns the pad while it is open
    }

    private void OnLand(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left or PadButton.L: TravelTo(_at - 1); break;
            case PadButton.Right or PadButton.R: TravelTo(_at + 1); break;
            case PadButton.Up: WalkTo(Here.Won - 1); break;
            case PadButton.Down: WalkTo(Here.Won + 1); break;
            case PadButton.A: Close(Here.Row); break;
            case PadButton.X when Team.Members.Count > 0: (Seen, _member) = (View.Team, -1); _member = Beside(1); break;
            case PadButton.Select: OpenAll(); break;
            case PadButton.Y: _ = AchievementsScreen.ShowAsync(_host); break;
            case PadButton.B: Close(); break;
        }
    }

    private void OnTeam(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left: _member = Beside(-1); break;
            case PadButton.Right: _member = Beside(1); break;
            case PadButton.A: OpenOne(_member); break;
            case PadButton.B or PadButton.X: (Seen, _member) = (View.Land, -1); break;
        }
    }

    private void OnSee(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left: Another(-1); break;
            case PadButton.Right: Another(1); break;
            case PadButton.Up or PadButton.Down:
                var to = Here.History.Another(Here.History.RunnerOf(Here.Won, _member), Here.Won, button == PadButton.Up ? -1 : 1);
                if (to != Here.Won) Jump(to);
                break;
            case PadButton.A or PadButton.B: CloseOne(); break;
        }
    }

    private void OnAll(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left or PadButton.L: Slide(_at - 1); break;
            case PadButton.Right or PadButton.R: Slide(_at + 1); break;
            case PadButton.A: CloseAll(_at); break;
            case PadButton.B or PadButton.Select: CloseAll(_from); break;
            case PadButton.Y: _ = AchievementsScreen.ShowAsync(_host); break;
        }
    }

    private readonly FingerTracker _finger = new();
    private enum Hold { None, Save, Victory, Peaks }
    // What a finger holds between two places, and whether it was holding the save now travelled from.
    private Hold _held;
    private bool _pulled;
    private bool? _sideways;
    // How far a finger pulls for one save, as far as the teams slide, and for one victory.
    private const float Across = 720, Stride = 90;

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        var down = _finger.Pressed is not null || _finger.Moving;
        var result = _finger.Handle(_canvas, args);
        if (_touch) Pressing();
        if (_closed || !_arrived) return;
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed is not null && (!down || result == FingerResult.Cancelled)) _sideways = null;
        switch (result)
        {
            case FingerResult.Drag when Seen == View.All && _touch: PullPeaks(_finger.Delta.X / _cloth.Unit); return;
            case FingerResult.Drag when Seen == View.All:
                if (_finger.Start.Y <= (_cloth.H - 27) * _cloth.Unit) Slide(NearestPeak(_finger.At.X / _cloth.Unit));
                return;
            case FingerResult.Drag:
                // A finger pulls the next land in; down, it pulls the older victory closer.
                _sideways ??= MathF.Abs(_finger.At.X - _finger.Start.X) > MathF.Abs(_finger.At.Y - _finger.Start.Y);
                if (Seen == View.Land) Pull(_finger.Delta.X / _cloth.Unit, _finger.Delta.Y / _cloth.Unit);
                return;
            case FingerResult.SwipeLeft when Seen == View.See: OnPadButton(PadButton.Right); return;
            case FingerResult.SwipeRight when Seen == View.See: OnPadButton(PadButton.Left); return;
            case FingerResult.SwipeUp when Seen == View.See: OnPadButton(PadButton.Down); return;
            case FingerResult.SwipeDown when Seen == View.See: OnPadButton(PadButton.Up); return;
        }
        if (_finger.Pressed is not null || _finger.Moving) return;
        if (_held != Hold.None) Unhand(result);
        else if (result == FingerResult.Tap) Tapped(_finger.Start);
    }

    private void Tapped(SKPoint at)
    {
        if (_motion is not null)
        {
            var gliding = _touch && Seen == View.All && _going;
            Finish();
            _canvas.InvalidateSurface();
            // The mountains ran under the finger: it only stopped them.
            if (_closed || gliding && at.Y < PeaksEnd * _cloth.Unit && at.Y > 47 * _cloth.Unit) return;
            _cloth.Lay(Still);
        }
        for (var i = _cloth.Hits.Count - 1; i >= 0; i--)
            if (_cloth.Hits[i].Area.Contains(at)) { _cloth.Hits[i].Tap(); if (!_closed) _canvas.InvalidateSurface(); return; }
        if (Seen == View.Team) { OnPadButton(PadButton.B); return; }
        if (Seen != View.All || _touch && at.Y > PeaksEnd * _cloth.Unit) return;
        var peak = NearestPeak(at.X / _cloth.Unit);
        if (peak == _at) OnPadButton(PadButton.A);
        else Slide(peak);
    }

    private void Pull(float right, float down)
    {
        if (_held == Hold.None)
        {
            var save = _sideways == true;
            if ((save ? _stops.Count : Here.History.Count) < 2) return;
            // A passage of the same kind is taken where it is; any other one ends first.
            if (!(save ? _going : _walking)) { Finish(); (_going, _walking, _pos, _wonPos) = (false, false, _at, Here.Won); }
            (_motion, _held, _member) = (null, save ? Hold.Save : Hold.Victory, -1);
            if (save) (_at, _going, _pulled) = ((int)MathF.Round(_pos), true, true);
            else _walking = true;
        }
        if (_held == Hold.Save) _pos = Math.Clamp(_pos - right / Across, MathF.Max(0, _at - 1), MathF.Min(_stops.Count - 1, _at + 1));
        else
        {
            _wonPos = Math.Clamp(_wonPos - down / Stride, 0, Here.History.Count - 1);
            var won = (int)MathF.Round(_wonPos);
            if (won != Here.Won) { Here.Won = won; _ = LoadAsync(); }
        }
        _canvas.InvalidateSurface();
    }

    /// <summary>The finger lets go: on to the save it was flicked to or pulled past the middle, or as many victories as its speed runs on.</summary>
    private void Unhand(FingerResult result)
    {
        var held = _held;
        _held = Hold.None;
        if (held == Hold.Peaks) { SettlePeaks(result); return; }
        if (held == Hold.Save)
        {
            var to = result switch
            {
                FingerResult.SwipeLeft => (int)MathF.Floor(_pos) + 1,
                FingerResult.SwipeRight => (int)MathF.Ceiling(_pos) - 1,
                _ => (int)MathF.Round(_pos),
            };
            to = Math.Clamp(to, 0, _stops.Count - 1);
            if (to != _pos) { TravelTo(to); return; }
            (_going, _pulled) = (false, false);
            if (to != _at) { _at = to; _ = LoadAsync(); }
        }
        else
        {
            // As far as the app's lists run on, all their glides added up.
            var speed = result == FingerResult.Cancelled ? 0 : _finger.Speed.Y / _cloth.Unit;
            var to = Math.Clamp((int)MathF.Round(_wonPos - speed / Stride * 320), 0, Here.History.Count - 1);
            if (to != _wonPos) { WalkTo(to); return; }
            _walking = false;
        }
        _canvas.InvalidateSurface();
    }
}
