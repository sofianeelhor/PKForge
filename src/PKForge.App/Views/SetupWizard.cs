using Android.Views;
using Android.Widget;
using Microsoft.Maui.Platform;
using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using View = Android.Views.View;

namespace PKForge.App.Views;

/// <summary>
/// The setup: a voice asks its questions while Home puts itself together behind it, and at the end the
/// player is on it. It lies over the whole window, so the page underneath can be made again in the
/// colors just chosen without a cut.
/// </summary>
internal sealed partial class SetupWizard : ISystemBackHandler, IPadSounds
{
    private const string SeenKey = "setup_wizard", StepKey = "setup_step";

    /// <summary>What an answer does: goes on, takes one, goes back, or is done with a question.</summary>
    private enum Reply { Next, Pick, Back, Done }

    /// <summary>What is asked now. Without choices, it only waits to go on.</summary>
    private sealed class Ask(int count, int columns, int lit)
    {
        public int Count => count;
        public int Columns => columns;
        public int Lit { get; set; } = lit;
        public Action<int>? Moved { get; init; }
        public bool CanGoBack { get; init; }
        /// <summary>The words of the + key, when there is one.</summary>
        public string? Done { get; init; }
        public string Pick { get; set; } = "Choose";
        /// <summary>A finger on a choice takes it; else it only lights it, to see it first.</summary>
        public bool TakesTouch { get; init; }
        public TaskCompletionSource<(Reply Reply, int Index)> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // Its letters and its plates are heard, not its window.
    public MenuSound? Opens => null;
    public MenuSound? Closes => null;

    public static SetupWizard? Current { get; private set; }
    private static readonly TaskCompletionSource Over = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The setup runs, or this player has not been through the one this version brings.</summary>
    public static bool Wanted => Current is not null || SetupPlan.Due(Preferences.Default.Get(SeenKey, 0));

    /// <summary>Once no setup stands before Home any more.</summary>
    public static Task OverAsync() => Wanted ? Over.Task : Task.CompletedTask;

    private HomePage _home;
    private readonly GamepadRouter? _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
    private readonly IMusicPlayer? _music = IPlatformApplication.Current?.Services.GetService<IMusicPlayer>();
    private readonly PlayStyle _guess = TouchMode.Guess();
    private IReadOnlyList<(EmulatorEntry Entry, SKImage? Icon)> _emulators = InstalledEmulators.Unasked;
    private IReadOnlyList<SetupStep> _steps = [];
    private SetupStep _step;
    private Ask? _ask;
    private bool _over;
    private (string Theme, bool Pixels) _built = (ColorTheme.Current.Id, PixelArt.On);

    private SetupWizard(HomePage home) => _home = home;

    /// <summary>Home appears: the setup starts over it when it is due, or comes back in front of the new page.</summary>
    /// <returns>Whether it stands before Home.</returns>
    public static bool Meet(HomePage home)
    {
        if (!Wanted) return false;
        var first = Current is null;
        var setup = Current ??= new(home);
        setup._home = home;
        try
        {
            setup.Attach();
            home.HoldPlaces(true);
            home.StageChanged = setup.PiecesChanged;
            setup._router?.Push(setup);
        }
        catch (Exception error) when (error is InvalidOperationException or Java.Lang.Exception)
        {
            AppLog.Error("setup", "The setup could not be shown", error);
            // Asked again at the next start: nothing was seen.
            setup.Finish(seen: false);
            return false;
        }
        if (first) _ = setup.RunAsync();
        return true;
    }

    // ── Over the window ────────────────────────────────────────────────────

    private SKCanvasView? _canvas;
    private View? _view;
    private FramePacer? _pacer;
    private FingerTracker? _finger;

    private void Attach()
    {
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("No activity to show the setup in.");
        if (activity.Window?.DecorView is not ViewGroup window) throw new InvalidOperationException("The window has no view.");
        // Android may have made the activity again: its window is another one.
        if (_view is not null && ReferenceEquals(_view.Parent, window)) { _view.BringToFront(); return; }
        Detach();
        var services = IPlatformApplication.Current?.Services ?? throw new InvalidOperationException("The app is not up yet.");
        _canvas = new SKCanvasView { EnableTouchEvents = true };
        _canvas.PaintSurface += PaintGuard.Wrap("SetupWizard.Paint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap("SetupWizard.OnTouch", OnTouch);
        _pacer = new FramePacer(new FrameInvalidator(_canvas));
        _finger = new FingerTracker(_pacer.Kick);
        _view = _canvas.ToPlatform(new MauiContext(services, activity));
        window.AddView(_view, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _pacer.Kick();
    }

    private void Detach()
    {
        (_view?.Parent as ViewGroup)?.RemoveView(_view);
        _canvas?.Handler?.DisconnectHandler();
        (_canvas, _view) = (null, null);
    }

    /// <summary>One of the page's own windows, over the page itself.</summary>
    private async Task AsideAsync(Func<Task> window)
    {
        if (_view is { } view) view.Visibility = ViewStates.Gone;
        _router?.Remove(this);
        try { await window(); }
        finally
        {
            if (_view is { } back) back.Visibility = ViewStates.Visible;
            _router?.Push(this);
            Redraw();
        }
    }

    private void Redraw() => _pacer?.Kick();

    // ── Buttons and fingers ────────────────────────────────────────────────

    public bool OnSystemBack() => OnPadButton(PadButton.B);

    public bool OnPadButton(PadButton button)
    {
        _finger?.Drop();
        if (_ask is not { } ask) { _router?.Still(); return true; }
        switch (button)
        {
            case PadButton.A: Take(ask); break;
            case PadButton.B when ask.CanGoBack: Reply_(ask, Reply.Back); break;
            case PadButton.Start when ask.Done is not null: Reply_(ask, Reply.Done); break;
            case PadButton.Up: Move(ask, -ask.Columns, ask.Columns > 0 && ask.Lit >= ask.Columns); break;
            case PadButton.Down: Move(ask, ask.Columns, ask.Lit + ask.Columns < ask.Count); break;
            case PadButton.Left: Move(ask, -1, ask.Columns > 1 && ask.Lit % ask.Columns > 0); break;
            case PadButton.Right: Move(ask, 1, ask.Columns > 1 && ask.Lit % ask.Columns < ask.Columns - 1 && ask.Lit + 1 < ask.Count); break;
            default: _router?.Still(); break;
        }
        return true;
    }

    private void Move(Ask ask, int by, bool can)
    {
        if (!can || ask.Count == 0) { _router?.Still(); return; }
        Light(ask, ask.Lit + by);
    }

    private void Light(Ask ask, int index)
    {
        if (ask.Lit == index) return;
        ask.Lit = index;
        ask.Moved?.Invoke(index);
        Redraw();
    }

    /// <summary>The line is finished first when there is nothing to choose; then the setup goes on.</summary>
    private void Take(Ask ask)
    {
        if (ask.Count > 0) Reply_(ask, Reply.Pick);
        else if (!Told) Tell();
        else Reply_(ask, Reply.Next);
    }

    private void Reply_(Ask ask, Reply reply)
    {
        if (!ReferenceEquals(ask, _ask)) return;
        _ask = null;
        ask.Answer.TrySetResult((reply, ask.Lit));
        Redraw();
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        if (_canvas is not { } canvas || _finger?.Tap(canvas, args) is not { } tap || _ask is not { } ask) return;
        for (var i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Shape.Contains(tap.X, tap.Y)) { _hits[i].Act(ask); return; }
        // Nothing to choose: the whole screen goes on.
        if (ask.Count == 0) Take(ask);
    }

    private void Touched(Ask ask, int index)
    {
        if (ask.Lit != index)
        {
            MenuSounds.Play(MenuSound.Cursor);
            Light(ask, index);
        }
        if (ask.TakesTouch) Reply_(ask, Reply.Pick);
    }

    private Task<(Reply Reply, int Index)> AskAsync(Ask ask)
    {
        _ask = ask;
        Redraw();
        return ask.Answer.Task;
    }

    // ── From one question to the next ──────────────────────────────────────

    private SavePickerViewModel Shelf => _home.Shelf;
    private static bool Fingers => TouchMode.On;
    /// <summary>Until the player says how they play, the setup itself is made for what the device looks like.</summary>
    private bool ForFingers => TouchMode.Asked ? TouchMode.On : _guess == PlayStyle.Touch;

    private async Task RunAsync()
    {
        try
        {
            _ = ReadEmulatorsAsync();
            var returning = SavePickerViewModel.Returning;
            _steps = SetupPlan.Steps(Shelf.HasLinks && (Shelf.IsBusy || Shelf.Saves.Count > 0));
            _step = SetupPlan.Resume(_steps, Preferences.Default.Get(StepKey, ""));
            AppLog.Info("setup", $"The setup starts at {_step}, {(returning ? "a returning player" : "a new player")}");
            await Task.Delay(120);
            await WipeAsync();
            MenuSounds.Play(MenuSound.Open);
            await MoveAsync(280, v => _box = v);
            // Taken up again where it was left: Home's games are read first, they stand behind the question.
            if (_step > SetupStep.Play) await ReadAsync();

            while (true)
            {
                Preferences.Default.Set(StepKey, _step.ToString());
                var on = _step switch
                {
                    SetupStep.Hello => await HelloAsync(returning),
                    SetupStep.Play => await PlayAsync(),
                    SetupStep.Link => await LinkAsync(),
                    SetupStep.Style => await StyleAsync(),
                    SetupStep.Colors => await ColorsAsync(),
                    SetupStep.Sound => await SoundAsync(),
                    _ => await EndAsync(),
                };
                if (_step == SetupStep.End && on) break;
                if (_step == SetupStep.Play && on)
                {
                    // A shelf still being read says by now whether there is anything to link.
                    await ReadAsync();
                    _steps = SetupPlan.Steps(Shelf.Saves.Count > 0);
                }
                _step = on ? SetupPlan.Next(_steps, _step) : SetupPlan.Before(_steps, _step) ?? _step;
            }
            await ArriveAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Never a player shut out of Home by its welcome.
            AppLog.Error("setup", $"The setup stopped at {_step}", error);
            ColorThemeSetting.ApplyStored();
            PixelLookSetting.Apply();
        }
        Finish();
    }

    private async Task ReadEmulatorsAsync()
    {
        try { _emulators = await Task.Run(InstalledEmulators.Read); }
        catch (Java.Lang.Exception error) { AppLog.Warn("setup", $"The installed emulators could not be read: {error.Message}"); }
    }

    /// <summary>The shelf's scan, when one runs.</summary>
    private async Task ReadAsync()
    {
        for (var waited = 0; Shelf.IsBusy && waited < 60_000; waited += 50) await Task.Delay(50);
    }

    private void Finish(bool seen = true)
    {
        if (_over) return;
        _over = true;
        if (seen)
        {
            Preferences.Default.Set(SeenKey, SetupPlan.Version);
            Preferences.Default.Remove(StepKey);
            Shelf.CompleteSetup();
        }
        AppLog.Info("setup", "The setup is over");
        _router?.Remove(this);
        Detach();
        _home.HoldPlaces(false);
        _home.FreeStage();
        FreePictures();
        Current = null;
        Over.TrySetResult();
        _home.SetupOver();
    }

    // ── The steps: each true to go on, false to go back ────────────────────

    private async Task<bool> HelloAsync(bool returning)
    {
        Say(SetupPlan.Hello(returning));
        await AskAsync(new(0, 0, 0));
        return true;
    }

    private async Task<bool> PlayAsync()
    {
        Say("First, how do you play?");
        await StageAsync(shelf: false);
        var was = !TouchMode.Asked ? _guess : TouchMode.On ? PlayStyle.Touch : PlayStyle.Handheld;
        var ask = new Ask(2, 2, was == PlayStyle.Touch ? 1 : 0) { TakesTouch = true };
        MenuSounds.Play(MenuSound.Open);
        _playLit = () => ask.Lit;
        await MoveAsync(300, v => _shots = v);
        var (_, index) = await AskAsync(ask);
        var style = index == 1 ? PlayStyle.Touch : PlayStyle.Handheld;
        MenuSounds.Play(MenuSound.Open);
        await MoveAsync(220, v => _shots = 1 - v);
        AppLog.Info("setup", $"Player set how they play to {style}");
        var (looked, stood) = (ForFingers, Fingers);
        var changes = looked != (style == PlayStyle.Touch);
        if (changes) await MoveAsync(140, v => _box = 1 - v);
        KeepGround();
        TouchMode.Choose(style);
        if (stood != Fingers) await WipeAsync();
        if (changes) await MoveAsync(200, v => _box = v);
        return true;
    }

    private async Task<bool> LinkAsync()
    {
        while (true)
        {
            Say("Link the emulators you want!");
            await StageAsync(shelf: false);
            var lit = Math.Max(0, _emulators.ToList().FindIndex(e => e.Entry == _linkedLast));
            _linkLit = lit;
            MenuSounds.Play(MenuSound.Open);
            await MoveAsync(530, v => _links = v, eased: false);
            while (true)
            {
                Ask? ask = null;
                ask = new Ask(_emulators.Count, 3, _linkLit)
                {
                    CanGoBack = true, TakesTouch = true, Pick = PickOf(_linkLit), Done = Shelf.Groups.Count > 0 ? "Done" : "Later",
                    Moved = i => { _linkLit = i; ask!.Pick = PickOf(i); Say(_emulators[i].Entry.Hint); },
                };
                var (reply, index) = await AskAsync(ask);
                if (reply == Reply.Pick) { await LinkOneAsync(_emulators[index].Entry); continue; }
                MenuSounds.Play(MenuSound.Open);
                await MoveAsync(400, v => _links = 1 - v, eased: false);
                if (reply == Reply.Back) return false;
                break;
            }
            if (Shelf.Groups.Count == 0) return true;
            Say(SetupPlan.Shelf(Shelf.Groups.Count));
            await StageAsync(shelf: true);
            if ((await AskAsync(new(0, 0, 0) { CanGoBack = true })).Reply != Reply.Back) return true;
        }
    }

    private string PickOf(int index) => _emulators[index].Entry.Kind is null ? "Choose file" : "Choose folder";

    private EmulatorEntry? _linkedLast, _looking, _fileBy;

    private async Task LinkOneAsync(EmulatorEntry entry)
    {
        _looking = entry;
        Redraw();
        try
        {
            if (entry.Kind is { } kind)
            {
                if (!await Shelf.LinkQuietlyAsync(kind)) return;
                Linked(entry, Shelf.LinkedTo(kind).Games);
            }
            else if (await Shelf.LinkFileQuietlyAsync() is { } read)
            {
                if (read) _fileBy = entry;
                Linked(entry, read ? Shelf.LinkedTo(EmulatorKind.LinkedFile).Games : 0);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or Java.Lang.Exception)
        {
            AppLog.Error("setup", $"{entry.Name} could not be linked", error);
            MenuSounds.Play(MenuSound.Error);
            Say(error is NoPickerException ? NoFiles : "That one couldn't be opened. Try again?");
        }
        finally
        {
            _looking = null;
            _found.Clear();
            Redraw();
        }
    }

    private const string NoFiles = "I can't open your files. Turn the Files app on in Android's settings.";

    private void Linked(EmulatorEntry entry, int games)
    {
        _linkedLast = entry;
        _popped = Now;
        MenuSounds.Play(games > 0 ? MenuSound.OpenGame : MenuSound.Warning);
        Say(entry.Kind is null && games == 0 ? "I can't read that file. Is it a save?" : SetupPlan.Linked(entry.Name, entry.Folder, games));
    }

    private async Task<bool> StyleAsync()
    {
        _example = Shelf.Groups.Count == 0;
        Say("Do you like it pixel, or smooth?");
        await StageAsync(shelf: true, close: true);
        await PlatesInAsync(["Pixel", "Smooth"], PixelLookSetting.On ? 0 : 1);
        var (reply, index) = await AskAsync(new(2, 1, _plateLit)
        {
            CanGoBack = _steps.Contains(SetupStep.Play),
            Moved = i => { _plateLit = i; PixelArt.On = i == 0; },
        });
        if (reply == Reply.Pick)
        {
            PixelLookSetting.On = index == 0;
            AppLog.Info("setup", $"Player picked the {(index == 0 ? "Pixel" : "Smooth")} look");
        }
        else PixelLookSetting.Apply();
        await PlatesOutAsync();
        return reply == Reply.Pick;
    }

    /// <summary>The schemes offered first; "All" shows the others. Those won by an achievement come only once they are.</summary>
    private static List<ColorTheme> Schemes()
    {
        var list = new[] { "default", "pearl", "gengar", "hacker", "sakura", "blaze", "dreamy", "vice", "onyx", "lcd" }
            .Select(ColorThemes.ById).Distinct().Where(RewardGate.IsUnlocked).Take(6).ToList();
        if (!list.Contains(ColorThemeSetting.Stored)) list[^1] = ColorThemeSetting.Stored;
        return list;
    }

    private async Task<bool> ColorsAsync()
    {
        Say("Pick your colors!");
        await StageAsync(shelf: true);
        var schemes = Schemes();
        await PlatesInAsync([.. schemes.Select(s => s.Name), $"All {ColorThemes.All.Count}"], schemes.IndexOf(ColorTheme.Current), [.. schemes.Select(DialTone.Of), null]);
        while (true)
        {
            var (reply, index) = await AskAsync(new(schemes.Count + 1, 1, _plateLit)
            {
                CanGoBack = true,
                Moved = i => { _plateLit = i; ColorTheme.Apply(i < schemes.Count ? schemes[i] : ColorThemeSetting.Stored); },
            });
            if (reply == Reply.Back)
            {
                ColorThemeSetting.ApplyStored();
                await PlatesOutAsync();
                return false;
            }
            var theme = index < schemes.Count ? schemes[index] : null;
            if (theme is null)
            {
                await AsideAsync(async () => theme = await ThemePicker.ShowAsync(_home.SetupHost));
                if (theme is null || !RewardGate.IsUnlocked(theme)) { ColorTheme.Apply(ColorThemeSetting.Stored); continue; }
            }
            ColorThemeSetting.Set(theme);
            AppLog.Info("setup", $"Player picked the {theme.Id} color scheme");
            await PlatesOutAsync();
            await RebuildHomeAsync();
            return true;
        }
    }

    /// <summary>The page underneath was made in the colors and the look from before: it is made again, unseen.</summary>
    private async Task RebuildHomeAsync()
    {
        var wanted = (ColorTheme.Current.Id, PixelArt.On);
        if (_built == wanted || Application.Current is not App app) return;
        var was = _home;
        await app.ReloadForThemeAsync();
        for (var waited = 0; ReferenceEquals(_home, was) && waited < 5000; waited += 30) await Task.Delay(30);
        _built = wanted;
    }

    private static readonly string[] Sounds = ["PKForge music", "My music", "Only sounds", "Silent"];

    private async Task<bool> SoundAsync()
    {
        Say("And what would you like to hear?");
        await StageAsync(shelf: true);
        var now = _music is not { Autostart: true } ? MenuSounds.IsOn ? 2 : 3
            : _music.SourceFor(MusicPlace.Menus).Kind == MusicSourceKind.Default ? 0 : 1;
        await PlatesInAsync(Sounds, now);
        while (true)
        {
            var (reply, index) = await AskAsync(new(Sounds.Length, 1, _plateLit) { CanGoBack = true, Moved = i => { _plateLit = i; Hear(i < 2); } });
            if (reply == Reply.Back) Hear(now < 2);
            else if (!await SetSoundAsync(index, now)) continue;
            await PlatesOutAsync();
            return reply != Reply.Back;
        }
    }

    private void Hear(bool music)
    {
        if (_music is null || _music.IsOn == music) return;
        if (music) _music.Play();
        else _music.Pause();
    }

    private static bool PlaysOwn(IMusicPlayer music, MusicPlace place)
    {
        var source = MusicPlaces.Resolve(music.SourceFor(place), music.Library);
        return source.Kind is MusicSourceKind.AllTracks or MusicSourceKind.Shuffle
            || source.Kind == MusicSourceKind.Tracks && music.Library.Any(track => source.Tracks.Contains(track.DocumentId));
    }

    private async Task<bool> SetSoundAsync(int choice, int was)
    {
        if (choice == 1 && _music is not null && (was != 1 || _music.Library.Count == 0))
        {
            if (_music.Library.Count == 0)
            {
                var files = IPlatformApplication.Current?.Services.GetService<IDocumentPicker>();
                try { if (files is not null && await files.PickManyAsync() is { Count: > 0 } picked) _music.Add(picked); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    // The question stays: another answer needs no file.
                    AppLog.Error("setup", "The music files could not be picked", error);
                    MenuSounds.Play(MenuSound.Error);
                    Say(error is NoPickerException ? NoFiles : "Those couldn't be opened. Try again?");
                    return false;
                }
                if (_music.Library.Count == 0) return false;
            }
            // A place that already plays the player's own tracks keeps the ones chosen for it.
            if (!PlaysOwn(_music, MusicPlace.Menus)) _music.SetSource(MusicPlace.Menus, MusicSource.AllTracks);
            if (!PlaysOwn(_music, MusicPlace.Home)) _music.SetSource(MusicPlace.Home, MusicSource.Default);
        }
        // Everywhere: a place still set to the player's own files would not play what was just chosen.
        if (choice == 0 && was != 0 && _music is not null)
            foreach (var place in Enum.GetValues<MusicPlace>()) _music.SetSource(place, MusicSource.Default);
        _music?.SetAutostart(choice < 2);
        Hear(choice < 2);
        var sounds = choice < 3;
        if (MenuSounds.IsOn != sounds) MenuSounds.IsOn = sounds;
        AppLog.Info("setup", $"Player picked {Sounds[choice]}");
        return true;
    }

    private async Task<bool> EndAsync()
    {
        await RebuildHomeAsync();
        Say("All set. This is your Home. Have fun!");
        await StageAsync(shelf: true);
        if (Fingers) await MoveAsync(260, v => _top = v);
        if ((await AskAsync(new(0, 0, 0) { CanGoBack = true })).Reply != Reply.Back) return true;
        if (Fingers) await MoveAsync(200, v => _top = 1 - v);
        return false;
    }

    /// <summary>The page itself shows, and the box becomes its places.</summary>
    private async Task ArriveAsync()
    {
        Measure();
        await MoveAsync(200, v => _real = v);
        MenuSounds.Play(MenuSound.OpenGame);
        await MoveAsync(430, v => _split = v);
        _home.HoldPlaces(false);
        await MoveAsync(260, v => _gone = v, eased: false);
        _home.LandOnShelf();
        MenuSounds.Play(MenuSound.Cursor);
    }
}
