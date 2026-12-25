using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using PKHeX.Core;
using SkiaSharp;


namespace PKForge.App.Views;

/// <summary>
/// The open save: its boxes, its party and its tools. This file is the handheld's page;
/// BoxBrowserPage.Touch.cs is the one for fingers.
/// </summary>
public sealed partial class BoxBrowserPage : ContentPage, IPadPagingHandler, IPadReleaseHandler
{
    private readonly BoxBrowserViewModel _viewModel;
    private readonly ISpriteService _sprites;
    private readonly ThemeService _theme;
    private readonly PageCanvas _canvas;
    private readonly FrameInvalidator _frame;
    private readonly StatusToast _toast = new(foot: true);
    // The bag says what each write did in its own panel: the page's notice stays quiet meanwhile.
    private bool _bagOpen;
    // The marked Pokémon carried as one group: A held still picks them up, L/R turn the
    // pages with them, A sets them down.
    private bool _groupHeld;
    private bool _groupAwaitsRelease;
    private const int HoldToGrabMs = 450;
    private Grid _hostGrid = null!;
    /// <summary>A is down in multi-select: d-pad moves stretch the area gesture.</summary>
    private bool _selectHeld;
    /// <summary>The selection mode is open: A marks. Once it is left, what was marked stays, and A takes it all.</summary>
    private bool _marking;
    /// <summary>The slot a touch drag last reported, so moves only repaint on a new slot.</summary>
    private int _touchDragSlot = -1;
    private HashSet<int> _lockedSlots = [];

    public BoxBrowserPage(BoxBrowserViewModel viewModel, ISpriteService sprites, ThemeService theme)
    {
        PerfTrace.Track(this);
        _viewModel = viewModel;
        _viewModel.ConfirmHackRisk = AskHackRiskAsync;
        _sprites = sprites;
        _theme = theme;
        BindingContext = viewModel;
        Title = "Storage";
        NavigationPage.SetHasNavigationBar(this, false);

        _canvas = new PageCanvas { EnableTouchEvents = true };
        _finger = new(_canvas.Again) { LongHold = CarryByHold };
        _frame = new FrameInvalidator(_canvas);
        _dial = new SaveDial(sprites, _frame.Request);
        _canvas.PaintSurface += PaintGuard.Wrap("The save page", Paint);
        _canvas.Touch += TouchGuard.Wrap("BoxBrowserPage.Touch", Touch);

        _hostGrid = new Grid { StyleId = SaveDial.HostId, Children = { _canvas } };
        _hostGrid.Add(_toast);
        Content = _hostGrid;

        ViewModelChanged += (_, args) =>
        {
            OnDialChanged(args.PropertyName);
            // This screen has no readout: what an action reports is shown as a short notice.
            if (args.PropertyName is nameof(BoxBrowserViewModel.Status) && !_bagOpen
                && !((MysteryGiftPage.IsOpen || HallPage.IsOpen) && _viewModel.StatusTone == NoticeTone.Success)) _toast.Show(_viewModel.Status, _viewModel.StatusTone);
            if (args.PropertyName is nameof(BoxBrowserViewModel.Save) or nameof(BoxBrowserViewModel.BoxIndex)
                or nameof(BoxBrowserViewModel.SelectedSlot) or nameof(BoxBrowserViewModel.VisibleSlots))
            {
                // The locks follow the box's contents, not the cursor.
                if (args.PropertyName is not nameof(BoxBrowserViewModel.SelectedSlot)) RefreshLockedSlots();
                _canvas.InvalidateSurface();
            }
            if (args.PropertyName is nameof(BoxBrowserViewModel.MarkedCount) or nameof(BoxBrowserViewModel.SelectMode)
                or nameof(BoxBrowserViewModel.CarrySource) or nameof(BoxBrowserViewModel.Status) or nameof(BoxBrowserViewModel.LegalitySweep)) _canvas.InvalidateSurface();
        };
        AttachToViewModel();
        if (_viewModel.BoxIndex >= 0) _shownBox = _viewModel.BoxIndex;
        RefreshLockedSlots();
        QueueFile();
    }

    // The Bank and the park write the open save too, with this page covered or gone: the question goes
    // on the page in front, where it can be read before a button answers it.
    private static async Task<bool> AskHackRiskAsync(string why)
    {
        if (WidgetLinks.Front?.Content is not Grid host) return false;
        StageOverlay.Stop(); // the question is asked on the page, not under a scene
        var choice = await PadMenu.ShowAsync(host, RomHackNotice.Title, RomHackNotice.Warning,
            new PadOption(RomHackNotice.EditOption, Glyph: "!", Accent: UiTokens.Bad,
                Detail: "Saves your edit now."),
            new PadOption("Cancel", IconPath: "back", Detail: "Nothing is written."));
        return choice == RomHackNotice.EditOption;
    }

    // The view model and the theme are singletons and this page is built for every opened
    // save: the page listens through one relay that is let go once the page is popped, so
    // a closed box screen is never kept alive (nor repainted) by the singletons.
    private event System.ComponentModel.PropertyChangedEventHandler? ViewModelChanged;
    private bool _attachedToViewModel;

    private void RelayViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) =>
        ViewModelChanged?.Invoke(sender, args);

    private void OnThemeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ThemeService.SkAccent))
            _canvas.InvalidateSurface();
    }

    // The lower screen turns the file's tabs too.
    private SecondScreenState? _lower;

    private void OnLowerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(SecondScreenState.InspectorPage)) _canvas.InvalidateSurface();
    }

    private void AttachToViewModel()
    {
        if (_attachedToViewModel) return;
        _attachedToViewModel = true;
        _viewModel.PropertyChanged += RelayViewModelChanged;
        _theme.PropertyChanged += OnThemeChanged;
        TouchMode.Changed += OnStyleChanged;
        _lower = Second;
        if (_lower is not null) _lower.PropertyChanged += OnLowerChanged;
    }

    private void DetachFromViewModel()
    {
        if (!_attachedToViewModel) return;
        _attachedToViewModel = false;
        _viewModel.PropertyChanged -= RelayViewModelChanged;
        _theme.PropertyChanged -= OnThemeChanged;
        TouchMode.Changed -= OnStyleChanged;
        if (_lower is not null) _lower.PropertyChanged -= OnLowerChanged;
    }

    /// <summary>Popped (Back to Home, or replaced): the relay lets go. A push on top keeps it.</summary>
    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (args.NavigationType == NavigationType.Push) return;
        DetachFromViewModel();
        FreeTouch();
    }

    // ── Cursor modes ──────────────────────────────────────────────────────────
    // Like the games' PC: one hand moves a Pokémon, the other marks many. Select (-) flips
    // between them from anywhere; the arrow's colour, the lights and the key bar say which is on.

    /// <summary>The key bar for whichever mode is active; every mode change ends here.</summary>
    private void RefreshFooter() => _canvas.InvalidateSurface();

    private void EnterSelectMode()
    {
        if (_viewModel.Save is null) return;
        _selectHeld = false;
        _marking = true;
        _viewModel.EnterSelectMode();
        if (_viewModel.SelectedSlot < 0) _viewModel.SelectSlot(0);
        RepaintStorage();
    }

    private void ExitSelectMode()
    {
        _selectHeld = false;
        _groupHeld = false;
        _marking = false;
        _viewModel.ExitSelectMode();
        ShowReady();
        RepaintStorage();
    }

    /// <summary>Nothing is marked any more: the page is back to one Pokémon at a time, and what was just said stays.</summary>
    private void EndMarks()
    {
        if (_viewModel is { SelectMode: true, MarkedCount: 0 } && !_groupHeld && !_marking) _viewModel.EndSelectMode();
    }

    private void RepaintStorage()
    {
        _canvas.InvalidateSurface();
    }

    // ── Hardcore mode ─────────────────────────────────────────────────────────
    // One guard per surface, never a condition buried inside a flow. Allowed()/Menu()
    // decide what a menu may offer, so a blocked entry is simply absent and comes back
    // the moment the mode is turned off; Denied()/ReportHardcoreAsync() stop a flow
    // that was reached some other way (a panel button, a touch target) with the reason
    // on screen; and every save write still passes the guard in
    // BoxBrowserViewModel.RunMutationAsync.

    private static SaveGuard Guard => HardcoreMode.Guard;

    /// <summary>A menu entry that exists only while Hardcore mode allows its action; null hides it.</summary>
    private static PadOption? Allowed(SaveAction action, PadOption option) =>
        Guard.Allows(action) ? option : null;

    /// <summary>The menu's options without the entries Hardcore mode refuses.</summary>
    private static PadOption[] Menu(params PadOption?[] options) =>
        options.Where(option => option is not null).Select(option => option!).ToArray();

    /// <summary>Menu copy: what the surface wanted to say, plus the Hardcore line while it is on.</summary>
    private static string? Note(string? message) =>
        HardcoreMode.IsOn
            ? string.IsNullOrEmpty(message) ? HardcoreMode.StatusLine : $"{message}\n{HardcoreMode.StatusLine}"
            : message;

    /// <summary>True when Hardcore mode refuses <paramref name="action"/>; the reason lands in the status strip.</summary>
    private bool Denied(SaveAction action)
    {
        if (!HardcoreMode.Blocks(action, out var status)) return false;
        _viewModel.Status = status;
        return true;
    }

    /// <summary>The same refusal for a flow with no menu to filter; the reason is shown, never swallowed.</summary>
    private async Task<bool> DeniedAsync(SaveAction action)
    {
        if (!Denied(action)) return false;
        await PadMenu.ShowAsync(_hostGrid, "Hardcore mode", _viewModel.Status, "OK");
        return true;
    }

    /// <summary>The idle status line, carrying the marker so the mode is visible on the screen it gates.</summary>
    private void ShowReady() => _viewModel.Status = HardcoreMode.IsOn
        ? $"Ready · {HardcoreMode.StatusLine}"
        : LayoutMarker ?? "Ready";

    // ── Layout risk (ROM hacks on a retail layout) ────────────────────────────
    // A suspected hack warns once per save and stays read-only unless the player picks
    // "Edit at my own risk"; a corrupting layout is always read-only. Either way the strip
    // carries a marker for as long as the save is open.

    private string? _layoutCheckedFor;
    private LayoutRisk? _layoutRisk;
    private static readonly HashSet<string> CorruptingExplained = new(StringComparer.Ordinal);

    /// <summary>The strip marker for the open save's layout verdict; re-read on every use so
    /// a choice made on Home shows the moment the box comes back.</summary>
    private string? LayoutMarker => Access.Kind switch
    {
        SaveAccessKind.NoEngine => "READ-ONLY · no editor for this ROM hack",
        SaveAccessKind.Locked => "READ-ONLY · set on the game's card",
        SaveAccessKind.SuspectedHack => RomHackNotice.ReadOnlyStatus,
        SaveAccessKind.Corrupting => "READ-ONLY · PKForge can't edit this save",
        _ => _layoutRisk?.Kind == LayoutRiskKind.SuspectedHack ? RomHackNotice.Marker : null,
    };

    /// <summary>What the writer will say of the open save, by the verdict already reached on its layout.</summary>
    private SaveAccess Access
    {
        get
        {
            var identity = DocumentId is { } id ? IPlatformApplication.Current?.Services.GetService<ISaveIdentityStore>()?.Get(id) : null;
            return SaveAccess.Of(identity, _layoutRisk, identity?.AcceptedHackRisk == true);
        }
    }

    private async Task CheckLayoutRiskAsync()
    {
        var documentId = DocumentId;
        if (documentId is null) { _layoutRisk = null; return; }
        if (documentId != _layoutCheckedFor)
        {
            _layoutCheckedFor = documentId;
            _layoutRisk = null;
            LayoutRisk? risk;
            try { risk = await _viewModel.AssessOpenSaveLayoutAsync(); }
            catch (Exception) { return; } // the writer re-judges on every write; the notice is advisory
            if (DocumentId != documentId) return;
            _layoutRisk = risk;
            if (risk is not null) AppLog.Info("open", $"Layout not trusted ({risk.Kind}): {risk.Detail ?? risk.Reason}");
            _canvas.InvalidateSurface(); // the key bar says when the save is read-only
            await ExplainLayoutRiskAsync(documentId, risk);
            if (DocumentId != documentId) return;
        }
        if (LayoutMarker is { } marker && !HardcoreMode.IsOn) _viewModel.Status = marker;
    }

    private async Task ExplainLayoutRiskAsync(string documentId, LayoutRisk? risk)
    {
        switch (risk?.Kind)
        {
            // Not when it is allowed already, or closed for another reason that allowing it wouldn't lift.
            case LayoutRiskKind.SuspectedHack when !RomHackNotice.IsFlagged(documentId) && Access.Kind == SaveAccessKind.SuspectedHack:
                RomHackNotice.MarkFlagged(documentId);
                var choice = await PadMenu.ShowAsync(_hostGrid, RomHackNotice.Title, RomHackNotice.Warning,
                    new PadOption(RomHackNotice.ReadOnlyOption, IconPath: "box"),
                    new PadOption(RomHackNotice.EditOption, Glyph: "!", Accent: UiTokens.Bad,
                        Detail: "You can change this later on its card."));
                if (choice == RomHackNotice.EditOption) _viewModel.AcceptHackRisk();
                break;
            case LayoutRiskKind.CorruptingLayout when CorruptingExplained.Add(documentId):
                await PadMenu.ShowAsync(_hostGrid, RomHackNotice.CorruptingTitle,
                    $"This save can only be viewed: {risk.Reason}", "OK");
                break;
        }
    }

    /// <summary>The NDS12 face (the chrome's PixelUI voice) for Skia text.</summary>
    internal static SKTypeface PixelTypeface() => PixelFont.Read();


    /// <summary>The tools' face; returns the face the player turned to, 0 for the boxes.</summary>
    private async Task<int> ShowToolsAsync()
    {
        while (_sessionsFor() is { } session)
        {
            // A tool the session can't run (bulk box tools on most ROM hacks, legality and
            // encounters on every one) is hidden instead of failing mid-flow.
            var groups = StorageToolsMenu.Build(new StorageToolsCapabilities(
                BoxTools: session.SupportsBoxTools,
                CreateMon: Guard.Allows(SaveAction.CreateMon),
                BatchEdit: Guard.Allows(SaveAction.BatchEdit),
                LivingDex: session.LivingDexBundle is not null,
                Battle: PKForge.Engine.StrategyService.GameOf(session) is not null,
                Legality: session.SupportsLegalityAnalysis,
                Encounters: session is PKForge.Engine.SaveEngineSession));
            var (answer, tab, row) = await AskOnDiscAsync(ToolsFace(groups));
            (_toolsTab, _toolsRow) = (tab, row);
            if (answer != FaceAnswer.Open) return NextFace(answer);
            switch (groups[tab].Rows[row].Entry)
            {
                // These turn the boxes into another mode: the hub steps aside for good.
                case StorageTool.MultiSelect: _fan = null; EnterSelectMode(); return 0;
                case StorageTool.BoxManager: _fan = null; OpenBoxManager(); return 0;
                case StorageTool.SortBoxes: await ShowSortMenuAsync(); break;
                case StorageTool.ImportFiles: await BulkImportAsync(); break;
                case StorageTool.ImportShowdown: await ImportShowdownTeamAsync(); break;
                case StorageTool.RandomTeam: await ShowRandomTeamAsync(); break;
                case StorageTool.EggFactory: await ShowEggFactoryAsync(); break;
                case StorageTool.LivingDex: await GenerateLivingDexAsync(); break;
                case StorageTool.DayCare: await DaycareEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case StorageTool.BatchEditor: await RunBatchEditorAsync(); break;
                case StorageTool.BattlePrep: await ShowBattlePrepAsync(); break;
                case StorageTool.TeamCheck: await ShowBattleAsync(session, BattleTool.Team); break;
                case StorageTool.SpeedTiers: await ShowBattleAsync(session, BattleTool.Speed); break;
                case StorageTool.BattleSets: await ShowBattleAsync(session, BattleTool.Sets); break;
                case StorageTool.Presets: await ShowPresetsMenuAsync(); break;
                case StorageTool.Rename: await ShowBatchRenameAsync(); break;
                case StorageTool.TrainerProfiles: await ShowTrainerProfilesAsync(); break;
                // Game-scoped on purpose: "how do I get it in the game I am editing". The
                // all-games answer lives in the Collection dex.
                case StorageTool.HowToGet:
                    await EncounterGallery.ShowGameScopedAsync(_hostGrid, _viewModel, session, () => _canvas.InvalidateSurface());
                    break;
                case StorageTool.FindItem: if (await ShowCheckAsync(CheckTool.Items)) return 0; break;
                // A tool that lands on a Pokémon leaves the hub, so the box shows where it went.
                case StorageTool.IvRanking: if (await ShowCheckAsync(CheckTool.Ivs)) return 0; break;
                case StorageTool.CollectionDex:
                {
                    var services = IPlatformApplication.Current?.Services;
                    var data = services?.GetService<IGameDataService>();
                    var sprites = services?.GetService<ISpriteService>();
                    if (data is not null && sprites is not null)
                        await CollectionDexPage.ShowAsync(_hostGrid, _viewModel, data, sprites);
                    break;
                }
                case StorageTool.LegalityCheck: if (await ShowCheckAsync(CheckTool.Legality)) return 0; break;
                case StorageTool.AuditReport: if (await ShowCheckAsync(CheckTool.Audit)) return 0; break;
                case StorageTool.NuzlockeReport: if (await ShowCheckAsync(CheckTool.Nuzlocke)) return 0; break;
                case StorageTool.ExportShowdown: await ExportBoxShowdownAsync(); break;
            }
        }
        return 0;
    }

    // Where Storage tools was left: coming back from a tool lands on the same tile.
    private int _toolsTab;
    private int _toolsRow;

    /// <summary>
    /// Looks through the whole save: who holds what, the best IVs, the illegal ones, the clones and
    /// the first catch of each place. True when it left for a Pokémon in its box, or marked some.
    /// </summary>
    private async Task<bool> ShowCheckAsync(CheckTool tool)
    {
        var services = IPlatformApplication.Current?.Services;
        if (_sessionsFor() is not { } session || services?.GetService<IGameDataService>() is not { } data || services.GetService<ISpriteService>() is not { } sprites) return false;
        bool Locked(int box, int slot) => DocumentId is { } document
            && (IsLocked(box) || Protection.IsMonLocked(document, box, slot, session.GetRngInfo(box, slot).Pid, _viewModel.OneList));
        var window = await CheckWindow.ShowAsync(_hostGrid, sprites, session, _viewModel, tool, SaveItemNames(data), Locked);
        if (window is null) return false;
        if (window.Marked is { Count: > 0 } marked)
        {
            if (!_viewModel.SelectMode) EnterSelectMode();
            _marking = false; // found and marked already: A takes them
            _viewModel.MarkSlots(marked);
            _viewModel.JumpTo(marked[0].Box, marked[0].Slot);
            RefreshFooter();
        }
        else if (window.Go is { } go) _viewModel.JumpTo(go.Box, go.Slot);
        else
        {
            if (window.Changed) RefreshLockedSlots();
            _canvas.InvalidateSurface();
            return false;
        }
        _canvas.InvalidateSurface();
        return true;
    }

    /// <param name="taken">Chosen already, by touch: nothing is asked.</param>
    private async Task ShowOrganizerMenuAsync(string? taken = null)
    {
        if (!await SettledHereAsync(anywhere: true)) return;
        var count = _viewModel.MarkedCount;
        if (taken is null) TakeMarked();
        var choice = taken ?? await AskInPanelAsync(ManyPages(count), count == 0 ? "select" : "main", many: true);
        if (await TryRunBulkAsync(choice))
        {
            _marking = false;
            EndMarks();
            _canvas.InvalidateSurface();
            RefreshFooter();
            return;
        }
        switch (choice)
        {
            case "Select all in this box" or "Select all in the party" or "Unmark this box" or "Unmark the party":
                _viewModel.ToggleBoxMarks();
                break;
            case "Select all boxes":
                _viewModel.MarkAllBoxes();
                break;
            case "Invert this box" or "Invert the party":
                _viewModel.InvertBoxMarks();
                break;
            case "Clear marks":
                _viewModel.ClearMarks();
                break;
            case "Mark Pokémon holding…":
                await ShowCheckAsync(CheckTool.Items);
                break;
            case "Move to box…":
            {
                if (_viewModel.MarksEmptyTheParty(moving: true)) { _viewModel.Status = PartyNeedsOne; return; }
                if (_viewModel.OneList)
                {
                    if (await PadMenu.ConfirmAsync(_hostGrid, $"Move {count} Pokémon?", "They go after your last Pokémon: Let's Go leaves no empty spaces.", "Move"))
                        await _viewModel.BulkMoveAsync(new SlotRef(0, 0));
                    return;
                }
                var slots = _viewModel.AllSlots;
                if (await StartSlotPicker.PickAsync(_hostGrid, "Move to which box?", slots, count) is not { } start) return;
                if (!await PadMenu.ConfirmAsync(_hostGrid, $"Move {count} Pokémon?", StartSlotPicker.Describe(slots, start, count) + ".", "Move"))
                    return;
                await _viewModel.BulkMoveAsync(start);
                break;
            }
            case CompareFlow.Choice:
                await CompareMarkedAsync();
                return;
            case "Move to another game…":
                await SendSelectionToGameAsync(copy: false);
                break;
            case "Copy to another game…":
                await SendSelectionToGameAsync(copy: true);
                break;
            case "Duplicate":
                await DuplicateSelectionAsync();
                break;
            case "Move to Bank":
                await SendSelectionToBankAsync(copy: false);
                break;
            case "Copy to Bank":
                await SendSelectionToBankAsync(copy: true);
                break;
            case "Send to Poképark":
                await SendToParkAsync([.. _viewModel.MarkedSlots], marked: true);
                break;
            case "Export (.pk files)":
            {
                var directory = System.IO.Path.Combine(FileSystem.CacheDirectory, "export");
                Directory.CreateDirectory(directory);
                var paths = _viewModel.BulkExport(directory);
                if (paths.Count == 0) return;
                await Share.Default.RequestAsync(new ShareMultipleFilesRequest
                {
                    Title = $"{paths.Count} Pokémon",
                    Files = paths.Select(p => new ShareFile(p)).ToList(),
                });
                _viewModel.Status = $"Exported {paths.Count} Pokémon.";
                break;
            }
            case "Save .pk files to a folder":
                await SavePkFilesAsync(_viewModel.MarkedSlots, $"{count} marked");
                break;
            case "Release":
                await ReleaseSelectionAsync();
                break;
            case "Box manager…":
                OpenBoxManager();
                return;
            default:
                return;
        }
        _canvas.InvalidateSurface();
        RefreshFooter();
    }

    private const string PartyNeedsOne = "Your party can't be left empty. Unmark one of them.";

    /// <summary>Says why the marked ones can't all leave this save, and returns true then.</summary>
    private bool MarksMustStay()
    {
        if ((_viewModel.MarksEmptyTheParty() ? PartyNeedsOne : _viewModel.WhyMarksStay()) is not { } why) return false;
        _viewModel.Status = why;
        return true;
    }

    /// <summary>Says why the Pokémon of this slot can't leave this save, and returns true then.</summary>
    private bool MustStay(int slot)
    {
        if (_sessionsFor()?.WhyStays(_viewModel.BoxIndex, slot) is not { } why) return false;
        _viewModel.Status = why;
        return true;
    }

    /// <summary>The open save as Home's shelf knows it; null when it is not on the shelf.</summary>
    internal static DetectedSave? OpenGame()
    {
        var services = IPlatformApplication.Current?.Services;
        return services?.GetService<ISaveSessionService>()?.Current?.Document.DocumentId is { } open
            ? services.GetService<SavePickerViewModel>()?.Saves.FirstOrDefault(s => s.DocumentId == open)
            : null;
    }

    /// <summary>What stands at <paramref name="slots"/>, in their order: read before a write changes them.</summary>
    private SlotSummary[] Standing(IEnumerable<(int Box, int Slot)> slots)
    {
        var all = _viewModel.AllSlots;
        return [.. slots.Select(m => all.FirstOrDefault(s => s.Box == m.Box && s.Slot == m.Slot)).OfType<SlotSummary>()];
    }

    /// <summary>The cartridge scene of a duplicate in this game.</summary>
    private TransferScene Duplicated(IEnumerable<(int Box, int Slot)> slots) =>
        TransferScene.Duplicate(OpenGame(), _viewModel.Save?.Generation ?? 0,
            Standing(slots.Take(TransferScenePaint.MaxMembers(TransferSceneKind.Duplicate))), _sprites, BdspIcons.AppliesTo(_viewModel.Save?.Format));

    /// <summary>Sends Pokémon of this save to the Poképark, as many as there is room for; they stay here too.</summary>
    private async Task SendToParkAsync(IReadOnlyList<(int Box, int Slot)> slots, bool marked = false)
    {
        var sent = IPlatformApplication.Current!.Services.GetRequiredService<PokeparkService>().AddSaveVisitors(slots);
        if (sent.Arrival is { } arrival)
        {
            // The marks stay when some could not go: the player sees what the rest is about.
            if (marked && sent.Left is null) _viewModel.ClearMarksQuietly();
            _canvas.InvalidateSurface();
            // The scene says who moved in; what is left to say is said once it has ended.
            if (await ParkArrivalOverlay.PlayAsync(_hostGrid, sent.Joined, arrival, _sprites))
            {
                if (sent.Left is { } left) _viewModel.Status = left;
                return;
            }
        }
        _viewModel.Status = sent.Message;
    }

    /// <summary>A marked Pokémon's name for a message: its nickname, else its species, never a file name.</summary>
    private string MonName(int box, int slot)
    {
        if (_viewModel.AllSlots.FirstOrDefault(s => s.Box == box && s.Slot == slot) is { Nickname: { Length: > 0 } nick })
            return Kit.Tidy(nick);
        // The snapshot can lag behind the session: the exported Pokémon names itself.
        if (_sessionsFor() is { } session && IPlatformApplication.Current?.Services.GetService<ISaveEngine>() is { } engine)
        {
            var export = session.ExportSlot(box, slot);
            if (engine.TryDescribeEntity(export.Data, _viewModel.ConnectedName, export.Format) is { Nickname: { Length: > 0 } name })
                return Kit.Tidy(name);
        }
        return "A Pokémon";
    }

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    /// <summary>The Pokémon at <paramref name="slots"/> as the portal shows them leaving: read
    /// before a transfer empties their slots.</summary>
    private PortalSource[] PortalSources(IEnumerable<(int Box, int Slot)> slots)
    {
        var all = _viewModel.AllSlots;
        var shown = _viewModel.BoxIndex;
        return
        [
            .. slots.Take(PortalPaint.MaxMembers)
                .Select(m => (Mark: m, Summary: all.FirstOrDefault(s => s.Box == m.Box && s.Slot == m.Slot)))
                .Where(x => x.Summary is { Species: not null })
                .Select(x => new PortalSource(x.Summary!, shown >= 0 && x.Mark.Box == shown ? x.Mark.Slot : null)),
        ];
    }

    /// <summary>The transfer portal over the box, once a send has succeeded.</summary>
    private void PlayPortal(PortalSource[] leaving) =>
        PortalOverlay.Play(_hostGrid, _canvas, leaving, _sprites, BdspIcons.AppliesTo(_viewModel.Save?.Format), _viewModel.SelectedSlot, _dial.Portal(BoxSlots().Length));

    /// <summary>Clones every marked mon into the first free box slots. One write.</summary>
    private async Task DuplicateSelectionAsync()
    {
        if (_sessionsFor() is null) return;
        var sources = _viewModel.MarkedSlots.ToArray();
        var used = new HashSet<(int Box, int Slot)>();
        using var scene = Duplicated(sources);
        var ok = await _viewModel.RunMutationAsync(s =>
        {
            var cloned = 0;
            foreach (var source in sources)
            {
                (int Box, int Slot)? landing = null;
                foreach (var cand in _viewModel.Save!.Slots.Where(x => x.Box >= 0))
                {
                    if (used.Contains((cand.Box, cand.Slot))) continue;
                    if (!s.ReadEntity(cand.Box, cand.Slot).IsEmpty) continue; // live check: never overwrite
                    landing = (cand.Box, cand.Slot);
                    break;
                }
                if (landing is null) break;
                if (s.DuplicateSlot(source.Box, source.Slot, landing.Value.Box, landing.Value.Slot))
                {
                    used.Add(landing.Value);
                    cloned++;
                }
            }
            return new GenerationOutcome(cloned > 0,
                cloned == 0 ? "No Pokémon could be duplicated. Check free storage."
                : $"{cloned} Pokémon duplicated." + (cloned < sources.Length ? $" {sources.Length - cloned} couldn't be duplicated." : ""));
        }, Math.Max(0, _viewModel.SelectedSlot), action: SaveAction.Duplicate);
        _viewModel.RefreshAllSlots();
        if (!ok) return;
        _viewModel.ClearMarksQuietly();
        _canvas.InvalidateSurface();
        await scene.PlayAsync(_hostGrid, _viewModel.Status);
    }

    /// <summary>Deposits every marked mon in the Bank, all or none: every one is read first,
    /// the Bank takes them in one write, and only then does a move empty the slots in one safe
    /// save write (a failed save write takes the deposits back out of the Bank).</summary>
    private async Task SendSelectionToBankAsync(bool copy)
    {
        var session = _sessionsFor();
        var bank = IPlatformApplication.Current?.Services.GetService<IBankService>();
        var engine = IPlatformApplication.Current?.Services.GetService<ISaveEngine>();
        if (session is null || bank is null || engine is null) return;
        if (!copy && MarksMustStay()) return;

        var marked = _viewModel.MarkedSlots.ToArray();
        var deposits = new List<BankDeposit>(marked.Length);
        foreach (var (box, markedSlot) in marked)
        {
            var export = session.ExportSlot(box, markedSlot);
            if (engine.TryDescribeEntity(export.Data, _viewModel.ConnectedName, export.Format) is not { } info)
            {
                _viewModel.Status = $"Nothing was sent: {BoxBrowserViewModel.SlotLabel(box, markedSlot)} couldn't be read for the Bank.";
                return;
            }
            deposits.Add(new BankDeposit(export.Data, info));
        }
        var leaving = PortalSources(marked);
        var outcome = await PKForge.Engine.BankTransfers.DepositAsync(bank, deposits,
            copy ? null : () => LetGoAsync(marked));
        if (outcome.Success && copy) _viewModel.ClearMarksQuietly();
        if (outcome.Success) _viewModel.ReportWrite(outcome.Message);
        else _viewModel.Status = outcome.Message;
        if (outcome.Success) PlayPortal(leaving);
    }

    private async Task ReleaseSelectionAsync()
    {
        if (MarksMustStay()) return;
        var docId = DocumentId;
        var session = _sessionsFor();
        if (docId is not null && session is not null)
        {
            var locked = _viewModel.MarkedSlots
                .Where(m => !Protection.CanRelease(docId, m.Box, m.Slot, session.GetRngInfo(m.Box, m.Slot).Pid, _viewModel.OneList))
                .ToList();
            if (locked.Count > 0)
            {
                _viewModel.Status = locked.Count == 1
                    ? "A marked Pokémon is locked. Unlock or unmark it."
                    : $"{locked.Count} marked Pokémon are locked. Unlock or unmark them.";
                return;
            }
        }
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, $"Release {_viewModel.MarkedCount} Pokémon?",
            "Restore points can undo it.",
            "Release all");
        if (!confirmed) return;
        await _viewModel.BulkReleaseAsync();
    }

    /// <summary>Multi-pick .pk files and import them into this box's empty slots (one write).</summary>
    private async Task BulkImportAsync()
    {
        if (Denied(SaveAction.CreateMon)) return;
        var picker = IPlatformApplication.Current?.Services.GetService<IDocumentPicker>();
        var access = IPlatformApplication.Current?.Services.GetService<ISaveFileAccess>();
        if (picker is null || access is null) return;

        var documents = await picker.PickManyAsync();
        if (documents.Count == 0) return;

        var payloads = new List<(byte[] Bytes, string Name)>();
        foreach (var document in documents)
            payloads.Add(((await access.ReadAsync(document.DocumentId)).ToArray(), document.DisplayName));

        // Let's Go fills its boxes one after the other: only its last one has room.
        var empties = new Queue<SlotRef>(_viewModel.OneList && _viewModel.BoxIndex >= 0 ? SlotPlanning.FreeSlotsFrom(_viewModel.AllSlots, null)
            : _viewModel.VisibleSlots.Where(s => s.Species is null).Select(s => new SlotRef(s.Box, s.Slot)));
        await _viewModel.RunMutationAsync(session =>
        {
            var imported = 0;
            var failed = 0;
            foreach (var (bytes, name) in payloads)
            {
                // Checked on the save itself: another write may have come first.
                while (empties.TryPeek(out var room) && !session.ReadEntity(room.Box, room.Slot).IsEmpty) empties.Dequeue();
                if (empties.Count == 0) break;
                // The file extension (".pb8" vs ".pk8") names the format, as in PKHeX's own loader.
                if (session.ImportSlot(empties.Peek().Box, empties.Peek().Slot, bytes, name)) { empties.Dequeue(); imported++; }
                else failed++;
            }
            return new GenerationOutcome(imported > 0,
                $"Imported {imported} Pokémon." + (failed > 0 ? $" {Words.Count(failed, "file")} not recognized." : ""));
        }, Math.Max(0, _viewModel.SelectedSlot), action: SaveAction.CreateMon);
        _viewModel.RefreshAllSlots();
        _canvas.InvalidateSurface();
    }

    /// <summary>Paste a full Showdown team: every set is previewed with its legality, then placed into chosen empty slots.</summary>
    private Task ImportShowdownTeamAsync() => ImportShowdownPreviewedAsync("Import Showdown team");

    /// <summary>Every mon in the current box as one Showdown text: copy or share.</summary>
    private async Task ExportBoxShowdownAsync()
    {
        var session = _sessionsFor();
        if (session is null) return;
        var sets = _viewModel.VisibleSlots
            .Where(s => s.Species is not null)
            .Select(s => session.GetShowdownText(_viewModel.BoxIndex, s.Slot));
        var text = string.Join("\n\n", sets);
        if (text.Length == 0) { _viewModel.Status = "This box is empty."; return; }
        var choice = await PadMenu.ShowAsync(_hostGrid, "Box as Showdown team", null, "Copy to clipboard", "Share as file", "Close");
        switch (choice)
        {
            case "Copy to clipboard":
                await Clipboard.Default.SetTextAsync(text);
                _viewModel.Status = "Box copied as Showdown text.";
                return;
            case "Share as file":
                var path = System.IO.Path.Combine(FileSystem.CacheDirectory, $"box-{_viewModel.BoxIndex + 1}.txt");
                await File.WriteAllTextAsync(path, text);
                await Share.Default.RequestAsync(new ShareFileRequest { Title = "Showdown team", File = new ShareFile(path) });
                return;
        }
    }

    /// <summary>Fills the entire PC with a legal living dex (explicitly destructive; heavily confirmed).</summary>
    private async Task GenerateLivingDexAsync()
    {
        if (Denied(SaveAction.CreateMon)) return;
        var session = _sessionsFor();
        if (session is null) { _viewModel.Status = "No save is open."; return; }
        // The bundle is chosen by the save's exact game: Sword/Shield, Legends: Arceus and
        // Brilliant Diamond/Shining Pearl are all generation 8 but store different formats.
        if (session.LivingDexBundle is not { } bundleName)
        {
            await PadMenu.ShowAsync(_hostGrid, "No living dex for this game",
                "PKForge has none for this game yet.", "OK");
            return;
        }
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Generate living dex?",
            "This replaces every box with one legal Pokémon of each species. " +
            "Restore points can undo it.",
            "Fill my boxes");
        if (!confirmed) return;

        byte[] bundle;
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync($"dex/{bundleName}");
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            bundle = memory.ToArray();
        }
        catch
        {
            await PadMenu.ShowAsync(_hostGrid, "No living dex for this game",
                "Its file is missing from the app.", "OK");
            return;
        }

        var overlay = LoadingOverlay.Show(_hostGrid, "Filling the living dex…");
        GenerationOutcome? outcome = null;
        try
        {
            await _viewModel.RunMutationAsync(s =>
            {
                outcome = ((ILegalizerService)IPlatformApplication.Current!.Services.GetRequiredService(typeof(ILegalizerService)))
                    .FillLivingDex(s, bundle, (done, total) => overlay.Report(done, total));
                return outcome;
            }, Math.Max(0, _viewModel.SelectedSlot), action: SaveAction.CreateMon);
            _viewModel.RefreshAllSlots();
            _canvas.InvalidateSurface();
        }
        finally
        {
            overlay.Close();
        }
        // A refusal (a file made for another game, a damaged file) is said in a dialog,
        // not only on the status line the player may not be looking at.
        if (outcome is { Success: false } refused)
            await PadMenu.ShowAsync(_hostGrid, "Living dex not generated", refused.Message, "OK");
    }

    private async Task ExportBoxShowdownFromEngineAsync()
    {
        var session = _sessionsFor();
        if (session is null) return;
        var text = session.ExportBoxShowdown(_viewModel.BoxIndex);
        if (text.Length == 0) { _viewModel.Status = "This box is empty"; return; }
        var path = Path.Combine(FileSystem.CacheDirectory, $"box-{_viewModel.BoxIndex + 1:00}-showdown.txt");
        File.WriteAllText(path, text);
        await Share.Default.RequestAsync(new ShareFileRequest { Title = $"Box {_viewModel.BoxIndex + 1:00} Showdown", File = new ShareFile(path) });
    }

    private Task ImportShowdownSetsToBoxAsync() => ImportShowdownPreviewedAsync("Import Showdown sets");

    /// <summary>The speedrunner view: PID, EC, IVs, and a shiny-safe nature reroll.</summary>
    private async Task ShowRngAsync(int slot)
    {
        var session = _sessionsFor();
        if (session is null) return;
        var box = _viewModel.BoxIndex;
        var rng = session.GetRngInfo(box, slot);
        if (!rng.NatureRerollSupported)
        {
            _viewModel.Status = "This generation has no natures";
            return;
        }

        const string Reroll = "Reroll nature (keeps shiny)";
        var data = IPlatformApplication.Current!.Services.GetRequiredService<IGameDataService>();
        string[] options = Guard.CanEditMon ? [Reroll, "Close"] : ["Close"];
        while (true)
        {
            var message = string.Join('\n',
                $"PID: {rng.Pid:X8}",
                rng.EncryptionConstant is { } ec ? $"EC: {ec:X8}" : "EC: not in this generation",
                $"IVs: {string.Join("/", rng.IVs)}",
                $"Nature: {data.NatureNames[Math.Clamp(rng.Nature, 0, data.NatureNames.Count - 1)]}",
                $"Shiny: {(rng.Shiny ? "Yes" : "No")}");
            // A nature reroll edits the mon, so Hardcore mode hides the affordance and leaves
            // the read-out (PID, EC, IVs) alone - viewing stays, editing does not.
            if (HardcoreMode.IsOn) message += "\n" + HardcoreMode.StatusLine;
            if (await PadMenu.ShowAsync(_hostGrid, "RNG / IVs", message, options) != Reroll) return;

            // Ids come from the pick itself: an index into a filtered name list skipped Hardy
            // and shifted every choice by one.
            var preview = NaturePicker.Service?.PreviewSlot(session, box, slot);
            var picked = await NaturePicker.ShowAsync(_hostGrid, data.NatureNames, rng.Nature, preview, "Pick a nature");
            if (picked is null) continue;
            var nature = picked.Id;
            await _viewModel.RunMutationAsync(s => s.RerollNatureKeepShiny(box, slot, nature)
                ? new GenerationOutcome(true, "Nature rerolled; shiny state kept.")
                : new GenerationOutcome(false, "Could not find a matching PID. Try again."), slot);
            _canvas.InvalidateSurface();
            // The reroll wrote the save: the next window reads the slot again, where it is now.
            session = _sessionsFor();
            if (session is null || _viewModel.SelectedSlot < 0) return;
            (box, slot) = (_viewModel.BoxIndex, _viewModel.SelectedSlot);
            rng = session.GetRngInfo(box, slot);
        }
    }

    /// <summary>One confirmed, backed-up write that repairs every flagged slot.</summary>
    private async Task LegalizeAllIllegalAsync(IReadOnlyList<SlotLegality> illegal)
    {
        var session = _sessionsFor();
        var legalizer = IPlatformApplication.Current?.Services.GetService<ILegalizerService>();
        if (session is null || legalizer is null) return;

        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Legalize all illegal?",
            $"{illegal.Count} Pokémon. Their PID, nature or IVs may change. " +
            "Restore points can undo it.", "Legalize");
        if (!confirmed) return;

        var targets = illegal.Select(v => (v.Box, v.Slot)).ToList();
        var overlay = LoadingOverlay.Show(_hostGrid, "Legalizing…");
        try
        {
            var ok = await _viewModel.RunMutationAsync(
                s => legalizer.LegalizeSlots(s, targets, (done, total) => overlay.Report(done, total)),
                Math.Max(0, _viewModel.SelectedSlot),
                refreshSlot: false,
                changeDescription: $"Legalize {targets.Count} flagged Pokémon",
                action: SaveAction.EditMon);
            _viewModel.RefreshAllSlots();
            _canvas.InvalidateSurface();
            if (!ok)
                await PadMenu.ShowAsync(_hostGrid, "Legalize all", _viewModel.Status, "OK");
        }
        finally
        {
            overlay.Close();
        }
    }

    /// <summary>Mass egg generation: living egg dex, or one species filling this box.</summary>
    private async Task ShowEggFactoryAsync()
    {
        if (Denied(SaveAction.CreateMon)) return;
        var session = _sessionsFor();
        if (session is null) return;
        var legalizer = IPlatformApplication.Current!.Services.GetRequiredService<ILegalizerService>();
        var data = IPlatformApplication.Current!.Services.GetRequiredService<IGameDataService>();

        var choice = await PadMenu.ShowAsync(_hostGrid, "Egg factory", "Eggs go into empty slots.",
            new PadOption("One egg of every species", IconPath: "egg", Detail: "One per evolution line."),
            new PadOption("Pick a species…", IconPath: "pokedex"));
        if (choice is null) return;

        IReadOnlyList<int> species;
        if (choice == "Pick a species…")
        {
            var picked = await PokedexPicker.ShowAsync(_hostGrid, data, session);
            if (picked is null) return;
            species = [picked.Id];
        }
        else
        {
            species = Enumerable.Range(1, Math.Min(data.SpeciesNames.Count - 1, session.GetDexProgress().Total))
                .Where(id => data.SpeciesNames[id].Length > 0)
                .ToList();
        }

        var caps = session.GetTrainingCaps();
        var statKind = caps.IvMax == 15 ? "DVs" : "IVs";
        // Both are a yes or a no; backing out of either makes no egg.
        var perfect = $"Yes, 6{(caps.IvMax == 15 ? "DV" : "IV")}";
        if (await PadMenu.ShowAsync(_hostGrid, $"Perfect {statKind}?", $"Every egg gets {caps.IvMax} {statKind} in all six stats.", perfect, "No, random") is not { } ivs) return;
        if (await PadMenu.ShowAsync(_hostGrid, "Shiny eggs?", "Every egg hatches shiny.", "Yes, shiny", "No") is not { } sparkle) return;
        var (maxIv, shiny) = (ivs == perfect, sparkle == "Yes, shiny");

        var options = new Domain.EggOptions(maxIv, shiny);
        var overlay = LoadingOverlay.Show(_hostGrid, "Generating eggs…");
        try
        {
            var list = species;
            await _viewModel.RunMutationAsync(s => legalizer.GenerateEggs(s, list, options,
                (done, total) => overlay.Report(done, total)), Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false);
            _viewModel.RefreshAllSlots();
            _canvas.InvalidateSurface();
        }
        finally { overlay.Close(); }
    }

    /// <summary>One-tap battle preparation: heal, PP Max, flat rules - one backed-up write per action.</summary>
    private async Task ShowBattlePrepAsync()
    {
        if (Denied(SaveAction.BatchEdit)) return;
        var session = _sessionsFor();
        if (session is null) return;
        var choice = await PadMenu.ShowAsync(_hostGrid, "Battle prep", null,
            new PadOption("Heal party", IconPath: "heal"),
            new PadOption("Heal all (party + boxes)", IconPath: "heal"),
            new PadOption("PP Max all moves", IconPath: "moves", Detail: "PP Ups too. Locked boxes are skipped."),
            new PadOption("Set party to Lv50 (flat rules)", IconPath: "level"),
            new PadOption("Set all to Lv100", IconPath: "level", Detail: "Locked boxes are skipped."));
        if (choice is null) return;

        var party = new[] { -1 };
        var everywhere = PartyAndUnlockedBoxes();
        var everywhereText = everywhere.Count == 1
            ? "the party only (every box is locked)"
            : "the party and every unlocked box";
        IReadOnlyList<string> instructions;
        IReadOnlyList<int> boxes;
        string what;
        if (choice == "Heal party")
        {
            instructions = ["Heal"];
            boxes = party;
            what = "the party";
        }
        else if (choice == "Heal all (party + boxes)")
        {
            instructions = ["Heal"];
            boxes = everywhere;
            what = everywhereText;
        }
        else if (choice == "PP Max all moves")
        {
            // PP Ups persist even in box storage; current PP only lives in party data,
            // so HealPP tops off the party and is a no-op write for boxed mons.
            instructions = ["Move1_PPUps=3", "Move2_PPUps=3", "Move3_PPUps=3", "Move4_PPUps=3", "HealPP"];
            boxes = everywhere;
            what = everywhereText;
        }
        else if (choice == "Set party to Lv50 (flat rules)")
        {
            instructions = ["Level=50"];
            boxes = party;
            what = "the party";
        }
        else
        {
            instructions = ["Level=100"];
            boxes = everywhere;
            what = everywhereText;
        }

        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, $"{choice}?",
            $"Applies to {what}.", choice);
        if (!confirmed) return;

        await _viewModel.RunMutationAsync(s =>
        {
            var touched = s.BatchApply(instructions, boxes);
            return touched > 0
                ? new GenerationOutcome(true, $"{choice} applied to {touched} Pokémon.")
                : new GenerationOutcome(false, "Nothing to edit there.");
        }, Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false, action: SaveAction.BatchEdit);
        _viewModel.RefreshAllSlots();
        _canvas.InvalidateSurface();
    }

    /// <summary>The party plus every unlocked box: battle prep's whole-save scope.</summary>
    private IReadOnlyList<int> PartyAndUnlockedBoxes()
    {
        var docId = DocumentId;
        return [-1, .. Enumerable.Range(0, _viewModel.BoxCount)
            .Where(box => !IsLocked(box))];
    }

    // Where Save data was left: coming back from an editor lands on the same group and row.
    private int _saveDataTab;
    private int _saveDataRow;

    /// <summary>
    /// Save data: the trainer card at the left, the save's tools grouped by intent at the
    /// right (<see cref="SaveDataMenu"/>). Closing a tool comes back here, on the same row.
    /// </summary>
    private async Task<int> ShowSaveDataAsync()
    {
        // Started as a discarded task: a failure has to be caught here, or Y would do nothing.
        try { return await ShowSaveDataCoreAsync(); }
        catch (Exception error)
        {
            AppLog.Error("save-data", "Save data could not be shown", error);
            _viewModel.Status = $"Save data couldn't be opened. {Domain.ErrorText.Plain(error)}";
            return 0;
        }
    }

    private async Task<int> ShowSaveDataCoreAsync()
    {
        // The lower screen tells the save's story while the menu is open; a tool that has its own
        // lower screen claims it above, and closing the tool brings the story back.
        var second = IPlatformApplication.Current?.Services.GetService<SecondScreenState>();
        using var claim = second?.Routes.OpenOverlay(SecondScreenOwner.SaveData);
        try { return await ShowSaveDataLoopAsync(second); }
        finally
        {
            if (second is not null) second.SaveDataLower = null;
            _saveStory = null;
        }
    }

    private async Task<int> ShowSaveDataLoopAsync(SecondScreenState? second)
    {
        while (_sessionsFor() is { } session)
        {
            await ShowSaveStoryAsync(session, second);
            var groups = SaveDataMenu.Build(SaveDataCapabilitiesOf(session));
            var (answer, tab, row) = await AskOnDiscAsync(SaveFace(session, groups));
            (_saveDataTab, _saveDataRow) = (tab, row);
            if (answer != FaceAnswer.Open) return NextFace(answer);
            switch (groups[tab].Rows[row].Entry)
            {
                case SaveDataEntry.TrainerCard: await ShowTrainerCardAsync(); break;
                case SaveDataEntry.HallOfFame: await ShowHallOfFameAsync(session); break;
                case SaveDataEntry.Pokedex: await ShowDexMenuAsync(); _saveDataDex = null; break;
                case SaveDataEntry.TrainerRecords: await ShowTrainerRecordsAsync(); break;
                case SaveDataEntry.Fashion: await ShowFashionAsync(); break;
                case SaveDataEntry.Compass: await ShowCompassSettingsAsync(session); break;
                case SaveDataEntry.Bag: await ShowBagAsync(); break;
                case SaveDataEntry.PokeBeans: await PokeBeansEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.PoffinCase or SaveDataEntry.PokeblockCase: await ContestTreatsEditor.ShowAsync(_hostGrid, _sprites, session, _viewModel); break;
                case SaveDataEntry.Underground: await SinnohUndergroundEditor.ShowAsync(_hostGrid, _sprites, session, _viewModel); break;
                case SaveDataEntry.GrandUnderground: await GrandUndergroundEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.EventFlags: await FlagsWindow.ShowAsync(_hostGrid, _sprites, session, _viewModel); break;
                case SaveDataEntry.HoneyTrees when TouchMode.On: await SisterWindows.ShowAsync(_hostGrid, _sprites, _sessionsFor, _viewModel, Sister.Honey); break;
                case SaveDataEntry.HoneyTrees: await HoneyTreeEditor.ShowAsync(_hostGrid, _sprites, session, _viewModel); break;
                case SaveDataEntry.Pokewalker: await PokewalkerEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.Raids: await RaidEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.ZygardeCells: await ZygardeCellEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.FestivalPlaza: await FestivalPlazaEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.SuperTraining: await SuperTrainingSaveEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.World: await WorldEventsMenu.ShowAsync(_hostGrid, _sessionsFor, _viewModel); break;
                case SaveDataEntry.EventGallery:
                    await MysteryGiftPage.ShowAsync(_hostGrid, _viewModel, session, targetSlot: null, () => _canvas.InvalidateSurface());
                    break;
                case SaveDataEntry.GiftInbox: await MysteryGiftPage.ShowAsync(_hostGrid, _viewModel, session, targetSlot: null, () => _canvas.InvalidateSurface(), GiftDoor.InSave); break;
                case SaveDataEntry.KeyItemEvents when TouchMode.On: await SisterWindows.ShowAsync(_hostGrid, _sprites, _sessionsFor, _viewModel, Sister.KeyItems); break;
                case SaveDataEntry.KeyItemEvents: await KeyItemEventsEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.EReader: await EReaderEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.PalPark: await PalParkEditor.ShowAsync(_hostGrid, _sprites, session, _viewModel, box => WallOf(session, box)); break;
                case SaveDataEntry.SaveBlocks: await SaveBlockEditor.ShowAsync(_hostGrid, session, _viewModel); break;
                case SaveDataEntry.Bytes: await HexEditorPage.ShowAsync(_hostGrid, _viewModel, session); break;
                case SaveDataEntry.Export: await ExportModifiedSaveAsync(session); return 0;
                case SaveDataEntry.RestorePoints: await RestoreWindow.ShowAsync(_hostGrid, _sprites); break;
                case SaveDataEntry.Close: await Navigation.PopAsync(); return 0;
            }
        }
        return 0;
    }

    /// <summary>A menu opened from a button stopped on an error: say so instead of doing nothing.</summary>
    private void ReportScreenError(Exception error) =>
        _viewModel.Status = $"That screen couldn't be opened. {Domain.ErrorText.Plain(error)}";

    /// <summary>
    /// What Save data offers for this save. Each probe is fenced: a service that cannot read
    /// this save (a ROM hack engine, a damaged block) leaves its entry out instead of keeping
    /// the whole hub shut.
    /// </summary>
    private SaveDataCapabilities SaveDataCapabilitiesOf(ISaveEngineSession session)
    {
        var core = Fenced("core", () => Engine.SaveDataSupport.Of(session), Engine.SaveDataCoreSupport.All with { Pokedex = false, TrainerRecords = false, Bag = false, GiftInbox = false });
        return new SaveDataCapabilities(
            Fashion: Probe(nameof(SaveDataCapabilities.Fashion), () => session.SupportsLegalFashionUnlock && Guard.Allows(SaveAction.EditTrainer)),
            Compass: Probe(nameof(SaveDataCapabilities.Compass), () => session.SupportsCompassSettings && Guard.Allows(SaveAction.EditTrainer)),
            PokeBeans: Probe(nameof(SaveDataCapabilities.PokeBeans), () => session.GetPokeBeans().Count != 0),
            GrandUnderground: Probe(nameof(SaveDataCapabilities.GrandUnderground), () => session.GetGrandUndergroundItems().Count != 0 && Guard.Allows(SaveAction.EditInventory)),
            // Viewable in Hardcore mode; these editors refuse writes themselves.
            EventFlags: Probe(nameof(SaveDataCapabilities.EventFlags), () => Engine.EventFlagService.IsSupported(session)),
            World: Probe(nameof(SaveDataCapabilities.World), () => WorldEventsMenu.HasAny(session)),
            // A save the event archive has no profile for (a ROM hack engine) would open onto an empty gallery.
            EventGallery: Probe(nameof(SaveDataCapabilities.EventGallery), () => Guard.Allows(SaveAction.InjectEvent)
                && IPlatformApplication.Current?.Services.GetService<IEventDatabaseService>()?.GetSaveProfile(session) is not null),
            KeyItemEvents: Probe(nameof(SaveDataCapabilities.KeyItemEvents), () => Engine.KeyItemEventService.IsSupported(session)),
            Bytes: Probe(nameof(SaveDataCapabilities.Bytes), () => Guard.Allows(SaveAction.WriteRawBytes)),
            SaveBlocks: Probe(nameof(SaveDataCapabilities.SaveBlocks), () => Engine.SaveBlockEditorService.IsSupported(session)),
            HoneyTrees: Probe(nameof(SaveDataCapabilities.HoneyTrees), () => Engine.HoneyTreeService.IsSupported(session)),
            HallOfFame: Probe(nameof(SaveDataCapabilities.HallOfFame), () => Engine.HallOfFameService.IsSupported(session)),
            Raids: Probe(nameof(SaveDataCapabilities.Raids), () => Engine.RaidService.IsSupported(session)),
            PoffinCase: Probe(nameof(SaveDataCapabilities.PoffinCase), () => (Engine.TreatCaseService.GetKind(session) is Engine.TreatCaseKind.Poffins4 or Engine.TreatCaseKind.Poffins8b) && Guard.Allows(SaveAction.EditInventory)),
            PokeblockCase: Probe(nameof(SaveDataCapabilities.PokeblockCase), () => (Engine.TreatCaseService.GetKind(session) is Engine.TreatCaseKind.PokeBlocks3 or Engine.TreatCaseKind.PokeBlocks6) && Guard.Allows(SaveAction.EditInventory)),
            Underground: Probe(nameof(SaveDataCapabilities.Underground), () => Engine.SinnohUndergroundService.IsSupported(session) && Guard.Allows(SaveAction.EditInventory)),
            ZygardeCells: Probe(nameof(SaveDataCapabilities.ZygardeCells), () => Engine.ZygardeCellService.IsSupported(session)),
            FestivalPlaza: Probe(nameof(SaveDataCapabilities.FestivalPlaza), () => Engine.FestivalPlazaService.IsSupported(session)),
            SuperTraining: Probe(nameof(SaveDataCapabilities.SuperTraining), () => Engine.SuperTrainingService.IsSupported(session)),
            Pokewalker: Probe(nameof(SaveDataCapabilities.Pokewalker), () => Engine.PokewalkerService.IsSupported(session)),
            EReader: Probe(nameof(SaveDataCapabilities.EReader), () => Engine.EReaderService.IsSupported(session)),
            PalPark: Probe(nameof(SaveDataCapabilities.PalPark), () => Engine.PalParkService.IsSupported(session)),
            TrainerCard: core.TrainerCard, Pokedex: core.Pokedex, TrainerRecords: core.TrainerRecords,
            Bag: core.Bag, GiftInbox: core.GiftInbox);

        bool Probe(string what, Func<bool> probe) => Fenced(what, probe, false);

        static T Fenced<T>(string what, Func<T> probe, T fallback)
        {
            try { return probe(); }
            catch (Exception error)
            {
                AppLog.Warn("save-data", $"{what} probe failed, entry hidden: {error.GetType().Name}: {error.Message}");
                return fallback;
            }
        }
    }

    // The story on Save data's lower screen; kept so a reload can let its images go.
    private SaveStory? _saveStory;

    /// <summary>
    /// Save data's lower screen: the game's banner and logo, its badges and dates as the trainer
    /// card reads them, the restore points PKForge keeps for this file, and where the file lives.
    /// Read again each time the menu shows, so a badge or date changed in a tool is there on return.
    /// </summary>
    private async Task ShowSaveStoryAsync(ISaveEngineSession session, SecondScreenState? second)
    {
        try
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var game = OpenGame();
            var details = Engine.TrainerCardService.IsSupported(session) ? Engine.TrainerCardService.Get(session) : null;
            var badges = details is { SupportsBadges: true } ? details.Badges : [];
            // A date at the field's floor is the game's empty date (a Hall of Fame never entered), not a day.
            static DateTime? Set(TrainerDateField field) => field.Supported && field.Value is { } when && when > field.Min ? when : null;
            string? Day(TrainerDateField field) => Set(field) is { } when ? when.ToString("yyyy-MM-dd", inv) : null;
            string When(DateTime when, bool hasTime) =>
                when.Year != DateTime.Now.Year ? when.ToString("yyyy-MM-dd", inv)
                : hasTime ? $"{when.ToString("MMM d", inv)} · {when.ToString("HH:mm", inv)}" : when.ToString("MMM d", inv);
            var fame = details is { HallOfFameDate.Supported: true } ? Day(details.HallOfFameDate) ?? "" : null;
            // No date on the profile, yet teams on record (added here, say): the first one's day, else how many.
            if (fame is "" && Engine.HallOfFameService.IsSupported(session) && Engine.HallOfFameService.Get(session).Teams is { Count: > 0 } teams)
                fame = teams.FirstOrDefault(t => t.Date is not null)?.Date?.ToString("yyyy-MM-dd", inv) ?? (teams.Count == 1 ? "1 team" : $"{teams.Count} teams");
            // The game's own date of its last save, else the file's.
            var last = details is not null && Set(details.LastSaved) is { } saved ? When(saved, details.LastSaved.HasTime)
                : (_viewModel.WrittenAt ?? game?.LastModified) is { } modified ? When(modified.LocalDateTime, true) : null;

            var services = IPlatformApplication.Current?.Services;
            int? points = null;
            if (services?.GetService<IBackupService>() is { } backups && services.GetService<ISaveSessionService>()?.Current is { } open)
                points = (await backups.ListAsync()).Count(info => info.BelongsTo(open.Document.DocumentId, open.Snapshot));

            SKImage? Load(string? path)
            {
                if (path is null || !File.Exists(path)) return null;
                try { return SKImage.FromEncodedData(path); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
            }
            var hero = game is null ? null : Load(GameArt.GetHero(game) ?? (game.ArtLabel is { } art ? await GameArt.GetHeroAsync(art) : null));
            var logo = game is null ? null : Load(await GameArt.GetLogoAsync(game));

            var story = new SaveStory(hero, logo, game?.GameLabel ?? _viewModel.ConnectedName,
                badges.Count(b => b.Obtained), badges.Count,
                Day(details?.StartDate ?? new TrainerDateField(false, null, false, default, default)), fame, last, points,
                game is null ? "" : SaveDescriptions.EmulatorName(game.Emulator), game?.FileName ?? _viewModel.ConnectedName);
            _saveStory?.Hero?.Dispose();
            _saveStory?.Logo?.Dispose();
            _saveStory = story;
            if (second is not null) second.SaveDataLower = (c, r) => SaveStoryPaint.Paint(c, r, story);
        }
        catch (Exception error)
        {
            // The menu works without its lower screen.
            AppLog.Error("save-data", "The save's story could not be read", error);
        }
    }

    // Counted once per open save: walking every species on each repaint would be wasted work.
    private (int Seen, int Caught, int Total)? _saveDataDex;

    private static (int Seen, int Caught, int Total) CountDex(ISaveEngineSession session)
    {
        int seen = 0, caught = 0, total = 0;
        for (var species = 1; species <= session.MaxSpeciesId; species++)
        {
            if (!session.IsDexSpecies(species)) continue;
            total++;
            var entry = session.GetDexEntry(species);
            if (entry.Seen) seen++;
            if (entry.Caught) caught++;
        }
        return (seen, caught, total);
    }

    /// <summary>Exports the live edited save through the Android share sheet.</summary>
    private async Task ExportModifiedSaveAsync(Domain.ISaveEngineSession session)
    {
        try
        {
            var sourceName = IPlatformApplication.Current?.Services.GetService<ISaveSessionService>()?
                .Current?.Document.DisplayName;
            var originalName = string.IsNullOrWhiteSpace(sourceName) ? "pkforge-save" : sourceName;
            var baseName = Path.GetFileNameWithoutExtension(originalName);
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "pkforge-save";
            foreach (var invalid in Path.GetInvalidFileNameChars())
                baseName = baseName.Replace(invalid, '_');
            var extension = Path.GetExtension(originalName);
            if (string.IsNullOrWhiteSpace(extension)) extension = ".sav";
            var path = Path.Combine(FileSystem.CacheDirectory, $"{baseName}-modified{extension}");
            await File.WriteAllBytesAsync(path, session.Serialize().ToArray());
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Export modified save",
                File = new ShareFile(path),
            });
            _viewModel.Status = $"Exported {Path.GetFileName(path)}";
        }
        catch (Exception error)
        {
            _viewModel.Status = $"Save export failed. {Domain.ErrorText.Plain(error)}";
        }
    }

    /// <summary>
    /// Pokemon Compass romhack settings: the confirmed QoL toggles (exp share, level
    /// cap, spawn rate...). Each change is one backed-up write through the normal path.
    /// </summary>
    private async Task ShowCompassSettingsAsync(Domain.ISaveEngineSession session)
    {
        if (Denied(SaveAction.EditTrainer)) return;
        while (true)
        {
            var settings = session.GetCompassSettings();
            if (settings.Count == 0)
            {
                _viewModel.Status = "No Compass settings found in this save.";
                return;
            }

            var options = settings
                .Select(setting => new PadOption($"{setting.Name}: {setting.Choices[setting.Selected]}", IconPath: "settings"))
                .Append(new PadOption("Close", IconPath: "close"))
                .ToArray();
            var choice = await PadMenu.ShowAsync(_hostGrid, "Compass settings",
                null, options);
            if (choice is null or "Close") return;

            var setting = settings.FirstOrDefault(s => choice.StartsWith(s.Name + ":", StringComparison.Ordinal));
            if (setting is null) return;
            var picked = await PickerMenu.ShowAsync(_hostGrid, setting.Name,
                setting.Choices.Select((label, index) => new PickItem(index, label)).ToList(), setting.Selected);
            if (picked is null) continue;
            var label = setting.Choices[picked.Id];

            var ok = await _viewModel.RunMutationAsync(s =>
                s.SetCompassSetting(setting.Id, picked.Id)
                    ? new GenerationOutcome(true, $"{setting.Name} set to {label}.")
                    : new GenerationOutcome(false, "That Compass setting couldn't be changed."),
                Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false,
                changeDescription: $"Compass: {setting.Name} -> {label}",
                action: SaveAction.EditTrainer);
            if (ok)
                _viewModel.Status = $"Compass: {setting.Name} = {label}";
        }
    }

    /// <summary>One currency the open save keeps: its in-game name, value, cap, and the edit that sets it.</summary>
    private sealed record Currency(string Name, int Value, int Max, Func<int, TrainerStatsEdit> Edit);

    private static List<Currency> CurrenciesOf(TrainerStats stats)
    {
        var list = new List<Currency>();
        if (stats.SupportsBP) list.Add(new("Battle Points", stats.BP, stats.BPMax, v => new(BP: v)));
        if (stats.SupportsCoins) list.Add(new("Game Corner coins", stats.Coins, stats.CoinsMax, v => new(Coins: v)));
        if (stats.SupportsWatts) list.Add(new("Watts", stats.Watts, stats.WattsMax, v => new(Watts: v)));
        if (stats.SupportsFestaCoins) list.Add(new("Festival Coins", stats.FestaCoins, stats.FestaCoinsMax, v => new(FestaCoins: v)));
        if (stats.SupportsLeaguePoints) list.Add(new("League Points", stats.LeaguePoints, stats.LeaguePointsMax, v => new(LeaguePoints: v)));
        if (stats.SupportsBlueberryPoints) list.Add(new("Blueberry Points", stats.BlueberryPoints, stats.BlueberryPointsMax, v => new(BlueberryPoints: v)));
        return list;
    }

    /// <summary>Trainer card: view + edit name, IDs, money, gender - written safely like everything; view only in Hardcore.</summary>
    private async Task ShowTrainerCardAsync()
    {
        if (_sessionsFor() is not null) await ShowTrainerCardScreenAsync();
    }

    private async Task ShowFashionAsync()
    {
        if (Denied(SaveAction.EditTrainer)) return;
        var session = _sessionsFor();
        if (session is null) return;
        if (!session.SupportsLegalFashionUnlock)
        {
            await EditorMenu.ShowAsync(_hostGrid, "Fashion",
                "Only X, Y, Sword and Shield can unlock clothes.", "OK");
            return;
        }
        if (session.SupportsStylePoints)
        {
            await ShowFashionXYAsync(session);
            return;
        }
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Unlock legal fashion?",
            "Every outfit this save can legally own.", "Unlock");
        if (!confirmed) return;
        await _viewModel.RunMutationAsync(s =>
        {
            s.UnlockAllLegalFashion();
            return new GenerationOutcome(true, "All legal fashion items unlocked.");
        }, Math.Max(0, _viewModel.SelectedSlot), action: SaveAction.EditTrainer);
    }

    private async Task ShowFashionXYAsync(ISaveEngineSession session)
    {
        var choice = await PadMenu.ShowAsync(_hostGrid, "Fashion", Note(null),
            new PadOption("Unlock all clothes", IconPath: "box"),
            new PadOption("Max Style", IconPath: "trainer", Detail: $"Now {session.GetStylePoints()} of {byte.MaxValue}. Opens the Lumiose boutiques."));
        switch (choice)
        {
            case "Unlock all clothes":
                if (!await PadMenu.ConfirmAsync(_hostGrid, "Unlock all clothes?",
                    "Every outfit this save can legally own.", "Unlock")) return;
                await _viewModel.RunMutationAsync(s =>
                {
                    s.UnlockAllLegalFashion();
                    return new GenerationOutcome(true, "All clothes unlocked.");
                }, Math.Max(0, _viewModel.SelectedSlot), action: SaveAction.EditTrainer);
                return;
            case "Max Style":
                if (!await PadMenu.ConfirmAsync(_hostGrid, "Set Style to max?",
                    "Opens every Lumiose boutique and restaurant.", "Set")) return;
                await _viewModel.RunMutationAsync(s =>
                {
                    s.SetStylePoints(byte.MaxValue);
                    return new GenerationOutcome(true, "Style set to max.");
                }, Math.Max(0, _viewModel.SelectedSlot), action: SaveAction.EditTrainer);
                return;
        }
    }

    private async Task ShowTrainerRecordsAsync()
    {
        if (_sessionsFor() is not null) await ShowTrainerCardScreenAsync("Records");
    }

    private async Task ShowTrainerProfilesAsync()
    {
        var session = _sessionsFor();
        if (session is null) return;
        var store = IPlatformApplication.Current!.Services.GetRequiredService<TrainerProfileStore>();

        while (true)
        {
            var profiles = store.Profiles;
            var options = Menu(
                new("Save current trainer as profile", IconPath: "profile"),
                _viewModel.SelectedSlot >= 0 && profiles.Count > 0
                    ? Allowed(SaveAction.EditMon, new("Apply profile to selected Pokémon", IconPath: "profile"))
                    : null,
                profiles.Count > 0 ? new("Delete a profile", IconPath: "delete") : null,
                new(store.UseCurrentTrainerForGeneration
                    ? "Generated Pokémon obey trainer: ON"
                    : "Generated Pokémon obey trainer: OFF", IconPath: "profile", Detail: "New Pokémon belong to the open save's trainer.")).ToList();

            var choice = await PadMenu.ShowAsync(_hostGrid, "Trainer profiles",
                Note(profiles.Count == 0 ? "No named profiles yet." : string.Join('\n', profiles.Select(ProfileSummary))),
                options.ToArray());
            if (choice is null) return;

            if (choice == "Save current trainer as profile")
            {
                var name = await TextPopup.ShowLineAsync(_hostGrid, "Profile name", "Profile name");
                if (string.IsNullOrWhiteSpace(name)) continue;
                store.Save(name, session.GetTrainer());
                _viewModel.Status = $"Trainer profile \"{name.Trim()}\" saved.";
                continue;
            }
            if (choice.StartsWith("Generated Pokémon obey trainer:", StringComparison.Ordinal))
            {
                store.SetUseCurrentTrainerForGeneration(!store.UseCurrentTrainerForGeneration);
                continue;
            }

            var labels = profiles.Select(ProfileSummary).ToArray();
            var selected = await PadMenu.ShowAsync(_hostGrid,
                choice == "Delete a profile" ? "Delete a profile" : "Apply a profile", null, labels);
            var index = Array.IndexOf(labels, selected);
            if (index < 0) continue;
            var profile = profiles[index];
            if (choice == "Delete a profile")
            {
                var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Delete profile?", profile.DisplayName, "Delete");
                if (confirmed) store.Delete(profile.Id);
                continue;
            }

            var (box, slot) = (_viewModel.BoxIndex, _viewModel.SelectedSlot);
            await _viewModel.RunMutationAsync(s => s.MakeMine(box, slot, profile), slot, action: SaveAction.EditMon);
            _canvas.InvalidateSurface();
            return;
        }
    }

    private static string ProfileSummary(TrainerProfile profile) =>
        $"{profile.DisplayName} · {profile.OriginalTrainer} · {profile.Ids} · {(profile.Gender == 1 ? "F" : "M")}";

    /// <summary>Bag: the navy inventory editor - pocket pills, item rows with count discs.</summary>
    private async Task ShowBagAsync()
    {
        var session = _sessionsFor();
        if (session is null) return;
        _bagOpen = true;
        try { await BagWindow.ShowAsync(this); }
        finally { _bagOpen = false; }
    }

    /// <summary>Pokédex progress + the one-tap complete.</summary>
    private async Task ShowDexMenuAsync()
    {
        // The dex editor's whole job is setting seen/caught flags; the read-only
        // collection dex ("Collection dex…" in STORAGE TOOLS) stays for viewing.
        if (Denied(SaveAction.EditDex)) return;
        var session = _sessionsFor();
        if (session is null) return;
        var legalizer = IPlatformApplication.Current!.Services.GetRequiredService<ILegalizerService>();
        var data = IPlatformApplication.Current!.Services.GetRequiredService<IGameDataService>();
        await DexWindow.ShowAsync(_hostGrid, _viewModel, session, legalizer, data, _sprites);
    }

    /// <summary>Every button on this screen, in one place.</summary>
    public bool OnPadButton(PadButton button)
    {
        var before = CursorAt;
        var taken = OnTouchButton(button) || OnButton(button);
        // Nothing moved, or the page only shows a Pokémon leaving: no tick.
        if (_stay is not null || CursorAt == before) IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Still();
        return taken;
    }

    /// <summary>Where the cursor is: in the boxes, on the save's or the tools' face, in the panel's menu.</summary>
    private (int, int, int?, int?, string?, int?) CursorAt =>
        (_viewModel.BoxIndex, _viewModel.SelectedSlot, _fan?.Group, _fan?.Tile, _menu?.Path[^1].Page, _menu?.Row);

    private bool OnButton(PadButton button)
    {
        if (_fan is { } fan) return OnFaceButton(fan, button);
        if (_menu is { } open) return OnMenuButton(open, button);

        if (_viewModel.SelectMode) return OnSelectModeButton(button);

        switch (button)
        {
            case PadButton.Up: return StepCursor(FocusDirection.Up);
            case PadButton.Down: return StepCursor(FocusDirection.Down);
            case PadButton.Left: return StepCursor(FocusDirection.Left);
            case PadButton.Right: return StepCursor(FocusDirection.Right);
            case PadButton.L: TurnBox(-1); return true;
            case PadButton.R: TurnBox(1); return true;
            case PadButton.A: return ConfirmCursor();
            case PadButton.B:
                if (_viewModel.CarrySource is not null) { _viewModel.CancelCarry(); _canvas.InvalidateSurface(); return true; }
                if (CompareFlow.Cancel() is { } cancelled) { _viewModel.Status = cancelled; _canvas.InvalidateSurface(); return true; }
                _ = Navigation.PopAsync();
                return true;
            // As in the Bank: Y selects several, X is what can be done with this one, + the menu.
            case PadButton.X: return OpenCursorMenu();
            case PadButton.Y when _viewModel.CarrySource is null: EnterSelectMode(); return true;
            case PadButton.Y: return true;
            case PadButton.Start: ShowFacesAsync(_lastFace).Observe("box", ReportScreenError); return true;
            case PadButton.Select when _viewModel.CarrySource is null: OpenBoxManager(); return true;
            case PadButton.Select: return true;
            case PadButton.R3: CryAsync().Observe("box", ReportScreenError); return true;
            default: return false;
        }
    }

    /// <summary>Selecting: A marks or unmarks (held while steering, it sweeps an area), − the whole box, B or Y
    /// leaves with everything still marked. From then on A picks them all up, Y goes back to selecting and B lets
    /// them go. X is what can be done with them; L/R keep every mark.</summary>
    private bool OnSelectModeButton(PadButton button)
    {
        if (_groupHeld) return OnGroupHeldButton(button);
        // Anything but steering ends an area gesture first, so no menu opens over a live span.
        if (_selectHeld && button is not (PadButton.A or PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right))
        {
            _selectHeld = false;
            _viewModel.CommitRectangle();
        }
        switch (button)
        {
            case PadButton.Up: return MoveSelectCursor(FocusDirection.Up);
            case PadButton.Down: return MoveSelectCursor(FocusDirection.Down);
            case PadButton.Left: return MoveSelectCursor(FocusDirection.Left);
            case PadButton.Right: return MoveSelectCursor(FocusDirection.Right);
            case PadButton.L: _selectHeld = false; TurnBox(-1); return true;
            case PadButton.R: _selectHeld = false; TurnBox(1); return true;
            case PadButton.A:
                if (_viewModel.Save is null) return false;
                if (_marking) return BeginMark();
                if (_viewModel.MarkedCount > 0) { CarryMarked(); return true; }
                // Nothing marked: the hand takes the one under it, as ever.
                ExitSelectMode();
                return ConfirmCursor();
            case PadButton.Y or PadButton.B when _marking: LeaveMarking(); return true;
            case PadButton.Y: EnterMarkingAgain(); return true;
            case PadButton.Select when !_marking: OpenBoxManager(); return true;
            case PadButton.Select:
                _viewModel.ToggleBoxMarks();
                _canvas.InvalidateSurface();
                return true;
            case PadButton.X or PadButton.Start: ShowOrganizerMenuAsync().Observe("box", ReportScreenError); return true;
            case PadButton.B: ExitSelectMode(); return true;
            default: return false;
        }
    }

    /// <summary>Done selecting: what is marked stays marked, ready for A.</summary>
    private void LeaveMarking()
    {
        _marking = false;
        EndMarks();
        if (!_viewModel.SelectMode) ShowReady();
        RepaintStorage();
    }

    private void EnterMarkingAgain()
    {
        _marking = true;
        RepaintStorage();
    }

    /// <summary>A goes down on a slot: it is marked, or unmarked; steering before letting go takes the area.</summary>
    private bool BeginMark()
    {
        if (_viewModel.Save is null) return false;
        if (_selectHeld) return true; // key repeat while held
        _selectHeld = true;
        var slot = Math.Max(0, _viewModel.SelectedSlot);
        _viewModel.SelectSlot(slot);
        _viewModel.BeginRectangle(slot);
        _canvas.InvalidateSurface();
        return true;
    }

    /// <summary>A finger is still down on the slot it touched: the hand takes every marked Pokémon. False when it takes none.</summary>
    private bool TryCarryGroup()
    {
        if (_touchDragSlot < 0 || !_viewModel.SelectMode || _groupHeld) return false;
        if (_viewModel.PendingRectangle is not { } pressed || pressed.From != pressed.To) return false; // an area is being swept
        var count = _viewModel.GatherMarks();
        _touchDragSlot = -1;
        if (count == 0) RepaintStorage();
        else CarryMarked();
        return count > 0;
    }

    /// <summary>Picks up every marked Pokémon.</summary>
    private void CarryMarked()
    {
        var count = _viewModel.MarkedCount;
        _selectHeld = false;
        _marking = false;
        _groupHeld = true;
        (_grabbedAt, _grabTravelled) = (Environment.TickCount64, false);
        _groupAwaitsRelease = true; // pad or finger, the press that picked them up is still down
        RefreshFooter();
        _viewModel.Status = $"Carrying {count} Pokémon.";
        RepaintStorage();
    }

    private bool OnGroupHeldButton(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: StepCursor(FocusDirection.Up); break;
            case PadButton.Down: StepCursor(FocusDirection.Down); break;
            case PadButton.Left: StepCursor(FocusDirection.Left); break;
            case PadButton.Right: StepCursor(FocusDirection.Right); break;
            case PadButton.L: TurnBox(-1); break;
            case PadButton.R: TurnBox(1); break;
            case PadButton.A:
                // The press that picked them up is still down: it is not the one that sets them down.
                if (!_groupAwaitsRelease) _ = DropGroupAsync();
                break;
            case PadButton.B:
            case PadButton.Select:
                _groupHeld = false;
                RefreshFooter();
                _viewModel.Status = $"Put back. {_viewModel.MarkedCount} still marked.";
                break;
        }
        RepaintStorage();
        return true;
    }

    /// <summary>Sets the carried group down: free slots from the cursor on, in one write.</summary>
    private async Task DropGroupAsync()
    {
        if (!_groupHeld) return;
        if (_viewModel.BoxIndex < 0)
        {
            _viewModel.Status = TouchMode.On ? "Move them into your party one at a time." : "A group can't be set down in the party. Turn to a box with L/R.";
            return;
        }
        // The whole party may leave when someone takes a place in it.
        if (_viewModel.MarksEmptyTheParty(moving: true) && _viewModel.PlanDrop().Trades.All(t => t.To.Box >= 0)) { _viewModel.Status = PartyNeedsOne; return; }
        _groupHeld = false;
        await _viewModel.DropGroupAsync();
        EndMarks();
        RefreshFooter();
        RepaintStorage();
    }

    private bool MoveSelectCursor(FocusDirection direction)
    {
        var moved = StepCursor(direction);
        if (_selectHeld) _viewModel.ExtendRectangle(_viewModel.SelectedSlot);
        _canvas.InvalidateSurface();
        return moved;
    }

    private long _grabbedAt;
    private bool _grabTravelled;

    public void OnPadReleased(PadButton button)
    {
        if (button == PadButton.A)
        {
            _groupAwaitsRelease = false;
            // Held down all the way to where it goes: letting go sets it down.
            var held = _grabbedAt != 0 && _grabTravelled && Environment.TickCount64 - _grabbedAt > HoldToGrabMs;
            _grabbedAt = 0;
            if (held && (_groupHeld || _viewModel.CarrySource is not null))
            {
                _ = _groupHeld ? DropGroupAsync() : DropAndRepaintAsync();
                return;
            }
        }
        if (button != PadButton.A || !_selectHeld) return;
        _selectHeld = false;
        _viewModel.CommitRectangle();
        EndMarks();
        _canvas.InvalidateSurface();
    }

    /// <summary>
    /// A is the hand, like the games' PC: grab the mon under the cursor, carry it,
    /// place (or swap) on the next press. Empty slot with empty hand → add sheet.
    /// </summary>
    private bool ConfirmCursor()
    {
        if (_viewModel.Save is null) return false;
        var slot = Math.Max(0, _viewModel.SelectedSlot);
        _viewModel.SelectSlot(slot);

        if (_viewModel.CarrySource is { } source)
        {
            _ = DropAndRepaintAsync();
            return true;
        }

        // A is the hand everywhere, party included: grab, carry, place or swap.
        // The mon's actions are on X.

        if (_viewModel.BeginCarry())
        {
            (_grabbedAt, _grabTravelled) = (Environment.TickCount64, false);
            _canvas.InvalidateSurface();
            return true;
        }
        OfferAddPokemonAsync(slot).Observe("box", ReportScreenError);
        return true;
    }

    private async Task DropAndRepaintAsync()
    {
        var drop = _viewModel.DropAsync();
        _canvas.InvalidateSurface();
        await drop;
        _canvas.InvalidateSurface();
    }

    /// <summary>Start opens the menu for whatever the cursor is on: mon actions or the add sheet.</summary>
    private bool OpenCursorMenu()
    {
        if (_viewModel.Save is null) return false;
        var slot = Math.Max(0, _viewModel.SelectedSlot);
        var slots = _viewModel.VisibleSlots;
        _viewModel.SelectSlot(slot);
        if (slot < slots.Count && slots[slot].Species is not null)
            ShowMonActionsAsync(slot).Observe("box", ReportScreenError);
        else
            OfferAddPokemonAsync(slot).Observe("box", ReportScreenError);
        return true;
    }

    /// <summary>The slot's verdict: the sweep's cached answer when fresh, else a one-slot
    /// analysis off-thread (the same report the side panel shows).</summary>
    private async Task<SlotLegality?> CurrentLegalityAsync(int slot)
    {
        var cached = _viewModel.LegalitySweep?.FirstOrDefault(v => v.Box == _viewModel.BoxIndex && v.Slot == slot);
        if (cached is not null) return cached;
        var session = _sessionsFor();
        var legality = IPlatformApplication.Current?.Services.GetService<ILegalityService>();
        if (session is null || legality is null || !session.SupportsLegalityAnalysis) return null;
        return await Task.Run(() =>
        {
            var report = legality.Analyze(session, _viewModel.BoxIndex, slot);
            return new SlotLegality(_viewModel.BoxIndex, slot, report.Valid,
                report.Valid ? string.Empty : report.Lines.FirstOrDefault() ?? "Illegal.", report.Lines);
        });
    }


    /// <summary>
    /// The full-screen summary of the slot's mon: L/R walk this box's (or the party's)
    /// occupied slots and carry the cursor along; X closes it into the side-panel editor,
    /// exactly where "Edit" goes. Read-only, so Hardcore mode keeps it.
    /// </summary>
    private async Task OpenSummaryAsync(int slot)
    {
        var session = _sessionsFor();
        var services = IPlatformApplication.Current?.Services;
        var summaries = services?.GetService<IMonSummaryService>();
        if (session is null || summaries is null) return;
        var box = _viewModel.BoxIndex;
        var slots = _viewModel.VisibleSlots;
        var deck = new SummaryDeck(
            slots.Count,
            i => i < slots.Count && slots[i].Species is not null,
            slot,
            (i, legality) => SummaryLoaders.FromSlot(session, summaries, box, i, legality),
            box == -1 ? "Party" : $"Box {box + 1:00}",
            CanEdit: true,
            Icon: i => i < slots.Count && slots[i].Species is int species ? new SlotIcon(species, slots[i].Form, slots[i].IsShiny, slots[i].HasItem, slots[i].Traits) : null,
            Moved: i =>
            {
                if (_viewModel.BoxIndex != box) return;
                _viewModel.SelectSlot(i);
                _canvas.InvalidateSurface();
            });
        var page = services?.GetService<SecondScreenState>()?.InspectorPage ?? SummaryPage.Info;
        var result = await MonSummaryScreen.ShowAsync(_hostGrid, _sprites, deck, page);
        if (!result.EditRequested || _viewModel.BoxIndex != box) return;
        _viewModel.SelectSlot(result.Slot);
        await EditAsync();
    }

    /// <summary>The Pokémon becomes the home-screen Partner widget's: a read-only copy, the save is not changed.</summary>
    private async Task SetWidgetPartnerAsync(int slot)
    {
        var services = IPlatformApplication.Current!.Services;
        var document = services.GetService<ISaveSessionService>()?.Current?.Document;
        if (_sessionsFor() is not { } session || document is null) return;
        var origin = HomeWidgetStore.Last is { } last && last.DocumentId == document.DocumentId ? last.Name : document.DisplayName;
        var box = _viewModel.BoxIndex;
        var export = await Task.Run(() => session.ExportSlot(box, slot));
        var partner = await Task.Run(() => HomeWidgets.PartnerFrom(export.Data, export.Format, origin, null, document.DocumentId));
        if (partner is null) { _viewModel.Status = "This Pokémon can't be a partner."; return; }
        await PartnerOverlay.ChooseAsync(_hostGrid, partner, _sprites, status => _viewModel.Status = status);
    }

    /// <summary>The open save's Day Care, for the egg widget's tap.</summary>
    public async Task ShowDaycareFromLinkAsync()
    {
        if (_sessionsFor() is { } session) await DaycareEditor.ShowAsync(_hostGrid, session, _viewModel);
    }

    private async Task LegalizeSlotAsync(int slot)
    {
        var box = _viewModel.BoxIndex; // the write may wait for its turn
        var overlay = LoadingOverlay.Show(_hostGrid, "Legalizing…");
        try
        {
            await _viewModel.RunLegalizerAsync((service, s) => service.LegalizeSlot(s, box, slot), slot, SaveAction.EditMon);
            _canvas.InvalidateSurface();
        }
        finally { overlay.Close(); }
    }

    /// <summary>The lower screen's "Make it legal", for the Pokémon under the cursor. Only from the boxes
    /// themselves: with a menu open above, or a Pokémon in hand, the touch does nothing.</summary>
    private async Task LegalizeFromLowerScreenAsync()
    {
        if (IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) != true) return;
        if (_viewModel.CarrySource is not null || _viewModel.Selected is not { IsEmpty: false, Box: >= 0 }) return;
        if (_viewModel.SelectedSlot is >= 0 and var slot) await LegalizeSlotAsync(slot);
    }

    /// <summary>What you can do with the mon under the cursor. Editing is live in the side panel already.</summary>
    /// <param name="taken">Chosen already, by touch: nothing is asked, and only what it needs is read.</param>
    private async Task ShowMonActionsAsync(int slot, string first = "main", string? taken = null)
    {
        if (!await SettledHereAsync()) return;
        var here = _viewModel.BoxIndex;
        var nickname = _viewModel.Selected?.Nickname is { Length: > 0 } nick ? nick : $"slot {slot + 1}";
        // An illegal mon leads with its repairs; the sweep's cached verdict answers
        // instantly, otherwise this one slot is analyzed before the menu opens.
        var verdict = taken is null or "Explain legality" ? await CurrentLegalityAsync(slot) : null;
        var park = IPlatformApplication.Current!.Services.GetRequiredService<PokeparkService>();
        var parkVisitor = park.VisitorAt(_viewModel.BoxIndex, slot);
        // Kept for the evolution menu, which is asked for from here.
        var open = _sessionsFor();
        var evolutions = IPlatformApplication.Current?.Services.GetService<IEvolutionService>();
        EvolutionPlan? evolution = null;
        if (taken is null && open is not null && evolutions is not null && Guard.Allows(SaveAction.EditMon))
        {
            var (box, hax) = (_viewModel.BoxIndex, HaXMode.IsOn);
            try { evolution = await Task.Run(() => evolutions.Plan(open, box, slot, hax)); }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException) { }
        }
        if (_viewModel.SelectedSlot != slot || taken is not null && _viewModel.BoxIndex != here) return; // the cursor went on while this was read
        var choice = taken ?? await AskInPanelAsync(MonPages(slot, nickname, verdict, parkVisitor is not null, evolution), first, many: false);
        switch (choice)
        {
            case "Retrieve from Poképark":
                if (parkVisitor is not null && park.RemoveVisitor(parkVisitor)) _viewModel.Status = $"{nickname} came back from the Poképark";
                return;
            case "Explain legality":
            {
                if (await TryShowLegalityFixesAsync()) return;
                var detail = string.IsNullOrWhiteSpace(_viewModel.LegalityText)
                    ? verdict?.Problem ?? "No legality details were reported."
                    : _viewModel.LegalityText;
                await ShowLegalityReportAsync(detail);
                return;
            }
            case "Legalize this one":
                await LegalizeSlotAsync(slot);
                return;
            case "Send to Poképark":
                await SendToParkAsync([(_viewModel.BoxIndex, slot)]);
                return;
            case "Set as widget partner":
                await SetWidgetPartnerAsync(slot);
                return;
            case "Summary":
                await OpenSummaryAsync(slot);
                return;
            case CompareFlow.Choice:
                await CompareSlotAsync(slot);
                return;
            case "Edit":
                await EditAsync();
                return;
            case "Move":
                if (_viewModel.BeginCarry()) _canvas.InvalidateSurface();
                return;
            case "Make mine":
                await MakeMineAsync();
                return;
            case "Duplicate":
                await DuplicateSlotAsync(slot);
                return;
            case "Evolve…":
                await EvolveSlotAsync(slot, evolution);
                return;
            case "Send to Bank":
                await SendToBankAsync(slot, nickname);
                return;
            case "Copy to Bank":
                await SendToBankAsync(slot, nickname, copyInsteadOfMove: true);
                return;
            case "Send to another game…":
                await SendSlotToAnotherGameAsync(slot);
                return;
            case "Copy to another game…":
                await SendSlotToAnotherGameAsync(slot, copyInsteadOfMove: true);
                return;
            case "Legalize all illegal":
            {
                var overlay = default(LoadingOverlay);
                IReadOnlyList<SlotLegality> sweep;
                try
                {
                    sweep = await _viewModel.GetLegalitySweepAsync(
                        () => overlay = LoadingOverlay.Show(_hostGrid, "Checking legality…"),
                        (done, total) => overlay?.Report(done, total));
                }
                finally
                {
                    overlay?.Close();
                }
                var illegal = sweep.Where(r => !r.Valid).ToList();
                if (illegal.Count == 0) { _viewModel.Status = "Nothing else is flagged."; return; }
                await LegalizeAllIllegalAsync(illegal);
                return;
            }
            case "Show as .pk QR":
            {
                var session = _sessionsFor();
                if (session is null) return;
                var export = session.ExportSlot(_viewModel.BoxIndex, slot);
                // The PKF1 envelope names no format, and a ROM hack's record cannot be read without one.
                if (PKForge.Engine.EntityBytes.RomHackGame(export.Format) is { } hack)
                {
                    await PadMenu.ShowAsync(_hostGrid, ".pk QR",
                        $"Pokémon from {hack} can't travel by .pk QR. Use Send to Bank or Export .pk file instead.", "OK");
                    return;
                }
                var detail = session.ReadEntity(_viewModel.BoxIndex, slot);
                await QrPopup.ShowBinaryAsync(_hostGrid, QrWho(detail, session.Generation),
                    Services.QrEntityService.MakePayload(export.Data, session.Generation, detail.SpeciesName));
                return;
            }
            case "Show as Showdown set":
                await ShowShowdownAsync(slot);
                return;
            case "Export .pk file":
                await ExportSlotAsync(slot);
                return;
            case "Show as QR code":
                await ShowQrAsync(slot);
                return;
            case "RNG / IVs":
                await ShowRngAsync(slot);
                return;
            case "Lock / Unlock release":
            {
                var docId = DocumentId;
                var session = _sessionsFor();
                if (docId is null || session is null) return;
                var pid = session.GetRngInfo(_viewModel.BoxIndex, slot).Pid;
                var locked = Protection.ToggleMon(docId, _viewModel.BoxIndex, slot, pid, _viewModel.OneList);
                RefreshLockedSlots();
                _canvas.InvalidateSurface();
                _viewModel.Status = locked ? "Locked: it can't be released." : "Unlocked.";
                return;
            }
            case "Release":
                await ReleaseSlotAsync(slot, nickname);
                return;
            case "Release to the Wilds":
                await ReleaseSlotAsync(slot, nickname, toWilds: true);
                return;
            default:
                return; // Edit: the editor is already open on the right
        }
    }

    /// <summary>Manual evolution (trade evolutions without a second console): the evolution
    /// menu plans it, the edit commits through RunMutationAsync (backup, Hardcore guard).</summary>
    private async Task EvolveSlotAsync(int slot, EvolutionPlan? known)
    {
        // Evolving rewrites the mon, so Hardcore mode refuses it like any other edit.
        if (await DeniedAsync(SaveAction.EditMon)) return;
        var session = _sessionsFor();
        var service = IPlatformApplication.Current?.Services.GetService<IEvolutionService>();
        if (session is null || service is null || _viewModel.IsBusy) return;
        var box = _viewModel.BoxIndex;
        var choice = await EvolutionWheel.RunAsync(_hostGrid, _sprites, session, box, slot, known);
        if (choice is null) return;
        var ok = await _viewModel.RunMutationAsync(s => service.Evolve(s, box, slot, choice.Request), slot,
            changeDescription: "Evolve", action: SaveAction.EditMon);
        _canvas.InvalidateSurface();
        // Written: with Animations on Full the evolution scene says it; otherwise the box does.
        if (ok && MotionSetting.Decorative)
        {
            await EvolutionOverlay.PlayAsync(_hostGrid, choice, _sprites);
            return;
        }
        await PadMenu.ShowAsync(_hostGrid, ok ? "Congratulations!" : "Evolution failed", _viewModel.Status, "OK");
    }

    /// <summary>Clone the mon in place: party clones append (cap 6), box clones fill the
    /// box's first empty slot. PKSM-style Duplicate, one backup per write.</summary>
    private async Task DuplicateSlotAsync(int slot)
    {
        var session = _sessionsFor();
        if (session is null || _viewModel.IsBusy) return;
        var box = _viewModel.BoxIndex;
        var source = session.ReadEntity(box, slot);
        if (source.IsEmpty) return;
        var name = source.Nickname is { Length: > 0 } nick ? nick : "Pokémon";
        if (_viewModel.FreeSlot() is not { } free)
        {
            _viewModel.Status = box == -1 ? "The party is full, so there's no room for a copy." : "This box is full, so there's no room for a copy.";
            await PadMenu.ShowAsync(_hostGrid, "Duplicate", _viewModel.Status, "OK");
            return;
        }
        using var scene = Duplicated([(box, slot)]);
        var ok = await _viewModel.RunMutationAsync(s =>
            s.DuplicateSlot(box, slot, free.Box, free.Slot)
                ? new GenerationOutcome(true, $"{name} duplicated.")
                : new GenerationOutcome(false, "Could not duplicate into that slot."), free.Slot, action: SaveAction.Duplicate, lands: free);
        if (!ok)
        {
            await PadMenu.ShowAsync(_hostGrid, "Duplicate failed", _viewModel.Status, "OK");
            return;
        }
        _viewModel.RefreshAllSlots(includeEmptyPartySlots: box == -1);
        _viewModel.SelectSlot(_viewModel.SelectedSlot);
        _canvas.InvalidateSurface();
        await scene.PlayAsync(_hostGrid, $"{name} duplicated.");
    }

    /// <summary>
    /// Batch identity toolkit: reset nicknames to species names, or adopt the
    /// connected trainer's OT across a scope. One write, one restore point; the
    /// confirmation says plainly that legality is not re-checked afterwards.
    /// </summary>
    private async Task ShowBatchRenameAsync()
    {
        if (Denied(SaveAction.BatchEdit)) return;
        var session = _sessionsFor();
        if (session is null) return;

        var scope = _viewModel.MarkedCount > 0
            ? await PadMenu.ShowAsync(_hostGrid, "Apply to…", null,
                $"Marked Pokémon ({_viewModel.MarkedCount})", "This box", "All boxes", "Cancel")
            : await PadMenu.ShowAsync(_hostGrid, "Apply to…", null, "This box", "All boxes", "Cancel");
        if (scope is null or "Cancel") return;

        var op = await PadMenu.ShowAsync(_hostGrid, "Which operation?", null,
            "Remove nicknames",
            "Make me their trainer",
            "Cancel");
        if (op is null or "Cancel") return;

        var marked = _viewModel.MarkedSlots.ToArray();
        var slots = scope.StartsWith("Marked", StringComparison.Ordinal) ? marked
            : scope == "This box"
                ? _viewModel.Save?.Slots.Where(x => x.Box == _viewModel.BoxIndex)
                    .Select(x => x.Slot).Distinct().OrderBy(x => x)
                    .Select(s => (_viewModel.BoxIndex, Slot: s)).ToArray()
                    ?? Enumerable.Range(0, _viewModel.BoxCapacity).Select(s => (_viewModel.BoxIndex, Slot: s)).ToArray()
                : null; // all boxes: the engine walks every slot itself
        var affected = slots?.Count(x => !session.ReadEntity(x.Item1, x.Item2).IsEmpty) ?? -1;

        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Apply to all of them?",
            $"{op} · {(affected < 0 ? "every box" : $"{affected} Pokémon")}" +
            (session.SupportsLegalityAnalysis ? "\nTheir legality is not checked again." : ""), "Apply");
        if (!confirmed) return;

        var overlay = LoadingOverlay.Show(_hostGrid, "Applying…");
        try
        {
            if (op.StartsWith("Remove nicknames", StringComparison.Ordinal))
            {
                await _viewModel.RunMutationAsync(s =>
                {
                    var touched = slots is null ? s.BatchApply(["IsNicknamed=false"]) : s.BatchApplySlots(slots, ["IsNicknamed=false"]);
                    return new GenerationOutcome(touched > 0, $"Nicknames reset for {touched} Pokémon.");
                }, Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false, action: SaveAction.BatchEdit);
            }
            else
            {
                var profileStore = IPlatformApplication.Current!.Services.GetRequiredService<TrainerProfileStore>();
                var profile = profileStore.Profiles.FirstOrDefault(); // null = MakeMine derives from the save itself
                await _viewModel.RunMutationAsync(s =>
                {
                    var targets = slots is null
                        ? s.Snapshot.Slots.Where(x => x.Box >= 0 && x.Species is > 0).Select(x => (x.Box, x.Slot)).ToArray()
                        : slots!;
                    var touched = 0;
                    foreach (var (box, monSlot) in targets)
                        if (s.ReadEntity(box, monSlot).Species > 0 && s.MakeMine(box, monSlot, profile).Success) touched++;
                    return new GenerationOutcome(touched > 0, $"You are now the original trainer of {touched} Pokémon.");
                }, Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false, action: SaveAction.BatchEdit);
            }
            _viewModel.RefreshAllSlots();
            _canvas.InvalidateSurface();
        }
        finally { overlay.Close(); }
    }

    /// <summary>
    /// Rolls a random legal team from the game's own species pool and offers to
    /// place it in the party (overwriting) or the first empty box slots.
    /// </summary>
    private async Task ShowRandomTeamAsync()
    {
        if (TouchMode.On) { await ShowRandomTeamPageAsync(); return; }
        var session = _sessionsFor();
        var services = IPlatformApplication.Current?.Services;
        var data = services?.GetService<IGameDataService>();
        var legalizer = services?.GetService<ILegalizerService>();
        if (session is null || data is null || legalizer is null) return;

        var countChoice = await PadMenu.ShowAsync(_hostGrid, "Team size", null, "1", "2", "3", "4", "5", "6");
        if (countChoice is null || !int.TryParse(countChoice, out var count)) return;
        var levelChoice = await PadMenu.ShowAsync(_hostGrid, "Level band", null,
            "Lv 5", "Lv 50", "Lv 100", "Wild card (5-70)", "Pick a level…");
        if (levelChoice is null) return;
        int lo, hi;
        if (levelChoice == "Pick a level…")
        {
            var typed = await TextPopup.ShowLineAsync(_hostGrid, "Team level", "", "50", confirm: "OK", numeric: true, min: 1, max: 100, unit: "Lv.");
            if (typed is null) return;
            if (!int.TryParse(typed, out var level) || level is < 1 or > 100)
            {
                _viewModel.Status = "A level is a number from 1 to 100.";
                return;
            }
            (lo, hi) = (level, level);
        }
        else
        {
            (lo, hi) = levelChoice switch
            {
                "Lv 5" => (5, 5),
                "Lv 50" => (50, 50),
                "Lv 100" => (100, 100),
                _ => (5, 70),
            };
        }
        (string Label, bool NoLegendaries, bool NoDuplicates)[] filters =
        [
            ("No restrictions", false, false),
            ("No legendaries", true, false),
            ("No duplicates", false, true),
            ("No legendaries, no duplicates", true, true),
        ];
        var filterChoice = await PadMenu.ShowAsync(_hostGrid, "Filters", null, [.. filters.Select(f => f.Label)]);
        if (filterChoice is null) return;
        var (_, noLegendaries, noDuplicates) = filters.First(f => f.Label == filterChoice);

        // The game's own pool: only species this game holds. Ids below the save's highest
        // one are not all in it (Sword has no Bulbasaur line without its DLC data), and a
        // species the game lacks can never be generated, so it would silently drop out.
        var max = session.MaxSpeciesId;
        var pool = new List<int>(max);
        for (var species = 1; species <= max; species++)
            if (species < data.SpeciesNames.Count && data.SpeciesNames[species].Length > 0 && Engine.SaveDataSupport.Holds(session, species))
                pool.Add(species);
        var options = new RandomTeamOptions(count, lo, hi, noLegendaries, noDuplicates, AllowNfe: true);
        var team = RandomTeamPlanner.Plan(pool, new HashSet<int>(), options, Random.Shared);

        var roster = string.Join(", ", team.Select(t => $"{data.SpeciesNames[t.Species]} Lv{t.Level}"));
        var placement = await PadMenu.ShowAsync(_hostGrid, "Roll this team?",
            roster, "Into the party", "Into first empty box slots", "Cancel");
        if (placement is null or "Cancel") return;

        var overlay = LoadingOverlay.Show(_hostGrid, "Generating team…");
        try
        {
            var generated = new List<(byte[] Data, int Level, string Name, string? Format)>();
            var missed = new List<string>();
            foreach (var (species, level) in team)
            {
                var mon = await Task.Run(() => legalizer.GenerateData(session,
                    new GenerationRequest(species, level, Shiny: false, null, null, null, null)));
                if (mon is not null) generated.Add((mon.Data, level, data.SpeciesNames[species], mon.Info.Format));
                else missed.Add(data.SpeciesNames[species]);
            }
            if (generated.Count == 0) { _viewModel.Status = "PKForge couldn't make this team legal."; return; }
            // Said after the write: the player rolled six and must know which ones are not there.
            var shortfall = missed.Count == 0 ? "" : $" Could not be built for this game: {string.Join(", ", missed)}.";

            if (placement == "Into the party")
            {
                var ok = await _viewModel.RunMutationAsync(s =>
                {
                    // The party only takes newcomers while it has room; it never gives a member up.
                    var joined = 0;
                    foreach (var mon in generated)
                    {
                        if (!s.ImportSlot(-1, joined, mon.Data, mon.Format)) break;
                        joined++;
                    }
                    return joined == 0
                        ? new GenerationOutcome(false, "The party is full. Move a Pokémon to a box first, or roll into the boxes.")
                        : new GenerationOutcome(true, (joined < generated.Count
                            ? $"{joined} of {generated.Count} joined the party, then it was full."
                            : $"Random team of {joined} now in the party.") + shortfall);
                }, Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false, action: SaveAction.CreateMon);
                if (!ok) return;
            }
            else
            {
                var empties = SlotPlanning.FreeSlotsFrom(_viewModel.LiveSlots, null).Take(generated.Count).ToArray();
                if (empties.Length < generated.Count)
                {
                    _viewModel.Status = $"Not enough empty box slots ({generated.Count} needed).";
                    return;
                }
                var ok = await _viewModel.RunMutationAsync(s =>
                {
                    // Checked again on the save itself: a roll never replaces a stored Pokémon.
                    if (empties.Any(room => !s.ReadEntity(room.Box, room.Slot).IsEmpty))
                        return new GenerationOutcome(false, "The boxes changed while the team was being built. Roll again.");
                    for (var i = 0; i < generated.Count; i++)
                        s.ImportSlot(empties[i].Box, empties[i].Slot, generated[i].Data, generated[i].Format);
                    return new GenerationOutcome(true, $"Random team of {generated.Count} placed in the boxes." + shortfall);
                }, Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false, action: SaveAction.CreateMon);
                if (!ok) return;
            }
            _viewModel.RefreshAllSlots();
            _canvas.InvalidateSurface();
        }
        finally { overlay.Close(); }
    }

    /// <summary>
    /// "Save .pk files to a folder": each Pokémon as PKHeX exports it (its name, its format's
    /// extension) into a picked folder; a name already there gets " (2)", " (3)"... so nothing
    /// in the folder is replaced. The save itself is only read.
    /// </summary>
    private async Task SavePkFilesAsync(IReadOnlyList<(int Box, int Slot)> slots, string label)
    {
        var session = _sessionsFor();
        if (session is null) return;
        if (slots.Count == 0)
        {
            _viewModel.Status = "Nothing to save: no Pokémon there.";
            return;
        }
        var services = IPlatformApplication.Current?.Services;
        var picker = services?.GetService<IFolderPicker>();
        var files = services?.GetService<IFolderFileAccess>();
        if (picker is null || files is null) return;
        if (await Services.PkforgeFolderExports.TryAsync(_hostGrid, label, () => slots.Select(s => session.ExportSlot(s.Box, s.Slot)).Select(e => new PkFile(e.FileName, e.Data)).ToArray()) is { } inFolder)
        {
            _viewModel.Status = inFolder;
            return;
        }
        var folder = await picker.PickFolderAsync();
        if (folder is null) return;
        var overlay = LoadingOverlay.Show(_hostGrid, "Saving .pk files…", $"Writing to {folder.DisplayName}.");
        try
        {
            var exports = slots.Select(s => session.ExportSlot(s.Box, s.Slot)).Select(e => new PkFile(e.FileName, e.Data)).ToArray();
            var written = await Task.Run(() => PkFileExport.WriteAsync(files, folder.TreeId, exports));
            _viewModel.Status = $"{written} .pk file{(written == 1 ? "" : "s")} from {label} saved to {folder.DisplayName}.";
        }
        catch (Exception error)
        {
            _viewModel.Status = $"Saving failed. {Domain.ErrorText.Plain(error)}";
        }
        finally
        {
            overlay.Close();
        }
    }

    /// <summary>Writes the decrypted .pk* file and hands it to Android's share sheet.</summary>
    private async Task ExportSlotAsync(int slot)
    {
        var session = _sessionsFor();
        if (session is null) return;
        try
        {
            var export = session.ExportSlot(_viewModel.BoxIndex, slot);
            var path = System.IO.Path.Combine(FileSystem.CacheDirectory, export.FileName);
            await File.WriteAllBytesAsync(path, export.Data);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = export.FileName,
                File = new ShareFile(path),
            });
            _viewModel.Status = $"Exported {export.FileName}";
        }
        catch (Exception error)
        {
            _viewModel.Status = $"Export failed. {Domain.ErrorText.Plain(error)}";
        }
    }

    private async Task ShowShowdownAsync(int slot)
    {
        var session = _sessionsFor();
        if (session is null) return;
        var text = session.GetShowdownText(_viewModel.BoxIndex, slot);
        var choice = await PadMenu.ShowAsync(_hostGrid, "Showdown set", text, "Copy to clipboard", "Close");
        if (choice == "Copy to clipboard")
        {
            await Clipboard.Default.SetTextAsync(text);
            _viewModel.Status = "Set copied to clipboard.";
        }
    }

    private async Task ShowQrAsync(int slot)
    {
        var session = _sessionsFor();
        if (session is null) return;
        var text = session.GetShowdownText(_viewModel.BoxIndex, slot);
        await QrPopup.ShowAsync(_hostGrid, QrWho(session.ReadEntity(_viewModel.BoxIndex, slot), session.Generation), text);
    }

    /// <summary>The Wonder Card's Pokémon: its battle sprite, or its box icon should there be none.</summary>
    private QrSubject QrWho(EntityDetail detail, int generation)
    {
        var front = _sprites.TryGetShowdownFront(detail.Look, () => { }, out var shown) ? shown : null;
        var art = (front ?? _sprites.GetSprite(detail.Look)) is { } bitmap ? Services.SpriteImages.Of(bitmap) : null;
        return QrPopup.Subject(detail, art, generation, _viewModel.ConnectedName);
    }

    /// <summary>
    /// Deposit: a copy duplicates into the vault and leaves the game untouched; a move
    /// additionally empties the game slot (one safe write, one restore point).
    /// </summary>
    private async Task SendToBankAsync(int slot, string nickname, bool copyInsteadOfMove = false)
    {
        // "Copy to Bank" duplicates (the original stays); "Send to Bank" is a move and
        // Hardcore mode keeps it, so the two paths are told apart right here.
        if (copyInsteadOfMove && Denied(SaveAction.Duplicate)) return;
        var session = _sessionsFor();
        var bank = IPlatformApplication.Current?.Services.GetService<IBankService>();
        var engine = IPlatformApplication.Current?.Services.GetService<ISaveEngine>();
        if (session is null || bank is null || engine is null) return;
        if (!copyInsteadOfMove && MustStay(slot)) return;

        var export = session.ExportSlot(_viewModel.BoxIndex, slot);
        var info = engine.TryDescribeEntity(export.Data, _viewModel.ConnectedName, export.Format);
        if (info is null)
        {
            _viewModel.Status = $"{nickname} couldn't be read for the Bank. Nothing was sent.";
            return;
        }

        var leaving = PortalSources([(_viewModel.BoxIndex, slot)]);
        if (copyInsteadOfMove)
        {
            bank.Add(export.Data, info);
            _viewModel.ReportWrite($"{nickname} copied to the Bank.");
            PlayPortal(leaving);
            return;
        }

        // The Bank holds the copy before the slot empties; a failed save write takes it back out.
        var box = _viewModel.BoxIndex;
        var outcome = await PKForge.Engine.BankTransfers.DepositAsync(bank, [new BankDeposit(export.Data, info)],
            async () => await _viewModel.RunMutationAsync(s =>
            {
                s.ReleaseSlot(box, slot);
                return new GenerationOutcome(true, $"{nickname} deposited in the Bank.");
            }, slot, changeDescription: $"Deposit {nickname} in the Bank ({BoxBrowserViewModel.SlotLabel(box, slot)})",
                action: SaveAction.Move) ? null : _viewModel.Status);
        if (outcome.Success)
        {
            _canvas.InvalidateSurface();
            PlayPortal(leaving);
        }
        else _viewModel.Status = outcome.Message;
    }

    /// <summary>Release with confirmation; the pre-release state stays recoverable as a restore point.</summary>
    private async Task ReleaseSlotAsync(int slot, string nickname, bool toWilds = false)
    {
        var docId = DocumentId;
        var session = _sessionsFor();
        if (docId is not null && session is not null)
        {
            var rng = session.GetRngInfo(_viewModel.BoxIndex, slot);
            if (!Protection.CanRelease(docId, _viewModel.BoxIndex, slot, rng.Pid, _viewModel.OneList))
            {
                _viewModel.Status = $"{nickname} is locked. Unlock it first.";
                return;
            }
        }
        if (MustStay(slot)) return;
        var box = _viewModel.BoxIndex;
        Task<bool> Release() => _viewModel.RunMutationAsync(session =>
        {
            session.ReleaseSlot(box, slot);
            return new GenerationOutcome(true, toWilds ? $"{nickname} went to live in the Wilds." : $"{nickname} was released. Bye-bye!");
        }, slot, action: SaveAction.Release);
        if (toWilds && session is not null && WildFriendOf(session, box, slot) is { } friend)
        {
            await WildsFarewell.RunAsync(_hostGrid, friend.Friend, async () =>
            {
                if (!await Release()) return false;
                // It no longer lives in the park either: it went further.
                if (friend.ResidentId is { } id) IPlatformApplication.Current?.Services.GetService<PokeparkService>()?.RemoveVisitor(id);
                return true;
            });
            _canvas.InvalidateSurface();
            return;
        }
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Release?",
            $"{nickname}. Restore points can undo it.",
            "Release");
        if (!confirmed) return;
        await Release();
        _canvas.InvalidateSurface();
    }

    // The Pokémon in this slot as the Wilds will remember it, and its park id if it lived there.
    private (ParkWildFriend Friend, string? ResidentId)? WildFriendOf(ISaveEngineSession session, int box, int slot)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<PokeparkWildsStore>() is not { } wilds || session.ReadEntity(box, slot) is not { IsEmpty: false } mon) return null;
        var document = services.GetService<ISaveSessionService>()?.Current?.Document;
        var resident = services.GetService<PokeparkService>()?.VisitorAt(box, slot);
        var name = string.IsNullOrWhiteSpace(mon.Nickname) ? mon.SpeciesName : mon.Nickname;
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(session.ExportSlot(box, slot).Data));
        return (wilds.Describe(mon.Species, mon.Form, mon.IsShiny, name, mon.OriginalTrainer, document?.DisplayName ?? "", resident, fingerprint), resident);
    }

    /// <summary>The Thor's second screen mirrors the box automatically while this page is open.</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        AttachToViewModel();
        MusicMenu.Enter(MusicPlace.Boxes);
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Push(this);
        PortalOverlay.Warm(_hostGrid);
        // The mode gates this whole screen, so the strip says so the moment it opens.
        if (HardcoreMode.IsOn) _viewModel.Status = HardcoreMode.StatusLine;
        _ = CheckLayoutRiskAsync();
        if (Delivered is { } gift) { Delivered = null; _ = ReceiveDeliveredAsync(gift); }
        // The egg widget and "Open last save" follow the save opened last (read only).
        _ = HomeWidgets.CaptureOpenSaveAsync();
        // The lower screen's inspector follows this box's cursor while the page is in front.
        _secondClaim ??= IPlatformApplication.Current?.Services.GetService<SecondScreenState>()?.Routes.CreateClaim(SecondScreenOwner.Box);
        _secondClaim?.Activate();
        EnsureCursor();
        KeepMoving();
        _canvas.InvalidateSurface(); // what the page in front changed
        if (IPlatformApplication.Current?.Services.GetService<SecondScreenState>() is { } lower) lower.LegalizeShown = LegalizeFromLowerScreenAsync;
        var host = IPlatformApplication.Current?.Services.GetService<ISecondaryDisplayHost>();
        if (host?.IsAvailable != true) return;
        try { _ = host.ShowAsync(); }
        catch (Exception error) { AppLog.Warn("second", $"The lower screen could not be shown: {error.Message}"); }
    }

    protected override void OnDisappearing()
    {
        PerfTrace.Mark("home");
        _finger.Drop();
        LetGo();
        DropTouch();
        if (_selectHeld) { _selectHeld = false; _viewModel.CommitRectangle(); }
        _ = HomeWidgets.CaptureOpenSaveAsync();
        PortalOverlay.Stop();
        StageOverlay.Stop();
        StopMotion();
        CloseMenus();
        base.OnDisappearing();
        MusicMenu.Leave(MusicPlace.Boxes);
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Remove(this);
        _secondClaim?.Release();
    }

    private SecondScreenClaim? _secondClaim;

    /// <summary>A gift chosen on Home for the save being opened: its card opens over the boxes.</summary>
    internal static WonderCardEntry? Delivered { get; set; }

    private async Task ReceiveDeliveredAsync(WonderCardEntry gift)
    {
        for (var i = 0; i < 100 && (_sessionsFor() is null || _viewModel.VisibleSlots.Count == 0); i++) await Task.Delay(50);
        if (_sessionsFor() is not { } session) return;
        // The open box may be full: it lands in the first one with room.
        if (_viewModel.VisibleSlots.All(s => s.Species is not null) && _viewModel.AllSlots.FirstOrDefault(s => s.Box >= 0 && s.Species is null) is { } free)
            _viewModel.JumpTo(free.Box, free.Slot);
        await MysteryGiftPage.ShowAsync(_hostGrid, _viewModel, session, targetSlot: null, () => _canvas.InvalidateSurface(), GiftDoor.Database, gift);
    }

    private Task ShowLegalityReportAsync(string detail)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Grid overlay = null!;
        PadOverlay pad = null!;
        void Close()
        {
            _hostGrid.Remove(overlay);
            pad?.Dispose();
            done.TrySetResult();
        }

        var content = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Kit.HeaderBar("Illegality report"),
                new ScrollView
                {
                    HeightRequest = 220,
                    Content = new Label
                    {
                        Text = detail,
                        TextColor = UiTokens.Ink0,
                        FontSize = UiTokens.TextSmall,
                        LineBreakMode = LineBreakMode.WordWrap,
                    },
                },
                Kit.WindowHints(("B", "Back", Close)),
            },
        };

        var window = Kit.OverlayWindow(_hostGrid, content, preferredMaxWidth: 340, padding: 14);
        overlay = Kit.AttachOverlay(_hostGrid, window, Close);
        pad = new PadOverlay(Close, Close);
        return done.Task;
    }

    private async Task RunSubEditorAsync(Func<Grid, Domain.ISaveEngineSession, int, int, Task<bool>> editor, string message)
    {
        // Met/origin, move details, move shop, potential, cosmetics, awards and the
        // ribbon album all mutate the live session as they go - before the write funnel
        // ever sees them - so Hardcore mode stops them at this one door.
        if (Denied(SaveAction.EditMon) || !await SettledHereAsync()) return;
        var slot = _viewModel.SelectedSlot;
        var session = _sessionsFor();
        if (slot < 0 || session is null) return;
        bool changed;
        try
        {
            changed = await editor(_hostGrid, session, _viewModel.BoxIndex, slot);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // A change the format refuses is said, never a crash.
            AppLog.Warn("editor", $"Sub-editor refused a change: {error.Message}");
            await EditorMenu.ShowAsync(_hostGrid, "Not changed", $"This change can't be made. {Domain.ErrorText.Plain(error)}", "OK");
            return;
        }
        if (changed)
            await _viewModel.RunMutationAsync(_ => new GenerationOutcome(true, message), slot);
    }

    private Domain.ISaveEngineSession? _sessionsFor() =>
        IPlatformApplication.Current?.Services.GetService<ISaveSessionService>()?.CurrentSession;

    private Services.ProtectionStore Protection =>
        IPlatformApplication.Current!.Services.GetRequiredService<Services.ProtectionStore>();

    private string? DocumentId =>
        IPlatformApplication.Current?.Services.GetService<ISaveSessionService>()?.Current?.Document.DocumentId;

    /// <summary>
    /// Item names in the open save's own id space. A held item is stored as the game's id:
    /// Gen 1-3 number their items differently from the modern table (Gen 2's 156 is Sacred
    /// Ash, the modern 156 is Persim Berry), so naming it with the modern list shows, and
    /// lets you pick, the wrong item.
    /// </summary>
    private IReadOnlyList<string> SaveItemNames(IGameDataService data) =>
        _sessionsFor()?.GetHeldItemNames() is { Count: > 0 } names ? names : data.ItemNames;

    private async Task PushAsync<TPage>() where TPage : Page
    {
        var services = IPlatformApplication.Current?.Services
            ?? throw new InvalidOperationException("MAUI services are unavailable.");
        await Navigation.PushAsync(services.GetRequiredService<TPage>());
    }

    /// <summary>Locked-mon badges for the current box; refreshed on box/mutation changes, never per frame.</summary>
    private void RefreshLockedSlots() => _lockedSlots = LocksOf(BoxSlots());

    private HashSet<int> LocksOf(SlotSummary[] slots)
    {
        var locks = new HashSet<int>();
        var docId = DocumentId;
        var session = _sessionsFor();
        if (docId is null || session is null || !Protection.LocksAnyMon(docId)) return locks;
        // Reading a Pokémon's identity takes decrypting it: only where a lock was put, unless locks follow their Pokémon.
        var places = _viewModel.OneList ? null : Protection.LockedMonsIn(docId, [.. slots.Select(s => s.Box).Distinct()]).Select(m => (m.Box, m.Slot)).ToHashSet();
        foreach (var summary in slots)
        {
            if (summary.Species is null || places?.Contains((summary.Box, summary.Slot)) == false) continue;
            var pid = session.GetRngInfo(summary.Box, summary.Slot).Pid;
            if (Protection.IsMonLocked(docId, summary.Box, summary.Slot, pid, _viewModel.OneList))
                locks.Add(summary.Slot);
        }
        return locks;
    }

    /// <summary>An empty slot is an invitation, not a dead cell: offer the ways to fill it.</summary>
    /// <param name="taken">Chosen already, by touch: nothing is asked.</param>
    private async Task OfferAddPokemonAsync(int slot, string? taken = null)
    {
        // Every way in this sheet fabricates a Pokémon, so Hardcore mode refuses the
        // whole sheet - with the reason on screen instead of an empty menu.
        if (await DeniedAsync(SaveAction.CreateMon) || !await SettledHereAsync()) return;
        var choice = taken ?? await AskInPanelAsync(new Dictionary<string, DialSheet>
        {
            ["add"] = new("Add", "px_create", Rows(
                new("Create one", "px_create", "Create a Pokémon", Why: "Species, then details."),
                new("Showdown set", "art_showdown", "Paste a Showdown set"),
                new(".pk file", "px_import", "Import .pk file"),
                new("Mystery Gift", "art_gift", "From event database", Why: "An event's Pokémon."))),
        }, "add", many: false);
        switch (choice)
        {
            case "Create a Pokémon":
                await RunGenerateWizardAsync(slot);
                return;
            case "Paste a Showdown set":
                await RunShowdownPasteAsync(slot);
                return;
            case "Import .pk file":
            {
                var box = _viewModel.BoxIndex;
                var picker = IPlatformApplication.Current?.Services.GetService<IDocumentPicker>();
                var access = IPlatformApplication.Current?.Services.GetService<ISaveFileAccess>();
                if (picker is null || access is null) return;
                var document = await picker.PickSaveAsync();
                if (document is null) return;
                var bytes = (await access.ReadAsync(document.DocumentId)).ToArray();
                await _viewModel.RunMutationAsync(session =>
                    session.ImportSlot(box, slot, bytes, document.DisplayName) // extension names the format
                        ? new GenerationOutcome(true, $"Imported {document.DisplayName}.")
                        : new GenerationOutcome(false, "That file isn't a recognizable Pokémon."), slot, action: SaveAction.CreateMon);
                _canvas.InvalidateSurface();
                return;
            }
            case "From event database":
            {
                var session = _sessionsFor();
                if (session is null) return;
                await MysteryGiftPage.ShowAsync(_hostGrid, _viewModel, session, slot, () => _canvas.InvalidateSurface(), GiftDoor.Database);
                return;
            }
            default:
                return;
        }
    }

    /// <summary>Step-by-step creation: species → features → offline legalizer → into the slot.</summary>
    private async Task RunGenerateWizardAsync(int slot)
    {
        if (Denied(SaveAction.CreateMon)) return;
        var services = IPlatformApplication.Current!.Services;
        var data = services.GetRequiredService<IGameDataService>();
        if (_sessionsFor() is not { } opened) return;
        await GenerateWizard.RunAsync(_hostGrid, data, () => opened = _sessionsFor() ?? opened, (window, request, session) => BirthAsync("Creating your Pokémon…", BirthPlan.Named(data.SpeciesNames, request.Species), slot, window,
            () => BirthPlan.Of(data, session, request),
            (legalizer, s, box) => legalizer.Generate(s, box, slot, request),
            (legalizer, s) => legalizer.WhyNot(s, request)));
    }

    /// <summary>Paste a competitive set; the legalizer turns it into a legal mon in the slot.</summary>
    private async Task RunShowdownPasteAsync(int slot)
    {
        if (Denied(SaveAction.CreateMon)) return;
        if (IPlatformApplication.Current?.Services is not { } services || _sessionsFor() is not { } opened) return;
        var data = services.GetRequiredService<IGameDataService>();
        await TextPopup.MakeAsync(_hostGrid, "Paste a Showdown set", "Use this set", TextPopup.ShowdownExample, (sheet, text) =>
        {
            var session = opened = _sessionsFor() ?? opened;
            var asked = services.GetService<ILegalizerService>()?.ReadSet(session, text);
            return BirthAsync("Reading the set…", asked is null ? "This set" : BirthPlan.Named(data.SpeciesNames, asked.Species), slot, sheet,
                () => asked is null ? null : BirthPlan.Of(data, session, asked),
                (legalizer, s, box) => legalizer.GenerateFromShowdown(s, box, slot, text, Services.HaXMode.IsOn),
                (legalizer, s) => asked is null ? null : legalizer.WhyNot(s, BirthPlan.Asked(asked, data)));
        });
    }
}
