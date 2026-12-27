using System.Diagnostics;
using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

public sealed partial class PokeparkPage : ContentPage, IPadHandler, IPadStickHandler
{
    private readonly PokeparkService _park;
    private readonly ISpriteService _sprites;
    private readonly PokeparkSpriteService _walking;
    private readonly PokeparkNarrativeMemory _narrativeMemory;
    private readonly PokeparkSocialService _social;
    private readonly PokeparkNewsStore _news = new();
    private readonly PokeparkCareStore _care;
    private readonly PokeparkTreasureStore _treasures;
    private readonly PokeparkDaycareService _daycare;
    private readonly PokeparkWildsStore _wilds;
    private readonly PokeparkWeatherService _weather;
    private readonly HashSet<string> _restored = new();
    private IReadOnlyDictionary<string, (int Friendship, int Rivalry)> _relations = new Dictionary<string, (int, int)>();
    private long _lastCareSave, _lastWeatherCheck;
    private readonly PokeparkScene _scene;
    private const string CaptionsKey = "pkforge.pokepark.captions.v1";
    private readonly ParkCanvas _canvas = new();
    private readonly Grid _host;
    private readonly VsyncLoop _timer;
    private float _sinceFrame;
    private readonly Stopwatch _clock = new();
    private readonly SemaphoreSlim _widgetPublishGate = new(1, 1);
    private readonly object _renderGate = new();
    // Refreshes in a row the interface did not step because a screen was being painted; and whether highlights wait for the next step.
    private int _gateMisses;
    private bool _pollDue;
    private CancellationTokenSource? _secondaryShowCts;
    private bool _active;
    private bool _menuOpen;
    private long _lastMoments;
    private int _widgetRevision;
    private int _publishedWidgetRevision;
    private bool _loading;
    private int _selected;

    public PokeparkPage(PokeparkService park, ISpriteService sprites, PokeparkSpriteService walking,
        PokeparkNarrativeMemory narrativeMemory, PokeparkSocialService social,
        PokeparkCareStore care, PokeparkTreasureStore treasures,
        PokeparkDaycareService daycare, PokeparkWildsStore wilds, PokeparkWeatherService weather)
    {
        _park = park; _sprites = sprites; _walking = walking;
        _narrativeMemory = narrativeMemory; _social = social; _care = care; _treasures = treasures;
        _daycare = daycare; _wilds = wilds; _weather = weather;
        _scene = new(sprites, walking) { NatureOf = park.NatureOf, ShowCaptions = Preferences.Default.Get(CaptionsKey, true) };
        _scene.Notified = _tells.Enqueue;
        // A legend witnessed in the park is an achievement (one started by hand is not credited).
        _scene.Life.LegendPlayed = (legend, credit) => AchievementService.Current?.RecordLegend(legend, credit);
        LoadSky();
        ArtMemory.OnTrim(this, () => { if (!_active) _scene.ReleaseArt(); });
        Title = "Poképark";
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = UiTokens.Housing;
        // The camera fits any size at a whole-number scale, so the map takes all the room left.
        _canvas.Touch += (_, e) =>
        {
            e.Handled = true;
            // The first touch on a sleeping park only wakes it.
            if (e.ActionType == SKTouchAction.Pressed && WakeUp()) { _swallowTouch = true; return; }
            if (_swallowTouch) { if (e.ActionType is SKTouchAction.Released or SKTouchAction.Cancelled) _swallowTouch = false; return; }
            _lastInput = _clock.ElapsedMilliseconds;
            if (!_menuOpen) { lock (_renderGate) OnTouch(e); if (_active) _canvas.InvalidateSurface(); }
            // A finger lifted while a dialogue is open (a pat that opened one) is still let go of.
            else if (e.ActionType is SKTouchAction.Released or SKTouchAction.Cancelled) _touches.Remove(e.Id);
        };
        _canvas.Paint += PaintPark;
        _host = new Grid { Children = { _canvas.View } };
        Content = _host;
        // PMD frame durations count 60ths of a second. The park ticks on the screen's own
        // refresh, so its frames land evenly (a 16 ms timer drifted and skipped some).
        _timer = new VsyncLoop(elapsed =>
        {
            if (_clock.ElapsedMilliseconds - _lastMoments >= 250)
            {
                _lastMoments = _clock.ElapsedMilliseconds;
                RecordMoments();
                _pollDue = true;
                UpdateMusic();
                if (_clock.ElapsedMilliseconds - _lastWeatherCheck >= 600_000) { _lastWeatherCheck = _clock.ElapsedMilliseconds; _ = RefreshWeatherAsync(); }
            }
            if (_clock.ElapsedMilliseconds - _lastCareSave >= 30_000)
            {
                SaveCare();
                // The park is in front: tonight's time, and the real sky it shows (never a picked one).
                AchievementService.Current?.ParkTick(ParkRealWeather.RealSkyShown(_scene.WeatherOverride, _scene.RealWeather, DateTimeOffset.Now));
            }
            // Both screens paint under this lock on their own threads. The step does not wait for them, but it is
            // never put off more than twice in a row: the glides count at most 50 ms a step.
            if (Monitor.TryEnter(_renderGate, _gateMisses < 2 ? 0 : Timeout.Infinite))
            {
                _gateMisses = 0;
                try
                {
                    if (_pollDue) { _pollDue = false; PollHighlights(); }
                    CheckLongPress(_clock.ElapsedMilliseconds);
                    StepHud();
                }
                finally { Monitor.Exit(_renderGate); }
            }
            else _gateMisses++;
            CheckScreensaver();
            // 60 frames a second while the camera moves or someone is playing, 30 otherwise: the PMD
            // animations and the park's life look the same at 30, and it halves the drawing. As a
            // screensaver, slower still (and slowest with reduced motion), to spare the battery.
            var moving = FullRate() || HudMoves || !_asleep && _clock.ElapsedMilliseconds - _lastInput < 8000;
            // A frame every stride sixtieths of a second, on a refresh: 60, 30 or fewer a second
            // whatever the screen's own rate, and never more often when refreshes come late.
            _sinceFrame += elapsed;
            var period = ParkScreensaver.FrameStride(_asleep, moving, (int)MotionSetting.Level) * 1000f / 60f;
            if (_sinceFrame >= period - 6f)
            {
                _sinceFrame = Math.Clamp(_sinceFrame - period, 0f, period / 2);
                _canvas.InvalidateSurface();
            }
            return true;
        });
    }

    // ── Highlights: something worth watching has started somewhere ──────────────

    private bool _spectating;
    private ParkHighlight? _watching;
    private long _watchingSince;
    private const long IdleSpectate = 30_000;

    // A good moment is told and waits on the edge of the screen; in contemplation the camera goes there by itself.
    private void PollHighlights()
    {
        var now = Clock;
        foreach (var highlight in _scene.Life.TakeHighlights().OrderByDescending(h => h.Event is not null).ThenByDescending(h => h.Priority))
        {
            PerfTrace.Park($"moment ({highlight.Priority}): {highlight.Text}");
            if (highlight.Event is not null && !highlight.Secret) NewsOf(highlight);
            if (highlight.Priority >= 2) See(highlight, highlight.Event is not null);
            if (highlight.EvolvesInto > 0 && !_menuOpen && !_asleep && _lesson is null && _mode is ParkMode.Explore or ParkMode.Watch or ParkMode.Rose)
            {
                _words = null;
                Go(ParkMode.Window, new EvolveWindow(this, highlight));
                continue;
            }
            // One of the park's events crosses the whole screen, once in a while at most.
            var big = highlight.Event is not null && (_lastEventAt == 0 || now - _lastEventAt > EventsEvery);
            if (big) _lastEventAt = now;
            if (_spectating && (_watching is null || _watching.Until <= _scene.Life.Now || highlight.Priority > _watching.Priority)) Watch(highlight);
            if (big || highlight.Priority >= 2 && !_spectating) Tell(highlight, big);
        }
        WatchScenes();
        if (_spectating && (_watching is null || _watching.Until <= _scene.Life.Now) && now - _watchingSince > IdleSpectate)
        {
            // Nothing big going on: whatever is still worth a look, else someone at random.
            if (_scene.Life.Highlights.FirstOrDefault() is { } any) Watch(any);
            else if (_scene.Residents.Count > 0)
            {
                _watching = null; _watchingSince = now;
                Aim(_scene.Residents[Random.Shared.Next(_scene.Residents.Count)].Id, true, false);
            }
        }
    }

    private long _lastEventAt;
    private const long EventsEvery = 90_000;

    // One piece of news per event and minute, however many of its cast it highlights.
    private void NewsOf(ParkHighlight highlight)
    {
        var at = DateTimeOffset.Now;
        // An evolution tells itself; the others are the park's special events.
        var text = highlight.EvolvesInto > 0 ? highlight.Text : $"Special event: {highlight.Event}";
        _news.Add([new ParkNewsItem($"event:{highlight.Event}:{at:yyyyMMddHHmm}", at, text,
            highlight.Cast.Select(id => FaceOf(id, "Happy")).OfType<ParkNewsFace>().Take(3).ToArray())]);
    }

    private void Watch(ParkHighlight highlight)
    {
        _watching = highlight; _watchingSince = _clock.ElapsedMilliseconds;
        if (_scene.Life[highlight.ActorId] is null) return;
        Aim(highlight.ActorId, true, false);
        _ring = (highlight.ActorId, Clock + 300);
    }

    // A photo of the park as it looks right now, captioned with what is happening, into the album.
    private async Task TakePhotoAsync()
    {
        if (_menuOpen || _scene.Residents.Count == 0) return;
        var (width, height) = ((int)_canvas.CanvasSize.Width, (int)_canvas.CanvasSize.Height);
        if (width <= 0 || height <= 0) return;
        var takenAt = DateTime.Now;
        string caption;
        PrintWindow? window = null;
        ParkPage? page = null;
        var keep = false;
        using (var surface = SKSurface.Create(new SKImageInfo(width, height)))
        {
            lock (_renderGate)
            {
                // The park alone: neither its interface nor the light on the one aimed at.
                (_scene.Dim, _scene.Lit) = (0, NoOne);
                _scene.Draw(surface.Canvas, width, height, _clock.ElapsedMilliseconds);
                _print?.Dispose();
                _print = surface.Snapshot();
                caption = (_watching ?? _notes.FirstOrDefault()?.What ?? _scene.Life.Highlights.FirstOrDefault())?.Text is { } happening
                    ? happening.Split("!")[0].TrimEnd('.', ' ') + (happening.Contains('!') ? "!" : "")
                    : Aimed is { } actor
                        ? $"{actor.Resident.Name}: {actor.Activity}"
                        : "The Poképark";
                // One of the notebook's scenes: its photo develops on its page.
                if (_mode == ParkMode.Photo && BestShot() is { } shot)
                {
                    See(shot.What, quiet: true);
                    _tell = null;
                    var before = _notebook.Page(shot.Scene.Id);
                    keep = before?.Photo is null || ParkNotebook.Count(shot.Stars) >= ParkNotebook.Count(before.Stars);
                    caption = shot.Scene.Name;
                    page = new ParkPage(shot.Scene.Id, before?.SeenAt ?? takenAt)
                    {
                        Stars = shot.Stars, TakenAt = takenAt, Text = shot.What.Text, Faces = FacesOf(shot.What), FocusX = shot.Focus.X, FocusY = shot.Focus.Y
                    };
                    Go(ParkMode.Window, window = new PrintWindow(this, shot, _print, before, keep));
                }
            }
            try
            {
                await Task.Run(() =>
                {
                    // From the surface's own pixels: the next photo disposes the print, maybe before this is done.
                    using var pixels = surface.PeekPixels();
                    using var data = pixels.Encode(SKEncodedImageFormat.Jpeg, 88) ?? throw new IOException("The picture could not be encoded.");
                    var jpeg = data.ToArray();
                    PokeparkAlbum.Save(jpeg, caption, takenAt);
                    if (page is null) return;
                    var had = _notebook.Statue;
                    var rank = keep ? _notebook.Keep(page, jpeg) : null;
                    lock (_renderGate)
                    {
                        window?.Saved(jpeg, page);
                        if (rank is { } reached) _rankDue = (had, reached);
                    }
                });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("album", $"Keeping a photo: {error.Message}");
                lock (_renderGate)
                {
                    if (window is not null && _window == window) Shut();
                    Speak(null, "The photo couldn't be saved. Check your storage, then take it again.", "Normal", _words?.Then);
                }
                return;
            }
        }
        if (page is null) _scene.Notify("Saved in the photo album.");
    }

    // ── Screensaver: the park alone on the screen after a while with no input ──────────

    private const string ScreensaverKey = "pkforge.pokepark.screensaver.v1";
    private long _lastInput;
    private bool _asleep, _swallowTouch, _sleepSpectating;

    private static int ScreensaverMinutes
    {
        get => Preferences.Default.Get(ScreensaverKey, 0);
        set => Preferences.Default.Set(ScreensaverKey, value);
    }

    private void CheckScreensaver()
    {
        if (_asleep || _menuOpen || _touches.Count > 0 || _scene.Life.Game is not null) return;
        if (!ParkScreensaver.ShouldSleep(ScreensaverMinutes, _lastInput, _clock.ElapsedMilliseconds)) return;
        _asleep = true;
        // The camera wanders to whatever is happening, as when spectating.
        _sleepSpectating = !_spectating;
        if (_sleepSpectating) { _spectating = true; _watching = null; _watchingSince = 0; }
        KeepScreenOn(true);
        AppLog.Info("pokepark", "Screensaver on");
    }

    /// <summary>Any input: notes it, and wakes a sleeping park (true when it was asleep, so the
    /// input only wakes it).</summary>
    private bool WakeUp()
    {
        _lastInput = _clock.ElapsedMilliseconds;
        if (!_asleep) return false;
        _asleep = false;
        if (_sleepSpectating) { _spectating = false; _watching = null; }
        _sleepSpectating = false;
        KeepScreenOn(false);
        return true;
    }

    // The screen stays on only while the park is a screensaver.
    private static void KeepScreenOn(bool on)
    {
#if ANDROID
        var window = Platform.CurrentActivity?.Window;
        if (on) window?.AddFlags(Android.Views.WindowManagerFlags.KeepScreenOn);
        else window?.ClearFlags(Android.Views.WindowManagerFlags.KeepScreenOn);
#endif
    }

    private (float X, float Y, float Scale) _lastView;

    private bool FullRate()
    {
        var viewport = _scene.Viewport;
        var view = (viewport.CenterX, viewport.CenterY, viewport.Scale);
        var moved = MathF.Abs(view.CenterX - _lastView.X) + MathF.Abs(view.CenterY - _lastView.Y) > .05f || view.Scale != _lastView.Scale;
        _lastView = view;
        return moved || _touches.Count > 0 || viewport.IsMoving;
    }

    // The park's own music: one for the day, one for the evening and the night (Options, Music).
    private static IMusicPlayer? Music => IPlatformApplication.Current?.Services.GetService<IMusicPlayer>();

    private void UpdateMusic()
    {
        var place = _scene.Life.Phase is ParkDayPhase.Evening or ParkDayPhase.Night ? MusicPlace.ParkNight : MusicPlace.ParkDay;
        if (Music is { } music && music.Place != place) music.EnterPlace(place);
    }

    private SecondScreenClaim? _secondClaim;
    protected override void OnAppearing()
    {
        base.OnAppearing(); _active = true;
        _secondClaim ??= IPlatformApplication.Current?.Services.GetService<SecondScreenState>()?.Routes.CreateClaim(SecondScreenOwner.Pokepark);
        _secondClaim?.Activate();
        OpenLower();
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Push(this);
        App.Resumed += Resume; App.Suspended += Suspend;
        _clock.Start(); _timer.Start();
        AchievementService.Current?.ParkShown();
        _lastInput = _clock.ElapsedMilliseconds;
        _ = RefreshWeatherAsync();
        // The persisted roster is cheap and gives the first paint immediately.
        // Initialization only scans on first use and refreshes this view afterwards.
        Reload();
        OpenNotebook();
        _scene.PrepareWhole = TouchMode.On || IPlatformApplication.Current?.Services.GetService<PKForge.Domain.ISecondaryDisplayHost>()?.IsAvailable == true;
        _ = LoadParkAsync();
        UpdateMusic();
        // A park can be opened from the widget/deep link without passing through
        // HomePage. Ensure Thor's lower display is alive and observing the journal.
        var secondary = IPlatformApplication.Current?.Services.GetService<PKForge.Domain.ISecondaryDisplayHost>();
        if (secondary?.IsAvailable == true)
        {
            _secondaryShowCts?.Cancel();
            _secondaryShowCts?.Dispose();
            _secondaryShowCts = new CancellationTokenSource();
            _ = ShowSecondaryJournalAsync(secondary, _secondaryShowCts.Token);
        }
        if (PendingScreen is { } screen)
        {
            PendingScreen = null;
            Dispatcher.Dispatch(async () => await OpenScreenAsync(screen));
        }
    }

    /// <summary>A screen of the park a launcher widget asked for ("walker"); opened once the park is in front.</summary>
    public string? PendingScreen { get; set; }

    /// <summary>Opens one of the park's screens on behalf of a widget or a shortcut.</summary>
    public async Task OpenScreenAsync(string screen)
    {
        if (screen is not ("walker" or "walkerhome")) return;
        var home = screen == "walkerhome";
        // The park tells its "while you were away" stories first; the Pokéwalker opens after them.
        if (_window is not WalkerWindow) await Task.Delay(1500);
        for (var i = 0; i < 600 && (_menuOpen || _window is AwayWindow) && _active; i++) await Task.Delay(200);
        if (!_active || _menuOpen) return;
        lock (_renderGate)
        {
            WakeUp();
            // Already open: it asks about coming home where it is.
            if (_window is WalkerWindow open) { if (home) open.AskHome(); }
            else
            {
                Go(ParkMode.Window, new WalkerWindow(this, home));
                MenuSounds.Play(MenuSound.Open);
            }
        }
        _canvas.InvalidateSurface();
    }

    private static async Task ShowSecondaryJournalAsync(PKForge.Domain.ISecondaryDisplayHost host, CancellationToken cancellationToken)
    {
        try { await host.ShowPokeparkJournalAsync(cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Poképark second screen: {ex.Message}"); }
    }
    protected override void OnDisappearing()
    {
        WakeUp();
        SaveCare();
        _active = false; _timer.Stop(); _clock.Stop();
        AchievementService.Current?.ParkHidden();
        _secondaryShowCts?.Cancel();
        _secondaryShowCts?.Dispose();
        _secondaryShowCts = null;
        App.Resumed -= Resume; App.Suspended -= Suspend;
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Remove(this);
        if (WidgetDirty) _ = PublishWidgetAsync();
        CloseLower();
        _secondClaim?.Release();
        Music?.EnterPlace(MusicPlace.Menus);
        base.OnDisappearing();
    }
    private void Resume() { if (_active) { _clock.Start(); _timer.Start(); AchievementService.Current?.ParkShown(); } }
    private void Suspend()
    {
        WakeUp();
        SaveCare();
        _timer.Stop(); _clock.Stop(); if (WidgetDirty) _ = PublishWidgetAsync();
        if (_active) AchievementService.Current?.ParkHidden();
    }

    // The story of the time away, and today's anniversaries, told once the park is showing.
    private IReadOnlyList<ParkAbsence.Story> _absence = [];
    private TimeSpan _away;

    private void RunOfflineLife()
    {
        var stories = _absence;
        _absence = [];
        foreach (var moment in stories.Select(s => s.Moment).OfType<ParkMoment>())
            if (_scene.Life[moment.FirstId] is { } first && _scene.Life[moment.SecondId] is { } second)
                _social.Witness(moment, first.Resident.Name, second.Resident.Name);
        var parties = Anniversaries();
        if (stories.Count == 0 && parties.Count == 0) return;
        // Everything that happened, in one list shown once, and in the week's news after that.
        var now = DateTime.Now;
        var rows = stories.Select(s => new ParkNewsPaint.Row(new ParkNewsItem(Guid.NewGuid().ToString("N"), new DateTimeOffset(s.At), s.Line,
                s.Cast.Select(id => FaceOf(id)).OfType<ParkNewsFace>().Concat(s.Visitor is { } visitor ? [visitor] : []).ToArray(), s.Mark),
                ParkAbsence.When(s.At, now)))
            .ToList();
        _news.Add(rows.Select(r => r.Item));
        var away = Away(_away);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!_active || _menuOpen) return;
            lock (_renderGate)
            {
                if (rows.Count > 0)
                {
                    // The parties come last: they are today's.
                    var told = rows.Select(r => r.Item).Concat(parties.Select(p => new ParkNewsItem(Guid.NewGuid().ToString("N"), DateTimeOffset.Now, p.Line,
                        [new ParkNewsFace(p.Mon.Species, p.Mon.Form, p.Mon.Shiny, p.Mon.Id, "Joyous")]))).ToArray();
                    Go(ParkMode.Window, new AwayWindow(this, away, told));
                    MenuSounds.Play(MenuSound.Open);
                    return;
                }
                Party(0);
            }
            void Party(int at)
            {
                if (at >= parties.Count) return;
                Aim(parties[at].Mon.Id, true, false);
                Speak(parties[at].Mon.Id, parties[at].Line, "Joyous", () => Party(at + 1));
            }
        });
    }

    // A moment's kind, whoever it happened to: its capitalised words (the names) left out.
    [System.Text.RegularExpressions.GeneratedRegex(@"\b\p{Lu}[\p{L}'’-]*")]
    private static partial System.Text.RegularExpressions.Regex NamesOut();

    // How long the player was gone, as the list's tag says it.
    private static string Away(TimeSpan away) => away.TotalHours < 1 ? $"Gone {Math.Max(1, (int)away.TotalMinutes)} minutes"
        : away.TotalHours < 48 ? (int)away.TotalHours == 1 ? "Gone 1 hour" : $"Gone {(int)away.TotalHours} hours"
        : $"Gone {(int)away.TotalDays} days";

    // A resident's face for the news, while it lives at the park; the journal knows it by who it is.
    private ParkNewsFace? FaceOf(string id, string emotion = "Normal")
    {
        if (_scene.Life[id]?.Resident is { } r) return new ParkNewsFace(r.Species, r.Form, r.Shiny, r.Id, emotion);
        return _scene.Residents.FirstOrDefault(m => m.Identity == id) is { } mon
            ? new ParkNewsFace(mon.Species, mon.Form, mon.Shiny, mon.Id, emotion) : null;
    }

    // Go see works for news with a resident still at the park.
    private bool CanSee(ParkNewsItem item) => item.Faces.Any(f => f.Id is { } id && _scene.Residents.Any(r => r.Id == id));

    // Residents met on this day in an earlier year (or today): each gets its party once a year.
    private List<(ParkPokemon Mon, string Line)> Anniversaries()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var parties = new List<(ParkPokemon, string)>();
        foreach (var mon in _scene.Residents)
        {
            if (_park.MetDateOf(mon) is not { } met || met.Month != today.Month || met.Day != today.Day) continue;
            var key = $"pkforge.pokepark.party.{mon.Id}";
            if (Preferences.Default.Get(key, 0) == today.Year) continue;
            if (_scene.Life.Celebrate(mon.Id, today.Year - met.Year).Line is not { } line) continue;
            Preferences.Default.Set(key, today.Year);
            parties.Add((mon, line));
        }
        return parties;
    }

    private async Task LoadParkAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var needsInitialization = _scene.Residents.Count == 0;
            await _scene.LoadArtAsync().ConfigureAwait(true);
            if (!_active) return;
            _canvas.InvalidateSurface();
            if (needsInitialization)
            {
                // Let the navigation animation and first frame complete before doing
                // optional first-use population work.
                await Task.Delay(350).ConfigureAwait(true);
                await Task.Run(_park.EnsureInitialized).ConfigureAwait(true);
                if (!_active) return;
                Reload();
            }
            RunOfflineLife();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Poképark load: {ex.Message}");
        }
        finally { _loading = false; }
    }

    private void Reload()
    {
        _scene.Residents = _park.LoadRoster();
        // Needs saved at the last visit come back, aged by the time away; once per resident.
        var now = DateTimeOffset.Now;
        // The needs saved at the last visit, aged by the time away, and the story of that time.
        var saved = _care.Load().Where(c => _restored.Add(c.Id)).ToArray();
        var before = saved.ToDictionary(c => c.Id);
        _scene.Life.Restore(saved, now);
        SetUpDaycareAndWilds();
        if (saved.Length > 0 && saved.Max(c => c.LastSeen) is var lastSeen && lastSeen != default)
        {
            var residents = _scene.Life.Actors.Where(a => before.ContainsKey(a.Resident.Id)).ToArray();
            _absence = ParkAbsence.Tell(residents.Select(a => a.Resident).ToArray(), before,
                residents.ToDictionary(a => a.Resident.Id, a => a.Care), lastSeen.LocalDateTime, DateTime.Now, new Random(), _scene.Life.OldFriends);
            _away = DateTime.Now - lastSeen.LocalDateTime;
        }
        // Newcomers since the last visit make the news (not everyone, the first time the park opens).
        var newcomers = _scene.Residents.Where(m => !_restored.Contains(m.Id)).ToArray();
        if (_restored.Count > 0 && newcomers.Length > 0)
            _news.Add(newcomers.Select(m => new ParkNewsItem("arrival:" + m.Id, now, $"{m.Name} moved in.",
                [new ParkNewsFace(m.Species, m.Form, m.Shiny, m.Id, "Happy")])));
        foreach (var mon in _scene.Residents) _restored.Add(mon.Id);
        // Friendships are kept by who each resident is, so one that comes back finds its friends.
        _social.Souls = _scene.Residents.ToDictionary(r => r.Id, r => r.Identity);
        _relations = _social.Relations(now);
        if (!_chronicleLoaded)
        {
            _scene.Life.Chronicle = ParkChronicle.Load(Preferences.Default.Get<string?>(ChronicleKey, null));
            _chronicleLoaded = true;
        }
        RefreshRecent();
        _scene.Life.Relation = (a, b) => _relations.GetValueOrDefault(ParkRelationship.KeyFor(a, b));
        SelectResident(Math.Min(_selected, _scene.Residents.Count - 1));
        foreach (var mon in _scene.Residents)
        {
            _sprites.Warm(mon.Species, mon.Form, mon.Shiny, AssetsLoaded);
            _walking.Warm(mon.Species, mon.Form, mon.Shiny, AssetsLoaded);
            // Portraits for the card and the lower screen, before anyone opens them.
            foreach (var emotion in new[] { "Normal", "Happy", "Joyous" }) _walking.GetPortrait(mon.Species, mon.Form, mon.Shiny, emotion);
        }
        MarkWidgetDirty();
        _canvas.InvalidateSurface();
    }
    private void AssetsLoaded() => MainThread.BeginInvokeOnMainThread(() =>
    {
        MarkWidgetDirty();
        if (_active) _canvas.InvalidateSurface();
        else _ = PublishWidgetAsync();
    });
    private void SelectResident(int index)
    {
        var visible = Enumerable.Range(0, _scene.Residents.Count).ToArray();
        if (visible.Length == 0)
        {
            _selected = 0;
            _canvas.InvalidateSurface();
            return;
        }
        var position = Array.IndexOf(visible, index);
        if (position < 0) position = index < 0 ? 0 : Array.FindIndex(visible, candidate => candidate > index);
        if (position < 0) position = 0;
        _selected = visible[(position + visible.Length) % visible.Length];
        if (_aim is null || _scene.Life[_aim] is null) { _aim = _scene.Residents[_selected].Id; _scene.FollowId = _aim; }
        _canvas.InvalidateSurface();
    }

    // While the news is open, the lower screen shows who the piece under its cursor is about.
    private string? _lowerId;

    private async Task PublishWidgetAsync()
    {
        if (!PokeparkWidgetPublisher.HasActiveWidgets())
        {
            Volatile.Write(ref _publishedWidgetRevision, Volatile.Read(ref _widgetRevision));
            return;
        }
        if (!await _widgetPublishGate.WaitAsync(0).ConfigureAwait(false)) return;
        try
        {
            // The widget paints its own scene from the roster, the journal and the residents'
            // sprites (already loaded here); it never copies this page's camera view.
            var revision = Volatile.Read(ref _widgetRevision);
            await PokeparkWidgetPublisher.RefreshAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Volatile.Write(ref _publishedWidgetRevision, revision);
        }
        finally { _widgetPublishGate.Release(); }
    }

    // The park's latest moments for the lower screen, newest first.
    private ParkNewsItem[] _log = [];
    private IReadOnlyList<ParkSocialEvent> _journalLines = [];
    private void RefreshRecent()
    {
        _journalLines = _social.Journal(100);
        // The log shows one moment of each kind, the newest, so three visits in a row read as one.
        _log = _journalLines.DistinctBy(e => NamesOut().Replace(e.Text, "_")).Take(6).Select(e => new ParkNewsItem("social:" + e.Id, e.OccurredAt, e.Text,
            e.PokemonIds.Select(id => FaceOf(id)).OfType<ParkNewsFace>().Take(2).ToArray())).ToArray();
    }

    // What the card remembers for a resident: something that really happened to it in the park,
    // the newest while it is fresh, else one of its last few in turn; its standing story when it
    // has none yet.
    private string MemoryOf(ParkPokemon mon, string story)
    {
        var own = _journalLines.Where(e => e.PokemonIds.Contains(mon.Id) && e.Kind != ParkSocialEventKind.Rest).Take(5).ToArray();
        if (own.Length == 0) return story;
        if (DateTimeOffset.Now - own[0].OccurredAt < TimeSpan.FromHours(1)) return own[0].Text;
        return own[(int)(DateTime.Now.Ticks / TimeSpan.FromSeconds(30).Ticks % own.Length)].Text;
    }

    // Today's three goals, kept until midnight.
    private const string GoalsKey = "pkforge.pokepark.goals.v1";
    private ParkGoalsState? _goals;

    private ParkGoalsState Goals()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_goals is null || _goals.Day != today)
            _goals = ParkGoals.Load(Preferences.Default.Get<string?>(GoalsKey, null), today, _scene.Residents.Count,
                _scene.Residents.Any(r => HabitatCatalog.TypesFor(r.Species, r.Form).Contains(ParkType.Fighting)));
        return _goals;
    }

    // Counts something the player did toward today's goals; a finished goal shows at the top, and all
    // three set off a party with a rare find.
    private void Deed(ParkDeed deed, string id)
    {
        if (_scene.Residents.Count == 0) return;
        var before = Goals();
        var state = ParkGoals.Record(before, deed, id, out _);
        for (var i = 0; i < state.Goals.Count; i++)
            if (state.Progress[i] != before.Progress[i]) _goalShown = (state.Goals[i].Text, before.Progress[i], state.Progress[i], state.Goals[i].Count, Clock);
        if (state.AllDone && !state.Rewarded)
        {
            var reward = ParkGoals.RewardFor(state.Day);
            state = state with { Rewarded = true };
            _treasures.Add(reward);
            _scene.Life.Rejoice();
            _scene.Notify($"All of today's goals done! You find {reward.Name}.");
            AchievementService.Current?.RecordParkDay(state.Day);
        }
        _goals = state;
        Preferences.Default.Set(GoalsKey, ParkGoals.Save(state));
    }

    // A resident's name in a list, with its slot in the park when another has the same name.
    private string Named(ParkPokemon mon) => _scene.Residents.Count(r => r.Name == mon.Name) > 1
        ? $"{mon.Name} ({_scene.Residents.ToList().FindIndex(r => r.Id == mon.Id) + 1})" : mon.Name;

    private static string Stayed(TimeSpan time) => time.TotalHours switch
    {
        < 1 => "less than an hour",
        < 24 => $"{Math.Max(1, (int)time.TotalHours)} h",
        _ => $"{(int)time.TotalDays} d {time.Hours} h"
    };

    // Who it loves, its best friend and its rival: the species' own feelings plus what happened in the park.
    private string BondsOf(ParkPokemon mon)
    {
        string? friend = null, rival = null; var friendScore = 14; var rivalScore = 14; var love = false; var fear = false;
        foreach (var other in _scene.Residents.Where(r => r.Id != mon.Id))
        {
            var (friendship, rivalry) = _relations.GetValueOrDefault(ParkRelationship.KeyFor(mon.Id, other.Id));
            var feeling = _scene.Life.FeelingOf(mon.Id, other.Id);
            var near = friendship + feeling switch { ParkPairKind.Love => 60, ParkPairKind.Family => 40, ParkPairKind.Friends => 30, _ => 0 };
            var far = rivalry + feeling switch { ParkPairKind.Rivals => 60, ParkPairKind.Fears or ParkPairKind.Hunts => 40, _ => 0 };
            if (near > friendScore) { friendScore = near; friend = other.Name; love = feeling == ParkPairKind.Love; }
            if (far > rivalScore) { rivalScore = far; rival = other.Name; fear = feeling == ParkPairKind.Fears; }
        }
        var parts = new List<string>();
        if (friend is not null) parts.Add(love ? $"in love with {friend}" : $"best friend {friend}");
        if (rival is not null && rival != friend) parts.Add(fear ? $"scared of {rival}" : $"rival {rival}");
        return parts.Count == 0 ? "no close bonds yet" : string.Join(" · ", parts);
    }

    private void SaveCare()
    {
        _lastCareSave = _clock.ElapsedMilliseconds;
        if (_scene.Life.Actors.Count > 0) _care.Save(_scene.Life.Snapshot(DateTimeOffset.Now));
        // The park's ongoing stories (Bidoof's dam, Lapras's regulars…), kept across days.
        Preferences.Default.Set(ChronicleKey, _scene.Life.SaveChronicle());
    }

    private const string ChronicleKey = "pkforge.pokepark.chronicle.v1";
    private bool _chronicleLoaded;

    // Moments seen live go to the journal and move the relationships.
    // The daycare is open on the home meadow; its guests, the egg Blissey keeps, and the Pokémon
    // released to the Wilds who may wander back in.
    private readonly Dictionary<string, bool> _breeds = new();

    private static string BreedKey(string a, string b) => string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a;

    // The guests, and which pairs of them could leave an egg: found here on the UI thread, since it
    // reads their saves and the Bank, never from inside the park's step.
    private void SetGuests()
    {
        var roster = _scene.Residents.ToDictionary(r => r.Id);
        var guests = _daycare.Stays.Select(s => s.ResidentId).ToArray();
        foreach (var (a, i) in guests.Select((g, i) => (g, i)))
            foreach (var b in guests.Skip(i + 1))
            {
                var key = BreedKey(a, b);
                lock (_breeds) if (_breeds.ContainsKey(key)) continue;
                var can = roster.TryGetValue(a, out var x) && roster.TryGetValue(b, out var y) && _daycare.CanBreed(x, y);
                lock (_breeds) _breeds[key] = can;
            }
        _scene.Life.DaycareGuests = guests;
    }

    private void SetUpDaycareAndWilds()
    {
        var life = _scene.Life;
        var roster = _scene.Residents.ToDictionary(r => r.Id);
        foreach (var stay in _daycare.Stays.Where(s => !roster.ContainsKey(s.ResidentId))) _daycare.Forget(stay.ResidentId);
        life.DaycareOpen = true;
        SetGuests();
        // The park asks while it runs on the drawing thread: it only reads what SetGuests worked out.
        life.CanBreed = (a, b) => { lock (_breeds) return _breeds.GetValueOrDefault(BreedKey(a, b)); };
        if (_daycare.Egg is { } egg && life.Egg is null) life.KeepEgg(egg);
        life.OldFriends = _wilds.Load();
    }

    private void RecordMoments()
    {
        if (_scene.Life.Egg is { } found && _daycare.Egg != found) _daycare.KeepEgg(found);
        var moments = _scene.Life.TakeMoments();
        if (moments.Count == 0) return;
        // Pairs with a wild visitor make no lasting relationship; their own stories still count.
        foreach (var moment in moments.Where(m => m.SecondId.Length == 0 || !ParkLife.IsVisitor(m.SecondId) && !ParkLife.IsVisitor(m.FirstId)))
            if (_scene.Life[moment.FirstId] is { } first)
                _social.Witness(moment, first.Resident.Name, _scene.Life[moment.SecondId]?.Resident.Name ?? "");
        _relations = _social.Relations();
        RefreshRecent();
    }

    private string ActivityOf(ParkPokemon mon) => _scene.Life[mon.Id] is not { } actor ? "Exploring another area"
        : actor.Indoors ? "Sleeping in the cabin" : actor.Activity;

    // A line of the About page starts with a capital, as a sentence does.
    private static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // Everything the park knows about it, each with what it means.
    private IReadOnlyList<ParkCardPaint.AboutRow> AboutRows(ParkPokemon mon, ParkActor? actor, ParkCareState care)
    {
        var rows = new List<ParkCardPaint.AboutRow>();
        if (actor is null) return rows;
        var resident = actor.Resident;
        // Who it is and where it really lives.
        rows.Add(new("Species", _park.SpeciesName(mon.Species) + (mon.Form > 0 ? $" ({PokemonForms.Name(mon.Species, mon.Form)})" : "") + (mon.Shiny ? " · shiny" : "")));
        var game = string.Join(" · ", new[] { mon.Origin, mon.GameName, mon.TrainerName.Length > 0 ? $"trainer {mon.TrainerName}" : "" }.Where(s => s.Length > 0));
        if (game.Length > 0) rows.Add(new("Comes from", game));
        rows.Add(new("Lives in", mon.Source));
        rows.Add(new("Temperament", Sentence(ParkLore.Explain(resident.Temperament))));
        rows.Add(new("Likes", Sentence(Personality(mon).Likes)));
        var nature = _park.NatureOf(mon);
        var taste = ParkTaste.Describe(ParkTaste.NatureOrGuess(nature, mon.Id), care.TasteKnown);
        rows.Add(new("Nature", nature is { } n ? $"{_park.NatureName(n)} · {taste}" : $"Unknown until its save is open · {taste}"));
        foreach (var (habit, meaning) in ParkLore.Habits(resident.Species, resident.Types, ParkLife.IsTroll(resident)).Take(2))
            rows.Add(new(habit, Sentence(meaning)));
        if (ParkLore.TouchWarning(resident.Species, resident.Types, resident.Temperament) is { } touch) rows.Add(new("Touch", Sentence(touch)));
        if (care.SparCount > 0) rows.Add(new("Training", $"Your best: {care.SparBest} of {ParkLife.SparRounds} blocked over {care.SparCount} sessions"));
        return rows;
    }

    // Takes the player to the resident's own slot: in the Bank, or in the boxes of the save it came
    // from when that save is the one open (the park only ever holds a copy).
    private async Task FindInBoxAsync(ParkPokemon mon)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services is null) return;
        var parts = mon.Id.Split(':');
        if (parts[0] == "bank" && Guid.TryParse(parts.ElementAtOrDefault(1), out var id))
        {
            var bank = services.GetRequiredService<IBankService>();
            if (bank.GetAll().FirstOrDefault(e => e.Id == id) is not { } entry)
            {
                await ParkDialogue.ShowAsync(_host, mon.Name, $"{mon.Name} is no longer in the Bank. Only its copy lives here now.", voice: MenuSounds.VoiceOf(mon.Species));
                return;
            }
            var page = services.GetRequiredService<BankPage>();
            page.Reveal(entry.Box, entry.Slot);
            await Navigation.PushAsync(page);
            return;
        }
        if (parts[0] == "save" && parts.Length >= 4 && int.TryParse(parts[2], out var box) && int.TryParse(parts[3], out var slot))
        {
            var saves = services.GetRequiredService<ISaveSessionService>();
            var document = saves.Current?.Document;
            var hash = document is null ? "" : ParkIds.DocumentKey(document.DocumentId);
            var where = box < 0 ? $"party, slot {slot + 1}" : $"box {box + 1}, slot {slot + 1}";
            if (hash != parts[1])
            {
                await ParkDialogue.ShowAsync(_host, mon.Name,
                    $"{mon.Name} came from {(mon.Origin.Length > 0 ? mon.Origin : "another save")}. Open that save to find it: {where}.", voice: MenuSounds.VoiceOf(mon.Species));
                return;
            }
            var boxes = services.GetRequiredService<BoxBrowserPage>();
            await Navigation.PushAsync(boxes);
            services.GetRequiredService<PKForge.App.ViewModels.BoxBrowserViewModel>().JumpTo(box, slot);
            return;
        }
        await ParkDialogue.ShowAsync(_host, mon.Name, $"{mon.Name} lives in {mon.Source}.", voice: MenuSounds.VoiceOf(mon.Species));
    }

    private bool WidgetDirty => Volatile.Read(ref _widgetRevision) != Volatile.Read(ref _publishedWidgetRevision);
    private void MarkWidgetDirty() => Interlocked.Increment(ref _widgetRevision);

    private static (string Trait, string Likes, string Story, string Greeting) Personality(ParkPokemon mon)
    {
        uint hash = 2166136261;
        foreach (var letter in mon.Id) hash = (hash ^ letter) * 16777619;
        var types = HabitatCatalog.TypesFor(mon.Species, mon.Form);

        // A few residents have difficult days, shaped by what they are and where
        // they feel most at home.
        if (hash % 5 == 0)
        {
            if (types.Contains(ParkType.Water))
                return ("Homesick swimmer", "quiet water and familiar shores", "Misses the place it came from and keeps searching the pond for a familiar ripple.", "looks toward the lake, then gives you a small, uncertain wave.");
            if (types.Contains(ParkType.Fire))
                return ("Short-tempered spark", "warm stones and plenty of personal space", "Has been on edge all day and snaps at every leaf that lands nearby.", "huffs a tiny puff of smoke, then tries very hard to calm down.");
            if (types.Contains(ParkType.Electric))
                return ("Overloaded thinker", "quiet shade and gentle company", "The meadow feels too loud today, even when everything is perfectly still.", "flinches at a distant rustle and slowly relaxes when you stay nearby.");
            if (types.Contains(ParkType.Ghost) || types.Contains(ParkType.Dark))
                return ("Lonely night wanderer", "dim corners and one trusted friend", "Has spent most of the day at the edge of the meadow, hoping someone will notice.", "keeps its distance, but does not leave when you sit beside it.");
            if (types.Contains(ParkType.Grass) || types.Contains(ParkType.Bug))
                return ("Wilted little heart", "soft rain and untouched grass", "The meadow feels strangely empty today, and even its favorite flowers cannot cheer it up.", "lowers its gaze, then accepts your quiet company.");
            return ("Uneasy visitor", "calm voices and a little extra patience", "Still has not decided whether this park is somewhere it can truly relax.", "watches you carefully, waiting to see whether you will stay.");
        }

        return (hash % 12) switch
        {
            0 => ("Curious explorer", "new paths and rustling grass", "Keeps checking whether that flower has grown since yesterday.", "tilts its head, curious about your day."),
            1 => ("Easygoing dreamer", "quiet afternoons and soft grass", "Has found a sunny patch and considers it the best spot in the park.", "gives you a slow, contented nod."),
            2 => ("Friendly neighbor", "company and little greetings", "Always seems to be nearby when a new resident arrives.", "comes closer to keep you company."),
            3 => ("Playful wanderer", "stretching its legs and surprises", "Once followed a drifting leaf all the way across the meadow.", "does a cheerful little wiggle."),
            4 => ("Thoughtful observer", "watching the pond and peaceful corners", "Is convinced the ripples on the pond are trying to say something.", "pauses its daydream to look up at you."),
            5 => ("Flower enthusiast", "colorful petals and fresh air", "Has a favorite flower, but seems to pick a different one every day.", "looks delighted that you stopped by."),
            6 => ("Tiny pathfinder", "hidden trails and bent blades of grass", "Found a shortcut through the meadow and now checks whether anyone else has discovered it.", "points proudly toward a nearby path."),
            7 => ("Rain listener", "fresh puddles and soft drumming", "Remembers the last rainstorm by the little rings it left in the pond.", "leans closer as if waiting for the clouds to speak."),
            8 => ("Berry guardian", "ripe berries and generous picnics", "Planted a berry seed near the fence and visits it with great responsibility.", "offers you a berry, then keeps one for later."),
            9 => ("Cloud watcher", "open skies and slow afternoons", "Once spent so long watching clouds that it mistook one for a very sleepy Pokémon.", "looks up, then points at a particularly convincing cloud."),
            10 => ("Grassland guide", "tall grass and familiar footsteps", "Can recognize every regular resident by the sound of their walk through the meadow.", "greets you with a knowing little nod."),
            _ => ("Sunset collector", "golden light and quiet goodbyes", "Keeps returning to the same hill to watch the meadow turn amber at day's end.", "settles beside you for one peaceful moment.")
        };
    }

    // The journal's big moments as news: new couples, bonds, a catch, an egg, a party; one of each
    // kind a day, newest, however many pairs it happened to. Its play fights, visits and naps stay
    // on the lower screen and in each Pokémon's Bonds. One a story already tells is left out.
    private IEnumerable<ParkNewsItem> JournalNews(IReadOnlyList<ParkNewsItem> book)
    {
        bool Told(string text) => book.Any(n => n.Text.StartsWith(text.TrimEnd('.'), StringComparison.Ordinal));
        var big = _social.Journal(100)
            .Where(e => e.Kind is ParkSocialEventKind.Bond or ParkSocialEventKind.Crush && !Told(e.Text))
            .DistinctBy(e => (e.OccurredAt.LocalDateTime.Date, Kind: NamesOut().Replace(e.Text, "_")));
        foreach (var e in big)
            yield return new ParkNewsItem("social:" + e.Id, e.OccurredAt, e.Text, e.PokemonIds.Select(id => FaceOf(id)).OfType<ParkNewsFace>().Take(3).ToArray());
        foreach (var e in ParkOldJournal.Memories.Where(e => !Told(e.Text)))
            yield return new ParkNewsItem($"offline:{e.Timestamp.UtcTicks}:{e.Kind}", e.Timestamp, e.Text,
                e.ResidentIds.Select(id => FaceOf(id)).OfType<ParkNewsFace>().Take(3).ToArray());
    }

    // The PKForge statue's plaque: who made PKForge and the park, what it is built on, and who drew
    // the sprites of the Pokémon living in the park right now.
    private async Task<IReadOnlyList<ParkCreditsPaint.Section>> CreditsAsync()
    {
        var names = await _walking.CreditNamesAsync();
        var sprites = new List<ParkCreditsPaint.Entry>();
        foreach (var mon in _scene.Residents.DistinctBy(p => (p.Species, p.Form, p.Shiny)))
        {
            var artists = PokeparkSpriteService.Artists(_walking.GetAttribution(mon.Species, mon.Form, mon.Shiny), names);
            sprites.Add(new(_park.SpeciesName(mon.Species) + (mon.Shiny ? " (shiny)" : ""),
                artists.Count > 0 ? string.Join(", ", artists) : "PKHeX's sprite, until its animated sprite loads",
                (mon.Species, mon.Form, mon.Shiny)));
        }
        sprites.Add(new("PMD SpriteCollab", "the community that draws the Mystery Dungeon sprites (CC BY-NC 4.0); the original sprites by CHUNSOFT"));
        ParkCreditsPaint.Section[] sections =
        [
            new("Made by", [new("sofianeelhor", "PKForge and the Poképark")]),
            new("Art", [new("spritedmistery", "the Poképark's map, the PKForge logo and this statue, the app's look, its colors and its buttons"),
                new("AlchemyBats", "the tileset the park is built on")]),
            new("Music and sounds", [new("Anti", "the music"), new("Leaf", "the sound effects of the menus and the voices of the talking boxes")]),
            new("In the park right now", sprites),
            new("Built on", [
                new("PKHeX", "Kaphotics and all its contributors: the engine everything runs on, and its sprites"),
                new("PKHeX-Plugins", "santacrab2 and contributors: Auto Legality Mod, the offline legalizer"),
                new("EventsGallery", "Project Pokémon: the Wonder Cards of the Mystery Gift database"),
                new("FlagsEditorEX", "fattard: the names of Legends: Z-A's flags (GPL-3.0)"),
                new("PKSM", "FlagBrew: the interface art PKForge's look builds on"),
                new("Pokémon Showdown", "Smogon and the artists of its sprite projects: sprites and box icons; Guangcong Luo and contributors: tiers and random battle sets (MIT)"),
                new("Smogon usage statistics", "the monthly numbers behind the battle helper's common sets, speeds and threats (through data.pkmn.cc)"),
                new("PokeAPI", "item art, the cries and the evolution lines"),
                new("Open-Meteo", "the real weather (CC BY 4.0)"),
                new("SteamGridDB", "its community: the game library's art"),
                new("game-icons.net", "Lorc, Delapouite, Guard13007, Carl Olsen and others: symbols"),
                new("Bulbagarden Archives", "the Pokérus sprites"),
                new("PUSE", "Zannael: the Unbound data (MIT)"),
                new("Rad-Red-4.1-Team-Exporter", "eliyahu1702: the Radical Red data"),
                new("pokeemerald-expansion", "RHH: data of the hacks built on it"),
                new("soulgold", "Eemeliri: the Soul Gold data"),
                new("The Elite Redux team", "the Elite Redux data"),
                new("BlupBlurp, Team Lumi", "the Luminescent Platinum data"),
                new("G0LD, Ruki Studios", "the GS Chronicles data"),
                new("ZXing.Net", "Michael Jahn and contributors: QR codes (Apache-2.0)"),
                new("NDS12", "Caveras: the pixel font (CC BY-NC-SA 3.0)"),
                new("Rounded M+", "The Rounded M+ Project Authors: the rounded font (SIL OFL 1.1)"),
            ]),
            new("Pokémon", [new("Nintendo, Creatures Inc., GAME FREAK inc.", "Pokémon and Pokémon names ©")]),
        ];
        return sections;
    }

    // The player picks: the real clock and the day's weather, or a time and a sky of their own.
    private const string SkyKey = "pkforge.pokepark.sky.v1";

    private void LoadSky()
    {
        var saved = Preferences.Default.Get(SkyKey, "auto|auto").Split('|');
        _scene.PhaseOverride = saved.Length > 0 && Enum.TryParse<ParkDayPhase>(saved[0], out var phase) ? phase : null;
        _scene.WeatherOverride = saved.Length > 1 && Enum.TryParse<ParkWeather>(saved[1], out var weather) ? weather : null;
    }

    // The real weather, when it is on: read again at most once an hour; offline, silently nothing.
    private async Task<ParkWeatherReading?> RefreshWeatherAsync()
    {
        _scene.RealWeather = _weather.Current;
        if (_weather.City is null) return null;
        var reading = await _weather.RefreshAsync();
        _scene.RealWeather = _weather.Current;
        return reading;
    }

    // ── Games ────────────────────────────────────────────────────────────────

    private int _seekCursor = -1;

    // A befriended wild one goes to the Bank as a legal Pokémon of a game the player picks:
    // generated by the offline legalizer, as a wild encounter of that game would be.
    private async Task<string> SendCaughtAsync(ParkCatchTarget caught, int? era)
    {
        var keepsake = new ParkTreasure($"a feather from a wild {caught.Name} that came along", 2);
        if (HardcoreMode.Blocks(SaveAction.CreateMon, out _))
        {
            _treasures.Add(keepsake);
            return $"Hardcore mode makes no new Pokémon. The {caught.Name} leaves you a keepsake.";
        }
        var services = IPlatformApplication.Current!.Services;
        var open = services.GetService<ISaveSessionService>()?.CurrentSession;
        var engine = services.GetRequiredService<ISaveEngine>();
        var session = era is { } gen ? engine.OpenBlankSessionFor(gen, caught.Species, 0) : open!;
        var legalizer = services.GetRequiredService<ILegalizerService>();
        var overlay = LoadingOverlay.Show(_host, $"Welcoming {caught.Name}…");
        GeneratedEntity? made;
        try
        {
            const int PokeBall = 4;
            made = await Task.Run(() => legalizer.GenerateData(session, new GenerationRequest(caught.Species, caught.Level, caught.Shiny, null, null, PokeBall, null))
                ?? (caught.Shiny ? null : legalizer.GenerateData(session, new GenerationRequest(caught.Species, null, false, null, null, null, null))));
        }
        catch (Exception e)
        {
            AppLog.Info("pokepark", $"Catch: generation failed: {e.Message}");
            made = null;
        }
        finally { overlay.Close(); }
        if (made is null)
        {
            _treasures.Add(keepsake);
            return $"No legal {caught.Name} fits {(era is { } wanted ? $"Generation {Numerals[wanted - 1]}" : "that game")}, so nothing was added. It leaves you a keepsake before heading home.";
        }
        var bank = services.GetRequiredService<IBankService>();
        var entry = bank.Add(made.Data, made.Info with { SourceName = "Poképark" });
        // It is in the Bank now: failing over its badge on Home would offer to add it a second time.
        try { HomeNews.BankArrived([entry.Id]); }
        catch (Exception e) when (e is not OutOfMemoryException) { AppLog.Error("pokepark", "The arrival could not be noted for Home", e); }
        AppLog.Info("pokepark", $"Caught a wild {caught.Name} into the Bank");
        return $"{caught.Name} is in your Bank, box {entry.Box + 1}, slot {entry.Slot + 1}.";
    }

    public bool OnPadButton(PadButton button)
    {
        // The phone's own Back comes as B: no sign of a pad.
        if (button != PadButton.B) _padHand = true;
        if (!WakeUp()) Press(button);
        return true;
    }
}
