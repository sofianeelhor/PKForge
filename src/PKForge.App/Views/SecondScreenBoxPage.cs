using System.ComponentModel;
using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Thor's second screen, a pure function of <see cref="SecondScreenState.Owner"/>:
/// the Pokémon inspector (the shared <see cref="MonSummaryView"/>) following the box or
/// Bank cursor or the compare screen's focused side, with its INFO / STATS / MOVES / ORIGIN / LEGAL pages turned by the tabs
/// here or SELECT in the Bank; the box overview while the full-screen summary shows the
/// details on top; the Pokédex picker's species; the Poképark journal; hero art of the
/// home shelf's highlighted game, or the title of the button under Home's cursor; idle branding when nobody claims it.
/// </summary>
public sealed class SecondScreenBoxPage : ContentPage
{
    private readonly BoxBrowserViewModel _viewModel;
    private readonly ISpriteService _sprites;
    private readonly PropertyChangedEventHandler _viewModelHandler;
    private readonly SecondScreenState? _secondScreenState;
    private readonly PropertyChangedEventHandler? _secondScreenHandler;
    private readonly MonSummaryView _inspector;
    private readonly LowerMonView _mon;
    private Func<Task>? _swapAsync;
    private ILowerPage? _ownLower;
    private Action? _forgetBank;
    private bool _cleanedUp;

    public SecondScreenBoxPage(BoxBrowserViewModel viewModel, ISpriteService sprites, ThemeService theme)
    {
        _viewModel = viewModel;
        _sprites = sprites;
        BackgroundColor = UiTokens.Housing;

        var state = _secondScreenState = IPlatformApplication.Current?.Services.GetService<SecondScreenState>();
        var services = IPlatformApplication.Current?.Services;
        var summaries = services?.GetService<Domain.IMonSummaryService>();
        var sessions = services?.GetService<Domain.ISaveSessionService>();

        // The Bank's Pokémon, under the Bank's own tabs.
        _inspector = new MonSummaryView(sprites);
        // The Pokémon under a save's cursor, and a compared side.
        _mon = new LowerMonView(sprites) { IsVisible = false };
        if (state is not null)
        {
            _inspector.SetPage(state.InspectorPage);
            _inspector.PageChanged += page => state.InspectorPage = page;
            _mon.SetPage(state.InspectorPage);
            _mon.PageChanged += page => state.InspectorPage = page;
        }
        // The summary is drawn for this screen's full 1240×1080 and runs to its edges.
        var summary = new Grid { Children = { _inspector } };

        var hero = new GameHeroBackdrop { IsVisible = false };
        // Home's buttons have a title each.
        var title = new HomeTitleView { IsVisible = false };

        var idle = new VerticalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Image { Source = ThemeLogo.Source(), WidthRequest = 96, HeightRequest = 96, HorizontalOptions = LayoutOptions.Center },
                new Label { Text = "PKFORGE", TextColor = UiTokens.Ink0, FontSize = 22, FontAttributes = FontAttributes.Bold, CharacterSpacing = 4, HorizontalTextAlignment = TextAlignment.Center },
            },
        };

        var journal = _journalView = new PokeparkJournalView();
        var dex = BuildDexView();
        var overview = BuildOverview();
        // The achievements at a glance while their screen is open: the tiers, then every category.
        var achievement = new SKCanvasView { IsVisible = false, InputTransparent = true };
        achievement.PaintSurface += PaintGuard.Wrap("SecondScreen.Achievement", (_, args) =>
        {
            args.Surface.Canvas.Clear(SKColors.Transparent);
            AchievementsScreen.PaintOverview(args.Surface.Canvas, args.Info, state?.Achievement);
        });
        // A card the top screen paints for what its cursor is on, as Create a Pokémon's row.
        var create = new SKCanvasView { IsVisible = false, InputTransparent = true };
        create.PaintSurface += PaintGuard.Wrap("SecondScreen.Create", (_, args) =>
        {
            var c = args.Surface.Canvas;
            c.Clear(SKColors.Transparent);
            var owner = state?.Owner;
            var paint = owner == SecondScreenOwner.Bytes ? state!.BytesLower
                : owner == SecondScreenOwner.SaveData ? state!.SaveDataLower
                : owner == SecondScreenOwner.Museum ? state!.MuseumLower
                : owner == SecondScreenOwner.Daycare ? state!.DaycareLower
                : owner == SecondScreenOwner.Gift ? state!.GiftLower
                : owner == SecondScreenOwner.HallOfFame ? state!.HallLower
                : state?.CreateLower?.Paint;
            if (paint is null) return;
            var unit = args.Info.Width / 900f;
            c.Save();
            c.Scale(unit);
            // Save data's banner and the museum's sheet run edge to edge; the other cards sit inside the grid's margins.
            paint(c, owner is SecondScreenOwner.SaveData or SecondScreenOwner.Museum or SecondScreenOwner.Daycare or SecondScreenOwner.Gift or SecondScreenOwner.HallOfFame ? new SKRect(0, 0, 900, args.Info.Height / unit) : new SKRect(40, 72, 860, args.Info.Height / unit - 36));
            c.Restore();
        });

        // The pages the Bank's three halls draw themselves; the Bank's third one is the summary, under its tabs.
        var bank = new SKCanvasView { IsVisible = false, EnableTouchEvents = true };
        bank.PaintSurface += PaintGuard.Wrap("SecondScreen.Bank", (_, args) =>
        {
            args.Surface.Canvas.Clear(SKColors.Transparent);
            state?.OwnLower?.Paint(args.Surface.Canvas, args.Info);
        });
        bank.Touch += TouchGuard.Wrap("SecondScreen.Bank", (_, args) => state?.OwnLower?.Touch(args));

        // The box cursor's mon, decoded off the UI thread and shared with the page above it
        // (SlotSummaries); latest request wins. Legality comes from the view model's own verdict.
        var boxSequence = 0;
        // The lower screen is a companion: whatever goes wrong there turns it off for the
        // session (logged) and never takes the app down with it.
        async void ShowBoxSummary(Domain.EntityDetail detail)
        {
            try { await ShowBoxSummaryCore(detail); }
            catch (Exception error) { LowerScreenFailed("box summary", error); }
        }

        async Task ShowBoxSummaryCore(Domain.EntityDetail detail)
        {
            var session = sessions?.CurrentSession;
            if (session is null || summaries is null) { _mon.Show(null); return; }
            var sequence = ++boxSequence;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var built = await SlotSummaries.Of(summaries, session, _viewModel.MutationGeneration, detail.Box, detail.Slot);
            PerfTrace.Log("second.box-build", watch);
            // A newer cursor position (or another surface) took over meanwhile.
            if (sequence != boxSequence || _viewModel.Selected != detail) return;
            var shown = SlotSummaries.WithVerdict(built, _viewModel, session, out var pending);
            // A party Pokémon has no box slot for the legalizer to write to.
            _mon.Fix = detail.Box >= 0 ? state?.LegalizeShown : null;
            _mon.Show(shown, pending);
        }

        var swapQueued = false;
        // The lower screen is a pure function of the top claim (SecondScreenState.Routes):
        // each owner reads only its own payload, so leaving a surface can never leave its
        // content behind.
        async void SwapAsync()
        {
            try { await SwapCoreAsync(); }
            catch (Exception error) { LowerScreenFailed("swap", error); }
        }

        async Task SwapCoreAsync()
        {
            var swapWatch = System.Diagnostics.Stopwatch.StartNew();
            var owner = state?.Owner ?? SecondScreenOwner.Box;
            var detail = _viewModel.Selected;
            var species = state?.PreviewSpecies;
            var preview = state?.PreviewGame;
            var showJournal = owner == SecondScreenOwner.Pokepark;
            var showDex = owner == SecondScreenOwner.Pokedex && species is not null;
            var showOverview = owner == SecondScreenOwner.Summary && state?.Overview is not null;
            var bankDriven = owner == SecondScreenOwner.Bank;
            var compareDriven = owner == SecondScreenOwner.Compare && state?.Compared is not null;
            var bankPage = bankDriven ? state!.BankLower?.Page : null;
            var showSummary = bankDriven && bankPage is null or BankLower.SummaryPage;
            var showMon = compareDriven || (owner == SecondScreenOwner.Box && detail is { IsEmpty: false });
            var titled = owner == SecondScreenOwner.Home ? state?.PreviewTitle : null;
            var showHero = owner == SecondScreenOwner.Home && preview is not null && titled is null;
            var showAchievement = owner == SecondScreenOwner.Achievements && state?.Achievement is not null;
            var created = owner == SecondScreenOwner.Create ? state?.CreateLower : null;
            var showCreate = created?.Paint is not null || (owner == SecondScreenOwner.Bytes && state?.BytesLower is not null)
                || (owner == SecondScreenOwner.SaveData && state?.SaveDataLower is not null)
                || (owner == SecondScreenOwner.Museum && state?.MuseumLower is not null)
                || (owner == SecondScreenOwner.Daycare && state?.DaycareLower is not null)
                || (owner == SecondScreenOwner.Gift && state?.GiftLower is not null)
                || (owner == SecondScreenOwner.HallOfFame && state?.HallLower is not null);
            if (created is { Paint: null }) { showDex = true; species = created.Species; }

            boxSequence++; // any in-flight box decode is now stale
            if (showDex) UpdateDex(species!.Value);
            if (showOverview) { _overview = state!.Overview; _overviewCanvas.InvalidateSurface(); }
            if (showSummary)
                _inspector.Show(state!.Inspected?.Summary, state.Inspected?.LegalityPending == true, state.Inspected?.Caption, "EMPTY BANK SLOT");
            if (compareDriven)
            {
                _mon.Fix = null;
                _mon.Show(state!.Compared!.Summary, state.Compared.LegalityPending, state.Compared.Caption);
            }
            else if (showMon) ShowBoxSummary(detail!);
            if (showHero) hero.SetGame(preview!);

            journal.IsVisible = showJournal;
            dex.IsVisible = showDex;
            overview.IsVisible = showOverview;
            summary.IsVisible = showSummary;
            _mon.IsVisible = showMon;
            summary.Margin = new Thickness(0, bankPage is null ? 0 : Height * BankLower.TabsBottom / 360, 0, 0);
            Follow(state?.OwnLower);
            bank.IsVisible = _ownLower is not null;
            if (bank.IsVisible) bank.InvalidateSurface();
            hero.IsVisible = showHero;
            title.Show(titled);
            title.IsVisible = titled is not null;
            achievement.IsVisible = showAchievement;
            if (showAchievement) achievement.InvalidateSurface();
            create.IsVisible = showCreate;
            if (showCreate) create.InvalidateSurface();
            idle.IsVisible = !showJournal && !showDex && !showOverview && !showSummary && !showMon && !showHero && titled is null && !showAchievement && !showCreate && _ownLower is null;
            PerfTrace.Log("second.swap", swapWatch);
        }

        _swapAsync = () =>
        {
            SwapAsync();
            return Task.CompletedTask;
        };
        Content = new Grid { Children = { DsChrome.GridBackground(), bank, hero, title, summary, _mon, overview, journal, dex, achievement, create, idle } };
        SwapAsync();

        // Selected, LegalityBadge and friends change together on a cursor move: coalesce
        // them into one swap on the next dispatcher turn instead of one per property.
        void QueueSwap()
        {
            if (swapQueued) return;
            swapQueued = true;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                swapQueued = false;
                if (!_cleanedUp) SwapAsync();
            });
        }
        _viewModelHandler = (_, args) =>
        {
            if (state is not null && state.Owner != SecondScreenOwner.Box) return; // the cursor is not in front
            if (args.PropertyName is nameof(BoxBrowserViewModel.Selected) or nameof(BoxBrowserViewModel.LegalityBadge))
                QueueSwap();
        };
        _viewModel.PropertyChanged += _viewModelHandler;
        if (state is not null)
        {
            _secondScreenHandler = (_, args) =>
            {
                if (args.PropertyName == nameof(SecondScreenState.InspectorPage))
                    MainThread.BeginInvokeOnMainThread(() => { _inspector.SetPage(state.InspectorPage); _mon.SetPage(state.InspectorPage); });
                else QueueSwap();
            };
            state.PropertyChanged += _secondScreenHandler;
        }

        // Such a page says when it changed; one on screen at a time.
        void Follow(ILowerPage? lower)
        {
            if (ReferenceEquals(lower, _ownLower)) return;
            if (_ownLower is not null) _ownLower.Changed -= BankChanged;
            _ownLower = lower;
            if (lower is not null) lower.Changed += BankChanged;
        }
        void BankChanged()
        {
            if (_cleanedUp || !ReferenceEquals(state?.OwnLower, _ownLower)) return;
            if (_ownLower is BankLower && summary.IsVisible != (state?.BankLower?.Page == BankLower.SummaryPage)) QueueSwap();
            else MainThread.BeginInvokeOnMainThread(bank.InvalidateSurface);
        }
        _forgetBank = () => Follow(null);
    }

    private static void LowerScreenFailed(string what, Exception error)
    {
        SecondScreenMode.DisableForSession($"the lower screen's {what} failed", error);
        var host = IPlatformApplication.Current?.Services.GetService<ISecondaryDisplayHost>();
        try { _ = host?.DismissAsync(); }
        catch (Exception dismiss) when (dismiss is InvalidOperationException or Java.Lang.Exception)
        {
            AppLog.Error("second", "Dismissing the lower screen failed", dismiss);
        }
    }

    public ValueTask RefreshPokeparkJournalAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_cleanedUp) return ValueTask.CompletedTask;
        MainThread.BeginInvokeOnMainThread(() => _swapAsync?.Invoke());
        return ValueTask.CompletedTask;
    }

    private readonly PokeparkJournalView _journalView;

    /// <summary>Detach from the shared view model before the presentation is discarded.</summary>
    public void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _forgetBank?.Invoke();
        _viewModel.PropertyChanged -= _viewModelHandler;
        if (_secondScreenState is not null && _secondScreenHandler is not null)
            _secondScreenState.PropertyChanged -= _secondScreenHandler;
        _journalView.Detach();
        _swapAsync = null;
    }


    // ── The box overview (while the full-screen summary owns the details) ──

    private SKCanvasView _overviewCanvas = null!;
    private SummaryOverview? _overview;

    /// <summary>The walked box as the PKSM grid, the viewed mon under the red hand: where you
    /// are in the box, not the details the top screen already carries.</summary>
    private View BuildOverview()
    {
        _overviewCanvas = new SKCanvasView { IsVisible = true };
        _overviewCanvas.PaintSurface += PaintGuard.Wrap("SecondScreenBoxPage.PaintOverview", PaintOverview);
        return new Grid { IsVisible = false, Padding = new Thickness(14, 12), Children = { _overviewCanvas } };
    }

    private void PaintOverview(object? sender, SKPaintSurfaceEventArgs args)
    {
        var canvas = args.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (_overview is not { } o) return;
        var info = args.Info;
        var unit = info.Width / 360f;
        using var font = new SKFont(PixelFont.Face, 13 * unit) { Edging = SKFontEdging.Antialias, Embolden = true };
        using var small = new SKFont(PixelFont.Face, 11 * unit) { Edging = SKFontEdging.Antialias };

        var bar = new SKRect(0, 0, info.Width, 30 * unit);
        var label = o.Total > 0 ? $"{o.Context} · {o.Position} / {o.Total}" : o.Context;
        PksmPaint.BoxNameBar(canvas, bar, label, font, false, false);

        var hintHeight = 24 * unit;
        var gridArea = new SKRect(0, bar.Bottom + 8 * unit, info.Width, info.Height - hintHeight - 6 * unit);
        var size = new SKSize(gridArea.Width, gridArea.Height);
        var wallpaper = BoxGridRenderer.WallpaperAt(0);
        var shadow = Pksm.WallpaperShade(wallpaper);
        canvas.Save();
        canvas.Translate(gridArea.Left, gridArea.Top);
        var bounds = BoxGridRenderer.GridBounds(size);
        PksmPaint.Wallpaper(canvas, SKRect.Inflate(bounds, 6 * unit, 6 * unit), wallpaper);
        // A list longer than a box: the page of it that holds the one on show.
        const int page = BoxGridRenderer.Columns * BoxGridRenderer.Rows;
        var from = Math.Max(0, o.Slot) / page * page;
        for (var i = from; i < Math.Min(o.Count, from + page); i++)
        {
            var rect = BoxGridRenderer.SlotRect(size, i - from);
            var icon = i < o.Icons.Count ? o.Icons[i] : null;
            PksmPaint.Slot(canvas, rect, wallpaper, empty: icon is null);
            if (icon is not null) DrawOverviewSprite(canvas, rect, icon);
            if (icon is { Shiny: true })
                BoxGridRenderer.DrawSparkle(canvas, rect.Right - rect.Width * 0.14f, rect.Top + rect.Height * 0.16f,
                    Math.Min(rect.Width, rect.Height) * 0.09f, BoxGridRenderer.SparklePaint(wallpaper));
            if (icon is { HasItem: true }) BoxGridRenderer.DrawHeldItemBadge(canvas, rect);
            if (i == o.Slot) PksmPaint.Selection(canvas, rect);
        }
        canvas.Restore();

        // The Thor's top panel; on panels Android cannot tell apart (Gamma OS), the main one.
        var arrangement = IPlatformApplication.Current?.Services.GetService<ISecondaryDisplayHost>()?.Arrangement ?? ScreenArrangement.MainOnTop;
        PksmPaint.CenterText(canvas, $"SUMMARY ON {DualScreenLayout.MainScreenCaps(arrangement)}  ·  L / R  NEXT POKéMON  ·  B  CLOSE",
            info.Width / 2f, info.Height - hintHeight / 2, small, Pksm.PanelWhite, shadow, SKTextAlign.Center);
    }

    private void DrawOverviewSprite(SKCanvas canvas, SKRect rect, SlotIcon icon)
    {
        var bitmap = _sprites.GetSprite(icon.Look);
        if (bitmap is null)
        {
            _sprites.Warm(icon.Look, () => MainThread.BeginInvokeOnMainThread(_overviewCanvas.InvalidateSurface));
            return;
        }
        var inset = Math.Min(rect.Width, rect.Height) * 0.03f;
        var box = SKRect.Inflate(rect, -inset, -inset);
        var scale = Math.Min(box.Width / bitmap.Width, box.Height / bitmap.Height);
        var w = bitmap.Width * scale;
        var h = bitmap.Height * scale;
        var image = Services.SpriteImages.Of(bitmap);
        canvas.DrawImage(image, new SKRect(rect.MidX - w / 2, rect.MidY - h / 2, rect.MidX + w / 2, rect.MidY + h / 2), BoxGridRenderer.SpriteSampling);
    }

    // ── The logo-deck Pokédex view (species preview while the picker is open) ──

    private DexEntryView _dexEntry = null!;

    /// <summary>The species' Pokédex page, in the summary's layout.</summary>
    private View BuildDexView()
    {
        _dexEntry = new DexEntryView(_sprites);
        return new Grid { IsVisible = false, Children = { _dexEntry } };
    }

    private void UpdateDex(int species) => _dexEntry.Show(species);

}
