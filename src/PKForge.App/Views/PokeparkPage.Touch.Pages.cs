using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The park's four pages under the fingers: every choice in reach, and one tap makes it.</summary>
public sealed partial class PokeparkPage
{
    private static readonly (string Page, string Icon)[] ThumbTabs = [(PageResidents, "art_park"), (PageToday, "px_calendar"), (PageSky, "px_palette"), (PageMore, "px_all")];
    private static readonly string[] Phases = ["Automatic", "Morning", "Day", "Evening", "Night"], Weathers = ["Automatic", "Sunny", "Cloudy", "Rain", "Storm"];
    // The view before the pages came, when the player had moved it away from everyone.
    private (float X, float Y)? _leftView;

    /// <summary>Residents in one row of their page.</summary>
    private int Across => _thumbs ? 10 : 6;
    /// <summary>How far the page goes, on a sheet wider than 800 too.</summary>
    private float PageWide => 424 + _pen.W - ThumbSheet;

    private void TurnPage(int by)
    {
        var at = Array.FindIndex(ThumbTabs, tab => tab.Page == _page);
        ShowPage(ThumbTabs[(at + by + ThumbTabs.Length) % ThumbTabs.Length].Page);
    }

    private void ShowPage(string page)
    {
        if (page != _page) OpenPark(page);
    }

    /// <summary>Somewhere else than the pages: who moves in is settled first.</summary>
    private void FromPage(Action open) { ApplyFill(); open(); }
    private void FromPage(Func<ParkWindow> window) => FromPage(() => Go(ParkMode.Window, window()));

    private void ThumbPark()
    {
        if (_fillAt > 0 && Clock - _fillAt > 1500) ApplyFill();
        if (_page is not { } page) return;
        Heading(page, page == PageResidents ? $"{_scene.Residents.Count} of {PokeparkService.MaximumResidents}" : null);
        // Nothing of the park is picked through the page.
        _pen.Hit(0, 40, Side(46) + PageWide, Foot - 40, static () => { });
        for (var i = 0; i < ThumbTabs.Length; i++)
        {
            var (name, icon) = ThumbTabs[i];
            var (y, h, on) = (RowY(46 + i * 76), RowH(73), name == page);
            var right = MathF.Round(Side(y + h)) - 10;
            var (mid, m) = ((Side(y + h / 2) - 10) / 2 + 2, y + h / 2);
            _pen.Blade(-40, y, right + 40, h, new ParkBlade(On: on ? 1 : 0, Alpha: on ? 1 : 0.94f, Slope: Slant));
            _pen.Icon(icon, mid + 2, MathF.Round(m - 9), on ? _pen.T.Low : _pen.T.Soft);
            _pen.Text(mid, m + 13.5f, name, _pen.On(on ? 1 : 0), align: SKTextAlign.Center);
            _pen.Hit(0, y - 1, right + 6, h + 3, () => ShowPage(name));
        }
        switch (page)
        {
            case PageResidents: ThumbResidents(); break;
            case PageToday: ThumbToday(); break;
            case PageSky: ThumbSky(); break;
            default: ThumbMore(); break;
        }
    }

    // ── Who lives here ─────────────────────────────────────────────────────

    private void ThumbResidents()
    {
        var (folk, wide) = (_scene.Residents, PageWide);
        var rows = Math.Max(3, (folk.Count + Across - 1) / Across);
        var (top, foot) = (46f, RowY(196) - 3);
        var pitch = (foot - top + 1) / rows;
        var step = (wide - 2) / Across;
        for (var r = 0; r < rows; r++)
        {
            var (y, h) = (MathF.Round(top + r * pitch), MathF.Round(pitch) - 1);
            var x = MathF.Round(Side(y + h));
            _pen.Blade(x, y, wide, h, new ParkBlade(Slope: Slant, Bare: r < rows - 1));
            for (var c = 0; c < Across && r * Across + c < folk.Count; c++)
            {
                var index = r * Across + c;
                var mon = folk[index];
                var (cx, cy) = (x + 24 + c * step + (h - 48) * Slant / 2, y + h / 2);
                Icon(mon, cx, cy);
                if (_scene.Life[mon.Id] is { } a && Needs[Lowest(a)] is var need && a.Care.Get(need) < 30) _pen.Glyph(ParkGlyph.Of(need), cx + 13, cy + 13, 1);
                if (_sel == index - folk.Count) Rim(cx - step / 2, y, step, h);
                _pen.Hit(cx - step / 2, y, step, h + 1, () => { ApplyFill(); Shut(); Open(mon.Id); });
            }
        }
        var settings = _park.Settings;
        Setting(Side(RowY(196) + RowH(74)), RowY(196), wide, RowH(74), "px_refresh", "Fill by itself", [.. Fills.Select(f => f.Name)], Array.FindIndex(Fills, f => f.Source == settings.Source), i =>
        {
            if (_park.Settings.Source == Fills[i].Source) return;
            _park.SaveSettings(_park.Settings with { Source = Fills[i].Source });
            (_fillAt, _refill) = (Clock, true);
        }, _sel == 1);
        Setting(Side(RowY(273) + RowH(74)), RowY(273), wide, RowH(74), "px_range", "How many", [.. Sizes.Select(n => n.ToString())], Array.IndexOf(Sizes, settings.Count), i =>
        {
            if (_park.Settings.Count == Sizes[i]) return;
            _park.SaveSettings(_park.Settings with { Count = Sizes[i] });
            if (_fillAt == 0) _refill = false;
            _fillAt = Clock;
        }, _sel == 2);
        if (folk.Count > 0) RightPlate(46, "art_quit", "Empty the park", null, () => FromPage(() => new EmptyWindow(this)), red: true, pad: _sel == 4);
        RightPlate(Foot - 106, "art_daycare", "Daycare", $"{Guests.Count} of {PokeparkDaycareCapacity}", () => FromPage(() => new YardWindow(this, 0)), pad: _sel == 3);
        RightPlate(Foot - 51, "px_send", "Invite", null, () => FromPage(() => new InviteWindow(this)), pad: _sel == 0);
    }

    // ── What the day asks ──────────────────────────────────────────────────

    private void ThumbToday()
    {
        var t = _pen.T;
        var goals = Goals();
        var (wide, prize) = (PageWide - 152, 149f);
        for (var i = 0; i < goals.Goals.Count; i++)
        {
            var (goal, part) = (goals.Goals[i], Math.Min(1, goals.Progress[i] / (float)goals.Goals[i].Count));
            var (y, h) = (RowY(46 + i * 101), RowH(98));
            var x = MathF.Round(Side(y + h));
            float Q(float at) => x + (y + h - at) * Slant;
            _pen.Blade(x, y, wide, h, new ParkBlade(Slope: Slant, Plain: true));
            Gauge(MathF.Round(Q(y + h - 22)) + 14, y + h - 23, wide - 28, part);
            var m = y + h / 2 - 9;
            var value = goals.Done(i) ? "Done" : $"{goals.Progress[i]}/{goal.Count}";
            var big = goals.Done(i) ? 2 : 3;
            var lines = ParkPen.Wrap(goal.Text, wide - 40 - ParkPen.Wide(value, big), 2);
            if (lines.Count > 2) lines = ParkPen.Wrap(goal.Text, wide - 40 - ParkPen.Wide(value, big = 2), 2);
            // A long one is written smaller rather than cut.
            var (p, line) = lines.Count > 2 ? (1f, 15f) : (2f, 26f);
            if (lines.Count > 2) lines = ParkPen.Wrap(goal.Text, wide - 40 - ParkPen.Wide(value, big = 3));
            for (var j = 0; j < lines.Count; j++) { var at = m + (j - (lines.Count - 1) / 2f) * line; _pen.Text(Q(at) + 14, at, lines[j], t.Text, p); }
            _pen.Text(Q(m) + wide - 14, m, value, part > 0 ? t.Text : t.Soft, big, SKTextAlign.Right);
        }
        // What the three of them bring, beside all three.
        var (top, high) = (46f, Foot - 45);
        var left = MathF.Round(Side(top + high)) + wide + 3;
        float Mid(float at) => left + prize / 2 + (top + high - at) * Slant;
        _pen.Blade(left, top, prize, high, new ParkBlade(Slope: Slant, Plain: true));
        var middle = top + high / 2;
        _pen.Text(Mid(middle - 78), middle - 78, goals.Rewarded ? "All done" : "All three", t.Soft, align: SKTextAlign.Center);
        var name = ParkGoals.RewardFor(goals.Day).Name;
        name = name[(name.IndexOf(' ') + 1)..];
        if (GiftArt.Item(name, _canvas.InvalidateSurface) is { } art)
        {
            var size = MathF.Max(1, MathF.Floor(116f / Math.Max(art.Drawn.Width, art.Drawn.Height)));
            if (art.Large) size = 116f / Math.Max(art.Drawn.Width, art.Drawn.Height);
            _pen.Picture(art.Image, art.Drawn, Mid(middle - 3), middle - 3, Math.Min(size, 12));
        }
        _pen.Text(Mid(middle + 76), middle + 76, ParkPen.Cut(name, prize - 12, 2), t.Text, 2, SKTextAlign.Center);
        var first = goals.Goals.Count;
        RightPlate(Foot - 216, "art_tickets", "Park news", _counts.News == 0 ? null : _counts.News.ToString(), () => FromPage(() => new NewsWindow(this)), pad: _sel == first);
        RightPlate(Foot - 161, "px_show", "Notebook", $"{_notebook.Filled} of {ParkNotebook.Scenes.Count}", () => FromPage(() => new NotebookWindow(this)), pad: _sel == first + 1);
        RightPlate(Foot - 106, "px_all", "Photo album", _counts.Photos.ToString(), () => FromPage(() => new AlbumWindow(this)), pad: _sel == first + 2);
        RightPlate(Foot - 51, "art_underground", "Treasures", _counts.Kinds.ToString(), () => FromPage(() => new TreasureWindow(this)), pad: _sel == first + 3);
    }

    // ── The sky, the sounds and the screen ─────────────────────────────────

    private void ThumbSky()
    {
        var wide = PageWide;
        ParkDayPhase?[] phases = [null, ParkDayPhase.Morning, ParkDayPhase.Day, ParkDayPhase.Evening, ParkDayPhase.Night];
        ParkWeather?[] skies = [null, ParkWeather.Sunny, ParkWeather.Cloudy, ParkWeather.Rain, ParkWeather.Storm];
        var real = _scene.WeatherOverride is null && _weather.City is not null;
        float X(float y, float h) => Side(RowY(y) + RowH(h));
        Setting(X(46, 73), RowY(46), wide, RowH(73), "px_refresh", "Time of day", Phases, Array.IndexOf(phases, _scene.PhaseOverride), i => KeepSky(phases[i], _scene.WeatherOverride), _sel == 0);
        Setting(X(122, 73), RowY(122), wide, RowH(73), "px_nature", "Weather", Weathers, real ? -1 : Array.IndexOf(skies, _scene.WeatherOverride), i =>
        {
            // The town is kept in mind: the pad's own list goes back to it.
            if (_weather.Place is { } town) _town = town;
            _weather.TurnOff();
            KeepSky(_scene.PhaseOverride, skies[i]);
            _ = RefreshWeatherAsync();
        }, _sel == 1);
        Setting(X(198, 73), RowY(198), wide, RowH(73), "px_hide", "Screensaver", [.. ParkScreensaver.Choices.Select(n => n == 0 ? "Off" : $"{n} minutes")], Array.IndexOf([.. ParkScreensaver.Choices], ScreensaverMinutes),
            i => ScreensaverMinutes = ParkScreensaver.Choices[i], _sel == 4);
        var (x, y, h) = (X(274, 73), RowY(274), RowH(73));
        var half = MathF.Floor((wide - 3) / 2);
        Switch(x, y, half, h, "art_edit", "Captions", _scene.ShowCaptions, () =>
        {
            _scene.ShowCaptions = !_scene.ShowCaptions;
            Preferences.Default.Set(CaptionsKey, _scene.ShowCaptions);
        }, _sel == 3);
        var gpu = Preferences.Default.Get(ParkCanvas.RendererKey, ParkCanvas.UsesGpu ? "gpu" : "cpu") == "gpu";
        Setting(x + half + 3, y, wide - half - 3, h, "art_settings", "Drawing", ["GPU", "CPU"], gpu ? 0 : 1, i =>
        {
            if (i == (gpu ? 0 : 1)) return;
            Preferences.Default.Set(ParkCanvas.RendererKey, i == 0 ? "gpu" : "cpu");
            _scene.Notify("From the next time you open the park.");
        }, _sel == 5);
        RightPlate(Foot - 161, "art_tree", "Just watch", null, () => FromPage(() => { LeavePark(); Contemplate(); }));
        RightPlate(Foot - 106, "art_origin", "Real weather", _weather.City is { } city ? city.Split(',')[0] : "Pick a town", () => FromPage(() => new TownWindow(this)), on: real);
        RightPlate(Foot - 51, "art_music", "Music", null, () => FromPage(() => Outside(() => MusicMenu.ShowAsync(_host, _scene.Notify))), pad: _sel == 2);
    }

    // ── The walker, the widgets, and what the park is ──────────────────────

    private void ThumbMore()
    {
        var t = _pen.T;
        var (y, h) = (46f, Foot - 45);
        var x = MathF.Round(Side(y + h));
        const float one = 172;
        var two = PageWide - one - 3;
        float Q(float at) => (y + h - at) * Slant;
        _pen.Blade(x, y, one, h, new ParkBlade(Slope: Slant));
        _pen.Blade(x + one + 3, y, two, h, new ParkBlade(Slope: Slant));
        float First(float at) => x + one / 2 + Q(at);
        float Second(float at) => x + one + 3 + two / 2 + Q(at);
        var lift = MathF.Round((Foot - 346) / 2);
        LoadMorePictures();
        var walker = 165 + lift;
        if (_morePictures is { } all)
        {
            if (all.Walker is { } device) _pen.Cloth.Detailed(device, First(walker), walker, WalkerDevice.Width * WholeScale(2 / 3f));
            // The painter's previews are three times the size of a unit.
            var top = 62 + lift;
            if (all.Park is { } park) { var w = park.Width / 3f; _pen.Cloth.Detailed(park, Second(top + 44), top + park.Height / 6f, w, smooth: true); }
            top += 94;
            var m = Second(top + 50);
            if (all.Egg is { } egg) _pen.Cloth.Detailed(egg, m - egg.Width / 6f - 2, top + egg.Height / 6f, egg.Width / 3f, smooth: true);
            if (all.Steps is { } steps) _pen.Cloth.Detailed(steps, m + steps.Width / 6f + 2, top + steps.Height / 6f, steps.Width / 3f, smooth: true);
        }
        _pen.Text(First(Foot - 44), Foot - 44, "Pokéwalker", t.Text, 2, SKTextAlign.Center);
        _pen.Text(Second(Foot - 57), Foot - 57, "Home-screen", t.Text, 2, SKTextAlign.Center);
        _pen.Text(Second(Foot - 31), Foot - 31, "widgets", t.Text, 2, SKTextAlign.Center);
        if (_sel == 0) Rim(x, y, one, h);
        if (_sel == 1) Rim(x + one + 3, y, two, h);
        _pen.Hit(x + h * Slant / 2, y, one, h, () => FromPage(() => new WalkerWindow(this, false)));
        _pen.Hit(x + one + 3 + h * Slant / 2, y, two, h, () => FromPage(() => Outside(() => WidgetMenu.ShowAsync(_host, HomeWidgetTab.Pokepark))));
        RightPlate(Foot - 161, "px_rarity", "Statue", _notebook.Statue.ToString(), () => FromPage(() => new StatueWindow(this, true)), pad: _sel == 2);
        RightPlate(Foot - 106, "art_info", "How to play", null, () => FromPage(() => new HelpWindow(this)), pad: _sel == 3);
        RightPlate(Foot - 51, "art_records", "Credits", null, () => FromPage(() => new CreditsWindow(this, true)), pad: _sel == 4);
    }

    /// <summary>A size in units whose pixels are whole on the screen.</summary>
    private float WholeScale(float k) => MathF.Max(1, MathF.Round(k * _pen.Cloth.Unit)) / _pen.Cloth.Unit;

    // What the two plates open, as they look: read once, away from the drawing.
    private sealed record MorePictures(SKImage? Walker, SKImage? Park, SKImage? Egg, SKImage? Steps);
    private MorePictures? _morePictures;
    private bool _moreAsked;

    private void LoadMorePictures()
    {
        if (_moreAsked) return;
        _moreAsked = true;
        _ = Task.Run(() =>
        {
            var steps = WidgetPicture("walker");
            var made = new MorePictures(WalkerWindow.Portrait(steps), WidgetPicture("live_park"), WidgetPicture("egg"), steps);
            lock (_renderGate) { _morePictures = made; _sheetUntil = Clock + 100; }
        });
    }

    /// <summary>The picture Android's own widget list shows.</summary>
    private static SKImage? WidgetPicture(string name)
    {
#if ANDROID
        try
        {
            var id = name switch
            {
                "walker" => Resource.Drawable.walker_widget_preview_image, "egg" => Resource.Drawable.egg_widget_preview_image, _ => Resource.Drawable.live_park_widget_preview_image,
            };
            using var stream = Android.App.Application.Context.Resources?.OpenRawResource(id);
            using var bitmap = stream is null ? null : SKBitmap.Decode(stream);
            return bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or Android.Content.Res.Resources.NotFoundException) { AppLog.Warn("pokepark", error.Message); return null; }
#else
        return null;
#endif
    }
}
