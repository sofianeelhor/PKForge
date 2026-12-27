using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// Home: the shelf of games and the buttons to every place. This file is the handheld's page;
/// HomePage.Touch.cs is the one for fingers.
/// </summary>
public sealed partial class HomePage : ContentPage, ISystemBackHandler
{
    private readonly SavePickerViewModel _viewModel;
    private ScrollView _shelf = null!;
    private HorizontalStackLayout _shelfItems = null!;
    private int _shelfIndex = -1;
    private Label _shelfCount = null!;
    private ShelfArrow _shelfLeft = null!;
    private ShelfArrow _shelfRight = null!;
    private DsCard[] _cards = [];
    /// <summary>What the lower screen shows for each card.</summary>
    private static readonly string[] CardTitles = [HomeTitleView.Bank, HomeTitleView.Saves, HomeTitleView.Dex, HomeTitleView.Park, HomeTitleView.Events, HomeTitleView.Settings];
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
        filterTap.Tapped += (_, _) => ShowFilterMenuAsync().Observe("home", ReportError);
        filterChip.GestureRecognizers.Add(filterTap);
        // Where the cursor is among the games, and how many there are.
        _shelfCount = new Label
        {
            FontFamily = DsChrome.PixelFont, FontSize = UiTokens.TextTitle,
            TextColor = UiTokens.InkSoft, VerticalOptions = LayoutOptions.Center,
        };
        var gamesTitle = new HorizontalStackLayout { Spacing = 12, VerticalOptions = LayoutOptions.Center, Children = { gamesLabel, _shelfCount } };
        // − opens the filter: its key sits on the button instead of in the legend.
        var filterKey = Kit.GlyphKey("-", () => ShowFilterMenuAsync().Observe("home", ReportError));
        var pointsKey = Kit.GlyphKey("R", () => PushRestorePointsAsync().Observe("home", ReportError));
        var pointsChip = Kit.Tab("Restore points");
        pointsChip.Content = new Label
        {
            Text = "Restore points", FontFamily = DsChrome.PixelFont, FontSize = filterCaption.FontSize,
            TextColor = UiTokens.Ink0, VerticalOptions = LayoutOptions.Center,
        };
        Kit.SetTab(pointsChip, false);
        pointsChip.Padding = new Thickness(12, 4);
        var pointsTap = new TapGestureRecognizer();
        pointsTap.Tapped += (_, _) => PushRestorePointsAsync().Observe("home", ReportError);
        pointsChip.GestureRecognizers.Add(pointsTap);
        var headerRow = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)],
            Children = { gamesTitle, BuildAchievementsButton(), _achievementsNews, filterKey, filterChip, pointsKey, pointsChip },
        };
        Grid.SetColumn(pointsKey, 4);
        Grid.SetColumn(pointsChip, 5);
        Grid.SetColumn(_achievementsButton, 1);
        Grid.SetColumn(_achievementsNews, 1);
        Grid.SetColumn(filterKey, 2);
        Grid.SetColumn(filterChip, 3);
        _shelfItems = new HorizontalStackLayout
        {
            Spacing = 12,
            VerticalOptions = LayoutOptions.Center,
        };
        if (!TouchMode.On) BindableLayout.SetItemsSource(_shelfItems, _viewModel.Groups);
        BindableLayout.SetItemTemplate(_shelfItems, new DataTemplate(BuildCartridgeTile));
        _shelf = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalOptions = LayoutOptions.Center,
            Content = _shelfItems,
        };
        // More games past an edge: an arrow there, a tap on it scrolls that way.
        // They sit in the screen's side margins, so the area reaches into them: a touch outside
        // its parent never arrives.
        _shelfLeft = new ShelfArrow(-1) { HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(1, 0, 0, 0) };
        _shelfRight = new ShelfArrow(1) { HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 2, 0) };
        headerRow.Margin = new Thickness(14, 0);
        _shelf.Margin = new Thickness(14, 0);
        _shelfLeft.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => PageShelf(-1)) });
        _shelfRight.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => PageShelf(1)) });
        var shelfArea = new Grid
        {
            RowSpacing = 6,
            Margin = new Thickness(-14, 0),
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            Children = { headerRow, _shelf, _shelfLeft, _shelfRight },
        };
        (_shelfArea, _headerRow) = (shelfArea, headerRow);
        Grid.SetRow(_shelf, 1);
        Grid.SetRow(_shelfLeft, 1);
        Grid.SetRow(_shelfRight, 1);
        _shelf.Scrolled += (_, _) => { _lastPressMs = Environment.TickCount64; UpdateShelfEdges(); };
        BlockNativeFocus(_shelf);
        // A short screen (a 20:9 phone in landscape) leaves the shelf less height than a
        // cartridge: the cartridges get shorter (their third line goes) instead of losing
        // their top and bottom. The Thor has the room, so nothing changes there.
        // Measured on the area, not on the shelf: the shelf is as tall as its tiles, so once shortened they never grew back.
        void FitTiles() => FitShelfTiles(shelfArea.Height - headerRow.Height - shelfArea.RowSpacing);
        shelfArea.SizeChanged += (_, _) => FitTiles();
        headerRow.SizeChanged += (_, _) => FitTiles();
        _shelf.SizeChanged += (_, _) => CenterShelf();
        _viewModel.Groups.CollectionChanged += OnShelfChanged;
        // The destinations as PKSM tiles with bundled pixel icons.
        var bank = new DsCard("bank", "Bank") { Tapped = () => PushAsync<BankPage>().Observe("home", ReportError) };
        var saves = new DsCard("sdcard", "Saves") { Tapped = () => PushSavesAsync().Observe("home", ReportError) };
        var autopilot = new DsCard("pokedex", "Dex Autopilot") { Tapped = () => OpenAutopilotAsync().Observe("home", ReportError) };
        var park = new DsCard("park", "Poképark") { Tapped = () => PushParkAsync().Observe("home", ReportError) };
        var events = new DsCard("events", "Mystery Gift") { Tapped = () => OpenGiftsAsync().Observe("home", ReportError) };
        var settings = new DsCard("settings", "Settings") { Tapped = () => ShowSettingsAsync().Observe("home", ReportError) };
        settings.ShowKey("+");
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
        _placesRow = cards;
        var bodyHost = new Grid { Children = { DsChrome.GridBackground(scene: true), body } };

        var footer = DsChrome.Footer(
            ("A", "Open", () => OnPadButton(PadButton.A)),
            // The cartridge's card: X on the pad, a hold by touch.
            ("X", "Card", () =>
            {
                if ((uint)_shelfIndex < (uint)_viewModel.Groups.Count) ShowGameCardAsync(_viewModel.Groups[_shelfIndex]).Observe("home", ReportError);
            }),
            // − (Filter), R (Restore points) and + (Settings) show their key on the button they open.
            ("Y", "Add games", () => ShowLinkMenuAsync().Observe("home", ReportError)));


        var root = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            Children = { DsChrome.TitleBar(), DsChrome.StatusStripWithClock("PKForge"), bodyHost, footer },
        };
        Grid.SetRow((View)root.Children[1], 1);
        Grid.SetRow(bodyHost, 2);
        Grid.SetRow(footer, 3);

        _padHome = root;
        _hostGrid = new Grid { Children = { root } };
        _hostGrid.Add(_toast);
        Content = _hostGrid;
        Dress();
    }

    // Home's own messages ("HaX mode is ON.", "Archive saved…") pass by as a notice, like on the other pages.
    // Subscribed while Home shows: the view model is a singleton, and a color scheme change builds a
    // new Home, so a subscription made once would keep every old Home alive, toasting unseen.
    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The scan's own report ("5 saves on the shelf…") is not news at every launch: only what
        // the player did is said.
        if (e.PropertyName == nameof(SavePickerViewModel.Status) && !_viewModel.IsBusy) _toast.Show(_viewModel.Status);
        if (e.PropertyName == nameof(SavePickerViewModel.IsBusy)) RedrawTouch();
    }

    private void OnShelfChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
    {
        CenterShelf();
        UpdateShelfCount();
        FollowSelection();
        RedrawTouch();
    }

    /// <summary>What a button asked for stopped on an error: said at once, not left to look like a dead button.</summary>
    private void ReportError(Exception error) => _toast.Show(Domain.ErrorText.Plain(error), NoticeTone.Problem);

    /// <summary>"Could not open this save. The file is gone…" under a "This save won't open" title: the reason alone.</summary>
    private static string AfterFirstSentence(string text) =>
        text.IndexOf(". ", StringComparison.Ordinal) is var cut and > 0 && cut + 2 < text.Length ? text[(cut + 2)..] : text;

    private Grid _hostGrid = null!;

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
    /// <param name="onPress">The finger is on it (true), or not any more: what answers before the tap does.</param>
    private static void AttachPress(View view, Action<bool> onPress, Action onTap, Action onLongPress)
    {
        view.HandlerChanged += (_, _) =>
        {
            if (view.Handler?.PlatformView is not Android.Views.View platform) return;
            var slop = Android.Views.ViewConfiguration.Get(platform.Context!)!.ScaledTouchSlop;
            var timeout = Android.Views.ViewConfiguration.LongPressTimeout;
            var token = 0;
            var pressing = false;
            var finger = -1;
            float downX = 0, downY = 0;
            void LetGo()
            {
                if (pressing) onPress(false);
                pressing = false;
            }
            void Lift()
            {
                token++;
                finger = -1;
                var tapped = pressing;
                LetGo();
                if (tapped) TouchGuard.Run("HomePage.Tap", onTap);
            }
            platform.Touch += (_, e) =>
            {
                var motion = e.Event!;
                switch (motion.ActionMasked)
                {
                    case Android.Views.MotionEventActions.Down:
                        var pressed = ++token;
                        pressing = true;
                        finger = motion.GetPointerId(0);
                        downX = motion.GetX();
                        downY = motion.GetY();
                        onPress(true);
                        view.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(timeout), () =>
                        {
                            if (pressed != token || !pressing) return;
                            LetGo();
                            platform.PerformHapticFeedback(Android.Views.FeedbackConstants.LongPress);
                            TouchGuard.Run("HomePage.Hold", onLongPress);
                        });
                        break;
                    case Android.Views.MotionEventActions.Move:
                        if (motion.FindPointerIndex(finger) is >= 0 and var at
                            && (Math.Abs(motion.GetX(at) - downX) > slop || Math.Abs(motion.GetY(at) - downY) > slop))
                            LetGo();
                        break;
                    // The first finger's touch ends with it, whatever a second one does.
                    case Android.Views.MotionEventActions.PointerUp when motion.GetPointerId(motion.ActionIndex) == finger:
                    case Android.Views.MotionEventActions.Up when motion.GetPointerId(0) == finger:
                        Lift();
                        break;
                    case Android.Views.MotionEventActions.Cancel:
                        token++;
                        finger = -1;
                        LetGo();
                        break;
                }
                e.Handled = true;
            };
        };
    }

    // Once per launch, not per page: a color scheme change rebuilds Home, and the new page
    // must not scan, welcome or check for updates again.
    private static bool _appearedOnce;
    private static bool _scannedOnce;
    private static bool _updateCheckQueued;
    private bool _isAppearing;
    private bool _eventsSubscribed;
    private AvailableAppUpdate? _pendingAuthorizedUpdate;

    /// <summary>The lower screen is on from launch.</summary>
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
        _viewModel.Groups.CollectionChanged -= OnShelfChanged;
        try { BindableLayout.SetItemsSource(_shelfItems, null); }
        catch (Exception error) { AppLog.Error("home", "The closed Home's shelf did not clear", error); }
        _shelfTileFits.Clear();
        FreeTouch();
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
        var setup = SetupWizard.Wanted;
        if (!setup) _crashOffer = OfferCrashOnceAsync();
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
            // The PKForge folder syncs once per launch (after the first scan, below), then on resume and
            // after data writes: coming back to Home (from the boxes, the Bank, the park) is neither.
            IPlatformApplication.Current?.Services.GetService<PkforgeFolder>()?.Start();
            // The achievements wake 5 s later, in the background: Home's first frame never waits for them.
            if (AchievementService.Current is { } achievements)
            {
                AchievementNotices.Attach(achievements);
                achievements.Store.Changed += CountAchievements;
                achievements.Start();
            }
            HomeNews.Changed += OnNewsChanged;
            WakeTouch();
            CountAchievements();
        }
        else RefreshNews();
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
                // The folder's sync reads the Bank and asks the same storage as the scan: after it too,
                // unless a linked folder doesn't answer.
                _ = Task.WhenAny(scan, Task.Delay(TimeSpan.FromSeconds(30))).ContinueWith(_ => services.GetService<PkforgeFolder>()?.RequestSync(TimeSpan.Zero),
                    CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                _parkWarm = scan.ContinueWith(_ =>
                {
                    WarmFirstSave();
                    var parkWatch = System.Diagnostics.Stopwatch.StartNew();
                    if (services.GetService<PokeparkService>() is not { } park) return;
                    PerfTrace.Log("start.park-service-resolve", parkWatch);
                    park.EnsureInitialized();
                    HabitatCatalog.Warm(park.LoadRoster().Select(mon => (mon.Species, mon.Form)));
                    PerfTrace.Log("start.park-warm", parkWatch);
                    GameArt.SweepOldCopies();
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }
        }
        // Until the setup is over nothing else asks anything.
        if (setup) setup = SetupWizard.Meet(this);
        var host = IPlatformApplication.Current?.Services.GetService<ISecondaryDisplayHost>();
        if (host is AndroidSecondaryDisplayHost { IsAvailable: true } lower) lower.ShowSoon();
        if (_parkPage is null) _ = PrebuildParkAsync();

        // Returning from Android's install-unknown-apps screen finishes an update the
        // user already accepted with YES. No second question, no manual Check for update.
        if (_pendingAuthorizedUpdate is { } authorized && AppUpdateService.CanInstallUpdates())
        {
            _pendingAuthorizedUpdate = null;
            Dispatcher.DispatchAsync(async () => await InstallUpdateAsync(authorized));
            return;
        }

        if (!setup && !_updateCheckQueued)
        {
            _updateCheckQueued = true;
            Dispatcher.Dispatch(async () =>
            {
                // Nobody awaits this: an escaping exception would close the app.
                try
                {
                    await CheckForUpdateAsync(automatic: true);
                }
                catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Error("update", "The update could not be offered", error); }
            });
        }
        PerfTrace.Log("home.onappearing", appearingWatch);
    }

    // ── With buttons or by touch ────────────────────────────────────────────

    private static string PlayStyleName => TouchMode.On ? "Phone or tablet" : "Handheld";

    /// <summary>"How do you play?", on today's answer, or on what this device looks made for. B changes nothing.</summary>
    private async Task AskPlayStyleAsync()
    {
        if (IPlatformApplication.Current?.Services.GetService<ISpriteService>() is not { } sprites) return;
        var lit = !TouchMode.Asked ? TouchMode.Guess() : TouchMode.On ? PlayStyle.Touch : PlayStyle.Handheld;
        if (await PlayStyleScreen.ShowAsync(_hostGrid, sprites, lit) is not { } style) return;
        AppLog.Info("touch", $"Player set how they play to {style}");
        TouchMode.Choose(style);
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
            HomeNews.Changed -= OnNewsChanged;
            RestTouch();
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
        _lastPressMs = Environment.TickCount64;
        var was = (_zone, _cardIndex, _shelfIndex);
        _padded = true;
        _touchBoard?.Drop();
        var taken = Press(button);
        RedrawTouch();
        // The cursor is where it was: no tick.
        if ((_zone, _cardIndex, _shelfIndex) == was) IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Still();
        return taken;
    }

    /// <summary>
    /// The phone's own Back, in the touch mode: to the shelf first, then out of PKForge, which stays
    /// open behind (an older Android would close Home and build it again).
    /// </summary>
    public bool OnSystemBack()
    {
        if (_zone != 0) return OnPadButton(PadButton.B);
        Platform.CurrentActivity?.MoveTaskToBack(true);
        return true;
    }

    private bool Press(PadButton button)
    {
        // The save under way is the page on screen.
        if (_opening is not null) return true;
        switch (button)
        {
            case PadButton.Down when _zone == 0: _zone = 1; return FocusCard(0);
            case PadButton.Up when _zone == 1: _zone = 0; ClearCardFocus(); return true;
            case PadButton.Up when _zone == 0: FocusAchievements(true); return true;
            case PadButton.Down when _zone == 2: FocusAchievements(false); return true;
            case PadButton.Left or PadButton.Right or PadButton.Up when _zone == 2: return true;
            case PadButton.A when _zone == 2: ShowAchievementsAsync().Observe("home", ReportError); return true;
            // Below the cards: the status line's facts, each leading to its place.
            case PadButton.Left: return _zone == 0 ? MoveShelf(-1) : FocusCard(TouchMode.On ? BesideCard(-1) : _cardIndex - 1);
            case PadButton.Right: return _zone == 0 ? MoveShelf(1) : FocusCard(TouchMode.On ? BesideCard(1) : _cardIndex + 1);
            case PadButton.A:
                if (_zone == 1) { _cards[_cardIndex].Tapped?.Invoke(); return true; }
                return OpenShelfSelection();
            case PadButton.Select: ShowFilterMenuAsync().Observe("home", ReportError); return true;
            // B only ever goes back: to the shelf from the cards or the achievements.
            case PadButton.B when _zone == 1: _zone = 0; ClearCardFocus(); return true;
            case PadButton.B when _zone == 2: FocusAchievements(false); return true;
            // Coming back with a few B too many must not close the app.
            case PadButton.B: return true;
            case PadButton.X when _zone == 0 && _shelfIndex >= 0 && _shelfIndex < _viewModel.Groups.Count:
                ShowGameCardAsync(_viewModel.Groups[_shelfIndex]).Observe("home", ReportError);
                return true;
            case PadButton.Y: ShowLinkMenuAsync().Observe("home", ReportError); return true;
            case PadButton.R: PushRestorePointsAsync().Observe("home", ReportError); return true;
            case PadButton.Start: ShowSettingsAsync().Observe("home", ReportError); return true;
            default: return false;
        }
    }

    /// <summary>Move the cursor among the Bank/Events/Settings cards (the second focus zone).</summary>
    private bool FocusCard(int index)
    {
        if (_cards.Length == 0) return false;
        _cardIndex = Math.Clamp(index, 0, _cards.Length - 1);
        for (var i = 0; i < _cards.Length; i++) _cards[i].Selected = i == _cardIndex;
        ShowTitle(CardTitles[_cardIndex]);
        return true;
    }

    private void ClearCardFocus()
    {
        foreach (var card in _cards) card.Selected = false;
        ShowTitle(_settingsOpen ? HomeTitleView.Settings : null);
    }

    /// <summary>The lower screen's title for the card under the cursor; null: back to the game's.</summary>
    private static void ShowTitle(string? title)
    {
        if (IPlatformApplication.Current?.Services.GetService<SecondScreenState>() is { } state) state.PreviewTitle = title;
    }

    /// <summary>
    /// A shelf narrower than the screen (a filter left few games) sits in its middle. The
    /// scroller stretches the row to its own width, so the games' room is counted from the cards.
    /// </summary>
    private void CenterShelf()
    {
        if (_shelf.Width <= 0) return;
        _shelfItems.TranslationX = Math.Max(0, Math.Floor((_shelf.Width - ShelfRowWidth()) / 2));
        UpdateShelfEdges();
    }

    /// <summary>The games' own width: the scroller stretches the row, so it's counted from the cards.</summary>
    private double ShelfRowWidth()
    {
        var count = _viewModel.Groups.Count;
        return count * (TileInnerWidth + 2 * TilePadding) + Math.Max(0, count - 1) * _shelfItems.Spacing;
    }

    private void UpdateShelfEdges()
    {
        var room = _shelf.Width;
        var x = _shelf.ScrollX;
        _shelfLeft.IsVisible = room > 0 && x > 2;
        _shelfRight.IsVisible = room > 0 && ShelfRowWidth() - x > room + 2;
    }

    /// <summary>A tap on an edge arrow: most of a screen of games that way.</summary>
    private void PageShelf(int direction)
    {
        var max = Math.Max(0, ShelfRowWidth() - _shelf.Width);
        _ = _shelf.ScrollToAsync(Math.Clamp(_shelf.ScrollX + direction * _shelf.Width * 0.8, 0, max), 0, true);
    }

    private void UpdateShelfCount()
    {
        var count = _viewModel.Groups.Count;
        _shelfCount.Text = count == 0 ? "" : (uint)_shelfIndex < (uint)count ? $"{_shelfIndex + 1} / {count}" : $"{count}";
    }

    private bool _following;

    /// <summary>
    /// The shelf was built again after a rename, a color or a choice of game, and its lit cartridge
    /// may stand elsewhere: the keys act on that one. It is lit once the whole shelf is there.
    /// </summary>
    private void FollowSelection()
    {
        if (_following) return;
        _following = true;
        Dispatcher.Dispatch(() =>
        {
            _following = false;
            var at = _viewModel.Groups.ToList().FindIndex(group => group.IsSelected);
            if (at < 0) return;
            // A scan may have found another game there: the lower screen says the lit one.
            var lit = _viewModel.Groups[at].Save;
            if (IPlatformApplication.Current?.Services.GetService<SecondScreenState>() is { PreviewGame: { } shown } state
                && (shown.GameLabel, shown.ArtLabel, shown.CustomArtKey) != (lit.GameLabel, lit.ArtLabel, lit.CustomArtKey)) state.PreviewGame = lit;
            if (at == _shelfIndex) return;
            _shelfIndex = at;
            UpdateShelfCount();
        });
    }

    private bool MoveShelf(int delta)
    {
        if (_viewModel.Groups.Count == 0) return false;
        _shelfIndex = Math.Clamp(_shelfIndex < 0 ? 0 : _shelfIndex + delta, 0, _viewModel.Groups.Count - 1);
        var selected = _viewModel.Groups[_shelfIndex];
        for (var i = 0; i < _viewModel.Groups.Count; i++)
            _viewModel.Groups[i].IsSelected = i == _shelfIndex;
        UpdateShelfCount();
        if (_shelfIndex < _shelfItems.Children.Count && _shelfItems.Children[_shelfIndex] is View selectedView)
        {
            var centeredX = Math.Max(0, selectedView.X - Math.Max(0, (_shelf.Width - selectedView.Width) / 2));
            // Smooth scroll for single steps; snap while the pad repeats fast. Overlapping
            // animated scrolls during held navigation would make the shelf teleport.
            var snap = Environment.TickCount64 - _lastShelfMoveMs < 200;
            _ = _shelf.ScrollToAsync(centeredX, 0, !snap);
        }
        _lastShelfMoveMs = Environment.TickCount64;
        RevealGame();
        // The lower screen previews the highlighted game's hero art.
        var state = IPlatformApplication.Current?.Services.GetService<SecondScreenState>();
        if (state is not null) state.PreviewGame = selected.Save;
        return true;
    }

    private long _lastShelfMoveMs;
    /// <summary>The last time the player did something here, by the pad or by touch.</summary>
    private long _lastPressMs;

    private bool OpenShelfSelection()
    {
        if (_shelfIndex < 0 || _shelfIndex >= _viewModel.Groups.Count) return MoveShelf(0);
        OpenCardAsync(_viewModel.Groups[_shelfIndex]).Observe("home", ReportError);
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
        MoveShelf(0);
    }

    /// <summary>A cartridge with one save opens it; a shared cartridge asks which save first.</summary>
    private async Task OpenCardAsync(SaveCard card)
    {
        var save = await ChooseSaveAsync(card, "Which save do you want to open?");
        if (save is not null) await OpenSaveAsync(save);
    }

    /// <summary>The cartridge's card, on its save played last; L and R turn the shelf's cartridges.</summary>
    private async Task ShowGameCardAsync(SaveCard card)
    {
        var services = IPlatformApplication.Current?.Services;
        if (_cardOpen || services?.GetService<GameCardModel>() is not { } model || services.GetService<ISpriteService>() is not { } sprites) return;
        _cardOpen = true;
        try
        {
            var end = await GameCard.ShowAsync(_hostGrid, sprites, model, card.Save.DocumentId, () => [.. _viewModel.Groups.Select(group => group.Save)]);
            HighlightSave(end.LastSeen);
            if (end.Open is { } save) await OpenSaveAsync(save);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Error("home", "The card could not be shown", error); }
        finally { _cardOpen = false; }
    }

    private bool _cardOpen;

    /// <summary>Puts the shelf's cursor on a save's cartridge; where it was when that one has left Home.</summary>
    private void HighlightSave(string documentId)
    {
        var at = _viewModel.Groups.ToList().FindIndex(group => group.Saves.Any(save => save.DocumentId == documentId));
        if (at >= 0) _shelfIndex = at;
        MoveShelf(0);
    }

    private Task<DetectedSave?> ChooseSaveAsync(SaveCard card, string message) =>
        SavePickerSheet.ChooseFromTileAsync(_hostGrid, card.Saves,
            $"{card.DisplayName} · {card.SaveCount} saves", message);

    /// <summary>
    /// First open of a save whose editions share one format (FireRed/LeafGreen, Ruby/Sapphire,
    /// Diamond/Pearl): the bytes cannot say which cartridge it is, so the player picks once and
    /// the choice sticks (its card can change it). False when they backed out.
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
        var games = await Services.GameIcons.OfAllAsync(editions.Select(c => c.ArtLabel));
        var options = editions.Select((c, i) => new PadOption(c.Label, IconPath: "game", Game: games[i]))
            .Append(new PadOption(later, IconPath: "close")).ToArray();
        // The file's own name ("… Blue Version (USA).sav") puts the cursor on its edition.
        var named = SaveIdentityRules.EditionFromFileName(editions, save.FileName);
        var message = "These versions write the same save file. " +
            "You can change it later on its card.";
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

    /// <summary>
    /// A Battle Revolution file holds up to four trainers, each with boxes of their own. With
    /// several, opening it asks whose, on the one opened last. No go when they backed out.
    /// </summary>
    private async Task<(bool Go, int? Trainer)> ChooseTrainerAsync(string documentId)
    {
        if (IPlatformApplication.Current?.Services is not { } services
            || services.GetService<ISaveFileAccess>() is not { } files
            || services.GetService<ISaveEngine>() is not { } engine)
            return (true, null);
        IReadOnlyList<SaveTrainer> trainers;
        try { trainers = await Task.Run(async () => engine.TrainersIn(await files.ReadAsync(documentId))); }
        catch (Exception error) when (error is not OutOfMemoryException) { return (true, null); } // opening it says what's wrong

        if (trainers.Count == 0) return (true, null);
        var store = _viewModel.Identities;
        var current = store.Get(documentId) ?? new SaveIdentity(documentId);
        int? number = null;
        if (trainers.Count > 1)
        {
            var last = trainers.ToList().FindIndex(trainer => trainer.Number == SaveIdentityRules.TrainerOfChoice(current.GameChoiceId));
            // Two trainers may have the same name: their place tells them apart.
            var options = trainers.Select(trainer => new PadOption($"{trainer.Number}. {trainer.Name}")).ToArray();
            var choice = await PadMenu.ShowAtAsync(_hostGrid, "Which trainer?", "Each one has their own party and boxes.", Math.Max(0, last), options);
            if (choice is null) return (false, null);
            number = trainers[Array.FindIndex(options, option => option.Label == choice)].Number;
        }
        // One trainer needs no choice; a choice whose trainer was erased in the game is dropped.
        var id = number is { } chosen ? SaveIdentityRules.TrainerChoice(chosen).Id : null;
        if (current.GameChoiceId != id) store.Set(current with { GameChoiceId = id });
        return (true, number);
    }

    /// <summary>Saves whose edition the player chose to decide later: not asked again this session.</summary>
    private readonly HashSet<string> _editionDeferred = new(StringComparer.Ordinal);

    /// <summary>Platform folders keep emulator choices together for touch and controller use.</summary>
    private async Task ShowLinkMenuAsync()
    {
        if (TouchMode.On)
        {
            await ShowLinkTouchAsync();
            return;
        }
        while (true)
        {
            var platform = await PadMenu.ShowAsync(_hostGrid, "Add games", null,
                new PadOption("Game Boy / Game Boy Color", IconPath: "platform-gb"),
                new PadOption("Game Boy Advance", IconPath: "platform-gba"),
                new PadOption("Nintendo DS", IconPath: "platform-ds"),
                new PadOption("GameCube / Wii", IconPath: "platform-gc"),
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
                "GameCube / Wii" => new[] { new PadOption("Dolphin", IconPath: "dolphin") },
                "Nintendo 3DS" => new[]
                {
                    new PadOption("Azahar / Lime3DS", IconPath: "azahar"),
                    new PadOption("Citra MMJ", IconPath: "azahar"),
                },
                _ => new[]
                {
                    new PadOption("Eden", IconPath: "eden"),
                    new PadOption("Peanuts Native", IconPath: "storage"),
                },
            };
            var choice = await PadMenu.ShowAsync(_hostGrid, platform, null, options);
            if (choice is null) continue;
            var guidance = choice == "Afterplay"
                ? "Export the game's own save from Afterplay, not a save state, then choose it. After editing, import it back."
                : choice == "Peanuts Native" ? $"Save in the game and close it first.\n\nFolder: {AddGamesPage.FolderOf(choice)}"
                : $"Save in the game and close it first.\n\nFolder: {AddGamesPage.FolderOf(choice)}\n\nAfter editing, start the game normally: loading an old save state would undo your edits.";
            var proceed = await PadMenu.ShowAsync(_hostGrid, $"Link {choice}",
                guidance + (choice is "Afterplay" or "Peanuts Native" ? "" : " If Android hides the folder, export the save and pick it with Single save file."),
                choice == "Afterplay" ? new PadOption("Choose file", IconPath: "file") : new PadOption("Choose folder", IconPath: "folder"),
                new PadOption("Back", IconPath: "back"));
            if (proceed == "Choose file") { await LinkFileAsync(); return; }
            if (proceed != "Choose folder") continue;
            if (SaidBusy()) return;
            switch (choice)
            {
                case "RetroArch": await _viewModel.AddRetroArchCommand.ExecuteAsync(null); break;
                case "melonDS": await _viewModel.AddMelonDsCommand.ExecuteAsync(null); break;
                case "Linkboy": await _viewModel.AddLinkboyCommand.ExecuteAsync(null); break;
                case "Azahar / Lime3DS": await _viewModel.AddAzaharCommand.ExecuteAsync(null); break;
                case "Citra MMJ": await _viewModel.AddCitraMmjCommand.ExecuteAsync(null); break;
                case "Eden": await _viewModel.AddEdenCommand.ExecuteAsync(null); break;
                case "Peanuts Native": await _viewModel.AddPeanutsNativeCommand.ExecuteAsync(null); break;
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
    // A section stays open while the player flips its switches (each row shows its state), B
    // goes back up to the sections, and only a row that leaves this screen (a folder picker,
    // another page) closes the menus behind it.

    private const string GamesSection = "Games and folders";
    private const string LookSection = "Look and feel";
    private const string WidgetsSection = "Home-screen widgets";
    private const string EditingSection = "Editing and safety";
    private const string HelpSection = "Help and about";

    private async Task ShowSettingsAsync()
    {
        // + opens it from anywhere on Home: the lower screen says where the player is all the same.
        ShowTitle(HomeTitleView.Settings);
        _settingsOpen = true;
        try { await SettingsAsync(); }
        finally
        {
            _settingsOpen = false;
            // A new color scheme builds another Home while this one's menus close: the title is its own by then.
            if (_isAppearing) ShowTitle(_zone == 1 ? CardTitles[_cardIndex] : null);
        }
    }

    private bool _settingsOpen;

    private async Task SettingsAsync()
    {
        // The fingers' settings give way to the pad's only when the player goes back to buttons.
        if (TouchMode.On && !await ShowSettingsTouchAsync()) return;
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
                new(WidgetsSection, IconPath: "park", Detail: "Park, Pokéwalker, partner, egg"),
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
                WidgetsSection => await WidgetMenu.ShowAsync(_hostGrid, HomeWidgetTab.Pokepark),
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

    private static Func<Task<bool>> Stay(Func<Task> action) => async () => { await action(); return true; };
    // The menus close at once: a scan or a download goes on without them.
    private Func<Task<bool>> Leave(Func<Task> action) => () => { action().Observe("home", ReportError); return Task.FromResult(false); };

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
        (new($"Style: {(PixelLookSetting.On ? "Pixel" : "Smooth")}", IconPath: "blocks"), Stay(TogglePixelLookAsync)),
        (new($"Animations: {MotionSetting.Name(MotionSetting.Level)}", IconPath: "gears", Detail: MotionSetting.Describe(MotionSetting.Level)), Stay(CycleMotionAsync)),
        (new($"UI scale: {UiScaleSetting.Name(UiScaleSetting.Percent)}", IconPath: "compact", Detail: UiScaleSetting.Describe(UiScaleSetting.Percent)), Stay(CycleUiScaleAsync)),
        (new("How do you play?", IconPath: "platform-gba", Detail: PlayStyleName), Stay(AskPlayStyleAsync)),
        (new(SecondScreenMode.UserOff ? "Second screen: OFF" : "Second screen: ON", IconPath: "compact", Detail: "OFF leaves it free for an emulator."), Stay(ToggleSecondScreenAsync)),
        (new("Sprite packs", IconPath: "download"), Leave(ShowSpritePacksAsync)),
        (new("Music", IconPath: "music", Detail: "PKForge's, or your own files."), Stay(ShowMusicAsync)),
        (new($"Pokémon cries: {CryMenu.Describe(IPlatformApplication.Current!.Services.GetRequiredService<CryService>())}", IconPath: "pokedex"), Stay(() => CryMenu.ShowAsync(_hostGrid, text => _viewModel.Status = text))),
        (new($"Menu sounds: {(MenuSounds.IsOn ? "ON" : "OFF")}", IconPath: "music"), Stay(ToggleMenuSoundsAsync)),
        (new($"Achievement sound: {(GameSound.Achievement.IsOn ? "ON" : "OFF")}", IconPath: "achievements"), Stay(() => ToggleSoundAsync(GameSound.Achievement))),
        (new($"Evolution sound: {(GameSound.Evolution.IsOn ? "ON" : "OFF")}", IconPath: "evolve"), Stay(() => ToggleSoundAsync(GameSound.Evolution))),
        (new("Home-screen widgets", IconPath: "park"), () => WidgetMenu.ShowAsync(_hostGrid, HomeWidgetTab.Pokepark)),
    ]);

    /// <summary>
    /// A widget or a shortcut asked for a save ("Open last save", the egg widget): Home first, then the
    /// save in the boxes, as a tap on its cartridge does. True once the box page shows it. A cold
    /// start waits for the first scan: until then the save is not found, or not to be opened yet.
    /// </summary>
    public async Task<bool> OpenDocumentFromLinkAsync(string documentId)
    {
        if (Navigation.NavigationStack.Count > 1) await Navigation.PopToRootAsync(false);
        for (var waited = 0; _viewModel.IsBusy && !_viewModel.ReleaseIfStuck() && waited < 60_000; waited += 100)
        {
            if (waited == 1000) _toast.Show("Reading your games…", NoticeTone.Info);
            await Task.Delay(100);
        }
        // The player went elsewhere meanwhile.
        if (Navigation.NavigationStack.Count > 1) return false;
        DetectedSave? save = null;
        for (var i = 0; i < 20 && (save = _viewModel.Saves.FirstOrDefault(s => s.DocumentId == documentId)) is null; i++)
            await Task.Delay(300);
        if (save is null)
        {
            await TellNotFoundAsync();
            return false;
        }
        return await OpenSaveAsync(save);
    }

    private Task TellNotFoundAsync() =>
        PadMenu.ShowAsync(_hostGrid, "Save not found", "PKForge can't see this save right now. Is its folder still linked?", "OK");

    private Task<bool> ShowEditingSettingsAsync() => ShowSectionAsync(EditingSection, () =>
    {
        var trainerProfiles = IPlatformApplication.Current!.Services.GetRequiredService<TrainerProfileStore>();
        return
        [
            (new("Restore points", IconPath: "history", Detail: "Undo a change to a save."), Leave(PushRestorePointsAsync)),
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
            await PadMenu.ShowAsync(_hostGrid, "Export all PKForge data", $"The data couldn't be packed. {Domain.ErrorText.Plain(error)}", "OK");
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
            (int Count, string Said)[] came =
            [
                (result.BankImported, $"{result.BankImported} Pokémon added to the Bank"), (result.RestorePoints, Words.Count(result.RestorePoints, "restore point")),
                (result.AlbumPhotos, Words.Count(result.AlbumPhotos, "photo")), (result.ItemPresets, Words.Count(result.ItemPresets, "item preset")),
                (result.MonPresets, Words.Count(result.MonPresets, "Pokémon preset")), (result.ItemBankItems, Words.Count(result.ItemBankItems, "Item Bank item")),
            ];
            var told = string.Join(", ", came.Where(part => part.Count > 0).Select(part => part.Said));
            // Those that aren't counted there are new all the same.
            var others = result.SaveIdentities + result.Gifts + result.History > 0 || result.NationalDexGrew || result.AchievementsGrew;
            await PadMenu.ShowAsync(_hostGrid, "PKForge data imported",
                (told.Length > 0 ? $"{told}.\n\n" : others ? "" : "Nothing new to add.\n\n")
                + (result.BankUnreadable > 0 ? $"{result.BankUnreadable} Pokémon in the archive couldn't be read, so they weren't added.\n\n" : "")
                + (preview.ToRelink.Count > 0 ? $"Link your emulator folders again from Settings, under {(TouchMode.On ? "Games" : "Games and folders")}.\n\n" : "")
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
            BankSpriteChoices.Reload();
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

    /// <summary>
    /// Pixel and smooth in turn. The painted screens follow at once; the borders and buttons of
    /// the menus are built when PKForge starts.
    /// </summary>
    private Task TogglePixelLookAsync()
    {
        PixelLookSetting.On = !PixelLookSetting.On;
        AppLog.Info("look", $"Player set the style to {(PixelLookSetting.On ? "pixel" : "smooth")}");
        _viewModel.Status = "Menus change when PKForge starts again.";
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
        // The shelf stays up meanwhile: what runs is said.
        _toast.Show("Reading your games…", NoticeTone.Info);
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

    private static Task ToggleMenuSoundsAsync()
    {
        MenuSounds.IsOn = !MenuSounds.IsOn;
        return Task.CompletedTask;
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
            _viewModel.Status = "No linked folders.";
            return;
        }

        var options = roots
            .Select(root => new PadOption(root.Kind == EmulatorKind.LinkedFile
                ? $"Forget linked file · {root.DisplayName}"
                : $"Unlink {SaveDescriptions.EmulatorName(root.Kind)} · {root.DisplayName}", IconPath: IconFor(root.Kind)))
            .Append(new PadOption("Unlink all folders", IconPath: "unlink"))
            .Append(new PadOption("Cancel", IconPath: "close"))
            .ToArray();
        var choice = await PadMenu.ShowAsync(_hostGrid, "Linked storage", "Your files stay on the device.", options);
        if (choice is null or "Cancel") return;

        var store = IPlatformApplication.Current!.Services.GetRequiredService<IWatchedRootStore>();
        if (choice == "Unlink all folders")
        {
            var confirmedAll = await PadMenu.ConfirmAsync(_hostGrid, "Unlink all folders?",
                "Your files stay on the device.", "Unlink all");
            if (!confirmedAll) return;
            foreach (var root in roots)
                store.RemoveRoot(root);
            _viewModel.Status = "All folders unlinked.";
        }
        else
        {
            var index = Array.FindIndex(options, option => option.Label == choice);
            if (index < 0 || index >= roots.Count) return;
            var root = roots[index];
            var file = root.Kind == EmulatorKind.LinkedFile;
            var confirmed = await PadMenu.ConfirmAsync(_hostGrid, file ? "Forget this file?" : "Unlink this folder?",
                $"{SaveDescriptions.EmulatorName(root.Kind)} · {root.DisplayName}. Your files stay on the device.", file ? "Forget" : "Unlink");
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
            AppLog.Error("update", "Update check failed", error);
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
                // Put off: the Settings tile keeps saying so until the next launch asks again.
                _updateWaiting = true;
                RefreshNews();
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
        var overlay = LoadingOverlay.Show(_hostGrid, $"Downloading PKForge {update.Version}…",
            "Android will ask you to confirm.");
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
            AppLog.Error("update", "Download or install failed", error);
            _viewModel.Status = $"Update failed. {Domain.ErrorText.Plain(error)}";
            var openRelease = await PadMenu.ConfirmAsync(_hostGrid, "Open the release page?",
                "The update couldn't be installed. You can get it from the GitHub release page.", "Open");
            if (openRelease)
                await OpenReleaseAsync(update.ReleaseUrl);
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
                    _installFailed = null;
                    ReportInstallFailureAsync(update, reason).Observe("home", ReportError);
                }
                if (_installFailed is { } old) UpdateInstallReceiver.Failed -= old;
                UpdateInstallReceiver.Failed += _installFailed = OnFailed;
#endif
                break;
            case AppUpdateInstallResult.ReleasePageOpened:
                _viewModel.Status = "The PKForge release page is open.";
                break;
            case AppUpdateInstallResult.InstallPermissionRequired:
                _pendingAuthorizedUpdate = update;
                var permissionChoice = await DialogueChoiceBox.ShowAsync(_hostGrid,
                    "Allow PKForge to install unknown apps in Android's settings, then check again.",
                    "Open settings", "Not now");
                if (permissionChoice == "Open settings" && !AppUpdateService.OpenInstallPermissionSettings())
                    _viewModel.Status = "That screen couldn't open. Look for \"Install unknown apps\" in Android's settings.";
                break;
        }
    }

    private async Task ReportInstallFailureAsync(AvailableAppUpdate update, string reason)
    {
        _viewModel.Status = $"Update failed: {reason}";
        if (!_isAppearing)
        {
            // Another page is in front: a question asked under it would hold the buttons unseen.
            AppLog.Warn("update", $"Android did not install the update: {reason}");
            // The Settings tile says an update waits.
            _updateWaiting = true;
            return;
        }
        var openRelease = await PadMenu.ConfirmAsync(_hostGrid, "Open the release page?",
            $"Android didn't install the update ({reason}). You can get it from the GitHub release page.", "Open");
        if (openRelease)
            await OpenReleaseAsync(update.ReleaseUrl);
    }

    /// <summary>The release page in the browser; its address when there is none.</summary>
    private async Task OpenReleaseAsync(string url)
    {
        try { await Launcher.OpenAsync(url); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Warn("update", $"The release page did not open: {error.Message}");
            _viewModel.Status = $"No browser here. The page is {url.Replace("https://", "", StringComparison.Ordinal)}";
        }
    }

    // One at a time, whichever Home asked: a prompt the player turned down leaves its handler behind.
    private static Action<string>? _installFailed;

    private Task ShowMusicAsync() => MusicMenu.ShowAsync(_hostGrid, text => _viewModel.Status = text);

    /// <summary>How each PC box shows its game wallpaper.</summary>
    private async Task ShowBoxBackgroundAsync()
    {
        var styles = Enum.GetValues<PKForge.Chrome.StoragePaint.WallpaperStyle>();
        var picked = await PadMenu.ShowAsync(_hostGrid, "Box background", null,
            [
                new PadOption(BoxBackground.Name(PKForge.Chrome.StoragePaint.WallpaperStyle.Original), Detail: "The wallpaper as the game shows it."),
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
            await PadMenu.ShowAsync(_hostGrid, "Share logs", $"The logs couldn't be packed. {Domain.ErrorText.Plain(error)}", "OK");
        }
    }

    private static bool _crashOffered;
    private static Task _crashOffer = Task.CompletedTask;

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

    private async Task ShowSpritePacksAsync()
    {
        var downloader = IPlatformApplication.Current?.Services.GetService<SpritePackDownloader>();
        if (downloader is null) return;
        await SpritePackScreen.ShowAsync(_hostGrid, downloader, text => _viewModel.Status = text);
    }

    /// <summary>True when something else runs, which is then said: a link or an opening would do nothing.</summary>
    private bool SaidBusy()
    {
        if (!_viewModel.IsBusy || _viewModel.ReleaseIfStuck()) return false;
        _toast.Show($"PKForge is busy with {_viewModel.BusyWith}.");
        return true;
    }

    private async Task LinkFileAsync()
    {
        if (SaidBusy()) return;
        await _viewModel.LinkFileCommand.ExecuteAsync(ChooseTrainerAsync);
        if (_viewModel.OpenedSave)
        {
            MenuSounds.Play(MenuSound.OpenGame);
            await PushAsync<BoxBrowserPage>();
            // The file is now linked: put its cartridge on the shelf for the way back.
            _ = _viewModel.RescanCommand.ExecuteAsync(null);
        }
        else if (_viewModel.Status.StartsWith("Could not", StringComparison.Ordinal))
            await PadMenu.ShowAsync(_hostGrid, "This save won't open", AfterFirstSentence(_viewModel.Status), "OK");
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

        // The game's label art when it is bundled; the identity mark stands in for homebrew,
        // hacks and unknown saves.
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
            StrokeShape = new PixelRoundRectangle { CornerRadius = 4 },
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
            StrokeShape = new PixelRoundRectangle { CornerRadius = 7 },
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
                StrokeShape = new PixelRoundRectangle { CornerRadius = 7 },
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
            StrokeShape = new PixelRoundRectangle { CornerRadius = 3 },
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
            _lastPressMs = Environment.TickCount64;
            // A touch takes the cursor to the games.
            if (_zone != 0) { FocusAchievements(false); ClearCardFocus(); }
            _shelfIndex = _viewModel.Groups.IndexOf(group);
            for (var i = 0; i < _viewModel.Groups.Count; i++)
                _viewModel.Groups[i].IsSelected = i == _shelfIndex;
            UpdateShelfCount();
            // The lower screen follows a touch as it does the pad.
            if (IPlatformApplication.Current?.Services.GetService<SecondScreenState>() is { } state) state.PreviewGame = group.Save;
        }

        // A tap opens the save; a long press (held ~0.5 s) opens its card instead.
        AttachPress(card,
            // At once, and by its size alone: its colors belong to the cursor.
            pressed => card.Scale = pressed ? 0.95 : 1,
            () =>
            {
                if (card.BindingContext is not SaveCard group) return;
                Select(group);
                OpenCardAsync(group).Observe("home", ReportError);
            },
            () =>
            {
                if (card.BindingContext is not SaveCard group) return;
                Select(group);
                ShowGameCardAsync(group).Observe("home", ReportError);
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
        var before = boxes.Status;
        await LivingDexAutopilotPage.ShowAsync(_hostGrid, boxes, data, sprites);
        // Pokémon moved between games: said here too. Nothing was: the last notice of a save opened earlier is not news.
        if (boxes.Status != before) _viewModel.Status = boxes.Status;
    }

    /// <summary>Every gift, with no save open. One sent to a game opens that save, with its card ready to receive.</summary>
    private async Task OpenGiftsAsync()
    {
        if (IPlatformApplication.Current?.Services.GetService<BoxBrowserViewModel>() is not { } boxes) return;
        if (await MysteryGiftPage.BrowseAsync(_hostGrid, boxes) is not { } delivery) return;
        BoxBrowserPage.Delivered = delivery.Gift;
        if (!await OpenSaveAsync(delivery.Save)) BoxBrowserPage.Delivered = null;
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
        if (_viewModel.IsScanning)
        {
            if (await FindAfterScanAsync(save.DocumentId) is not { } read) return false;
            save = read;
        }
        if (!await ChooseEditionOnceAsync(save)) return false;
        if (save.Guess?.Family == SaveLayoutFamily.BattleRevolution && !(await ChooseTrainerAsync(save.DocumentId)).Go) return false;
        // The pick re-resolves the save: open the version that carries the chosen edition.
        save = _viewModel.Saves.FirstOrDefault(s => s.DocumentId == save.DocumentId) ?? save;
        if (save.RequiresExtraCare)
        {
            var confirmed = await PadMenu.ConfirmAsync(_hostGrid,
                $"Is {SaveDescriptions.EmulatorName(save.Emulator)} closed?",
                $"Close it before you edit {save.GameLabel}.",
                "Open");
            if (!confirmed) return false;
        }

        // Opening does nothing while something else runs: it is said instead.
        if (SaidBusy()) return false;
        PerfTrace.Mark("open");
        PerfTrace.Mark("open.settle");
        PerfTrace.Mark("open.total");
        var frame = ShowOpening();
        try
        {
            await _viewModel.OpenAsync(save);
            PerfTrace.Since("open.total", "open.session", close: false);
            if (_viewModel.OpenedSave)
            {
                MenuSounds.Play(MenuSound.OpenGame);
                WarmSavePage(save);
                // PreviewGame stays: Home's claim is released while the box is in front, and
                // coming back shows the game just left instead of blank branding.
                // Without the slide: the page takes the place of its own frame.
                await PushAsync<BoxBrowserPage>(animated: false);
                PerfTrace.Since("open.total", "open.pushed");
                return true;
            }
        }
        finally
        {
            // Once the page stands over it, or Home would show for an instant between the two.
            if (_viewModel.OpenedSave) Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () => HideOpening(frame));
            else HideOpening(frame);
        }
        if (_viewModel.Status.StartsWith("Could not", StringComparison.Ordinal))
            await PadMenu.ShowAsync(_hostGrid, "This save won't open", AfterFirstSentence(_viewModel.Status), "OK");
        return false;
    }

    private bool _waitingForScan;

    /// <summary>
    /// A save chosen while the shelf is read again: what is shown of it is from the scan before, so it
    /// opens once this one has found it. Null when it is not to be opened.
    /// </summary>
    private async Task<DetectedSave?> FindAfterScanAsync(string documentId)
    {
        if (_waitingForScan)
        {
            _toast.Show($"PKForge is busy with {_viewModel.BusyWith}.");
            return null;
        }
        _waitingForScan = true;
        var frame = ShowOpening();
        try
        {
            for (var waited = 0; _viewModel.IsScanning && !_viewModel.ReleaseIfStuck(); waited += 50)
            {
                if (waited == 1000) _toast.Show("Reading your games…", NoticeTone.Info);
                await Task.Delay(50);
            }
            // The frame gave Home back after a while, or a widget led elsewhere: nothing opens over that.
            if (Navigation.NavigationStack.Count > 1 || (!ReferenceEquals(_opening, frame)
                && IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) != true)) return null;
        }
        finally
        {
            _waitingForScan = false;
            HideOpening(frame);
        }
        if (_viewModel.Saves.Concat(_viewModel.HiddenSaves).FirstOrDefault(save => save.DocumentId == documentId) is { } found) return found;
        await TellNotFoundAsync();
        return null;
    }

    private SKCanvasView? _opening;

    /// <summary>
    /// The save page's own frame, shown while the save is read: a tap on a cartridge opens it at once.
    /// It takes the touches and the buttons meanwhile, so nothing else opens.
    /// </summary>
    private SKCanvasView ShowOpening()
    {
        HideOpening(_opening);
        var frame = new SKCanvasView { EnableTouchEvents = true };
        frame.PaintSurface += PaintGuard.Wrap("HomePage.Opening", (_, args) => PaintOpening(args.Surface.Canvas, args.Info));
        frame.Touch += (_, args) => args.Handled = true;
        _opening = frame;
        _hostGrid.Add(frame);
        StatusToast.RaiseIn(_hostGrid);
        // A cloud folder that never answers must not hold Home: it comes back, and the save opens when it can.
        Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(5), () => HideOpening(frame));
        return frame;
    }

    private void HideOpening(SKCanvasView? frame)
    {
        if (frame is null || !ReferenceEquals(_opening, frame)) return;
        _opening = null;
        _hostGrid.Remove(frame);
    }

    /// <summary>What the first save opened needs whatever the save: the page's small art and the tables of its lower screen.</summary>
    private static void WarmFirstSave()
    {
        try
        {
            if (!TouchMode.On) SaveDial.WarmArt();
            _ = DexFacts.Default;
            _ = Domain.Strategy.StrategyData.Default;
        }
        // Each is loaded again by what needs it.
        catch (Exception error) { AppLog.Warn("open", $"The save page could not be readied: {error.Message}"); }
    }

    /// <summary>What the save page asks for first loads while the page is being made: its first Pokémon's file, its wallpapers, the disc's picture.</summary>
    private static void WarmSavePage(DetectedSave save)
    {
        if (IPlatformApplication.Current?.Services is not { } services || services.GetService<ISaveSessionService>()?.CurrentSession is not { } session) return;
        try
        {
            var boxes = services.GetRequiredService<BoxBrowserViewModel>();
            if (boxes.VisibleSlots is [{ Species: not null }, ..] && services.GetService<IMonSummaryService>() is { } summaries)
                _ = SlotSummaries.Of(summaries, session, boxes.MutationGeneration, boxes.BoxIndex, 0);
            var (open, count) = (Math.Max(0, boxes.BoxIndex), boxes.BoxCount);
            for (var by = -1; by <= 1 && count > 0; by++) BoxWalls.Of(BoxWalls.AssetOf(session, (open + by + count) % count), static () => { }, out _);
            if (!TouchMode.On) DialPictures.Hero(save.ArtLabel, static () => { });
        }
        // The page reads all of it again when it needs it: a save must open all the same.
        catch (Exception error) { AppLog.Warn("open", $"The save page could not be readied: {error.Message}"); }
    }

    /// <summary>The save page with nothing on it yet: its ground, its disc, its box and its panel, where they will be.</summary>
    internal static void PaintOpening(SKCanvas c, SKImageInfo info)
    {
        if (TouchMode.On) { SaveDial.TouchOpening(c, info); return; }
        var t = DialTone.Current;
        var page = new ChipPage(info);
        var at = new Dial(page);
        c.Clear(t.Page);
        c.Save();
        page.Enter(c);
        var a = new ChipArt(c, page);
        SaveDial.Ground(a, page);
        a.Plate(Dial.Arc(at.BoxLeft + 3, at.BoxRight, Dial.BarTop, Dial.BarBottom, 6, 6, 6, 6), new(t.Page, t.Page, t.Line, 1), shadow: true);
        a.Plate(Dial.Arc(at.BoxLeft + 38, at.BoxRight - 36, 8, 38), DialPlate.Gloss, shadow: true);
        using (var box = DialArt.Path(Dial.Arc(at.BoxLeft + 3, at.BoxRight, Dial.BoxTop, Dial.BoxBottom, 6, 6, 6, 6)))
        {
            a.Plate(box, DialPlate.Flat(t.Panel), shadow: true);
            SaveDial.Edge(a, box);
        }
        var rim = new DialPoint[89];
        for (var i = 0; i < rim.Length; i++) { var p = Dial.At(Dial.Radius + 3, i * 2 - 88); rim[i] = new(p.X, p.Y); }
        a.Plate(rim, new(t.Dark, t.Dark, t.Edge, 1));
        for (var i = -7; i < 14; i++) a.Plate(Dial.Wedge(i), new(t.PlaceTop, t.Panel, t.Line, 1));

        var edge = new List<DialPoint>();
        for (var y = at.Foot + 20; y > 112; y -= 8) edge.Add(new(at.X(y), y));
        edge.AddRange([new(at.X(112), 112), new(at.Width + 20, 112), new(at.Width + 20, at.Foot + 20)]);
        a.Plate(edge.ToArray(), new(t.Panel, t.Panel, t.Edge, 1.2f));
        a.Rect(0, at.Foot, at.Width + 1, at.Foot + 40, t.Foot);
        a.Rect(0, at.Foot, at.Width + 1, at.Foot + 1, t.FootLine);
        c.Restore();
    }

    private async Task PushAsync<TPage>(bool animated = true) where TPage : Page
    {
        var services = IPlatformApplication.Current?.Services
            ?? throw new InvalidOperationException("MAUI services are unavailable.");
        PerfTrace.Mark("nav");
        PerfTrace.Mark("nav.settle");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var page = services.GetRequiredService<TPage>();
        PerfTrace.Log($"nav.resolve[{typeof(TPage).Name}]", watch);
        await Navigation.PushAsync(page, animated);
        PerfTrace.Log($"nav.pushed[{typeof(TPage).Name}]", watch);
    }

    /// <summary>The restore points of every game, on those of the cartridge under the cursor first.</summary>
    private async Task PushRestorePointsAsync()
    {
        var page = IPlatformApplication.Current!.Services.GetRequiredService<BackupHistoryPage>();
        page.StartWith = (uint)_shelfIndex < (uint)_viewModel.Groups.Count ? _viewModel.Groups[_shelfIndex].Save.DocumentId : null;
        await Navigation.PushAsync(page);
    }

    /// <summary>The Saves section. Opening a save from it comes back here first, so the
    /// box browser sits on top of Home as it always does.</summary>
    private async Task PushSavesAsync()
    {
        var services = IPlatformApplication.Current?.Services
            ?? throw new InvalidOperationException("MAUI services are unavailable.");
        var page = services.GetRequiredService<SaveLibraryPage>();
        // The Saves page has closed by then: Home says what went wrong.
        page.OpenSave = save =>
        {
            OpenSaveAsync(save).Observe("home", ReportError);
            return Task.CompletedTask;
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
    /// work goes first), then for a moment without a press, and is built only while Home is in front,
    /// never under another screen's first frames.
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
            var ready = Environment.TickCount64;
            while (_isAppearing && _parkPage is null && (Environment.TickCount64 - Math.Max(ready, _lastPressMs) < 1500 || _opening is not null
                || IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) != true))
                await Task.Delay(250);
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
