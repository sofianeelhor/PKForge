using Microsoft.Maui.Controls.Shapes;
using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The console home: a horizontal shelf of game cartridges, a first-run wizard when
/// nothing is linked, and a bottom hint bar. Landscape composition for the AYN Thor.
/// </summary>
public sealed partial class HomePage : ContentPage, IPadHandler
{
    private readonly SavePickerViewModel _viewModel;
    private ScrollView _shelf = null!;
    private HorizontalStackLayout _shelfItems = null!;
    private int _shelfIndex = -1;
    private DsCard[] _cards = [];
    private readonly StatusToast _toast = new();
    private int _zone;       // 0 = game shelf, 1 = the destination cards, 2 = the Achievements button above the shelf
    private int _cardIndex;
    private PokeparkPage? _parkPage;
    private int _parkNavigationPending;

    public HomePage(SavePickerViewModel viewModel)
    {
        _viewModel = viewModel;
        BindingContext = viewModel;
        Title = "PKForge";
        BackgroundColor = UiTokens.Housing;
        NavigationPage.SetHasNavigationBar(this, false);

        // GAMES section: the cartridge shelf (reused), labelled DS-style.
        var gamesLabel = new Label
        {
            Text = "Games", FontFamily = DsChrome.PixelFont, FontSize = UiTokens.TextTitle,
            TextColor = UiTokens.Ink0, VerticalOptions = LayoutOptions.Center,
        };
        var filterCaption = new Label
        {
            FontFamily = DsChrome.PixelFont, FontSize = UiTokens.TextLabel,
            TextColor = UiTokens.Ink0, VerticalOptions = LayoutOptions.Center,
        };
        filterCaption.SetBinding(Label.TextProperty, new Binding("Caption",
            source: _viewModel.Filter, stringFormat: "Filter · {0}"));
        // A menu button (the summary's resting tab), not an outlined pill.
        var filterChip = Kit.Tab("Filter");
        filterChip.Content = filterCaption;
        Kit.SetTab(filterChip, false);
        filterCaption.TextColor = UiTokens.Ink0;
        filterChip.Padding = new Thickness(12, 4);
        filterChip.HorizontalOptions = LayoutOptions.End;
        var filterTap = new TapGestureRecognizer();
        filterTap.Tapped += (_, _) => _ = ShowFilterMenuAsync();
        filterChip.GestureRecognizers.Add(filterTap);
        var headerRow = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)],
            Children = { gamesLabel, BuildAchievementsButton(), filterChip },
        };
        Grid.SetColumn(_achievementsButton, 1);
        Grid.SetColumn(filterChip, 2);
        _shelfItems = new HorizontalStackLayout
        {
            Spacing = 12,
            VerticalOptions = LayoutOptions.Center,
        };
        BindableLayout.SetItemsSource(_shelfItems, _viewModel.Groups);
        BindableLayout.SetItemTemplate(_shelfItems, new DataTemplate(BuildCartridgeTile));
        _shelf = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalOptions = LayoutOptions.Center,
            Content = _shelfItems,
        };
        var shelfArea = new Grid
        {
            RowSpacing = 6,
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            Children = { headerRow, _shelf },
        };
        Grid.SetRow(_shelf, 1);
        BlockNativeFocus(_shelf);
        // A short screen (a 20:9 phone in landscape) leaves the shelf less height than a
        // cartridge: the cartridges get shorter (their third line goes) instead of losing
        // their top and bottom. The Thor has the room, so nothing changes there.
        _shelf.SizeChanged += (_, _) => FitShelfTiles(_shelf.Height);
        // The destinations as PKSM tiles with bundled pixel icons.
        var bank = new DsCard("bank", "Bank") { Tapped = () => _ = PushAsync<BankPage>() };
        var saves = new DsCard("sdcard", "Saves") { Tapped = () => _ = PushSavesAsync() };
        var autopilot = new DsCard("pokedex", "Dex Autopilot") { Tapped = () => _ = OpenAutopilotAsync() };
        var park = new DsCard("park", "Poképark") { Tapped = () => _ = PushParkAsync() };
        var events = new DsCard("events", "Events") { Tapped = () => _ = ShowEventsMenuAsync() };
        var settings = new DsCard("settings", "Settings") { Tapped = () => _ = ShowSettingsAsync() };
        _cards = [bank, saves, autopilot, park, events, settings];
        foreach (var card in _cards) BlockNativeFocus(card);
        var cards = new Grid
        {
            ColumnSpacing = 10,
        };
        for (var i = 0; i < _cards.Length; i++)
        {
            cards.ColumnDefinitions.Add(new(GridLength.Star));
            cards.Add(_cards[i], i);
        }

        var body = new Grid
        {
            Padding = new Thickness(14, 10),
            RowSpacing = 10,
            RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Children = { shelfArea, cards },
        };
        Grid.SetRow(cards, 1);
        var bodyHost = new Grid { Children = { DsChrome.GridBackground(scene: true), body } };

        var footer = DsChrome.Footer(
            ("A", "Open", () => OnPadButton(PadButton.A)),
            // The cartridge identity menu (rename, color, which game): B on the pad, a hold by touch.
            ("B", "Edit game · hold", () =>
            {
                if ((uint)_shelfIndex < (uint)_viewModel.Groups.Count) _ = ShowSaveMenuAsync(_viewModel.Groups[_shelfIndex]);
            }),
            ("L", "Filter", () => _ = ShowFilterMenuAsync()),
            ("Y", "Link", () => _ = ShowLinkMenuAsync()),
            ("X", "File", () => _ = LinkFileAsync()),
            ("+", "Settings", () => _ = ShowSettingsAsync()));


        var root = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            Children = { DsChrome.TitleBar(), DsChrome.StatusStrip("PKForge", "Offline"), bodyHost, footer },
        };
        Grid.SetRow((View)root.Children[1], 1);
        Grid.SetRow(bodyHost, 2);
        Grid.SetRow(footer, 3);

        _hostGrid = new Grid { Children = { root } };
        _hostGrid.Add(_toast);
        Content = _hostGrid;
    }

    // Home's own messages ("HaX mode is ON.", "Archive saved…") pass by as a notice, like on the other pages.
    // Subscribed while Home shows: the view model is a singleton, and a color scheme change builds a
    // new Home, so a subscription made once would keep every old Home alive, toasting unseen.
    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The scan's own report ("5 saves on the shelf…") is not news at every launch: only what
        // the player did is said.
        if (e.PropertyName == nameof(SavePickerViewModel.Status) && !_viewModel.IsBusy) _toast.Show(_viewModel.Status);
    }

    /// <summary>"Could not connect. The file is gone…" under a "Save could not open" title: the reason alone.</summary>
    private static string AfterFirstSentence(string text) =>
        text.IndexOf(". ", StringComparison.Ordinal) is var cut and > 0 && cut + 2 < text.Length ? text[(cut + 2)..] : text;

    private Grid _hostGrid = null!;

    // Static: a color scheme change builds a new Home, and that is not a new launch.
    private static bool _folderSyncedThisLaunch;

    /// <summary>
    /// The shelf's selection is drawn by PKForge (the cyan frame); Android's own focused
    /// state is the grey box that sticks around until the next tap, so it is disabled here.
    /// </summary>
    private static void BlockNativeFocus(View view)
    {
        view.HandlerChanged += (_, _) =>
        {
            if (view.Handler?.PlatformView is Android.Views.View platform)
            {
                platform.Focusable = false;
                platform.FocusableInTouchMode = false;
            }
        };
    }

    /// <summary>
    /// Handles touch on <paramref name="view"/> from the native touch stream: a press released
    /// within the touch slop is a tap, one that rests for the platform long-press timeout is a
    /// long press. Both live here because subscribing to the native stream replaces the
    /// listener a MAUI tap recognizer relies on, so a recognizer on the same view never fires.
    /// A drag that scrolls the shelf cancels the press.
    /// </summary>
    private static void AttachPress(View view, Action onTap, Action onLongPress)
    {
        view.HandlerChanged += (_, _) =>
        {
            if (view.Handler?.PlatformView is not Android.Views.View platform) return;
            var slop = Android.Views.ViewConfiguration.Get(platform.Context!)!.ScaledTouchSlop;
            var timeout = Android.Views.ViewConfiguration.LongPressTimeout;
            var token = 0;
            var pressing = false;
            float downX = 0, downY = 0;
            platform.Touch += (_, e) =>
            {
                var motion = e.Event!;
                switch (motion.ActionMasked)
                {
                    case Android.Views.MotionEventActions.Down:
                        var pressed = ++token;
                        pressing = true;
                        downX = motion.GetX();
                        downY = motion.GetY();
                        view.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(timeout), () =>
                        {
                            if (pressed != token || !pressing) return;
                            pressing = false;
                            platform.PerformHapticFeedback(Android.Views.FeedbackConstants.LongPress);
                            onLongPress();
                        });
                        break;
                    case Android.Views.MotionEventActions.Move:
                        if (Math.Abs(motion.GetX() - downX) > slop || Math.Abs(motion.GetY() - downY) > slop)
                            pressing = false;
                        break;
                    case Android.Views.MotionEventActions.Up:
                        token++;
                        if (pressing) onTap();
                        pressing = false;
                        break;
                    case Android.Views.MotionEventActions.Cancel:
                        token++;
                        pressing = false;
                        break;
                }
                e.Handled = true;
            };
        };
    }

    // Once per launch, not per page: a color scheme change rebuilds Home, and the new page
    // must not scan, welcome or check for updates again.
    private static bool _welcomeShown;
    private static bool _appearedOnce;
    private static bool _scannedOnce;
    private static bool _updateCheckQueued;
    private bool _isAppearing;
    private bool _eventsSubscribed;
    private AvailableAppUpdate? _pendingAuthorizedUpdate;

    /// <summary>The Thor's lower screen is on from launch - the app *is* dual-screen.</summary>
    private SecondScreenClaim? _secondClaim;

    private readonly TaskCompletionSource _appeared = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Done once Home has shown the first time: a widget tap at a cold start waits for it.</summary>
    internal Task Appeared => _appeared.Task;

    /// <summary>
    /// Lets go of the shelf once another Home took this one's place (a color scheme change, or
    /// the app left with B and opened again). The list outlives the page: a closed Home still
    /// building cartridges for it fails in its dead window and leaves the new shelf empty.
    /// </summary>
    internal void Retire()
    {
        try { BindableLayout.SetItemsSource(_shelfItems, null); }
        catch (Exception error) { AppLog.Error("home", "The closed Home's shelf did not clear", error); }
        _shelfTileFits.Clear();
    }

    /// <summary>A short line in Home's toast (a widget's target that is gone, say).</summary>
    internal void Notice(string text) => _toast.Show(text);

    protected override void OnAppearing()
    {
        base.OnAppearing();
        var appearingWatch = System.Diagnostics.Stopwatch.StartNew();
        if (!_appearedOnce) { _appearedOnce = true; PerfTrace.SinceProcessStart("start.home-appearing"); }
        PerfTrace.Since("home", "home.return.appearing");
        PerfTrace.Gc("home.appearing");
        _appeared.TrySetResult();
        MusicMenu.Enter(MusicPlace.Home);
        _isAppearing = true;
        if (!_crashOffered)
        {
            _crashOffered = true;
            _ = OfferCrashReportAsync();
        }
        _ = IPlatformApplication.Current?.Services.GetService<SpritePackDownloader>()?.FetchAddOnsQuietlyAsync();
        // The lower screen shows the shelf's highlighted game while Home is in front.
        _secondClaim ??= IPlatformApplication.Current?.Services.GetService<SecondScreenState>()?.Routes.CreateClaim(SecondScreenOwner.Home);
        _secondClaim?.Activate();
        if (!_eventsSubscribed)
        {
            App.Resumed += OnAppResumed;
            _viewModel.LinkReported += OnLinkReported;
            _viewModel.NoticeRaised += _toast.Show;
            _viewModel.PropertyChanged += OnViewModelChanged;
            _eventsSubscribed = true;
            // The PKForge folder syncs once per launch, then on resume and after data writes:
            // coming back to Home (from the boxes, the Bank, the park) is neither.
            IPlatformApplication.Current?.Services.GetService<PkforgeFolder>()?.Start(syncNow: !_folderSyncedThisLaunch);
            _folderSyncedThisLaunch = true;
            // The achievements wake 5 s later, in the background: Home's first frame never waits for them.
            if (AchievementService.Current is { } achievements)
            {
                AchievementNotices.Attach(achievements);
                achievements.Store.Changed += CountAchievements;
                achievements.Start();
            }
            CountAchievements();
        }
        FocusAchievements(false);
        ClearCardFocus();
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Push(this);
        // Scan once per launch; coming back from the box must not trigger a re-walk.
        if (!_scannedOnce)
        {
            _scannedOnce = true;
            // The shelf's scan goes first, alone. The park's warm-up waits for it and runs on the
            // pool: its service brings the Bank, whose index (one JSON file for every banked
            // Pokémon) is read when first asked for. On the UI thread it held Home's first frame
            // back; beside the scan it slowed the shelf down.
            var services = IPlatformApplication.Current?.Services;
            var scan = _viewModel.RescanCommand.ExecuteAsync(null);
            if (services is not null)
            {
                _parkWarm = scan.ContinueWith(_ =>
                {
                    var parkWatch = System.Diagnostics.Stopwatch.StartNew();
                    if (services.GetService<PokeparkService>() is not { } park) return;
                    PerfTrace.Log("start.park-service-resolve", parkWatch);
                    park.EnsureInitialized();
                    HabitatCatalog.Warm(park.LoadRoster().Select(mon => (mon.Species, mon.Form)));
                    PerfTrace.Log("start.park-warm", parkWatch);
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }
        }
        var host = IPlatformApplication.Current?.Services.GetService<ISecondaryDisplayHost>();
        if (host?.IsAvailable == true)
        {
            try { _ = host.ShowAsync(); }
            catch { }
        }
        if (_parkPage is null) _ = PrebuildParkAsync();

        // Returning from Android's install-unknown-apps screen finishes an update the
        // user already accepted with YES. No second question, no manual Check for update.
        if (_pendingAuthorizedUpdate is { } authorized && AppUpdateService.CanInstallUpdates())
        {
            _pendingAuthorizedUpdate = null;
            Dispatcher.DispatchAsync(async () => await InstallUpdateAsync(authorized));
            return;
        }

        // First run: welcome as the same in-world menu everything else uses, no special panel.
        if (_viewModel.ShowWizard && !_welcomeShown)
        {
            _welcomeShown = true;
            Dispatcher.Dispatch(async () =>
            {
                // First run plays like a Pokémon intro: a professor-style dialogue, then the choices.
                await DialogueBox.ShowSequenceAsync(_hostGrid,
                    "Hello! Welcome to PKForge!",
                    "Here, your Pokémon from every game live together.",
                    "I can edit them, keep them in the Bank, and make sure each one is legal.",
                    "And every change is backed up before it is written.",
                    "Now then... let's find your games!");

                var choice = await PadMenu.ShowAsync(_hostGrid, "Get started", null,
                    new PadOption("Link an emulator", IconPath: "link"),
                    new PadOption("Open a single save file", IconPath: "file"),
                    new PadOption($"Download the sprite pack ({SpritePackDownloader.SizeHint})", IconPath: "download"),
                    new PadOption("Maybe later", IconPath: "close"));
                switch (choice)
                {
                    case "Link an emulator": await ShowLinkMenuAsync(); break;
                    case "Open a single save file": await LinkFileAsync(); break;
                    case var pack when pack?.StartsWith("Download the sprite pack", StringComparison.Ordinal) == true:
                        await DownloadSpritePackAsync();
                        break;
                }
                _viewModel.CompleteSetup();
                await CheckForUpdateAsync(automatic: true);
            });
        }
        else if (!_updateCheckQueued)
        {
            _updateCheckQueued = true;
            Dispatcher.Dispatch(async () => await CheckForUpdateAsync(automatic: true));
        }
        PerfTrace.Log("home.onappearing", appearingWatch);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        MusicMenu.Leave(MusicPlace.Home);
        _isAppearing = false;
        _secondClaim?.Release();
        if (_eventsSubscribed)
        {
            App.Resumed -= OnAppResumed;
            if (AchievementService.Current is { } achievements) achievements.Store.Changed -= CountAchievements;
            _viewModel.LinkReported -= OnLinkReported;
            _viewModel.NoticeRaised -= _toast.Show;
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _eventsSubscribed = false;
        }
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Remove(this);
    }

    private void OnLinkReported(string title, string message) =>
        MainThread.BeginInvokeOnMainThread(() => _ = PadMenu.ShowAsync(_hostGrid, title, message, "OK"));

    /// <summary>Android settings do not trigger MAUI page appearing again; resume does.</summary>
    private void OnAppResumed()
    {
        if (_pendingAuthorizedUpdate is not { } authorized || !AppUpdateService.CanInstallUpdates())
            return;

        _pendingAuthorizedUpdate = null;
        Dispatcher.DispatchAsync(async () => await InstallUpdateAsync(authorized));
    }

    /// <summary>Every button on the home screen, in one place.</summary>
    public bool OnPadButton(PadButton button)
    {
        switch (button)
        {
            case PadButton.Down when _zone == 0: _zone = 1; return FocusCard(0);
            case PadButton.Up when _zone == 1: _zone = 0; ClearCardFocus(); return true;
            case PadButton.Up when _zone == 0: FocusAchievements(true); return true;
            case PadButton.Down when _zone == 2: FocusAchievements(false); return true;
            case PadButton.Left or PadButton.Right or PadButton.Up when _zone == 2: return true;
            case PadButton.A when _zone == 2: _ = ShowAchievementsAsync(); return true;
            // Below the cards: the status line's facts, each leading to its place.
            case PadButton.Left: return _zone == 0 ? MoveShelf(-1) : FocusCard(_cardIndex - 1);
            case PadButton.Right: return _zone == 0 ? MoveShelf(1) : FocusCard(_cardIndex + 1);
            case PadButton.A:
                if (_zone == 1) { _cards[_cardIndex].Tapped?.Invoke(); return true; }
                return OpenShelfSelection();
            case PadButton.L: _ = ShowFilterMenuAsync(); return true;
            // B on a highlighted cartridge: its identity menu (rename, color, set game).
            case PadButton.B when _zone == 0 && _shelfIndex >= 0 && _shelfIndex < _viewModel.Groups.Count:
                _ = ShowSaveMenuAsync(_viewModel.Groups[_shelfIndex]);
                return true;
            case PadButton.X: _ = LinkFileAsync(); return true;
            case PadButton.Y: _ = ShowLinkMenuAsync(); return true;
            case PadButton.R: _ = PushAsync<BackupHistoryPage>(); return true;
            case PadButton.Start: _ = ShowSettingsAsync(); return true;
            default: return false;
        }
    }

    /// <summary>Move the cursor among the Bank/Events/Settings cards (the second focus zone).</summary>
    private bool FocusCard(int index)
    {
        if (_cards.Length == 0) return false;
        _cardIndex = Math.Clamp(index, 0, _cards.Length - 1);
        for (var i = 0; i < _cards.Length; i++) _cards[i].Selected = i == _cardIndex;
        return true;
    }

    private void ClearCardFocus()
    {
        foreach (var card in _cards) card.Selected = false;
    }

    private bool MoveShelf(int delta)
    {
        if (_viewModel.Groups.Count == 0) return false;
        _shelfIndex = Math.Clamp(_shelfIndex < 0 ? 0 : _shelfIndex + delta, 0, _viewModel.Groups.Count - 1);
        var selected = _viewModel.Groups[_shelfIndex];
        for (var i = 0; i < _viewModel.Groups.Count; i++)
            _viewModel.Groups[i].IsSelected = i == _shelfIndex;
        if (_shelfIndex < _shelfItems.Children.Count && _shelfItems.Children[_shelfIndex] is View selectedView)
        {
            var centeredX = Math.Max(0, selectedView.X - Math.Max(0, (_shelf.Width - selectedView.Width) / 2));
            // Smooth scroll for single steps; snap while the pad repeats fast. Overlapping
            // animated scrolls during held navigation made the shelf teleport.
            var snap = Environment.TickCount64 - _lastShelfMoveMs < 200;
            _ = _shelf.ScrollToAsync(centeredX, 0, !snap);
        }
        _lastShelfMoveMs = Environment.TickCount64;
        // The lower screen previews the highlighted game's hero art.
        var state = IPlatformApplication.Current?.Services.GetService<SecondScreenState>();
        if (state is not null) state.PreviewGame = selected.Save;
        return true;
    }

    private long _lastShelfMoveMs;

    private bool OpenShelfSelection()
    {
        if (_shelfIndex < 0 || _shelfIndex >= _viewModel.Groups.Count) return MoveShelf(0);
        _ = OpenCardAsync(_viewModel.Groups[_shelfIndex]);
        return true;
    }

    /// <summary>Narrows the cartridge shelf: every game, one generation, one console,
    /// or plain alphabetical.</summary>
    private async Task ShowFilterMenuAsync()
    {
        // Keys are persisted (see ShelfFilter); the menu text is free to change.
        (string Key, PadOption Option)[] filters =
        [
            ("all", new PadOption("All games", IconPath: "all")),
            ("release", new PadOption("Release order", IconPath: "calendar")),
            ("az", new PadOption("Alphabetical (A-Z)", IconPath: "alpha")),
            ("vanilla", new PadOption("Official games", IconPath: "game")),
            ("hacks", new PadOption("ROM hacks", IconPath: "patch")),
            ("gb", new PadOption("Game Boy & Color (Gen I-II)", IconPath: "platform-gb")),
            ("gbmono", new PadOption("Game Boy (Gen I)", IconPath: "platform-gb")),
            ("gbc", new PadOption("Game Boy Color (Gen II)", IconPath: "platform-gb")),
            ("gba", new PadOption("GBA (Gen III)", IconPath: "platform-gba")),
            ("ds", new PadOption("DS (Gen IV-V)", IconPath: "platform-ds")),
            ("3ds", new PadOption("3DS (Gen VI-VII)", IconPath: "azahar")),
            ("switch", new PadOption("Switch (Gen VII-IX)", IconPath: "eden")),
            ("gen1", new PadOption("Gen I", IconPath: "generation")),
            ("gen2", new PadOption("Gen II", IconPath: "generation")),
            ("gen3", new PadOption("Gen III", IconPath: "generation")),
            ("gen4", new PadOption("Gen IV", IconPath: "generation")),
            ("gen5", new PadOption("Gen V", IconPath: "generation")),
            ("gen6", new PadOption("Gen VI", IconPath: "generation")),
            ("gen7", new PadOption("Gen VII", IconPath: "generation")),
            ("gen8", new PadOption("Gen VIII", IconPath: "generation")),
            ("gen9", new PadOption("Gen IX", IconPath: "generation")),
        ];
        var choice = await PadMenu.ShowAsync(_hostGrid, "Filter games", null, filters.Select(f => f.Option).ToArray());
        if (choice is null) return; // backed out: keep the current filter
        var key = filters.FirstOrDefault(f => f.Option.Label == choice).Key ?? ShelfFilter.Default;
        _viewModel.ApplyFilter(key);
        // Groups were replaced wholesale: re-run selection so a cartridge is highlighted.
        MoveShelf(_shelfIndex);
    }

    /// <summary>A cartridge with one save opens it; a shared cartridge asks which save first.</summary>
    private async Task OpenCardAsync(SaveCard card)
    {
        var save = await ChooseSaveAsync(card, "Which save do you want to open?");
        if (save is not null) await OpenSaveAsync(save);
    }

    /// <summary>Long-press / B: the save's identity menu ("Open save" first); a shared cartridge picks the save first.</summary>
    private async Task ShowSaveMenuAsync(SaveCard card)
    {
        var save = await ChooseSaveAsync(card, "");
        if (save is null) return;
        if (await SaveIdentitySheet.ShowAsync(_hostGrid, _viewModel, save))
            await OpenSaveAsync(save);
    }

    private Task<DetectedSave?> ChooseSaveAsync(SaveCard card, string message) =>
        SavePickerSheet.ChooseFromTileAsync(_hostGrid, card.Saves,
            $"{card.DisplayName} · {card.SaveCount} saves", message);

    /// <summary>
    /// First open of a save whose editions share one format (FireRed/LeafGreen, Ruby/Sapphire,
    /// Diamond/Pearl): the bytes cannot say which cartridge it is, so the player picks once and
    /// the choice sticks (it stays editable from the save's menu). False when they backed out.
    /// </summary>
    private async Task<bool> ChooseEditionOnceAsync(DetectedSave save)
    {
        var store = _viewModel.Identities;
        var current = store.Get(save.DocumentId) ?? new SaveIdentity(save.DocumentId);
        if (_editionDeferred.Contains(save.DocumentId) || save.Guess is not { } guess
            || !SaveIdentityRules.NeedsEditionChoice(guess, current.GameChoiceId))
            return true;

        const string later = "Decide later";
        var editions = SaveIdentityRules.ChoicesFor(guess.Family, guess.Label).Where(c => !c.IsHack).ToArray();
        var options = editions.Select(c => new PadOption(c.Label, IconPath: "game"))
            .Append(new PadOption(later, IconPath: "close")).ToArray();
        // The file's own name ("… Blue Version (USA).sav") puts the cursor on its edition.
        var named = SaveIdentityRules.EditionFromFileName(editions, save.FileName);
        var message = "These versions write the same save file. " +
            "You can change it later by holding the save.";
        if (named >= 0)
            message = $"The file name says {editions[named].Label}. " + message;
        else if (guess.Family == SaveLayoutFamily.RedBlue && SaveIdentityRules.FileNameSaysYellow(save.FileName))
            // A real Yellow save is told by its bytes (its starter Pikachu) and never asks; this
            // one's data has no Yellow marks, so it is read as Red/Blue whatever the name says.
            message = "The file name says Yellow, but this save holds no Yellow data (no starter Pikachu yet), " +
                "so PKForge reads it as Red/Blue. " + message;
        var choice = await PadMenu.ShowAtAsync(_hostGrid, "Which version is this?", message, Math.Max(0, named), options);
        if (choice is null) return false;
        if (choice == later)
        {
            _editionDeferred.Add(save.DocumentId);
            return true;
        }
        store.Set(current with { GameChoiceId = editions.First(c => c.Label == choice).Id });
        return true;
    }

    /// <summary>Saves whose edition the player chose to decide later: not asked again this session.</summary>
    private readonly HashSet<string> _editionDeferred = new(StringComparer.Ordinal);

    /// <summary>Platform folders keep emulator choices together for touch and controller use.</summary>
    private async Task ShowLinkMenuAsync()
    {
        while (true)
        {
            var platform = await PadMenu.ShowAsync(_hostGrid, "Link a storage unit", null,
                new PadOption("Game Boy / Game Boy Color", IconPath: "platform-gb"),
                new PadOption("Game Boy Advance", IconPath: "platform-gba"),
                new PadOption("Nintendo DS", IconPath: "platform-ds"),
                new PadOption("GameCube", IconPath: "platform-gc"),
                new PadOption("Nintendo 3DS", IconPath: "azahar"),
                new PadOption("Nintendo Switch", IconPath: "eden"),
                new PadOption("Single save file", IconPath: "file"));
            if (platform is null) return;
            if (platform == "Single save file") { await LinkFileAsync(); return; }
            var options = platform switch
            {
                "Game Boy / Game Boy Color" => new[]
                {
                    new PadOption("RetroArch", IconPath: "retroarch"),
                    new PadOption("Linkboy", IconPath: "linkboy"),
                    new PadOption("Pizza Boy C (GB/GBC)", IconPath: "pizzaboy"),
                    new PadOption("My OldBoy!", IconPath: "platform-gb"),
                    new PadOption("PokeDaisy", IconPath: "storage"),
                    new PadOption("Afterplay", IconPath: "file"),
                },
                "Game Boy Advance" => new[]
                {
                    new PadOption("RetroArch", IconPath: "retroarch"),
                    new PadOption("Linkboy", IconPath: "linkboy"),
                    new PadOption("Pizza Boy A (GBA)", IconPath: "pizzaboy"),
                    new PadOption("My Boy!", IconPath: "platform-gba"),
                    new PadOption("PokeDaisy", IconPath: "storage"),
                    new PadOption("Afterplay", IconPath: "file"),
                },
                "Nintendo DS" => new[]
                {
                    new PadOption("melonDS", IconPath: "melonds"),
                    new PadOption("DraStic", IconPath: "drastic"),
                    new PadOption("RetroArch", IconPath: "retroarch"),
                    new PadOption("PokeDaisy", IconPath: "storage"),
                    new PadOption("Afterplay", IconPath: "file"),
                },
                "GameCube" => new[] { new PadOption("Dolphin", IconPath: "dolphin") },
                "Nintendo 3DS" => new[]
                {
                    new PadOption("Azahar / Lime3DS", IconPath: "azahar"),
                    new PadOption("Citra MMJ", IconPath: "azahar"),
                },
                _ => new[] { new PadOption("Eden", IconPath: "eden") },
            };
            var choice = await PadMenu.ShowAsync(_hostGrid, platform, null, options);
            if (choice is null) continue;
            var guidance = choice switch
            {
                "Dolphin" => "Save in game and stop emulation before editing Colosseum or XD. Select Dolphin's GC folder, a region folder, or Card A / Card B containing .gci saves. For .raw memory cards, export the game as GCI with Dolphin's Memory Card Manager, or configure that card slot as GCI Folder. After editing, start the game normally; loading an old save state can undo your edits.",
                "DraStic" => "Save in game and close DraStic. Select its backup folder containing .dsv battery saves, or the DraStic data folder. Save states are not supported. Restart the game normally after editing.",
                "Pizza Boy A (GBA)" or "Pizza Boy C (GB/GBC)" => "Save in game and close Pizza Boy. Select the folder containing its battery saves (.sav), not save states. If Android hides the folder, export the battery save in Pizza Boy and link that export. Import the edited export back into Pizza Boy, then restart the game normally.",
                "My Boy!" => "Save in game and close My Boy!. Select its MyBoy folder on internal storage, or its save folder (MyBoy/save by default, or the save path set in My Boy!'s settings) containing .sav battery saves. Save states (.sgm) are not supported. Restart the game normally after editing.",
                "My OldBoy!" => "Save in game and close My OldBoy!. Select its MyOldBoy folder on internal storage, or its save folder (MyOldBoy/save by default, or the save path set in My OldBoy!'s settings) containing .sav battery saves. Save states are not supported. Restart the game normally after editing.",
                "PokeDaisy" => "Save in game and close PokeDaisy. Select the save folder you chose in its setup (its own folder, or the RetroArch or mGBA folder it shares) containing .sav or .srm saves. Restart the game normally after editing.",
                "Afterplay" => "In Afterplay, export the game's in-game save (not a save state) to your storage, then pick that file here. After editing, import it back into Afterplay and restart the game normally.",
                "Azahar / Lime3DS" => "Save in game and close the emulator. Select the user folder you chose in its setup (the one containing sdmc); sdmc, Nintendo 3DS or a folder above the user folder also work. Restart the game normally after editing.",
                "Citra MMJ" => "Save in game and close Citra MMJ. In the file picker open the Citra MMJ entry (or Android/data/org.citra.emu/files) and select citra-emu, or /citra-emu on older Android. Restart the game normally after editing.",
                "Eden" => "Save in game and close the emulator. Select its files root containing the emulated storage. Restart the game normally after editing.",
                "melonDS" => "Save in game and close melonDS. Select the folder containing your .sav battery saves: next to your ROMs by default, or the save folder set in melonDS's settings. Save states are not supported. Restart the game normally after editing.",
                _ => "Save in game and close the emulator. Select its saves folder (or the folder containing your battery saves). Save states are not supported. Restart the game normally after editing.",
            };
            var proceed = await PadMenu.ShowAsync(_hostGrid, $"Link {choice}",
                guidance + " If Android hides the folder, export the save and use Open a save file.",
                choice == "Afterplay" ? new PadOption("Choose file", IconPath: "file") : new PadOption("Choose folder", IconPath: "folder"),
                new PadOption("Back", IconPath: "back"));
            if (proceed == "Choose file") { await LinkFileAsync(); return; }
            if (proceed != "Choose folder") continue;
            switch (choice)
            {
                case "RetroArch": await _viewModel.AddRetroArchCommand.ExecuteAsync(null); break;
                case "melonDS": await _viewModel.AddMelonDsCommand.ExecuteAsync(null); break;
                case "Linkboy": await _viewModel.AddLinkboyCommand.ExecuteAsync(null); break;
                case "Azahar / Lime3DS": await _viewModel.AddAzaharCommand.ExecuteAsync(null); break;
                case "Citra MMJ": await _viewModel.AddCitraMmjCommand.ExecuteAsync(null); break;
                case "Eden": await _viewModel.AddEdenCommand.ExecuteAsync(null); break;
                case "Dolphin": await _viewModel.AddDolphinCommand.ExecuteAsync(null); break;
                case "DraStic": await _viewModel.AddDraSticCommand.ExecuteAsync(null); break;
                case "Pizza Boy A (GBA)": await _viewModel.AddPizzaBoyGbaCommand.ExecuteAsync(null); break;
                case "Pizza Boy C (GB/GBC)": await _viewModel.AddPizzaBoyGbcCommand.ExecuteAsync(null); break;
                case "My Boy!": await _viewModel.AddMyBoyCommand.ExecuteAsync(null); break;
                case "My OldBoy!": await _viewModel.AddMyOldBoyCommand.ExecuteAsync(null); break;
                case "PokeDaisy": await _viewModel.AddPokeDaisyCommand.ExecuteAsync(null); break;
            }
            return;
        }
    }

    // ── Settings ────────────────────────────────────────────────────────────
    // Five sections instead of one long list with a "Misc" drawer. A section stays open
    // while the player flips its switches (each row shows its state), B goes back up to the
    // sections, and only a row that leaves this screen (a folder picker, another page)
    // closes the menus behind it.

    private const string GamesSection = "Games and folders";
    private const string LookSection = "Look and feel";
    private const string WidgetsSection = "Home-screen widgets";
    private const string EditingSection = "Editing and safety";
    private const string HelpSection = "Help and about";

    private async Task ShowSettingsAsync()
    {
        var at = 0;
        while (true)
        {
            var hidden = _viewModel.HiddenSaves.Count;
            PadOption[] sections =
            [
                // One short line each: a row is narrow, and a line that scrolls is a line nobody reads.
                new(GamesSection, IconPath: "link", Detail: hidden > 0
                    ? $"Emulators, files, {hidden} hidden {(hidden == 1 ? "save" : "saves")}"
                    : "Emulators, files, rescan"),
                new(LookSection, IconPath: "palette", Detail: "Colors, animations, music, cries"),
                // Its own row, one press from Home: the widgets live outside PKForge, so nothing inside points at them.
                new(WidgetsSection, IconPath: "park", Detail: "Living park, Pokéwalker, partner, egg"),
                new(EditingSection, IconPath: "history", Detail: "Restore points and modes"),
                new(HelpSection, IconPath: "info", Detail: "About, updates, logs"),
                new("Quit PKForge", IconPath: "quit"),
            ];
            var choice = await PadMenu.ShowAtAsync(_hostGrid, "Settings", null, at, sections);
            if (choice is null) return;
            at = Math.Max(0, Array.FindIndex(sections, section => section.Label == choice));
            var stay = choice switch
            {
                GamesSection => await ShowGamesSettingsAsync(),
                LookSection => await ShowLookSettingsAsync(),
                WidgetsSection => await StayAsync(() => WidgetMenu.ShowAsync(_hostGrid, HomeWidgetTab.Pokepark)),
                EditingSection => await ShowEditingSettingsAsync(),
                HelpSection => await ShowHelpSettingsAsync(),
                _ => await QuitAsync(),
            };
            if (!stay) return;
        }
    }

    private async Task<bool> QuitAsync()
    {
        if (await PadMenu.ConfirmAsync(_hostGrid, "Quit PKForge?", null, "Quit"))
            Microsoft.Maui.Controls.Application.Current?.Quit();
        return true;
    }

    /// <summary>One section's menu. Each row's action says whether the menus stay up (a switch,
    /// a popup) or close because the row leads somewhere else. True: back to the sections.</summary>
    private async Task<bool> ShowSectionAsync(string title, Func<(PadOption Option, Func<Task<bool>> Run)[]> rows)
    {
        var at = 0;
        while (true)
        {
            var current = rows();
            var choice = await PadMenu.ShowAtAsync(_hostGrid, title, null, at, [.. current.Select(row => row.Option)]);
            if (choice is null) return true;
            at = Math.Max(0, Array.FindIndex(current, row => row.Option.Label == choice));
            if (!await current[at].Run()) return false;
        }
    }

    private static async Task<bool> StayAsync(Func<Task> action) { await action(); return true; }
    private static Func<Task<bool>> Stay(Func<Task> action) => async () => { await action(); return true; };
    private static Func<Task<bool>> Leave(Func<Task> action) => async () => { await action(); return false; };

    private Task<bool> ShowGamesSettingsAsync() => ShowSectionAsync(GamesSection, () =>
    {
        var hidden = _viewModel.HiddenSaves.Count;
        var rows = new List<(PadOption, Func<Task<bool>>)>
        {
            (new("Link an emulator", IconPath: "link"), Leave(ShowLinkMenuAsync)),
            (new("Manage linked storage", IconPath: "sdcard"), Stay(ShowManageLinkedStorageAsync)),
            (new("Open a save file", IconPath: "file"), Leave(LinkFileAsync)),
        };
        if (hidden > 0)
            rows.Add((new($"Hidden saves ({hidden})", IconPath: "show"), Stay(ShowHiddenSavesAsync)));
        var relink = AppDataTransfer.ToRelink.Count;
        if (relink > 0)
            rows.Insert(1, (new($"Folders to link again ({relink})", IconPath: "unlink"), Stay(ShowFoldersToRelinkAsync)));
        rows.Add(PkforgeFolderRow());
        rows.Add((new("Rescan games", IconPath: "refresh"), Leave(RescanFromSettingsAsync)));
        rows.Add((new("Scan report", IconPath: "report", Detail: "To send us when a save is missing."), Stay(ShowScanReportAsync)));
        return [.. rows];
    });

    private Task<bool> ShowLookSettingsAsync() => ShowSectionAsync(LookSection, () =>
    [
        (new($"Color scheme: {PKForge.Chrome.ColorTheme.Current.Name}", IconPath: "palette"), ShowColorSchemeAsync),
        (new($"Box background: {BoxBackground.Name(BoxBackground.Style)}", IconPath: "box"), Stay(ShowBoxBackgroundAsync)),
        (new($"Animations: {MotionSetting.Name(MotionSetting.Level)}", IconPath: "gears", Detail: MotionSetting.Describe(MotionSetting.Level)), Stay(CycleMotionAsync)),
        (new($"UI scale: {UiScaleSetting.Name(UiScaleSetting.Percent)}", IconPath: "compact", Detail: UiScaleSetting.Describe(UiScaleSetting.Percent)), Stay(CycleUiScaleAsync)),
        (new(SecondScreenMode.UserOff ? "Second screen: OFF" : "Second screen: ON", IconPath: "compact", Detail: "OFF leaves it free for an emulator."), Stay(ToggleSecondScreenAsync)),
        (new($"Sprite packs (full pack {SpritePackDownloader.SizeHint})", IconPath: "download"), Leave(() => DownloadSpritePackAsync(start: false))),
        (new("Music", IconPath: "music", Detail: "From your own audio files."), Stay(ShowMusicAsync)),
        (new($"Pokémon cries: {CryMenu.Describe(IPlatformApplication.Current!.Services.GetRequiredService<CryService>())}", IconPath: "pokedex"), Stay(() => CryMenu.ShowAsync(_hostGrid, text => _viewModel.Status = text))),
        (new($"Achievement sound: {(GameSound.Achievement.IsOn ? "ON" : "OFF")}", IconPath: "achievements"), Stay(() => ToggleSoundAsync(GameSound.Achievement))),
        (new($"Evolution sound: {(GameSound.Evolution.IsOn ? "ON" : "OFF")}", IconPath: "evolve"), Stay(() => ToggleSoundAsync(GameSound.Evolution))),
        (new("Home-screen widgets", IconPath: "park"), Stay(() => WidgetMenu.ShowAsync(_hostGrid, HomeWidgetTab.Pokepark))),
    ]);

    /// <summary>
    /// A widget or a shortcut asked for a save ("Open last save", the egg widget): Home first, then the
    /// save in the boxes, as a tap on its cartridge does. True once the box page shows it. Saves are
    /// found after the first scan, so a cold start waits for it a few seconds.
    /// </summary>
    public async Task<bool> OpenDocumentFromLinkAsync(string documentId)
    {
        if (Navigation.NavigationStack.Count > 1) await Navigation.PopToRootAsync(false);
        DetectedSave? save = null;
        for (var i = 0; i < 20 && (save = _viewModel.Saves.FirstOrDefault(s => s.DocumentId == documentId)) is null; i++)
            await Task.Delay(300);
        if (save is null)
        {
            await PadMenu.ShowAsync(_hostGrid, "Save not found", "PKForge can't see this save right now. Is its folder still linked?", "OK");
            return false;
        }
        return await OpenSaveAsync(save);
    }

    private Task<bool> ShowEditingSettingsAsync() => ShowSectionAsync(EditingSection, () =>
    {
        var trainerProfiles = IPlatformApplication.Current!.Services.GetRequiredService<TrainerProfileStore>();
        return
        [
            (new("Restore points", IconPath: "history", Detail: "Undo a change to a save."), Leave(() => PushAsync<BackupHistoryPage>())),
            (new(Services.HardcoreMode.IsOn ? "Hardcore mode: ON" : "Hardcore mode: OFF", IconPath: "hardcore", Detail: "No edits, new Pokémon or copies."), Stay(ToggleHardcoreAsync)),
            (new(Services.HaXMode.IsOn ? "HaX mode: ON" : "HaX mode: OFF", IconPath: "hax", Detail: "Allows illegal options."), Stay(ToggleHaXAsync)),
            (new(Services.PokemonHistorySetting.IsOn ? "Pokémon History: ON" : "Pokémon History: OFF", IconPath: "history",
                Detail: "A Pokémon back from an older game regains what it lost there."), Stay(TogglePokemonHistoryAsync)),
            (new(trainerProfiles.UseCurrentTrainerForGeneration ? "Generated Pokémon obey trainer: ON" : "Generated Pokémon obey trainer: OFF", IconPath: "profile",
                Detail: "New Pokémon belong to the open save's trainer."), Stay(() =>
            {
                trainerProfiles.SetUseCurrentTrainerForGeneration(!trainerProfiles.UseCurrentTrainerForGeneration);
                return Task.CompletedTask;
            })),
            (new(trainerProfiles.AddRibbonsToGenerated ? "Generated Pokémon get ribbons: ON" : "Generated Pokémon get ribbons: OFF", IconPath: "ribbons",
                Detail: "An event Pokémon always keeps its own."), Stay(() =>
            {
                trainerProfiles.SetAddRibbonsToGenerated(!trainerProfiles.AddRibbonsToGenerated);
                return Task.CompletedTask;
            })),
            (new($"Generated IVs: {TrainerProfileStore.IvLabel(trainerProfiles.GeneratedIvs)}", IconPath: "stats"), Stay(() =>
            {
                trainerProfiles.SetGeneratedIvs(trainerProfiles.GeneratedIvs switch
                {
                    GeneratedIvMode.Perfect => GeneratedIvMode.Random,
                    GeneratedIvMode.Random => GeneratedIvMode.LegalMinimum,
                    _ => GeneratedIvMode.Perfect,
                });
                return Task.CompletedTask;
            })),
            (new("Export all PKForge data", IconPath: "export", Detail: "One .zip, for another device."), Stay(ExportAllDataAsync)),
            (new("Import PKForge data", IconPath: "import", Detail: "Added to what is here."), Stay(ImportDataAsync)),
        ];
    });

    // ── Moving to another device ────────────────────────────────────────────

    private async Task ExportAllDataAsync()
    {
        try
        {
            var path = await Task.Run(AppDataTransfer.ExportForSharing);
            AppLog.Info("transfer", "Player exported all PKForge data");
            // With a PKForge folder the archive also lands in its Exports/, beside the share sheet.
            if (Mirror is { Folder: not null } mirror)
            {
                var bytes = await File.ReadAllBytesAsync(path);
                await mirror.ExportAsync([new PkFile(System.IO.Path.GetFileName(path), bytes)]);
                _viewModel.Status = $"Archive saved to {mirror.Folder!.DisplayName} › Exports.";
            }
            await Share.Default.RequestAsync(new ShareFileRequest("PKForge data", new ShareFile(path, "application/zip")));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Error("transfer", "Exporting PKForge data failed", error);
            await PadMenu.ShowAsync(_hostGrid, "Export all PKForge data", $"The data could not be packed. {Domain.ErrorText.Plain(error)}", "OK");
        }
    }

    private async Task ImportDataAsync()
    {
        var pick = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Pick a PKForge data .zip" });
        if (pick is null) return;

        var services = IPlatformApplication.Current!.Services;
        var bank = services.GetRequiredService<IBankService>();
        PKForge.Infrastructure.DataArchiveReader? reader = null;
        Stream? file = null;
        try
        {
            (reader, file) = await AppDataTransfer.OpenAsync(pick);
            var archive = reader;
            var preview = await Task.Run(() => PKForge.Infrastructure.DataArchive.Preview(archive, FileSystem.AppDataDirectory, bank, AppDataTransfer.ToRelink));
            var made = preview.Manifest;
            var bankLine = preview.BankDuplicates > 0
                ? $"Bank: {preview.BankNew} Pokémon added, {preview.BankDuplicates} already here skipped"
                : $"Bank: {preview.BankNew} Pokémon added";
            if (preview.BankKeepsLayout && preview.BankNew > 0) bankLine += " (in their boxes, with box names)";
            var message = $"Made by PKForge {made.AppVersion} on {made.CreatedUtc.ToLocalTime():d}.\n\n"
                + "Added to what is here (nothing is overwritten):\n"
                + $"• {bankLine}\n"
                + $"• Restore points: {preview.RestorePointsNew}\n"
                + $"• Poképark photos: {preview.AlbumPhotosNew}\n"
                + $"• Item presets: {preview.ItemPresetsNew}\n"
                + $"• Item Bank items: {preview.ItemBankNew}\n"
                + $"• Pokémon presets: {preview.MonPresetsNew}\n"
                + $"• Save names and colors: {preview.SaveIdentitiesNew}\n"
                + $"• Received gifts: {preview.GiftsNew}\n"
                + $"• Pokémon History: {preview.HistoryNew}\n\n"
                + $"Replaced: {preview.Preferences} settings (themes, modes, trainer profiles, Poképark journal).\n"
                + (preview.ToRelink.Count > 0 ? $"To link again: {string.Join(", ", preview.ToRelink.Select(r => r.DisplayName))}.\n" : "")
                + "\nYour current data is saved to a safety copy first.";
            if (!await PadMenu.ConfirmAsync(_hostGrid, "Import PKForge data?", message, "Import")) return;

            var result = await Task.Run(() =>
            {
                AppDataTransfer.WriteSafetyArchive();
                var restored = PKForge.Infrastructure.DataArchive.Restore(archive, FileSystem.AppDataDirectory, bank,
                    services.GetRequiredService<ISaveIdentityStore>(), services.GetRequiredService<InjectedGiftHistory>(),
                    BankBoxDecor.Names, BankBoxDecor.Wallpapers, services.GetService<PKForge.Infrastructure.ItemBankStore>(),
                    services.GetService<PKForge.Infrastructure.NationalDexStore>(), services.GetService<PKForge.Infrastructure.AchievementStore>());
                AppDataTransfer.ApplyPreferences(archive.Preferences);
                AppDataTransfer.SetToRelink(preview.ToRelink);
                return restored;
            });
            AppLog.Info("transfer", $"Player imported PKForge data: {result}");
            await PadMenu.ShowAsync(_hostGrid, "PKForge data imported",
                $"{result.BankImported} Pokémon added to the Bank, {result.RestorePoints} restore points, {result.AlbumPhotos} photos, {result.ItemPresets} item presets, {result.MonPresets} Pokémon presets, {result.ItemBankItems} Item Bank items.\n\n"
                + (preview.ToRelink.Count > 0 ? "Link your emulator folders again from Settings › Games and folders.\n\n" : "")
                + "Close and reopen PKForge so every setting takes effect.", "OK");
        }
        catch (DataArchiveException refused)
        {
            await PadMenu.ShowAsync(_hostGrid, "Import PKForge data", refused.Message, "OK");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            AppLog.Error("transfer", "Importing PKForge data failed", error);
            await PadMenu.ShowAsync(_hostGrid, "Import PKForge data",
                $"The import stopped. {Domain.ErrorText.Plain(error)}\nA safety copy of your data from before the import is in PKForge's storage.", "OK");
        }
        finally
        {
            reader?.Dispose();
            file?.Dispose();
        }
    }

    private async Task ShowFoldersToRelinkAsync()
    {
        var waiting = AppDataTransfer.ToRelink;
        var names = string.Join("\n", waiting.Select(r => $"• {SaveDescriptions.EmulatorName(r.Kind)} · {r.DisplayName}"));
        var choice = await PadMenu.ShowAsync(_hostGrid, "Folders to link again",
            $"An Android folder permission stays on the device that gave it. Link these again here:\n{names}",
            "Link an emulator", "Forget the list", "Close");
        if (choice == "Link an emulator") await ShowLinkMenuAsync();
        else if (choice == "Forget the list") AppDataTransfer.SetToRelink([]);
    }

    private Task<bool> ShowHelpSettingsAsync() => ShowSectionAsync(HelpSection, () =>
    [
        (new("About PKForge", IconPath: "info"), Stay(() => AboutPopup.ShowAsync(_hostGrid))),
        (new("Check for update", IconPath: "update"), Stay(() => CheckForUpdateAsync(automatic: false))),
        (new("Share logs", IconPath: "export", Detail: "To send us after a problem."), Leave(ShareLogsAsync)),
    ]);

    private Task CycleMotionAsync()
    {
        MotionSetting.Level = (MotionLevel)(((int)MotionSetting.Level + 1) % 3);
        // The row itself now reads the new level: no notice repeats it.
        AppLog.Info("motion", $"Player set animations to {MotionSetting.Name(MotionSetting.Level)}");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Auto, 90, 100, 115, 130 and round again. The painted screens follow at once; the
    /// menus are laid out at Android's density, read when PKForge starts.
    /// </summary>
    private Task CycleUiScaleAsync()
    {
        var choices = UiScaleSetting.Choices;
        UiScaleSetting.Percent = choices[(Array.IndexOf(choices, UiScaleSetting.Percent) + 1) % choices.Length];
        if (Window is { } window) UiScaleSetting.ApplyToPainters(window.Width, window.Height);
        AppLog.Info("scale", $"Player set the UI scale to {UiScaleSetting.Name(UiScaleSetting.Percent)}");
        // The row reads the new scale; only what it cannot show is said: menus wait for a restart.
        if (UiScaleSetting.LayoutFactor != UiScaleSetting.AppliedLayoutFactor)
            _viewModel.Status = "Menus change size when PKForge starts again.";
        return Task.CompletedTask;
    }

    private async Task RescanFromSettingsAsync()
    {
        if (_viewModel.IsBusy && !_viewModel.ReleaseIfStuck())
        {
            await PadMenu.ShowAsync(_hostGrid, "Still busy",
                $"PKForge is busy with {_viewModel.BusyWith}. If it stays stuck, close and reopen PKForge.", "OK");
            return;
        }
        // Called directly: the command refuses to start while an older run it owns is still pending.
        await _viewModel.RescanAsync();
    }

    private async Task ShowScanReportAsync()
    {
        var action = await PadMenu.ShowAsync(_hostGrid, "Scan report", _viewModel.ScanReport, "Copy report", "Close");
        if (action != "Copy report") return;
        await Clipboard.Default.SetTextAsync(_viewModel.ScanReport);
        _viewModel.Status = "Scan report copied.";
    }

    /// <summary>Turning it on plays it once: the player hears what they chose.</summary>
    private static Task ToggleSoundAsync(GameSound sound)
    {
        sound.IsOn = !sound.IsOn;
        _ = sound.PlayAsync();
        return Task.CompletedTask;
    }

    private async Task ToggleSecondScreenAsync()
    {
        var turnOff = !SecondScreenMode.UserOff;
        SecondScreenMode.SetUserOff(turnOff);
        var host = IPlatformApplication.Current?.Services.GetService<ISecondaryDisplayHost>();
        try
        {
            if (turnOff) { if (host is not null) await host.DismissAsync(); }
            else if (host?.IsAvailable == true) await host.ShowAsync();
        }
        catch (InvalidOperationException error)
        {
            AppLog.Warn("second", $"Toggling the lower screen: {error.Message}");
        }
        AppLog.Info("second", turnOff ? "Player turned the second screen off" : "Player turned the second screen on");
        // The row reads ON or OFF; only a second screen that is not there is worth saying.
        if (!turnOff && host?.IsAvailable != true) _viewModel.Status = "No second display found. It is used as soon as one is.";
    }

    private async Task TogglePokemonHistoryAsync()
    {
        if (Services.PokemonHistorySetting.IsOn)
        {
            Services.PokemonHistorySetting.Set(false);
            _viewModel.Status = "What it remembered is kept.";
            return;
        }
        var on = await PadMenu.ConfirmAsync(_hostGrid, "Turn on Pokémon History?",
            "An older game can't hold everything a Pokémon has, like a Hidden Ability or ribbons. " +
            "With Pokémon History on, the Pokémon gets it all back when it returns, " +
            "and keeps the levels, moves and EVs it gained.",
            "Turn on");
        if (on) Services.PokemonHistorySetting.Set(true);
    }

    private async Task ToggleHaXAsync()
    {
        if (Services.HaXMode.IsOn)
        {
            Services.HaXMode.Set(false);
            return;
        }
        var on = await PadMenu.ConfirmAsync(_hostGrid, "Turn on HaX mode?",
            "You can give a Pokémon anything, like any Ability. " +
            "It will show as illegal.", "Turn on");
        if (on) Services.HaXMode.Set(true);
    }

    private async Task ToggleHardcoreAsync()
    {
        if (Services.HardcoreMode.IsOn)
        {
            Services.HardcoreMode.Set(false);
            return;
        }
        if (await PadMenu.ConfirmAsync(_hostGrid, "Turn on hardcore mode?", Services.HardcoreMode.SettingExplanation, "Turn on"))
            Services.HardcoreMode.Set(true);
    }

    /// <summary>Hidden saves, one row each; picking one puts it back on the shelf.</summary>
    private async Task ShowHiddenSavesAsync()
    {
        while (_viewModel.HiddenSaves is { Count: > 0 } hidden)
        {
            var copies = hidden.Count(s => s.IsCopy);
            var save = await SavePickerSheet.ChooseFromTileAsync(_hostGrid, hidden, "Hidden saves",
                copies == 0
                    ? "Pick a save to show it again."
                    : $"Pick a save to show it again. {copies} of these {(copies == 1 ? "is a backup copy" : "are backup copies")} found in a backup or hidden folder.",
                allowSingle: true);
            if (save is null) return;
            var current = _viewModel.Identities.Get(save.DocumentId) ?? new SaveIdentity(save.DocumentId);
            // A backup copy the player shows stays shown: the next scan must not set it aside again.
            _viewModel.Identities.Set(current with { Hidden = false, KeepShown = save.IsCopy });
        }
    }

    private static string IconFor(EmulatorKind kind) => kind switch
    {
        EmulatorKind.RetroArch => "retroarch",
        EmulatorKind.MelonDS => "melonds",
        EmulatorKind.Linkboy => "linkboy",
        EmulatorKind.Azahar or EmulatorKind.CitraMmj => "azahar",
        EmulatorKind.Eden => "eden",
        EmulatorKind.Dolphin => "dolphin",
        EmulatorKind.DraStic => "drastic",
        EmulatorKind.PizzaBoyGba or EmulatorKind.PizzaBoyGbc => "pizzaboy",
        EmulatorKind.LinkedFile => "file",
        EmulatorKind.MyBoy => "platform-gba",
        EmulatorKind.MyOldBoy => "platform-gb",
        _ => "storage",
    };

    private async Task ShowManageLinkedStorageAsync()
    {
        var roots = IPlatformApplication.Current!.Services.GetRequiredService<IWatchedRootStore>().GetRoots();
        if (roots.Count == 0)
        {
            _viewModel.Status = "No linked storage units.";
            return;
        }

        var options = roots
            .Select(root => new PadOption(root.Kind == EmulatorKind.LinkedFile
                ? $"Forget linked file · {root.DisplayName}"
                : $"Unlink {SaveDescriptions.EmulatorName(root.Kind)} · {root.DisplayName}", IconPath: IconFor(root.Kind)))
            .Append(new PadOption("Unlink all storage units", IconPath: "unlink"))
            .Append(new PadOption("Cancel", IconPath: "close"))
            .ToArray();
        var choice = await PadMenu.ShowAsync(_hostGrid, "Linked storage", "Your files stay on the device.", options);
        if (choice is null or "Cancel") return;

        var store = IPlatformApplication.Current!.Services.GetRequiredService<IWatchedRootStore>();
        if (choice == "Unlink all storage units")
        {
            var confirmedAll = await PadMenu.ConfirmAsync(_hostGrid, "Unlink all storage?",
                "Your files stay on the device.", "Unlink all");
            if (!confirmedAll) return;
            foreach (var root in roots)
                store.RemoveRoot(root);
            _viewModel.Status = "All storage unlinked.";
        }
        else
        {
            var index = Array.FindIndex(options, option => option.Label == choice);
            if (index < 0 || index >= roots.Count) return;
            var root = roots[index];
            var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Unlink storage?",
                $"{SaveDescriptions.EmulatorName(root.Kind)} · {root.DisplayName}. Your files stay on the device.", "Unlink");
            if (!confirmed) return;
            store.RemoveRoot(root);
            _viewModel.Status = $"{SaveDescriptions.EmulatorName(root.Kind)} unlinked.";
        }

        await _viewModel.RescanCommand.ExecuteAsync(null);
    }

    /// <summary>Release checks: automatic failures stay quiet, manual failures explain themselves.</summary>
    private async Task CheckForUpdateAsync(bool automatic)
    {
        var service = IPlatformApplication.Current?.Services.GetService<AppUpdateService>();
        if (service is null) return;

        AppUpdateCheck check;
        try
        {
            check = await service.CheckAsync();
        }
        catch (Exception error)
        {
            Android.Util.Log.Warn("PKForgeUpdate", $"Automatic update check failed: {error}");
            if (!automatic)
                _viewModel.Status = $"Update check failed. {Domain.ErrorText.Plain(error)}";
            return;
        }

        if (check.Update is not { } update || !check.IsAvailable)
        {
            if (!automatic)
                await DialogueBox.ShowSequenceAsync(_hostGrid, check.Message);
            return;
        }
        if (automatic && !service.ShouldPromptAutomatically(update))
            return;
        if (automatic && !_isAppearing)
            return;

        var choice = await DialogueChoiceBox.ShowAsync(_hostGrid,
            $"PKForge {update.Version} is available. Update now?",
            "YES", "NO", "DON'T REMIND ME");
        switch (choice)
        {
            case "YES":
                await InstallUpdateAsync(update);
                break;
            case "NO":
                _viewModel.Status = $"Version {update.Version} will be offered again next launch.";
                break;
            case "DON'T REMIND ME":
                service.DontRemindMe(update);
                _viewModel.Status = $"Version {update.Version} is skipped.";
                break;
        }
    }

    private async Task InstallUpdateAsync(AvailableAppUpdate update)
    {
        var service = IPlatformApplication.Current!.Services.GetRequiredService<AppUpdateService>();
        var overlay = LoadingOverlay.Show(_hostGrid, "Downloading the update!",
            $"Downloading PKForge {update.Version}. Android will ask you to confirm.");
        AppUpdateInstallResult result;
        try
        {
            result = await service.DownloadAndInstallAsync(update, (done, total) =>
            {
                var percent = total <= 0 ? 0 : (int)Math.Clamp(done * 100 / total, 0, 100);
                overlay.Report(percent, 100);
            }, overlay.Cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            _viewModel.Status = "Update paused. You can start it again from Settings.";
            return;
        }
        catch (Exception error)
        {
            Android.Util.Log.Error("PKForgeUpdate", $"Download/install failed: {error}");
            _viewModel.Status = $"Update failed. {Domain.ErrorText.Plain(error)}";
            var openRelease = await PadMenu.ConfirmAsync(_hostGrid, "Open the release page?",
                "The update could not be installed. You can get it from the GitHub release page.", "Open");
            if (openRelease)
                await Launcher.OpenAsync(update.ReleaseUrl);
            return;
        }
        finally
        {
            overlay.Close();
        }

        switch (result)
        {
            case AppUpdateInstallResult.InstallerOpened:
                _viewModel.Status = "Android is installing the update.";
#if ANDROID
                // Android answers later, through the install receiver; a refusal is shown here.
                void OnFailed(string reason)
                {
                    UpdateInstallReceiver.Failed -= OnFailed;
                    _ = ReportInstallFailureAsync(update, reason);
                }
                UpdateInstallReceiver.Failed += OnFailed;
#endif
                break;
            case AppUpdateInstallResult.ReleasePageOpened:
                _viewModel.Status = "The PKForge release page is open.";
                break;
            case AppUpdateInstallResult.InstallPermissionRequired:
                _pendingAuthorizedUpdate = update;
                var permissionChoice = await DialogueChoiceBox.ShowAsync(_hostGrid,
                    "Allow PKForge to install unknown apps in Android's settings, then check again.",
                    "OPEN SETTINGS", "NOT NOW");
                if (permissionChoice == "OPEN SETTINGS")
                    AppUpdateService.OpenInstallPermissionSettings();
                break;
        }
    }

    private async Task ReportInstallFailureAsync(AvailableAppUpdate update, string reason)
    {
        _viewModel.Status = $"Update failed: {reason}";
        var openRelease = await PadMenu.ConfirmAsync(_hostGrid, "Open the release page?",
            $"Android did not install the update ({reason}). You can get it from the GitHub release page.", "Open");
        if (openRelease)
            await Launcher.OpenAsync(update.ReleaseUrl);
    }

    private Task ShowMusicAsync() => MusicMenu.ShowAsync(_hostGrid, text => _viewModel.Status = text);

    /// <summary>How each PC box shows its game wallpaper.</summary>
    private async Task ShowBoxBackgroundAsync()
    {
        var styles = Enum.GetValues<PKForge.Chrome.StoragePaint.WallpaperStyle>();
        var picked = await PadMenu.ShowAsync(_hostGrid, "Box background", null,
            [
                new PadOption(BoxBackground.Name(PKForge.Chrome.StoragePaint.WallpaperStyle.Blue), Detail: "The wallpaper in the color scheme's tones."),
                new PadOption(BoxBackground.Name(PKForge.Chrome.StoragePaint.WallpaperStyle.Veiled), Detail: "The wallpaper, tinted."),
                new PadOption(BoxBackground.Name(PKForge.Chrome.StoragePaint.WallpaperStyle.Duotone), Detail: "The wallpaper in two tones."),
                new PadOption(BoxBackground.Name(PKForge.Chrome.StoragePaint.WallpaperStyle.Horizon), Detail: "The wallpaper, fading to the top."),
            ]);
        foreach (var style in styles.Where(style => BoxBackground.Name(style) == picked))
        {
            BoxBackground.Set(style);
        }
    }

    /// <summary>The color scheme picker; a new scheme rebuilds Home and the lower screen in its colors.
    /// True (stay in the menus) only when nothing changed: a new scheme replaced this page, and a
    /// menu shown again on it would hold the pad without being seen.</summary>
    private async Task<bool> ShowColorSchemeAsync()
    {
        var theme = await ThemePicker.ShowAsync(_hostGrid);
        if (theme is null || theme.Id == PKForge.Chrome.ColorTheme.Current.Id || !RewardGate.IsUnlocked(theme)) return true;
        ColorThemeSetting.Set(theme);
        AppLog.Info("theme", $"Player picked the {theme.Id} color scheme");
        if (Application.Current is App app) await app.ReloadForThemeAsync();
        return false;
    }

    /// <summary>Maintenance actions: the sprite pack, the rescan, and the scan report.</summary>
    /// <summary>
    /// Zips the logs, crash reports, device details and scan report, then opens the share
    /// sheet. Nothing is sent anywhere unless the player picks where it goes.
    /// </summary>
    private async Task ShareLogsAsync()
    {
        try
        {
            var archive = await Task.Run(() => AppLog.BuildShareArchive(new Dictionary<string, string>
            {
                ["scan-report.txt"] = _viewModel.ScanReport,
            }));
            AppLog.MarkCrashesSeen();
            await Share.Default.RequestAsync(new ShareFileRequest("PKForge logs", new ShareFile(archive, "application/zip")));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Error("logs", "Sharing the logs failed", error);
            await PadMenu.ShowAsync(_hostGrid, "Share logs", $"The logs could not be packed. {Domain.ErrorText.Plain(error)}", "OK");
        }
    }

    private static bool _crashOffered;

    /// <summary>After a crash, offers the report once on the next launch.</summary>
    private async Task OfferCrashReportAsync()
    {
        if (AppLog.UnseenCrashes().Count == 0) return;
        var choice = await PadMenu.ShowAsync(_hostGrid, "PKForge closed unexpectedly",
            "Share the crash report? It holds the error, your recent activity, file names and device model, never your save data.",
            "Share report", "Not now");
        AppLog.MarkCrashesSeen();
        if (choice == "Share report") await ShareLogsAsync();
    }

    /// <summary>
    /// The sprite packs screen: every pack with its own sprites, size and state. From the welcome
    /// (the player already said "download") the main pack starts at once; from Settings the
    /// screen opens first and A starts the pack under the cursor.
    /// </summary>
    private async Task DownloadSpritePackAsync(bool start = true)
    {
        var downloader = IPlatformApplication.Current?.Services.GetService<SpritePackDownloader>();
        if (downloader is null) return;
        await SpritePackScreen.ShowAsync(_hostGrid, downloader, text => _viewModel.Status = text, download: start);
    }

    private async Task LinkFileAsync()
    {
        await _viewModel.LinkFileCommand.ExecuteAsync(null);
        if (_viewModel.OpenedSave)
        {
            await PushAsync<BoxBrowserPage>();
            // The file is now linked: put its cartridge on the shelf for the way back.
            _ = _viewModel.RescanCommand.ExecuteAsync(null);
        }
        else if (_viewModel.Status.StartsWith("Could not", StringComparison.Ordinal))
            await PadMenu.ShowAsync(_hostGrid, "Save could not open", AfterFirstSentence(_viewModel.Status), "OK");
    }

    /// <summary>
    /// A game as an actual cartridge: fixed uniform size, dark contact strip on top,
    /// and the game art as the cart's label sticker (era-colored plastic behind it).
    /// </summary>
    private const double TilePadding = 8;
    private const double CartridgeTileHeight = 166;
    private const double TileInnerWidth = 128;

    /// <summary>Keeps a tile's fit callback alive as long as the tile (the list holds it weakly).</summary>
    private static readonly BindableProperty ShelfFitProperty = BindableProperty.CreateAttached("ShelfFit", typeof(Action), typeof(HomePage), null);

    /// <summary>The shelf's tile height when the screen is too short for a whole cartridge; 0 when it fits.</summary>
    private double _shelfShortBy;
    private readonly List<WeakReference<Action>> _shelfTileFits = [];

    private void FitShelfTiles(double room)
    {
        var shortBy = room > 0 && room < CartridgeTileHeight ? Math.Min(CartridgeTileHeight - room, 70) : 0;
        if (Math.Abs(shortBy - _shelfShortBy) < 0.5) return;
        _shelfShortBy = shortBy;
        _shelfTileFits.RemoveAll(fit => !fit.TryGetTarget(out _));
        foreach (var fit in _shelfTileFits)
            if (fit.TryGetTarget(out var apply)) apply();
    }

    private View BuildCartridgeTile()
    {
        const double cartWidth = 76;
        const double cartHeight = 84;

        var contactStrip = new BoxView { HeightRequest = 9, Color = UiTokens.MaroonDeep };

        var gameMark = new GameCartridgeMark();
        gameMark.SetBinding(GameCartridgeMark.GenerationProperty, nameof(DetectedSave.Generation));

        // Use the real game label art whenever we bundle it. The identity mark remains a
        // deliberate, consistent fallback for homebrew, hacks, and unknown saves.
        var gameArt = new Image
        {
            Aspect = Aspect.AspectFit,
            IsVisible = false,
            Margin = new Thickness(3),
        };
        gameArt.BindingContextChanged += async (_, _) =>
        {
            if (gameArt.BindingContext is not SaveCard group) return;
            gameArt.IsVisible = false;
            gameMark.IsVisible = true;
            // Box art follows the game, never the custom name; unnamed hacks keep the mark.
            var path = await GameArt.GetIconAsync(group.Save);
            // A recycled template may have moved on while package I/O was in flight.
            if (!ReferenceEquals(gameArt.BindingContext, group)) return;
            gameArt.Source = path;
            gameArt.IsVisible = path is not null;
            gameMark.IsVisible = path is null;
        };
        var sticker = new Border
        {
            BackgroundColor = UiTokens.ShellPress,
            Stroke = UiTokens.Outline,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            Margin = new Thickness(7, 5, 7, 7),
            Content = new Grid { Children = { gameMark, gameArt } },
        };

        var cartLayout = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            Children = { contactStrip, sticker },
        };
        Grid.SetRow(sticker, 1);

        var cartBody = new Border
        {
            WidthRequest = cartWidth,
            HeightRequest = cartHeight,
            StrokeThickness = 1.5,
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            HorizontalOptions = LayoutOptions.Center,
            Padding = 0,
            Content = cartLayout,
        };
        // The plastic is the player's chosen color, else the console era's.
        cartBody.SetBinding(BackgroundColorProperty, new Binding(".", converter: CartColor));
        cartBody.SetBinding(Border.StrokeProperty, new Binding(".", converter: CartEdge));

        // Several saves of one game read as a stack of physical carts: up to two plain
        // carts in the same plastic sit askew behind the labelled one (max 3 layers).
        Border StackedCart(double rotation, double dx, double dy, string visibleWhen)
        {
            var back = new Border
            {
                WidthRequest = cartWidth,
                HeightRequest = cartHeight,
                StrokeThickness = 1.5,
                StrokeShape = new RoundRectangle { CornerRadius = 7 },
                HorizontalOptions = LayoutOptions.Center,
                Padding = 0,
                Rotation = rotation,
                TranslationX = dx,
                TranslationY = dy,
                InputTransparent = true,
                Content = new BoxView { HeightRequest = 9, Color = UiTokens.MaroonDeep, VerticalOptions = LayoutOptions.Start },
            };
            back.SetBinding(BackgroundColorProperty, new Binding(".", converter: CartColor));
            back.SetBinding(Border.StrokeProperty, new Binding(".", converter: CartEdge));
            back.SetBinding(IsVisibleProperty, visibleWhen);
            return back;
        }

        var backFar = StackedCart(-9, -13, 0, nameof(SaveCard.HasManySaves));
        var backNear = StackedCart(8, 13, -1, nameof(SaveCard.HasSeveralSaves));
        var iconHost = new Grid
        {
            WidthRequest = TileInnerWidth,
            HeightRequest = cartHeight,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                backFar,
                backNear,
                cartBody,
            },
        };

        // Every line gets the tile's full inner width so long names end in an ellipsis
        // instead of being clipped on both sides of a centred run.
        Label ShelfLine(double size, Color color, bool bold = false) => new()
        {
            TextColor = color,
            FontSize = size,
            FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1,
            WidthRequest = TileInnerWidth,
            // The pixel font's first glyph overhangs its advance; keep it off the clip edge.
            Padding = new Thickness(3, 0),
        };

        var name = ShelfLine(UiTokens.TextLabel, UiTokens.Ink0);
        name.FontFamily = DsChrome.PixelFont;
        name.SetBinding(Label.TextProperty, nameof(SaveCard.ShelfTitle));

        var trainer = ShelfLine(UiTokens.TextSmall, UiTokens.Ink1);
        trainer.SetBinding(Label.TextProperty, nameof(SaveCard.TrainerLine));

        // Emulator · folder · date: what tells two saves of one game apart at a glance.
        var detail = ShelfLine(12, UiTokens.InkSoft);
        detail.SetBinding(Label.TextProperty, nameof(SaveCard.DetailLine));

        // Every tile is exactly the same size: the shelf must read as a row of carts.
        // A stack also carries a solid "×N" plate on the free right of the carts, fully
        // inside the tile so it never clips.
        var countLabel = new Label
        {
            TextColor = UiTokens.OnVoid,
            FontSize = UiTokens.TextSmall,
            FontAttributes = FontAttributes.Bold,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };
        countLabel.SetBinding(Label.TextProperty, nameof(SaveCard.CountBadge));
        var countBadge = new Border
        {
            BackgroundColor = UiTokens.MaroonDeep,
            Stroke = UiTokens.Outline,
            StrokeThickness = 1.5,
            StrokeShape = new RoundRectangle { CornerRadius = 3 },
            HeightRequest = 22,
            MinimumWidthRequest = 30,
            Padding = new Thickness(5, 0),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, 2),
            InputTransparent = true,
            Content = countLabel,
        };
        countBadge.SetBinding(IsVisibleProperty, nameof(SaveCard.HasSeveralSaves));
        iconHost.Children.Add(countBadge);

        var card = Kit.DevicePanel(new VerticalStackLayout
        {
            Spacing = 3,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { iconHost, name, trainer, detail },
        }, padding: TilePadding);
        card.WidthRequest = TileInnerWidth + 2 * TilePadding;
        card.HeightRequest = CartridgeTileHeight;
        // Shorter tiles on a short screen: the detail line (about 18) goes first, then the carts get lower.
        void Fit()
        {
            var shortBy = _shelfShortBy;
            detail.IsVisible = shortBy <= 0;
            var carts = shortBy <= 0 ? cartHeight : Math.Max(40, cartHeight - Math.Max(0, shortBy - 18));
            cartBody.HeightRequest = carts;
            backFar.HeightRequest = carts;
            backNear.HeightRequest = carts;
            iconHost.HeightRequest = carts;
            card.HeightRequest = CartridgeTileHeight - shortBy;
        }
        Action fit = Fit;
        card.SetValue(ShelfFitProperty, fit);
        _shelfTileFits.Add(new WeakReference<Action>(fit));
        if (_shelfShortBy > 0) Fit();

        card.Triggers.Add(new DataTrigger(typeof(Border))
        {
            Binding = new Binding(nameof(SaveCard.IsSelected)),
            Value = true,
            Setters =
            {
                // The selected look: cobalt body, pale 2 dp edge - not a cyan glow ring.
                new Setter { Property = Border.BackgroundProperty, Value = new SolidColorBrush(UiTokens.SelectFill) },
                new Setter { Property = Border.StrokeProperty, Value = UiTokens.Ink0.WithAlpha(0.85f) },
            },
        });
        void Select(SaveCard group)
        {
            _shelfIndex = _viewModel.Groups.IndexOf(group);
            for (var i = 0; i < _viewModel.Groups.Count; i++)
                _viewModel.Groups[i].IsSelected = i == _shelfIndex;
        }

        // A tap opens the save; a long press (held ~0.5 s) opens its identity menu instead.
        AttachPress(card,
            () =>
            {
                if (card.BindingContext is not SaveCard group) return;
                Select(group);
                _ = OpenCardAsync(group);
            },
            () =>
            {
                if (card.BindingContext is not SaveCard group) return;
                Select(group);
                _ = ShowSaveMenuAsync(group);
            });
        BlockNativeFocus(card);
        return card;
    }

    /// <summary>The Living Dex Autopilot over every save on the shelf and the Bank.</summary>
    private async Task OpenAutopilotAsync()
    {
        var services = IPlatformApplication.Current?.Services;
        var boxes = services?.GetService<BoxBrowserViewModel>();
        var data = services?.GetService<IGameDataService>();
        var sprites = services?.GetService<ISpriteService>();
        if (boxes is null || data is null || sprites is null) return;
        await LivingDexAutopilotPage.ShowAsync(_hostGrid, boxes, data, sprites);
        // Pokémon moved between games: the shelf's counts and the open save follow.
        _viewModel.Status = boxes.Status;
    }

    /// <summary>The events shelf: community collections here, wondercards inside the game.</summary>
    private async Task ShowEventsMenuAsync()
    {
        var choice = await PadMenu.ShowAsync(_hostGrid, "Event database", null,
            new PadOption($"Community boxes ({Services.CommunityBoxService.RepoTitle})", IconPath: "community",
                Detail: "Event Pokémon to download into your Bank."),
            new PadOption("Wonder cards", IconPath: "events", Detail: "Inside each game, in Save data."));
        switch (choice)
        {
            case var boxes when boxes?.StartsWith("Community boxes", StringComparison.Ordinal) == true:
                await CollectionCenter.ShowAsync(_hostGrid);
                break;
            case "Wonder cards":
                await PadMenu.ShowAsync(_hostGrid, "Wonder cards",
                    "Open a game, press Y for Save data, then choose Gift gallery.", "OK");
                break;
        }
    }

    private static readonly IValueConverter CartColor = new FuncConverter(card =>
        card is SaveCard c ? SaveColors.For(c.ColorKey, c.Generation) : Kit.EraColor(0));
    private static readonly IValueConverter CartEdge = new FuncConverter(card =>
        (card is SaveCard c ? SaveColors.For(c.ColorKey, c.Generation) : Kit.EraColor(0)).AddLuminosity(-0.15f));

    private sealed class FuncConverter(Func<object?, Color> convert) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => convert(value);
        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>Opens <paramref name="save"/> in the boxes; true only when this call opened it.</summary>
    private async Task<bool> OpenSaveAsync(DetectedSave save)
    {
        if (!await ChooseEditionOnceAsync(save)) return false;
        // The pick re-resolves the save: open the version that carries the chosen edition.
        save = _viewModel.Saves.FirstOrDefault(s => s.DocumentId == save.DocumentId) ?? save;
        if (save.RequiresExtraCare)
        {
            var confirmed = await PadMenu.ConfirmAsync(_hostGrid,
                "Emulated console storage",
                $"Close {save.Emulator} before you edit {save.GameLabel}.",
                "Connect");
            if (!confirmed) return false;
        }

        PerfTrace.Mark("open");
        PerfTrace.Mark("open.settle");
        PerfTrace.Mark("open.total");
        await _viewModel.OpenAsync(save);
        PerfTrace.Since("open.total", "open.session", close: false);
        if (_viewModel.OpenedSave)
        {
            // PreviewGame stays: Home's claim is released while the box is in front, and
            // coming back shows the game just left instead of blank branding.
            await PushAsync<BoxBrowserPage>();
            PerfTrace.Since("open.total", "open.pushed");
            return true;
        }
        if (_viewModel.Status.StartsWith("Could not", StringComparison.Ordinal))
            await PadMenu.ShowAsync(_hostGrid, "Save could not open", AfterFirstSentence(_viewModel.Status), "OK");
        return false;
    }

    private async Task PushAsync<TPage>() where TPage : Page
    {
        var services = IPlatformApplication.Current?.Services
            ?? throw new InvalidOperationException("MAUI services are unavailable.");
        PerfTrace.Mark("nav");
        PerfTrace.Mark("nav.settle");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var page = services.GetRequiredService<TPage>();
        PerfTrace.Log($"nav.resolve[{typeof(TPage).Name}]", watch);
        await Navigation.PushAsync(page);
        PerfTrace.Log($"nav.pushed[{typeof(TPage).Name}]", watch);
    }

    /// <summary>The Saves section. Opening a save from it comes back here first, so the
    /// box browser sits on top of Home as it always does.</summary>
    private async Task PushSavesAsync()
    {
        var services = IPlatformApplication.Current?.Services
            ?? throw new InvalidOperationException("MAUI services are unavailable.");
        var page = services.GetRequiredService<SaveLibraryPage>();
        page.OpenSave = OpenSaveAsync;
        page.OpenRestorePoints = async save =>
        {
            // The list is the open save's own: its snapshots are there, under their filter. Only
            // when this pick opened it: never the restore points of the save opened before.
            if (await OpenSaveAsync(save)) await PushAsync<BackupHistoryPage>();
        };
        await Navigation.PushAsync(page);
    }

    private bool _parkPrebuildQueued;

    /// <summary>The launch's park warm-up (after the scan): the page is prebuilt after it, so
    /// the UI thread never waits on the Bank's index being read.</summary>
    private static Task _parkWarm = Task.CompletedTask;

    /// <summary>
    /// The park's page takes a moment to build on the UI thread, so it is built ahead, for an
    /// instant first visit. It waits for the shelf's scan and the park's warm-up (the launch's own
    /// work goes first) and is built only while Home is in front, never under another screen's first frames.
    /// </summary>
    private async Task PrebuildParkAsync()
    {
        if (_parkPrebuildQueued) return;
        _parkPrebuildQueued = true;
        try
        {
            await Task.Delay(250);
            for (var waited = 0; _viewModel.IsBusy && waited < 10_000; waited += 100)
                await Task.Delay(100);
            try { await _parkWarm; }
            catch (Exception) { /* a failed warm-up only means the page warms itself */ }
            if (_parkPage is not null || !_isAppearing) return;
            var parkWatch = System.Diagnostics.Stopwatch.StartNew();
            _parkPage = IPlatformApplication.Current?.Services.GetService<PokeparkPage>();
            PerfTrace.Log("start.park-page-build", parkWatch);
        }
        finally
        {
            _parkPrebuildQueued = false;
        }
    }

    private async Task PushParkAsync()
    {
        if (Interlocked.Exchange(ref _parkNavigationPending, 1) != 0) return;
        try
        {
            var services = IPlatformApplication.Current?.Services
                ?? throw new InvalidOperationException("MAUI services are unavailable.");
            _parkPage ??= services.GetRequiredService<PokeparkPage>();
            await Navigation.PushAsync(_parkPage);
        }
        finally
        {
            Volatile.Write(ref _parkNavigationPending, 0);
        }
    }
}

internal static class ViewBuilderExtensions
{
    public static T Also<T>(this T view, Action<T> configure) where T : View
    {
        configure(view);
        return view;
    }
}
