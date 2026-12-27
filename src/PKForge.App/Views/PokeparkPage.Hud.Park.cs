using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The park's own menu: the same four blades, then strips from the edge. The park behind it is the preview.</summary>
public sealed partial class PokeparkPage
{
    private const string PageResidents = "Residents", PageSky = "Sky and sound", PageMore = "More", PageToday = "Today";
    private static readonly string[] ParkPages = [PageResidents, PageSky, PageMore, PageToday];

    private string? _page;
    private long _turnedAt = -10_000;
    /// <summary>What the Today page counts, read once when it opens.</summary>
    private (int News, int Photos, int Kinds) _counts;

    /// <summary>One line of a page: what it is, what it is set to, and what it does.</summary>
    private sealed record ParkRow(string Text, string? Value = null, string? Icon = null, float? Fill = null, Action<int>? Turn = null, Action? Open = null, string OpenText = "Open", Func<ParkPoint?>? See = null);

    private float ParkDim => _thumbs ? 0.45f : _page is null ? 0.5f : 0.3f;

    private IReadOnlySet<string> ParkLit => (!_thumbs || _padHand) && PickedResident is { } mon ? new HashSet<string> { mon.Id } : NoOne;

    private int GridRows => _page == PageResidents ? (_scene.Residents.Count + 5) / 6 : 0;
    /// <summary>In the Residents page the cursor starts above the lines, on the Pokémon: −1 is the last of them.</summary>
    private ParkPokemon? PickedResident => _mode == ParkMode.Park && _page == PageResidents && _sel < 0 && _sel + _scene.Residents.Count is >= 0 and var i && i < _scene.Residents.Count ? _scene.Residents[i] : null;

    private void OpenPark(string? page, int sel = 0)
    {
        // With the fingers its pages stand side by side: there is no wheel to choose one from.
        if (_thumbs)
        {
            page ??= PageResidents;
            if (_mode == ParkMode.Explore) _leftView = _scene.Viewport.Following ? null : (_scene.Viewport.CenterX, _scene.Viewport.CenterY);
        }
        Go(ParkMode.Park);
        (_page, _sel) = (page, sel);
        _pen.Forget("root");
        if (page is null) { _scene.Viewport.Frame(504, 780, ScaleFor(2)); return; }
        if (page == PageToday)
            _counts = (ParkNews.ThisWeek(_news.Book, [], DateTimeOffset.Now).Length, PokeparkAlbum.List().Count, _treasures.Load().Count(t => t.Value > 0));
        if (page == PageResidents && sel == 0 && _scene.Residents.Count > 0) _sel = -_scene.Residents.Count;
        LookAtRow();
    }

    /// <summary>Back to the park, and to the one the camera was on.</summary>
    private void LeavePark()
    {
        ApplyFill();
        Shut();
        if (_leftView is { } view) _scene.Viewport.FlyTo(view.X, view.Y);
        else _scene.Viewport.Resume();
        _leftView = null;
    }

    private void LookAtRow()
    {
        var scale = ScaleFor(5);
        if (_thumbs && !(_padHand && PickedResident is not null)) { _scene.Viewport.Frame(380 + (_pen.W - ThumbSheet) / 4, 870, scale); return; }
        if (PickedResident is { } mon) { if (_scene.Life[mon.Id] is { } a) _scene.Viewport.Frame(a.X - 34, a.Y - 10, scale); return; }
        var rows = RowsOf(_page!);
        var at = _sel >= 0 && _sel < rows.Count ? rows[_sel].See?.Invoke() : null;
        var place = at ?? (_page == PageMore ? new ParkPoint(505, 890) : new ParkPoint(520, 868));
        _scene.Viewport.Frame(place.X - 34, place.Y - 10, scale);
    }

    // ── What each page holds ───────────────────────────────────────────────

    private static readonly (PokeparkSource Source, string Name)[] Fills = [(PokeparkSource.Both, "Save + Bank"), (PokeparkSource.Save, "This save"), (PokeparkSource.Bank, "Bank"), (PokeparkSource.Disabled, "Off")];
    private static readonly int[] Sizes = [.. new[] { 3, 6, 9, 12, 15, 18, 24, PokeparkService.MaximumResidents }.Distinct().Where(n => n <= PokeparkService.MaximumResidents)];

    private List<ParkRow> RowsOf(string page)
    {
        switch (page)
        {
            case PageToday:
                var goals = Goals();
                var rows = goals.Goals.Select((g, i) => new ParkRow(g.Text, goals.Done(i) ? "Done" : $"{goals.Progress[i]}/{g.Count}", Fill: Math.Min(1, goals.Progress[i] / (float)g.Count))).ToList();
                rows.Add(new ParkRow("Park news", _counts.News == 0 ? null : _counts.News.ToString(), "art_tickets", Open: () => Go(ParkMode.Window, new NewsWindow(this))));
                rows.Add(new ParkRow("Notebook", $"{_notebook.Filled} of {ParkNotebook.Scenes.Count}", "px_show", Open: () => Go(ParkMode.Window, new NotebookWindow(this))));
                rows.Add(new ParkRow("Photo album", _counts.Photos.ToString(), "px_all", Open: () => Go(ParkMode.Window, new AlbumWindow(this))));
                rows.Add(new ParkRow("Treasures", $"{_counts.Kinds}", "art_underground", Open: () => Go(ParkMode.Window, new TreasureWindow(this))));
                return rows;
            case PageSky:
                List<ParkRow> sky =
                [
                    new("Time of day", _scene.PhaseOverride?.ToString() ?? StatusClock.Format(DateTime.Now), "px_refresh", Turn: TurnPhase),
                    new("Weather", _scene.WeatherOverride?.ToString() ?? (_weather.City is { } city ? city.Split(',')[0] : "Automatic"), "px_nature", Turn: TurnWeather,
                        Open: () => Go(ParkMode.Window, new TownWindow(this)), OpenText: "Real weather"),
                    new("Music", null, "art_music", Open: () => Outside(() => MusicMenu.ShowAsync(_host, _scene.Notify))),
                    new("Captions", _scene.ShowCaptions ? "On" : "Off", "art_edit", Turn: _ =>
                    {
                        _scene.ShowCaptions = !_scene.ShowCaptions;
                        Preferences.Default.Set(CaptionsKey, _scene.ShowCaptions);
                    }),
                    new("Screensaver", ScreensaverMinutes == 0 ? "Off" : $"{ScreensaverMinutes} minutes", "px_hide", Turn: d => ScreensaverMinutes = Next(ParkScreensaver.Choices, ScreensaverMinutes, d)),
                    new("Drawing", Preferences.Default.Get(ParkCanvas.RendererKey, ParkCanvas.UsesGpu ? "gpu" : "cpu") == "gpu" ? "GPU" : "CPU", "art_settings", Turn: _ =>
                    {
                        var gpu = Preferences.Default.Get(ParkCanvas.RendererKey, ParkCanvas.UsesGpu ? "gpu" : "cpu") != "gpu";
                        Preferences.Default.Set(ParkCanvas.RendererKey, gpu ? "gpu" : "cpu");
                        _scene.Notify("From the next time you open the park.");
                    }),
                ];
#if DIAGNOSTIC
                // Frame times over the park, for measuring on a device.
                sky.Add(new("Performance", _scene.ShowPerformance ? "On" : "Off", "art_stats", Turn: _ => _scene.ShowPerformance = !_scene.ShowPerformance));
#endif
                return sky;
            case PageMore:
                return
                [
                    new("Pokéwalker", null, "art_origin", Open: () => Go(ParkMode.Window, new WalkerWindow(this, false))),
                    new("Home-screen widgets", null, "px_box", Open: () => Outside(() => WidgetMenu.ShowAsync(_host, HomeWidgetTab.Pokepark))),
                    new("Statue", _notebook.Statue.ToString(), "px_rarity", Open: () => Go(ParkMode.Window, new StatueWindow(this, true)), See: () => new ParkPoint(505, 880)),
                    new("How to play", null, "art_info", Open: () => Go(ParkMode.Window, new HelpWindow(this))),
                    new("Credits", null, "art_records", Open: () => Go(ParkMode.Window, new CreditsWindow(this, true)), See: () => new ParkPoint(505, 880)),
                ];
            default:
                return
                [
                    new("Invite a Pokémon", null, "px_send", Open: () => Go(ParkMode.Window, new InviteWindow(this)), See: () => new ParkPoint(505, 838)),
                    new("Fill by itself", Fills.First(f => f.Source == _park.Settings.Source).Name, "px_refresh", Turn: d =>
                    {
                        var source = Next([.. Fills.Select(f => f.Source)], _park.Settings.Source, d);
                        _park.SaveSettings(_park.Settings with { Source = source });
                        (_fillAt, _refill) = (Clock, true);
                    }),
                    new("How many", _park.Settings.Count.ToString(), "px_range", Turn: d =>
                    {
                        _park.SaveSettings(_park.Settings with { Count = Next(Sizes, _park.Settings.Count, d) });
                        if (_fillAt == 0) _refill = false;
                        _fillAt = Clock;
                    }),
                    new("Blissey's Daycare", $"{Guests.Count} of {PokeparkDaycareService.Capacity}", "art_daycare", Open: () => Go(ParkMode.Window, new YardWindow(this, 0)), See: () => new ParkPoint(860, 880)),
                    new("Empty the park", null, "art_quit", Open: _scene.Residents.Count == 0 ? null : () => Go(ParkMode.Window, new EmptyWindow(this))),
                ];
        }
    }

    private static T Next<T>(T[] all, T now, int by) => all[((Math.Max(0, Array.IndexOf(all, now)) + by) % all.Length + all.Length) % all.Length];

    /// <summary>The daycare's guests, in the order they came.</summary>
    private IReadOnlyList<ParkPokemon> Guests =>
        [.. _daycare.Stays.Select(s => _scene.Residents.FirstOrDefault(r => r.Id == s.ResidentId)).OfType<ParkPokemon>()];

    // Who moves in is worked out once the player has settled on a choice, not at every step through the list.
    private long _fillAt;
    private bool _refill;

    private void ApplyFill()
    {
        if (_fillAt == 0) return;
        _fillAt = 0;
        var refill = _refill;
        _refill = false;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            int arrived;
            try
            {
                arrived = await Task.Run(() =>
                {
                    if (!refill) return _park.TopUpAutoFill();
                    _park.EnsureInitialized();
                    return _park.RefreshAutoFill();
                });
                lock (_renderGate) Reload();
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Error("pokepark", "The park could not be filled", error);
                Failed(error);
                return;
            }
            if (arrived > 0) _scene.Notify(arrived == 1 ? "1 new resident moved in" : $"{arrived} new residents moved in");
        });
    }

    private void TurnPhase(int by)
    {
        ParkDayPhase?[] all = [null, ParkDayPhase.Morning, ParkDayPhase.Day, ParkDayPhase.Evening, ParkDayPhase.Night];
        KeepSky(Next(all, _scene.PhaseOverride, by), _scene.WeatherOverride);
    }

    // The town of the real weather, while the player looks at the other skies: turning past it finds it again.
    private ParkPlace? _town;

    private void TurnWeather(int by)
    {
        var real = _weather.Place;
        _town ??= real;
        if (real is not null) _town = real;
        List<(ParkWeather? Weather, bool Real)> all = [(null, false)];
        if (_town is not null) all.Add((null, true));
        all.AddRange(new[] { ParkWeather.Sunny, ParkWeather.Cloudy, ParkWeather.Rain, ParkWeather.Storm }.Select(w => ((ParkWeather?)w, false)));
        (ParkWeather? Weather, bool Real) next = Next([.. all], (_scene.WeatherOverride, _scene.WeatherOverride is null && _weather.City is not null), by);
        if (next.Real) _weather.SetPlace(_town!); else _weather.TurnOff();
        KeepSky(_scene.PhaseOverride, next.Weather);
        _ = RefreshWeatherAsync();
    }

    private void KeepSky(ParkDayPhase? phase, ParkWeather? weather)
    {
        Preferences.Default.Set(SkyKey, $"{phase?.ToString() ?? "auto"}|{weather?.ToString() ?? "auto"}");
        LoadSky();
    }

    /// <summary>One of the app's own windows, over the park; the page is there again after it.</summary>
    private void Outside(Func<Task> show) => MainThread.BeginInvokeOnMainThread(async () =>
    {
        if (_menuOpen) return;
        _menuOpen = true;
        try { await show(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("pokepark", "A window over the park stopped", error);
            Failed(error);
        }
        finally { _menuOpen = false; _lastInput = Clock; }
    });

    // ── Keys ───────────────────────────────────────────────────────────────

    private void PressPark(PadButton button, int way)
    {
        if (button == PadButton.Start) { LeavePark(); return; }
        if (_page is not { } page)
        {
            if (button == PadButton.B) LeavePark();
            else if (way >= 0) OpenPark(ParkPages[way]);
            return;
        }
        if (button == PadButton.B) { if (_thumbs) { LeavePark(); return; } ApplyFill(); OpenPark(null); return; }
        if (_thumbs && button is PadButton.L or PadButton.R) { TurnPage(button == PadButton.R ? 1 : -1); return; }
        var rows = RowsOf(page);
        var folk = page == PageResidents ? _scene.Residents.Count : 0;
        if (_sel < 0)
        {
            var at = _sel + folk;
            if (button == PadButton.A) { var id = _scene.Residents[at].Id; Shut(); Open(id); return; }
            if (way < 0) return;
            var row = at / Across;
            var length = Math.Min(Across, folk - row * Across);
            if (way is 1 or 3) at = row * Across + (at % Across + (way == 1 ? 1 : length - 1)) % length;
            else if (way == 0) at = Math.Max(row - 1, 0) * Across + at % Across;
            else if ((row + 1) * Across >= folk) { _sel = 0; LookAtRow(); return; }
            else at = Math.Min((row + 1) * Across + at % Across, folk - 1);
            _sel = at - folk;
            LookAtRow();
            return;
        }
        if (way is 0 or 2)
        {
            if (way == 0 && _sel == 0 && folk > 0) _sel = (folk - 1) / Across * Across - folk;
            else _sel = Math.Clamp(_sel + (way == 2 ? 1 : -1), 0, rows.Count - 1);
            LookAtRow();
            return;
        }
        var chosen = rows[Math.Min(_sel, rows.Count - 1)];
        if (button == PadButton.A && chosen.Open is { } open) { ApplyFill(); open(); }
        else if (chosen.Turn is { } turn && (way is 1 or 3 || button == PadButton.A)) { turn(way == 3 ? -1 : 1); _turnedAt = Clock; }
    }

    // ── Drawing ────────────────────────────────────────────────────────────

    private void DrawPark()
    {
        if (_fillAt > 0 && Clock - _fillAt > 1500) ApplyFill();
        if (_page is not { } page) { DrawParkRoot(); return; }
        var t = _pen.T;
        var rows = RowsOf(page);
        float Come(int i) => ParkPen.Out((Age - i * 24) / 190f);
        static float End(float y) => 296 - y * ParkPen.Lean * 0.6f;
        var folk = _scene.Residents;
        var grid = page == PageResidents;
        _pen.Air(16 - (1 - Come(0)) * 80, 26, page, 2);
        if (grid) _pen.Air(30 + ParkPen.Wide(page, 2), 30, $"{folk.Count} of {PokeparkService.MaximumResidents}", a: Come(1));
        var y = 48f;
        var line = 1;
        if (grid && folk.Count > 0)
        {
            const int most = 4;
            var all = GridRows;
            var at = _sel < 0 ? (_sel + folk.Count) / 6 : all - 1;
            var first = Math.Clamp(at - most + 1, 0, Math.Max(0, all - most));
            for (var r = first; r < Math.Min(all, first + most); r++)
            {
                var k = Come(line++);
                var dx = -(1 - k) * 300;
                _pen.Blade(-30 + dx, y, End(y + 15) + 14, 32, new ParkBlade(Alpha: 0.92f));
                for (var i = 0; i < 6 && r * 6 + i < folk.Count; i++)
                {
                    var mon = folk[r * 6 + i];
                    var index = r * 6 + i - folk.Count;
                    var x = 26 + i * 40 + dx;
                    if (_sel == index) _pen.Blade(x - 24, y - 2, 40, 36, new ParkBlade(On: 1));
                    Icon(mon, x, y + 13 - (_sel == index ? 2 : 0));
                    if (_scene.Life[mon.Id] is { } a && Needs[Lowest(a)] is var need && a.Care.Get(need) < 30) _pen.Glyph(ParkGlyph.Of(need), x + 13, y + 24, 1);
                    _pen.Hit(x - 20, y, 40, 32, () => { if (_sel == index) PressNow(PadButton.A); else { _sel = index; LookAtRow(); } });
                }
                y += 34;
            }
            if (first > 0) _pen.Key("▲", End(48) + 16, 60);
            if (first + most < all && _sel < 0) _pen.Key("▼", End(y) + 20, y - 18);
            y += 6;
        }
        for (var i = 0; i < rows.Count; i++)
        {
            var (r, index) = (rows[i], i);
            var k = Come(line++);
            var on = Math.Clamp(_pen.Go("row" + page + i, _sel == i ? 1 : 0, 900, 52), 0, 1);
            var h = grid ? 24f : 30;
            var (w, x) = (End(y + h / 2) + 20 + on * 14, -30 - (1 - k) * 340);
            _pen.Blade(x, y, w, h, new ParkBlade(On: on, Fill: r.Fill));
            var m = y + h / 2;
            var ink = _pen.On(on);
            var soft = on > 0.5f ? t.Low : t.Soft;
            SKColor? shade = on > 0.5f || r.Fill is null ? null : t.Halo;
            if (r.Icon is { } icon) _pen.Icon(icon, x + 54, m, soft);
            var tx = x + (r.Icon is null ? 46 : 70);
            var vx = x + w - 6;
            var value = r.Value is null ? null : ParkPen.Cut(r.Value, 110);
            var room = vx - tx - (value is null ? 0 : ParkPen.Wide(value) + 22);
            _pen.Text(tx, m, ParkPen.Cut(r.Text, room), ink, shade: shade, outline: true);
            if (value is not null)
            {
                var arrows = r.Turn is not null && on > 0.5f;
                _pen.Text(vx - (arrows ? 9 : 0), m, value, r.Fill is null ? soft : ink, align: SKTextAlign.Right, shade: shade, outline: true);
                if (arrows)
                {
                    var vw = ParkPen.Wide(value);
                    var n = _pen.Now - _turnedAt < 120 ? 2 : 0;
                    _pen.Poly(t.Low, 1, new(vx - vw - 15 - n, m), new(vx - vw - 11, m - 4), new(vx - vw - 11, m + 4));
                    _pen.Poly(t.Low, 1, new(vx - 1 + n, m), new(vx - 5, m - 4), new(vx - 5, m + 4));
                }
            }
            _pen.Hit(x, y, w, h, () => { if (_sel == index) PressNow(PadButton.A); else { _sel = index; LookAtRow(); } });
            y += h + 3;
        }
        if (page == PageToday && Goals() is { } goals)
            _pen.Air(18, y + 10, goals.Rewarded ? "All done. New goals tomorrow." : $"All three: {ParkGoals.RewardFor(goals.Day).Name}", a: Come(8));
        if (PickedResident is { } picked && _scene.Life[picked.Id] is { } shown && Outside(shown)) Tag(shown);
        var keys = new List<ParkKey>();
        if (_sel < 0) keys.Add(K(KeyA, "Open", PadButton.A));
        else if (_sel < rows.Count)
        {
            var r = rows[_sel];
            if (r.Turn is not null) keys.Add(K(Sideways, "Change"));
            if (r.Open is not null) keys.Add(K(KeyA, r.OpenText, PadButton.A));
        }
        keys.Add(K(KeyB, "Back", PadButton.B));
        Keys(true, [.. keys]);
    }

    private void DrawParkRoot()
    {
        var goals = Goals();
        var done = goals.Goals.Count(g => goals.Done(goals.Goals.ToList().IndexOf(g)));
        var life = _scene.Life;
        Rose(new RoseBox(_pen.MidX, _pen.MidY - 8, 78, 58),
        [
            new(PageResidents, Icon: "art_park", Big: 2, Sub: $"{_scene.Residents.Count} of {PokeparkService.MaximumResidents}", Fill: _scene.Residents.Count / (float)PokeparkService.MaximumResidents),
            new(PageSky, Icon: "px_palette", Big: 2, Sub: $"{life.Phase} · {life.Weather}", Fill: life.Phase switch { ParkDayPhase.Morning => 0.15f, ParkDayPhase.Day => 0.45f, ParkDayPhase.Evening => 0.75f, _ => 1 }),
            new(PageMore, Icon: "art_tree", Big: 2, Sub: "Walker, widgets"),
            new(PageToday, Icon: "px_calendar", Big: 2, Sub: $"{done} of {goals.Goals.Count} goals", Fill: goals.Goals.Count == 0 ? 0 : goals.Goals.Select((g, i) => Math.Min(1, goals.Progress[i] / (float)g.Count)).Average()),
        ], "root", 178, 46);
        Keys(true, K(KeyB, "Back to the park", PadButton.B));
    }
}
