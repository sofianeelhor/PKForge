using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Infrastructure;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;


namespace PKForge.App.Views;

/// <summary>
/// The Bank: the app's own cross-game vault, drawn as one storage component by
/// <see cref="BankChip"/>. A grabs what is under the cursor, or everything marked, and puts it
/// down; Y selects several; X opens the Pokémon's actions and + the Bank's own menu, both in the
/// Pokémon's file, the box still in sight. Left of the box are the Bank's halls, under it its
/// tools. Every write is an index write: the bank never touches a save itself.
/// </summary>
public sealed partial class BankPage : ContentPage, IPadPagingHandler, IPadRightStickHandler, IPadReleaseHandler
{
    private const int Columns = 6;
    private const int Rows = 5;

    private readonly IBankService _bank;
    private readonly ISpriteService _sprites;
    private readonly BoxBrowserViewModel _boxViewModel; // for send-to-game and shared status
    private readonly BankFacts _facts;
    private readonly IGameDataService _data;
    private readonly SKCanvasView _canvas;
    private readonly FrameInvalidator _frame;
    private readonly Grid _hostGrid;
    private readonly BankChip _chip;
    // Where the pad cursor stands: the box, the Bank's halls beside it or its tools below.
    private BankZone _zone;
    private int _zoneAt;
    // The menu open in the Pokémon's file, and the tool it belongs to.
    private ChipMenu? _menu;
    private int _menuTool = -1;
    // The card's tab (Info, Stats, Moves, Sprites); the Sprites tab is the sprite picker, which takes the pad.
    private int _cardTab;
    private bool _picking;
    private Guid _pickFor;
    private int _pickCursor;
    private bool _pickShiny, _pickFemale;
    // The cry under way: whose, and since when.
    private Guid _cryFor;
    private long _crySince;
    private string _boxTitle = "", _boxUnder = "";
    private readonly StatusToast _toast = new(foot: true);
    // What UpdateStatus last said about the cursor: no notice for it.
    private string? _quietStatus;
    private int _boxIndex;
    private int _selectedSlot;
    // What is in hand: one Pokémon, or everything that was marked, in slot order.
    private readonly List<BankEntry> _hand = [];
    private readonly HashSet<(int Box, int Slot)> _marked = [];
    // The last slot Y marked: the far end of "mark range to here".
    private (int Box, int Slot)? _anchor;
    /// <summary>The selection mode is open: A marks. Once it is left, what was marked stays, and A takes it all.</summary>
    private bool _selecting;
    /// <summary>A held down while selecting: from which slot, whether it marks, and what was marked before.</summary>
    private (int From, bool Mark, HashSet<(int Box, int Slot)> Before)? _sweep;

    // The current box's slot->entry map, rebuilt only when the box or bank changes.
    private Dictionary<int, BankEntry> _boxEntries = new();

    public BankPage(IBankService bank, ISpriteService sprites, BoxBrowserViewModel boxViewModel, IGameDataService data)
    {
        PerfTrace.Track(this);
        _bank = bank;
        _sprites = sprites;
        _boxViewModel = boxViewModel;
        _facts = new BankFacts(bank, data);
        _data = data;
        Title = "Bank";
        NavigationPage.SetHasNavigationBar(this, false);
        // The window's black shows between the rows; a light theme fills it with its page.
        if (ColorTheme.Current.Light) BackgroundColor = UiTokens.Housing;

        _canvas = new SKCanvasView { EnableTouchEvents = true };
        _frame = new FrameInvalidator(_canvas);
        _chip = new BankChip(sprites, _frame.Request) { Pressed = PressedNow };
        _finger = new FingerTracker(_canvas.InvalidateSurface);
        _slide = new BoxSlider(_canvas.InvalidateSurface);
        _canvas.PaintSurface += PaintGuard.Wrap("BankPage.Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap("BankPage.Touch", Touch);

        _hostGrid = new Grid { Children = { _canvas, _toast } };
        Content = _hostGrid;
        UpdatePageLabel();
        UpdateStatus();
    }

    // The bank's reports (marks, every action's result) come as the screen's notice at the top;
    // the cursor's own description stays quiet: the card already says it.
    private void Reported(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(BoxBrowserViewModel.Status) && _boxViewModel.Status != _quietStatus)
            _toast.Show(_boxViewModel.Status, _boxViewModel.StatusTone);
    }

    /// <summary>What a button asked for stopped on an error: said at once, not left to look like a dead button.</summary>
    private void ReportError(Exception error) => _toast.Show(ErrorText.Plain(error), NoticeTone.Problem);

    /// <summary>Why nothing came of a press. The same words twice raise no notice of their own: a second try would seem to do nothing.</summary>
    private void Tell(string said)
    {
        if (_boxViewModel.Status == said) _toast.Show(said, _boxViewModel.StatusTone);
        else _boxViewModel.Status = said;
    }

    /// <summary>The keys of the bar at the page's foot, for what they do right now.</summary>
    private IReadOnlyList<(string Key, string Text)> Keys()
    {
        if (_menu is { } menu) return [("A", menu.Verb), ("B", "Close")];
        if (_hand.Count > 0) return [("A", Drop().Trades.Count > 0 ? "Swap" : "Put down"), ("LR", "Box"), ("B", "Put back")];
        if (_picking) return [("A", "Set"), ("◀▶", "Game"), ("B", "Back")];
        if (_zone != BankZone.Box) return [("A", "Open"), ("B", "To the box")];
        if (_selecting)
            return [("A", _marked.Contains((_boxIndex, _selectedSlot)) ? "Unmark" : "Mark"), ("-", BoxAllMarked ? "Clear box" : "Whole box"), ("LR", "Box"), ("X", "Actions"), ("B", "Done")];
        if (_marked.Count > 0)
            return [("A", $"Grab {_marked.Count}"), ("Y", "Select"), ("X", "Actions"), ("LR", "Box"), ("+", "Menu"), ("B", "Clear")];
        return EntryAt(_selectedSlot) is null
            ? [("A", "Add"), ("Y", "Select"), ("-", "Search"), ("+", "Menu"), ("B", "Back")]
            : [("A", "Grab"), ("Y", "Select"), ("X", "Actions"), ("-", "Search"), ("+", "Menu"), ("B", "Back")];
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Only while the page is in front: the reports outlive it.
        _boxViewModel.PropertyChanged -= Reported;
        _boxViewModel.PropertyChanged += Reported;
        TouchMode.Changed -= OnStyleChanged;
        TouchMode.Changed += OnStyleChanged;
        HomeNews.BankSeen();
        MusicMenu.Enter(MusicPlace.Bank);
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Push(this);
        PortalOverlay.Warm(_hostGrid);
        // The lower screen belongs to the Bank's inspector while this page is in front.
        _secondClaim ??= IPlatformApplication.Current?.Services.GetService<SecondScreenState>()?.Routes.CreateClaim(SecondScreenOwner.Bank);
        if (IPlatformApplication.Current?.Services.GetService<SecondScreenState>() is { } lower) lower.BankLower = Lower;
        _secondClaim?.Activate();
        var host = IPlatformApplication.Current?.Services.GetService<ISecondaryDisplayHost>();
        if (host?.IsAvailable == true) { try { _ = host.ShowAsync(); } catch (Exception error) { AppLog.Warn("second", $"The lower screen could not be shown: {error.Message}"); } }
        RefreshBoxEntries();
        UpdatePreview();
        UpdateStatus();
        ReadItemKinds(); // the Items count may have changed in the Item Bank
        RepaintGrid();
        StartFactRotation();
        StartMotion();
    }

    protected override void OnDisappearing()
    {
        PerfTrace.Mark("home");
        PortalOverlay.Stop();
        StageOverlay.Stop();
        base.OnDisappearing();
        _boxViewModel.PropertyChanged -= Reported;
        TouchMode.Changed -= OnStyleChanged;
        DropTouch();
        HomeNews.BankSeen();
        MusicMenu.Leave(MusicPlace.Bank);
        _factTimer?.Stop();
        _motion?.Stop();
        StandStill();
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Remove(this);
        _inspectCancel?.Cancel();
        // Releasing the claim hands the lower screen back (and drops any overlay opened on it).
        _secondClaim?.Release();
        var state = IPlatformApplication.Current?.Services.GetService<SecondScreenState>();
        if (state is not null) (state.Inspected, state.BankLower) = (null, null);
        // Lazy held-item migration: persist what this visit probed from old entries' bytes.
        var facts = _facts;
        _ = Task.Run(facts.FlushHeldItemBackfill);
    }

    /// <summary>Popped (a page pushed on top keeps it): what it painted goes with it.</summary>
    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (args.NavigationType is not (NavigationType.Pop or NavigationType.PopToRoot or NavigationType.Remove)) return;
        _chip.Free();
        _lower?.Free();
        _board?.Free();
    }

    private SecondScreenClaim? _secondClaim;
    private BankLower? _lower;
    private BankLower Lower => _lower ??= new BankLower(_sprites, _bank, LowerTap);

    /// <summary>A box tapped on the lower screen: the Bank turns to it, or puts what is in hand in its free slots.</summary>
    private void LowerTap(int box)
    {
        if (_menu is not null || _next || _grasp is not null || _boxHeld is not null || IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) != true) return;
        if (_zone != BankZone.Box) LeaveZone();
        if (_hand.Count == 0)
        {
            if (box != _boxIndex) ChangeTo(box);
            return;
        }
        var places = BankPlacement.FromCursor([.. _hand.Select(e => e.Id)], box, 0, _bank.GetAll());
        if (box != _boxIndex) ChangeTo(box);
        if (places.Count == 0)
        {
            // Full: the page turns to it, still in hand, and shows who would swap. A does it.
            RepaintGrid();
            return;
        }
        _selectedSlot = places[0].Slot;
        PutDown();
    }

    /// <summary>The Item Bank screen: banked items on one side, any game's bag on the other. It
    /// comes in without a slide: it is another of the Bank's halls.</summary>
    private async Task OpenItemBankAsync()
    {
        LeaveZone();
        await Navigation.PushAsync(new ItemBankPage(() => OpenLivingDexAsync().Observe("bank", ReportError)), false);
    }

    // The Item Bank's kinds, read when the page shows (the Item Bank is its own page), never in paint.
    private int _itemKinds;

    private void ReadItemKinds()
    {
        try { _itemKinds = IPlatformApplication.Current?.Services.GetService<ItemBankStore>()?.Read().Entries.Count ?? 0; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { }
    }

    // ── The halls beside the box, the tools under it ───────────────────────

    private void EnterZone(BankZone zone, int at)
    {
        (_zone, _zoneAt) = (zone, at);
        RepaintGrid();
    }

    private void LeaveZone()
    {
        if (_zone == BankZone.Box) return;
        _zone = BankZone.Box;
        RepaintGrid();
    }

    /// <summary>The pad off the box. False when the button belongs to the box: the cursor is back there and it acts.</summary>
    private bool OnZoneButton(PadButton button)
    {
        var halls = _zone == BankZone.Sections;
        switch (button)
        {
            case PadButton.A when halls: OpenSection(_zoneAt); return true;
            case PadButton.A: RunTool(_zoneAt); return true;
            case PadButton.B: LeaveZone(); return true;
            case PadButton.Up when halls: EnterZone(_zone, Math.Max(0, _zoneAt - 1)); return true;
            case PadButton.Down when halls: EnterZone(_zone, Math.Min(BankChip.Sections.Length - 1, _zoneAt + 1)); return true;
            case PadButton.Right when halls: LeaveZone(); return true;
            case PadButton.Left when halls: return true;
            case PadButton.Left: EnterZone(_zone, Math.Max(0, _zoneAt - 1)); return true;
            case PadButton.Right: EnterZone(_zone, Math.Min(BankChip.Tools.Length - 1, _zoneAt + 1)); return true;
            case PadButton.Up: LeaveZone(); return true;
            case PadButton.Down: return true;
            default:
                LeaveZone();
                return false;
        }
    }

    private void OpenSection(int index)
    {
        if (index == 1) OpenItemBankAsync().Observe("bank", ReportError);
        else if (index == 2) { LeaveZone(); OpenLivingDexAsync().Observe("bank", ReportError); }
        else LeaveZone();
    }

    private async Task OpenLivingDexAsync()
    {
        var services = IPlatformApplication.Current?.Services;
        var data = services?.GetService<IGameDataService>();
        if (data is null) return;
        if (await CollectionDexPage.ShowAsync(_hostGrid, _boxViewModel, data, _sprites, (_bank.Count, _itemKinds)) == 1) await OpenItemBankAsync();
    }

    private async Task OpenSearchAsync()
    {
        var data = IPlatformApplication.Current?.Services?.GetService<IGameDataService>();
        if (data is null) return;
        try
        {
            await BankSearchPage.ShowAsync(_hostGrid, _bank, data, _sprites, JumpTo, MarkResults, _boxIndex, _itemKinds, ShowBelow);
            UpdatePreview(); // the lower screen followed the search
        }
        catch (Exception error)
        {
            _boxViewModel.Status = $"Search closed. {Domain.ErrorText.Plain(error)}";
        }
    }

    /// <summary>The lower screen follows the search's cursor while it is open.</summary>
    private void ShowBelow(MonSummary? summary, BankEntry entry)
    {
        if (!HasSecondScreen) return;
        Lower.Show(summary, false, entry.Box, []);
        if (summary is not null && IPlatformApplication.Current?.Services.GetService<SecondScreenState>() is { } state)
            state.Inspected = new InspectorContent(summary, summary.Legal is null, $"Bank · Box {entry.Box + 1:00} · slot {entry.Slot + 1:00}");
    }

    /// <summary>Opens on this box with the cursor on this slot (the Poképark's "Find in its box").</summary>
    public void Reveal(int box, int slot)
    {
        _boxIndex = Math.Clamp(box, 0, Math.Max(0, _bank.BoxCount - 1));
        _selectedSlot = slot;
    }

    /// <summary>A search hit lands the vault on the mon's box and slot, cursor on it.</summary>
    private void JumpTo(BankEntry entry)
    {
        _boxIndex = Math.Clamp(entry.Box, 0, _bank.BoxCount - 1);
        _selectedSlot = entry.Slot;
        RefreshBoxEntries();
        UpdatePageLabel();
        UpdatePreview();
        UpdateStatus();
        RepaintGrid();
    }

    /// <summary>"Select all filtered": the search's results become the organizer's marks, and
    /// the vault lands on the first of them so X acts on the whole set straight away.</summary>
    private void MarkResults(IReadOnlyList<BankEntry> results)
    {
        (_selecting, _sweep) = (false, null);
        _marked.Clear();
        foreach (var entry in results) _marked.Add((entry.Box, entry.Slot));
        _anchor = null;
        var first = results.OrderBy(e => e.Box).ThenBy(e => e.Slot).First();
        JumpTo(first);
    }

    /// <summary>True when Hardcore mode refuses <paramref name="action"/>; the reason lands in
    /// the status strip and a dialog, never swallowed - the same shape as the boxes.</summary>
    private async Task<bool> DeniedAsync(SaveAction action)
    {
        if (!HardcoreMode.Blocks(action, out var status)) return false;
        _boxViewModel.Status = status;
        await PadMenu.ShowAsync(_hostGrid, "Hardcore mode", status, "OK");
        return true;
    }

    private static bool Allowed(SaveAction action) => HardcoreMode.Guard.Allows(action);

    /// <summary>What the page calls the Pokémon taken together.</summary>
    private static string Picked => TouchMode.On ? "chosen" : "marked";

    /// <summary>Export: what, crossed with as what, each with its count.</summary>
    private async Task ExportArchiveAsync()
    {
        RefreshBoxEntries();
        var all = _bank.GetAll();
        var marked = _marked.Count > 0 ? Selection() : [];
        var rows = new List<(string Id, string Name, IReadOnlyList<BankEntry> Entries)>();
        if (marked.Count > 0) rows.Add(("marked", $"{marked.Count} {Picked}", marked));
        rows.Add(("box", $"Box {_boxIndex + 1:00}", [.. all.Where(e => e.Box == _boxIndex)]));
        rows.Add(("bank", "Whole bank", all));
        ChipItem[] Counts(string format) => [.. rows.Select(r => new ChipItem($"{format}:{r.Id}", $"{r.Entries.Count}"))];
        var at = rows.FindIndex(r => r.Entries.Count > 0);
        var choice = await MenuAsync(new ChipMenu([new(".pk files", Counts("pk"), "for PKHeX"), new(".bnk", Counts("bnk"), "for PKSM")], 0, Math.Max(0, at))
        {
            Rows = [.. rows.Select(r => r.Name)], Title = "Export",
            Verbs = item => item.Id.StartsWith("pk:", StringComparison.Ordinal) ? $"Export {item.Label} file{(item.Label == "1" ? "" : "s")}" : $"Export {item.Label} Pokémon",
        }, tool: 3);
        if (choice is null) return;
        var parts = choice.Id.Split(':');
        var row = rows.First(r => r.Id == parts[1]);
        if (row.Entries.Count == 0)
        {
            _boxViewModel.Status = parts[1] == "box" ? "Nothing to export: this box is empty." : "Nothing to export: the Bank is empty.";
            return;
        }
        var label = row.Id switch { "marked" => $"{marked.Count} {Picked}", "box" => $"box {_boxIndex + 1:00}", _ => "the whole Bank" };
        if (parts[0] == "bnk") await ExportPksmAsync(row.Entries, row.Id == "marked" ? PksmExportLayout.Pack : PksmExportLayout.KeepPositions, label);
        else await ExportToFolderAsync(row.Id == "bank" ? null : row.Entries, label);
    }

    /// <summary>Writes .pk files plus the manifest into a picked folder - the archive path
    /// shared by the strip's EXPORT and the organizer's bulk export. Null candidates = the bank.</summary>
    private async Task ExportToFolderAsync(IReadOnlyList<BankEntry>? candidates, string label)
    {
        var services = IPlatformApplication.Current?.Services;
        var picker = services?.GetService<IFolderPicker>();
        var files = services?.GetService<IFolderFileAccess>();
        if (picker is null || files is null) return;

        var folder = await picker.PickFolderAsync();
        if (folder is null) return;
        var overlay = LoadingOverlay.Show(_hostGrid, "Packing the archive…", $"Writing .pk files to {folder.DisplayName}.");
        try
        {
            var exported = await Task.Run(() => BankArchive.ExportAsync(_bank, files, folder.TreeId, candidates));
            _boxViewModel.Status = exported == 0
                ? "Nothing to export: the Bank is empty."
                : $"Archive written: {exported} Pokémon from {label} → {folder.DisplayName}.";
        }
        catch (Exception error)
        {
            Tell($"Export failed. {Domain.ErrorText.Plain(error)}");
        }
        finally
        {
            overlay.Close();
        }
    }

    /// <summary>
    /// "Save .pk files to a folder": each Pokémon as one plain .pk file in its own format's
    /// extension, under a clean name; a name already in the folder gets " (2)", " (3)"... so
    /// nothing there is ever replaced. No manifest - just the files, as PKHeX writes them.
    /// </summary>
    private async Task SavePkFilesAsync(IReadOnlyList<BankEntry> entries, string label)
    {
        if (entries.Count == 0)
        {
            _boxViewModel.Status = "Nothing to save: that box is empty.";
            return;
        }
        var services = IPlatformApplication.Current?.Services;
        var picker = services?.GetService<IFolderPicker>();
        var files = services?.GetService<IFolderFileAccess>();
        if (picker is null || files is null) return;
        if (await Services.PkforgeFolderExports.TryAsync(_hostGrid, label, () => [.. entries.Select(e => BankEntryFiles.PkFileFor(e, _bank.GetData(e.Id)))]) is { } inFolder)
        {
            _boxViewModel.Status = inFolder;
            return;
        }
        var folder = await picker.PickFolderAsync();
        if (folder is null) return;
        var overlay = LoadingOverlay.Show(_hostGrid, "Saving .pk files…", $"Writing to {folder.DisplayName}.");
        try
        {
            var written = await Task.Run(() => PkFileExport.WriteAsync(files, folder.TreeId,
                [.. entries.Select(e => BankEntryFiles.PkFileFor(e, _bank.GetData(e.Id)))]));
            _boxViewModel.Status = $"{written} .pk file{(written == 1 ? "" : "s")} from {label} saved to {folder.DisplayName}.";
        }
        catch (Exception error)
        {
            Tell($"Saving failed. {Domain.ErrorText.Plain(error)}");
        }
        finally
        {
            overlay.Close();
        }
    }

    private bool IsLocked(int box) => _bank.LockedBoxes.Contains(box);

    /// <summary>True, with the reason on the status line, when <paramref name="box"/> is locked.</summary>
    private bool RefuseLocked(int box)
    {
        if (!IsLocked(box)) return false;
        _boxViewModel.Status = BankBoxLocks.Refusal(box);
        return true;
    }

    /// <summary>Locks or unlocks a bank box (from the bank actions and the box overview).</summary>
    public bool ToggleBoxLock(int box)
    {
        var locking = !IsLocked(box);
        if (locking && _hand.Find(e => e.Box == box) is { } carried)
        {
            // A lock would keep the Pokémon in hand from ever leaving its box: it is dropped first.
            _boxViewModel.Status = $"Drop {carried.Info.Nickname} first: it is in hand from box {box + 1:00}.";
            return false;
        }
        try
        {
            _bank.SetBoxLocked(box, locking);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Tell(Domain.ErrorText.Plain(error));
            return false;
        }
        _boxViewModel.Status = locking
            ? $"Box {box + 1:00} locked."
            : $"Box {box + 1:00} unlocked.";
        RepaintGrid();
        return true;
    }

    /// <summary>PKSM bank export: the whole bank or a box keep their layout; a selection is packed.</summary>
    private async Task ExportPksmAsync(IReadOnlyList<BankEntry> entries, PksmExportLayout layout, string label)
    {
        var status = await PksmTransferFlow.ExportAsync(_hostGrid, _bank, entries, layout, label);
        if (status is not null) _boxViewModel.Status = status;
    }

    /// <summary>PKSM import (.bnk/.json, dumps zip, loose .pk) with a preview before any write.</summary>
    private async Task ImportPksmAsync()
    {
        var status = await PksmTransferFlow.ImportAsync(_hostGrid, _bank);
        if (status is not null) _boxViewModel.Status = status;
        RefreshBoxEntries();
        UpdatePageLabel();
        UpdatePreview();
        RepaintGrid();
    }

    /// <summary>Import: one Pokémon made or read, or many at once.</summary>
    private async Task ImportAsync(bool oneOnly = false)
    {
        var note = $"{(HardcoreMode.IsOn ? HardcoreMode.StatusLine : $"It goes to box {_boxIndex + 1:00}, or the next one with room.")}";
        var one = new ChipColumn("One Pokémon",
        [
            new("Create a Pokémon", "Create it"),
            new("Paste a Showdown set", "Showdown set"),
            new("Import .pk file", ".pk file"),
            new("Scan a .pk QR", "QR code"),
        ]);
        var many = new ChipColumn("Many at once",
        [
            new("pksm", "PKSM bank or dumps", Note: "From /3ds/PKSM on the 3DS's SD card."),
            new("folder", "Folder of .pk", Note: "Exact copies are skipped."),
        ]);
        var choice = await MenuAsync(new ChipMenu(oneOnly ? [one] : [one, many]) { RowHeight = 26, Note = note, Title = "Import" }, tool: oneOnly ? -1 : 2);
        switch (choice?.Id)
        {
            case null: return;
            case "pksm": await ImportPksmAsync(); return;
            case "folder": await ImportFolderAsync(); return;
            default: await AddAsync(choice.Id); return;
        }
    }

    private async Task ImportFolderAsync()
    {
        var services = IPlatformApplication.Current?.Services;
        var picker = services?.GetService<IFolderPicker>();
        var files = services?.GetService<IFolderFileAccess>();
        var engine = services?.GetService<ISaveEngine>();
        if (picker is null || files is null || engine is null) return;

        // Importing files fabricates bank entries from outside data: creation, not a move.
        if (await DeniedAsync(SaveAction.CreateMon)) return;
        var folder = await picker.PickFolderAsync();
        if (folder is null) return;
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Import from folder?",
            $"Every .pk file in {folder.DisplayName} joins the Bank. Exact copies are skipped.",
            "Import");
        if (!confirmed) return;

        var overlay = LoadingOverlay.Show(_hostGrid, "Reading the archive…", $"Scanning {folder.DisplayName}.");
        try
        {
            var summary = await Task.Run(() => BankArchive.ImportAsync(_bank,
                (bytes, name) => engine.TryDescribeEntity(bytes, name, name), // the extension names the format
                files, folder.TreeId, (done, total) => overlay.Report(done, total), overlay.Cancellation.Token));
            _boxViewModel.Status = summary.Imported == 0 && summary.SkippedDuplicates == 0
                ? "No recognizable Pokémon in that folder."
                : $"{summary.Imported} imported · {Words.Count(summary.SkippedDuplicates, "duplicate")} skipped"
                  + (summary.Rejected > 0 ? $" · {summary.Rejected} unreadable" : "") + ".";
        }
        catch (OperationCanceledException)
        {
            _boxViewModel.Status = "Import canceled.";
        }
        catch (Exception error)
        {
            Tell($"Import failed. {Domain.ErrorText.Plain(error)}");
        }
        finally
        {
            overlay.Close();
            RefreshBoxEntries();
            UpdatePageLabel();
            RepaintGrid();
        }
    }


    private void UpdatePageLabel()
    {
        _boxTitle = BankBoxDecor.Names.Get(_boxIndex) ?? "Box";
        // Within a group, L/R stay among its boxes: its name stands under the box's.
        _boxUnder = ScopeMembers() is { } members && members.Contains(_boxIndex)
            ? $"{_groupScope} {members.ToList().IndexOf(_boxIndex) + 1}/{members.Count}" : "";
        RepaintGrid();
    }

    private void ChangeBox(int delta)
    {
        StandStill();
        // Scoped to a group, L/R and the chevrons step through its boxes, wrapping.
        if (delta != 0 && ScopeMembers() is { } members && BankBoxGroups.Step(members, _boxIndex, delta) is { } next)
            delta = next - _boxIndex;
        PerfTrace.Mark("bankbox");
        _boxIndex = Math.Clamp(_boxIndex + delta, 0, _bank.BoxCount - 1);
        RefreshBoxEntries();
        UpdatePageLabel();
        UpdatePreview();
        UpdateStatus();
        RepaintGrid();
    }

    /// <summary>Rebuild the current box's slot map from the bank. Call after any mutation.</summary>
    private void RefreshBoxEntries()
    {
        var map = new Dictionary<int, BankEntry>();
        var live = new HashSet<(int Box, int Slot)>();
        var held = _hand.Select(e => e.Id).ToHashSet();
        var now = new Dictionary<Guid, BankEntry>();
        foreach (var entry in _bank.GetAll())
        {
            live.Add((entry.Box, entry.Slot));
            if (entry.Box == _boxIndex) map[entry.Slot] = entry;
            if (held.Contains(entry.Id)) now[entry.Id] = entry;
        }
        _boxEntries = map;
        // What is in hand may have moved with its box (the overview opens with a hand full): whoever
        // makes room for it goes where it is now, not where it was picked up.
        _hand.RemoveAll(e => !now.ContainsKey(e.Id));
        for (var i = 0; i < _hand.Count; i++) _hand[i] = now[_hand[i].Id];
        // Never keep a mark on a slot the bank no longer holds (release, move, sort).
        _marked.IntersectWith(live);
        CountBoxes();
    }

    private BankEntry? EntryAt(int slot) => _boxEntries.GetValueOrDefault(slot);

    private CancellationTokenSource? _inspectCancel;
    private Guid _criedFor;

    /// <summary>
    /// Feeds the second-screen inspector with the mon under the cursor: the summary first,
    /// the legality verdict second (it is the slow half). A short settle delay keeps a fast
    /// cursor sweep from decoding every slot it passes. Single-screen devices skip the work.
    /// </summary>
    private void UpdatePreview()
    {
        if (_picking && EntryAt(_selectedSlot)?.Id != _pickFor) StopPicking();
        RequestPanelSummary();
        if (TouchMode.On && _hand.Count > 0) return; // the file and the lower screen are about who is in hand
        var services = IPlatformApplication.Current?.Services;
        // The inspected Pokémon's cry once the cursor rests on it (each Pokémon once per visit).
        if (EntryAt(_selectedSlot) is { } inspected && inspected.Id != _criedFor)
        {
            _criedFor = inspected.Id;
            services?.GetService<CryService>()?.PlaySettled(inspected.Info.Species, inspected.Info.Form, inspected.Info.Generation, inspected.Info.Traits?.Gigantamax == true);
        }
        else if (EntryAt(_selectedSlot) is null) _criedFor = Guid.Empty;
        var state = services?.GetService<SecondScreenState>();
        if (state is null) return;
        _inspectCancel?.Cancel();
        var caption = $"Bank · Box {_boxIndex + 1:00} · slot {_selectedSlot + 1:00}";
        var entry = EntryAt(_selectedSlot);
        if (entry is null)
        {
            state.Inspected = new InspectorContent(null, false, caption);
            return;
        }
        if (services?.GetService<ISecondaryDisplayHost>()?.IsAvailable != true) return;
        var engine = services.GetService<ISaveEngine>();
        var summaries = services.GetService<IMonSummaryService>();
        if (engine is null || summaries is null) return;
        var cancel = _inspectCancel = new CancellationTokenSource();
        _ = InspectAsync(state, engine, summaries, entry, caption, cancel.Token);
    }

    private async Task InspectAsync(SecondScreenState state, ISaveEngine engine, IMonSummaryService summaries,
        BankEntry entry, string caption, CancellationToken cancel)
    {
        try
        {
            await Task.Delay(60, cancel);
            var loadWatch = System.Diagnostics.Stopwatch.StartNew();
            var quick = await SummaryLoaders.FromBank(_bank, engine, summaries, entry, analyzeLegality: false);
            PerfTrace.Log("bank.inspect.quick", loadWatch);
            if (cancel.IsCancellationRequested) return;
            // A revisited entry comes back from the summary cache with its verdict already in.
            var settled = quick?.Legal is not null;
            state.Inspected = new InspectorContent(quick, quick is not null && !settled, caption);
            if (quick is null || settled) return;
            loadWatch.Restart();
            var full = await SummaryLoaders.FromBank(_bank, engine, summaries, entry, analyzeLegality: true);
            PerfTrace.Log("bank.inspect.full", loadWatch);
            if (cancel.IsCancellationRequested) return;
            state.Inspected = new InspectorContent(full ?? quick, false, caption);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!cancel.IsCancellationRequested) state.Inspected = new InspectorContent(null, false, caption);
        }
    }

    private static bool HasSecondScreen =>
        IPlatformApplication.Current?.Services.GetService<ISecondaryDisplayHost>()?.IsAvailable == true;

    /// <summary>
    /// The full-screen summary of the cursor's mon. L/R inside it walk this bank box's
    /// occupied slots and carry the cursor along; X hands over to the bank editor when
    /// editing is allowed (Hardcore keeps the summary, drops the shortcut).
    /// </summary>
    private async Task OpenSummaryAsync(SummaryPage? on = null)
    {
        RefreshBoxEntries();
        if (EntryAt(_selectedSlot) is null) { _boxViewModel.Status = "Nothing to summarize in an empty slot."; return; }
        var services = IPlatformApplication.Current!.Services;
        var engine = services.GetRequiredService<ISaveEngine>();
        var summaries = services.GetRequiredService<IMonSummaryService>();
        var entries = _boxEntries;
        var box = _boxIndex;
        var deck = new SummaryDeck(
            Columns * Rows,
            slot => entries.ContainsKey(slot),
            _selectedSlot,
            (slot, legality) => entries.TryGetValue(slot, out var e)
                ? SummaryLoaders.FromBank(_bank, engine, summaries, e, legality)
                : Task.FromResult<MonSummary?>(null),
            $"Bank · Box {box + 1:00}",
            CanEdit: Allowed(SaveAction.EditMon),
            Icon: slot => entries.TryGetValue(slot, out var e) ? new SlotIcon(e.Info.Species, e.Info.Form, e.Info.Shiny, _facts.HeldItem(e) != 0, e.Info.Traits ?? default) : null,
            Moved: slot =>
            {
                if (_boxIndex != box) return;
                _selectedSlot = slot;
                UpdatePreview();
                UpdateStatus();
                RepaintGrid();
            });
        var page = on ?? services.GetService<SecondScreenState>()?.InspectorPage ?? SummaryPage.Info;
        var result = await MonSummaryScreen.ShowAsync(_hostGrid, _sprites, deck, page);
        if (result.EditRequested && entries.TryGetValue(result.Slot, out var chosen))
            await EditEntryAsync(chosen);
    }

    // ── The organizer: marks, count, status ──────────────────────────────────

    /// <summary>The readout under the grid: the marked count while marking, otherwise the
    /// mon under the cursor. The same words reach the shared status the boxes show.</summary>
    private void UpdateStatus()
    {
        var entry = EntryAt(_selectedSlot);
        _quietStatus = entry is null
            ? $"Box {_boxIndex + 1:00} slot {_selectedSlot + 1:00} empty" + (HardcoreMode.IsOn ? $" · {HardcoreMode.Marker}" : TouchMode.On ? "" : " · A adds")
            : TouchMode.On ? Describe(entry) : $"{Describe(entry)} · Y mark · X actions";
        _boxViewModel.Status = _quietStatus;
    }

    private void RunTool(int index)
    {
        if (_hand.Count > 0) return;
        switch (index)
        {
            case 0 when TouchMode.On: OpenMap(); break;
            case 0: OpenBoxOverviewAsync().Observe("bank", ReportError); break;
            case 1: OpenSearchAsync().Observe("bank", ReportError); break;
            case 2: ImportAsync().Observe("bank", ReportError); break;
            default: ExportArchiveAsync().Observe("bank", ReportError); break;
        }
    }

    /// <summary>Opens a menu in the Pokémon's file and waits for its answer.</summary>
    private async Task<ChipItem?> MenuAsync(ChipMenu menu, int tool = -1)
    {
        _menu?.Close();
        (_menu, _menuTool) = (menu, tool);
        MenuSounds.Play(MenuSound.Open);
        RepaintGrid();
        var chosen = await menu.Chosen;
        if (ReferenceEquals(_menu, menu))
        {
            (_menu, _menuTool) = (null, -1);
            MenuSounds.Closed(menu);
        }
        RepaintGrid();
        return chosen;
    }

    private string Describe(BankEntry entry)
    {
        var species = _facts.SpeciesName(entry.Info.Species);
        var nickname = BankFilter.IsDefaultNamed(entry.Info.Nickname, species) ? "" : $" \"{entry.Info.Nickname}\"";
        return $"#{entry.Info.Species:000} {species}{nickname} Lv.{entry.Info.Level} · Gen {entry.Info.Generation} · {entry.Info.SourceName}";
    }

    /// <summary>The cursor slot's mark, as the Y button and the footer chip both do it.</summary>
    private void ToggleCursorMark()
    {
        if (EntryAt(_selectedSlot) is null) { _boxViewModel.Status = "Nothing to mark in an empty slot."; return; }
        if (_marked.Remove((_boxIndex, _selectedSlot))) _anchor = null;
        else { _marked.Add((_boxIndex, _selectedSlot)); _anchor = (_boxIndex, _selectedSlot); }
        UpdateStatus();
        RepaintGrid();
    }

    /// <summary>The marked entries, in slot order, looked up fresh from the bank.
    /// With nothing marked the cursor's mon is the selection, so X always acts on something.</summary>
    private List<BankEntry> Selection()
    {
        var all = _bank.GetAll();
        if (_marked.Count == 0)
            return all.Where(e => e.Box == _boxIndex && e.Slot == _selectedSlot).ToList();
        return all.Where(e => _marked.Contains((e.Box, e.Slot)))
            .OrderBy(e => e.Box).ThenBy(e => e.Slot)
            .ToList();
    }

    private void ClearMarks()
    {
        _marked.Clear();
        _anchor = null;
        UpdateStatus();
        RepaintGrid();
    }

    private bool BoxAllMarked => _boxEntries.Count > 0 && _boxEntries.Values.All(e => _marked.Contains((e.Box, e.Slot)));

    /// <summary>Selecting: A marks or unmarks (held while steering, it sweeps an area), − the whole box, B or Y
    /// leaves with everything still marked. False for the keys that mean what they always do.</summary>
    private bool OnSelectButton(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: MoveCursor(0, -1); Sweep(); return true;
            case PadButton.Down: MoveCursor(0, 1); Sweep(); return true;
            case PadButton.Left: MoveCursor(-1, 0); Sweep(); return true;
            case PadButton.Right: MoveCursor(1, 0); Sweep(); return true;
            case PadButton.A:
                if (_sweep is not null) return true; // key repeat while held
                var here = (_boxIndex, _selectedSlot);
                _sweep = (_selectedSlot, !_marked.Contains(here), [.. _marked]);
                if (EntryAt(_selectedSlot) is not null) ToggleCursorMark();
                return true;
            case PadButton.Select:
                _sweep = null;
                if (BoxAllMarked) foreach (var entry in _boxEntries.Values) _marked.Remove((entry.Box, entry.Slot));
                else MarkThisBox();
                UpdateStatus();
                RepaintGrid();
                return true;
            case PadButton.B or PadButton.Y: StopSelecting(); return true;
            case PadButton.X or PadButton.Start when _marked.Count == 0: return true;
            case PadButton.X or PadButton.Start: StopSelecting(); return false;
            default: _sweep = null; return false; // L/R keep every mark
        }
    }

    private void StopSelecting()
    {
        (_selecting, _sweep) = (false, null);
        RepaintGrid();
    }

    /// <summary>A is still down: the area from where it went down to the cursor takes its mark.</summary>
    private void Sweep()
    {
        if (_sweep is not { } sweep) return;
        _marked.Clear();
        _marked.UnionWith(sweep.Before);
        foreach (var entry in _boxEntries.Values)
            if (StorageRectangle.Contains(sweep.From, _selectedSlot, entry.Slot, Columns))
                if (sweep.Mark) _marked.Add((entry.Box, entry.Slot)); else _marked.Remove((entry.Box, entry.Slot));
        UpdateStatus();
        RepaintGrid();
    }

    public void OnPadReleased(PadButton button)
    {
        if (button == PadButton.A) _sweep = null;
    }

    private void MarkThisBox()
    {
        foreach (var entry in _boxEntries.Values) _marked.Add((entry.Box, entry.Slot));
        UpdateStatus();
        RepaintGrid();
    }

    private void MarkWholeBank()
    {
        foreach (var entry in _bank.GetAll()) _marked.Add((entry.Box, entry.Slot));
        UpdateStatus();
        RepaintGrid();
    }

    /// <summary>Flips every mark in this box: the quick "everything but these" selection.</summary>
    private void InvertThisBox()
    {
        foreach (var entry in _boxEntries.Values)
            if (!_marked.Remove((entry.Box, entry.Slot))) _marked.Add((entry.Box, entry.Slot));
        _anchor = null;
        UpdateStatus();
        RepaintGrid();
    }

    /// <summary>Range mark: every occupied slot from the last Y mark to the cursor, across
    /// box pages, joins the selection.</summary>
    private void MarkRangeToCursor()
    {
        if (_anchor is not { } anchor) return;
        foreach (var slot in BankSelection.Range(anchor, (_boxIndex, _selectedSlot), _bank.GetAll()))
            _marked.Add(slot);
        _anchor = (_boxIndex, _selectedSlot);
        UpdateStatus();
        RepaintGrid();
    }

    // ── Interaction ──────────────────────────────────────────────────────────

    public bool OnPadButton(PadButton button)
    {
        var before = CursorAt;
        var taken = OnTouchButton(button) || OnButton(button);
        // Nothing moved: no tick.
        if (CursorAt == before) IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Still();
        return taken;
    }

    /// <summary>Where the cursor is: in the box, the halls or tools around it, the sprite picker, an open menu.</summary>
    private (int, int, BankZone, int, int, int?, int?) CursorAt => (_boxIndex, _selectedSlot, _zone, _zoneAt, _pickCursor, _menu?.Column, _menu?.Row);

    private bool OnButton(PadButton button)
    {
        if (_menu is { } menu)
        {
            menu.OnPadButton(button);
            RepaintGrid();
            return true;
        }
        if (_zone != BankZone.Box && OnZoneButton(button)) return true;
        if (_picking && OnPickerButton(button)) return true;
        var carrying = _hand.Count > 0;
        if (_selecting && !carrying && OnSelectButton(button)) return true;
        switch (button)
        {
            // Off the box's left edge are the Bank's halls, under it its tools (not with a hand full).
            case PadButton.Left when _selectedSlot % Columns == 0 && !carrying: EnterZone(BankZone.Sections, 0); return true;
            case PadButton.Down when _selectedSlot / Columns == Rows - 1 && !carrying: EnterZone(BankZone.Tools, Math.Min(BankChip.Tools.Length - 1, _selectedSlot % Columns * 2 / 3)); return true;
            case PadButton.Up: return MoveCursor(0, -1);
            case PadButton.Down: return MoveCursor(0, 1);
            case PadButton.Left: return MoveCursor(-1, 0);
            case PadButton.Right: return MoveCursor(1, 0);
            case PadButton.L: ChangeBox(-1); return true;
            case PadButton.R: ChangeBox(1); return true;
            case PadButton.A: ConfirmAsync().Observe("bank", ReportError); return true;
            case PadButton.B:
                if (carrying) { _hand.Clear(); UpdatePreview(); UpdateStatus(); RepaintGrid(); return true; }
                if (_marked.Count > 0) { ClearMarks(); return true; }
                if (CompareFlow.Cancel() is { } cancelled) { _boxViewModel.Status = cancelled; RepaintGrid(); return true; }
                _ = Navigation.PopAsync();
                return true;
            case PadButton.Y or PadButton.X or PadButton.Start or PadButton.Select when carrying: return true;
            case PadButton.Y: _selecting = true; RepaintGrid(); return true;
            case PadButton.X: OpenCursorMenuAsync().Observe("bank", ReportError); return true;
            case PadButton.Start: ShowBankActionsAsync().Observe("bank", ReportError); return true;
            case PadButton.Select: OpenSearchAsync().Observe("bank", ReportError); return true;
            case PadButton.R3: PlayPanelCry(); return true;
            default: return false;
        }
    }

    private readonly StickFlick _flick = new();

    /// <summary>The right stick leafs through the card's tabs, as on a save's boxes.</summary>
    public void OnRightStick(float x, float y)
    {
        var way = _flick.Read(x, y);
        if (way != 0 && _menu is null && _hand.Count == 0) TurnCardTab(way);
    }

    private bool MoveCursor(int dx, int dy)
    {
        var col = Math.Clamp(_selectedSlot % Columns + dx, 0, Columns - 1);
        var row = Math.Clamp(_selectedSlot / Columns + dy, 0, Rows - 1);
        _selectedSlot = row * Columns + col;
        UpdatePreview();
        UpdateStatus();
        RepaintGrid();
        return true;
    }

    private async Task ConfirmAsync()
    {
        if (_hand.Count > 0) { PutDown(); return; }
        if (_marked.Count > 0) { Grab(Selection()); return; }
        if (EntryAt(_selectedSlot) is { } entry) { Grab([entry]); return; }
        await OpenEmptySlotMenuAsync();
    }

    /// <summary>Takes these in hand; the ones in a locked box stay.</summary>
    private void Grab(List<BankEntry> entries)
    {
        if (entries.Count == 0) return;
        var (free, held) = BankBoxLocks.Split(entries, _bank.LockedBoxes);
        if (free.Count == 0) { _boxViewModel.Status = BankBoxLocks.Refusal(entries[0].Box); return; }
        if (held > 0) _boxViewModel.Status = $"{held} in a locked box stay where they are.";
        if (_picking) StopPicking();
        (_selecting, _sweep) = (false, null);
        _hand.Clear();
        _hand.AddRange(free);
        RequestPanelSummary();
        RepaintGrid();
    }

    /// <summary>Where the hand lands in this box from the cursor on, and who makes room for it.</summary>
    private GroupDrop Drop()
    {
        if (_hand.Count == 0) return GroupDrop.None;
        var taken = _bank.GetAll().Select(e => new SlotRef(e.Box, e.Slot)).ToHashSet();
        return GroupDrop.Plan([.. _hand.Select(e => new SlotRef(e.Box, e.Slot))], _boxIndex, IBankService.SlotsPerBox, _selectedSlot, taken.Contains);
    }

    private void PutDown()
    {
        if (RefuseLocked(_boxIndex)) return; // still in hand: put it down in an unlocked box
        try
        {
            var drop = Drop();
            if (drop.Landing.Count == 0) { _boxViewModel.Status = $"A box holds {IBankService.SlotsPerBox}: you're carrying {_hand.Count}."; return; }
            var there = _bank.GetAll().ToDictionary(e => new SlotRef(e.Box, e.Slot), e => e.Id);
            _bank.Place([.. _hand.Select((e, i) => (e.Id, _boxIndex, drop.Landing[i])), .. drop.Trades.Select(t => (there[t.From], t.To.Box, t.To.Slot))]);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // A box was locked meanwhile, say: the reason, and it stays in hand.
            Tell(Domain.ErrorText.Plain(error));
            return;
        }
        _hand.Clear();
        ForgetHand();
        _marked.Clear();
        _anchor = null;
        RefreshBoxEntries();
        UpdatePageLabel();
        // The panel and the lower screen still describe what the slot held before.
        UpdatePreview();
        UpdateStatus();
        RepaintGrid();
    }

    /// <summary>Works on the Bank's files; false when they could not be read or written: nothing changed then, and the page says why.</summary>
    private bool TryBank(Action work)
    {
        try
        {
            work();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Tell($"Nothing was changed. {Domain.ErrorText.Plain(error)}");
            return false;
        }
    }

    /// <summary>X: everything the Pokémon under the cursor can do; with marks, what they can do.</summary>
    /// <param name="taken">What was chosen elsewhere on the page: it is done without asking.</param>
    private async Task OpenCursorMenuAsync(string? taken = null)
    {
        if (_marked.Count > 0) { await ShowBankActionsAsync(onMarked: true); return; }
        RefreshBoxEntries(); // never decide the menu from a stale slot map
        var entry = EntryAt(_selectedSlot);
        if (entry is null)
        {
            await OpenEmptySlotMenuAsync();
            return;
        }

        // Hardcore mode keeps every move and drops every copy: the read-only Summary is always
        // offered, the editor only when editing is allowed; Duplicate and Copy to game are not offered at all.
        var (edits, copies) = (Allowed(SaveAction.EditMon), Allowed(SaveAction.Duplicate));
        var held = IsLocked(entry.Box); // a locked box keeps it: nothing that takes it out or moves it
        var see = new List<ChipItem>();
        if (edits) { see.Add(new("Edit", "Edit")); see.Add(new("Evolve…", "Evolve")); }
        see.Add(new("Summary", "Summary"));
        if (ReadablePlaceOf(entry) is { } place)
        {
            var comparing = CompareFlow.Option(place);
            see.Add(new(CompareFlow.Choice, comparing.Name, Note: comparing.Why.Length > 0 ? $"{comparing.Why}." : null));
        }
        var send = new List<ChipItem>();
        if (!held) send.Add(new("Send to game…", "To a game", Note: "It leaves the Bank."));
        if (copies) send.Add(new("Copy to game…", "Copy to game", Note: "The original stays in the Bank."));
        send.Add(new("Send to Poképark", "To Poképark", Note: "It stays in the Bank too."));
        var file = new List<ChipItem>();
        if (copies) file.Add(new("Duplicate", "Duplicate", Note: "Into the first free slot."));
        file.Add(new("Export .pk file", "Export .pk", Note: "Shares the file."));
        file.Add(new("Save .pk file to a folder", "To folder", Note: "Saves its .pk file."));
        file.Add(new("Set as widget partner", "Widget", Note: "Your partner on the home screen."));
        var columns = new List<ChipColumn> { new("Pokémon", see), new("Send", send), new("Keep", file) };
        if (!held)
            columns.Add(new("Let go", [new("Release from bank", "Release", Note: "Can't be undone."), new("Release to the Wilds", "To Wilds", Note: "It may visit your Poképark.")]));
        var note = HardcoreMode.IsOn ? HardcoreMode.StatusLine : held ? $"Box {entry.Box + 1:00} is locked."
            : $"From {entry.Info.SourceName}, {entry.AddedUtc.ToLocalTime():yyyy-MM-dd}.";
        if (taken is "Release from bank" or "Release to the Wilds" && RefuseLocked(entry.Box)) return;
        var choice = taken ?? (await MenuAsync(new ChipMenu(columns) { RowHeight = 26, Note = note, Title = NameOf(entry) }))?.Id;
        switch (choice)
        {
            case "Send to Poképark":
                await SendToParkAsync([entry]);
                return;
            case "Set as widget partner":
            {
                var data = _bank.GetData(entry.Id);
                var partner = await Task.Run(() => HomeWidgets.PartnerFrom(data, entry.Info.Format, "Bank", entry.Id, null));
                if (partner is null) { _boxViewModel.Status = "This Pokémon can't be a partner."; return; }
                await PartnerOverlay.ChooseAsync(_hostGrid, partner, _sprites, status => _boxViewModel.Status = status);
                return;
            }
            case "Summary":
                await OpenSummaryAsync();
                return;
            case CompareFlow.Choice:
                await CompareEntryAsync(entry);
                return;
            case "Edit":
                await EditEntryAsync(entry);
                return;
            case "Evolve…":
                await EvolveEntryAsync(entry);
                return;
            case "Duplicate":
                if (await DeniedAsync(SaveAction.Duplicate)) return;
                using (var scene = TransferScene.DuplicateInBank([Slot(entry, entry.Slot)], _sprites))
                {
                    BankEntry? clone = null;
                    if (!TryBank(() => clone = _bank.Add(_bank.GetData(entry.Id), entry.Info)) || clone is null) return;
                    _boxIndex = clone.Box;
                    _selectedSlot = clone.Slot;
                    RefreshBoxEntries();
                    UpdatePageLabel();
                    UpdatePreview();
                    _boxViewModel.Status = $"{entry.Info.Nickname} duplicated in the Bank.";
                    RepaintGrid();
                    await scene.PlayAsync(_hostGrid, _boxViewModel.Status);
                }
                return;
            case "Send to game…":
                await SendToGamePickerAsync(entry);
                return;
            case "Copy to game…":
                if (await DeniedAsync(SaveAction.Duplicate)) return;
                await SendToGamePickerAsync(entry, keepOriginal: true);
                return;
            case "Export .pk file":
                await ExportAsync(entry);
                return;
            case "Save .pk file to a folder":
                await SavePkFilesAsync([entry], entry.Info.Nickname);
                return;
            case "Release from bank":
                var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Release from the Bank?",
                    $"Release {entry.Info.Nickname}? A Bank release can't be undone.",
                    "Release");
                if (!confirmed || !TryBank(() => _bank.Remove(entry.Id))) return;
                RefreshBoxEntries();
                UpdatePreview();
                RepaintGrid();
                return;
            case "Release to the Wilds":
                await ReleaseToWildsAsync(entry);
                return;
        }
    }

    private async Task ReleaseToWildsAsync(BankEntry entry)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<PokeparkWildsStore>() is not { } wilds) return;
        byte[] data = [];
        if (!TryBank(() => data = _bank.GetData(entry.Id))) return;
        var trainer = PKForge.Engine.EntityBytes.Parse(entry, data)?.OriginalTrainerName ?? "";
        var residentId = $"bank:{entry.Id:N}";
        var park = services.GetService<PokeparkService>();
        var lived = park?.LoadRoster().Any(p => p.Id == residentId) == true;
        var friend = wilds.Describe(entry.Info.Species, entry.Info.Form, entry.Info.Shiny, entry.Info.Nickname, trainer, entry.Info.SourceName,
            lived ? residentId : null, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)));
        await WildsFarewell.RunAsync(_hostGrid, friend, () =>
        {
            if (!TryBank(() => _bank.Remove(entry.Id))) return Task.FromResult(false);
            if (lived) park?.RemoveVisitor(residentId);
            RefreshBoxEntries();
            UpdatePreview();
            RepaintGrid();
            return Task.FromResult(true);
        });
    }

    // ── The organizer's actions: bulk moves, keepsakes, releases, sorting ─────

    /// <summary>
    /// +: marking, what the marked can do, sorting, and this box. With nothing marked the cursor's
    /// Pokémon is the selection.
    /// </summary>
    /// <param name="taken">What was chosen elsewhere on the page: it is done without asking.</param>
    private async Task ShowBankActionsAsync(bool onMarked = false, string? taken = null)
    {
        RefreshBoxEntries(); // never decide the menu from a stale slot map
        var selection = Selection();
        var targets = TransferTargets();
        var many = _marked.Count > 0;
        var mark = new List<ChipItem>();
        if (_anchor is not null && _anchor != (_boxIndex, _selectedSlot)) mark.Add(new("Mark range to here", "Up to here", Note: "Everything from your last mark."));
        mark.Add(new("Mark everything in this box", "This box"));
        mark.Add(new("Mark the whole bank", "The Bank"));
        mark.Add(new("Mark by filter…", "By filter", Note: "What a search finds."));
        mark.Add(new("Invert marks in this box", "Invert", Note: "In this box."));
        if (many) mark.Add(new("Clear marks", "Clear"));
        var columns = new List<ChipColumn> { new("Mark", mark) };
        if (selection.Count > 0)
        {
            var act = new List<ChipItem>
            {
                new("Move to another box…", "To a box", Note: "Into its empty slots."),
                new("Move to a position…", "To a place", Note: "What is there slides back."),
            };
            if (Allowed(SaveAction.Duplicate)) act.Add(new("Duplicate", "Duplicate", Note: "Into the first free slots."));
            if (targets.ConnectedLabel is not null || targets.Detected.Length > 0) act.Add(new("Send to a game…", "To a game", Note: many ? "They leave the Bank." : "It leaves the Bank."));
            if (_marked.Count is > 1 and <= CompareTray.Most) act.Add(new(CompareFlow.Choice, "Compare", Note: "Side by side."));
            act.Add(new("Send to Poképark", "Poképark", Note: many ? "They stay in the Bank too." : "It stays in the Bank too."));
            act.Add(new("Export", "Export", Note: "As .pk files or a PKSM bank."));
            act.Add(new("Release from bank…", "Release", Note: "Can't be undone."));
            columns.Add(new(many ? $"The {Picked}" : "This one", act));
        }
        var sort = new List<ChipItem> { new("Sort box", "This box"), new("Sort the whole bank…", "All boxes") };
        if (_marked.Count > 1) sort.Add(new("Sort the marked into boxes…", "Marked", Note: "Into new boxes at the end."));
        sort.Add(new("Close the gaps in the bank", "Close gaps", Note: "Every box fills up, in order."));
        columns.Add(new("Sort", sort));
        var locked = IsLocked(_boxIndex);
        var box = new List<ChipItem>
        {
            new("Rename box", "Rename"),
            new("Wallpaper for box", "Wallpaper"),
            new("Lock box", locked ? "Unlock" : "Lock", Note: "Nothing moves in or out of a locked box."),
            new("Save box", "As .pk"),
        };
        if (_bank.BoxCount > 1 && !locked) box.Add(new("Delete box", "Delete", Note: "Its Pokémon move to other boxes."));
        columns.Add(new($"Box {_boxIndex + 1:00}", box));
        var choice = taken ?? (await MenuAsync(new ChipMenu(columns, (onMarked || many) && selection.Count > 0 ? 1 : 0)
        {
            // As high as its longest column needs, so the last row stays clear of the line at the foot.
            Title = many ? $"{_marked.Count} {Picked}" : "The Bank",
            Top = MathF.Min(136, 290 - 22 * columns.Max(c => c.Items.Count)), RowHeight = 22, Note = HardcoreMode.IsOn ? HardcoreMode.StatusLine : many ? "Marks stay when you change box." : null,
        }))?.Id;
        // Moves, sends and releases leave a locked box's Pokémon where they are.
        if (choice is "Move to another box…" or "Move to a position…" or "Send to a game…" or "Release from bank…")
        {
            var (free, held) = BankBoxLocks.Split(selection, _bank.LockedBoxes);
            if (free.Count == 0)
            {
                _boxViewModel.Status = BankBoxLocks.Refusal(selection[0].Box);
                return;
            }
            if (held > 0) _boxViewModel.Status = $"{held} in a locked box stay where they are.";
            selection = free;
        }
        switch (choice)
        {
            case null:
                return;
            case "Lock box":
                ToggleBoxLock(_boxIndex);
                return;
            case "Save box":
                await SavePkFilesAsync([.. _bank.GetAll().Where(e => e.Box == _boxIndex).OrderBy(e => e.Slot)], $"box {_boxIndex + 1:00}");
                return;
            case "Move to another box…":
                await MoveSelectionToBoxAsync(selection);
                return;
            case "Move to a position…":
                await MoveSelectionToPositionAsync(selection);
                return;
            case "Duplicate":
                if (await DeniedAsync(SaveAction.Duplicate)) return;
                await DuplicateSelectionAsync(selection);
                return;
            case "Send to Poképark":
                await SendToParkAsync(selection);
                return;
            case "Export" when _marked.Count > 0:
                await ExportArchiveAsync();
                return;
            case "Export":
                await SavePkFilesAsync(selection, selection[0].Info.Nickname);
                return;
            case CompareFlow.Choice:
                await CompareMarkedAsync(selection);
                return;
            case "Send to a game…":
                await SendSelectionToGameAsync(selection);
                return;
            case "Release from bank…":
                await ReleaseSelectionAsync(selection);
                return;
            case "Mark range to here":
                MarkRangeToCursor();
                return;
            case "Mark everything in this box":
                MarkThisBox();
                return;
            case "Invert marks in this box":
                InvertThisBox();
                return;
            case "Mark the whole bank":
                MarkWholeBank();
                return;
            case "Mark by filter…":
                await OpenSearchAsync();
                return;
            case "Clear marks":
                ClearMarks();
                return;
            case "Sort box":
                await SortAsync(_boxIndex);
                return;
            case "Sort the whole bank…":
                await SortAsync(null);
                return;
            case "Sort the marked into boxes…":
                await SortSelectionAsync(selection);
                return;
            case "Close the gaps in the bank":
                await CompactAsync();
                return;
            case "Rename box":
                await RenameBoxAsync(_boxIndex);
                return;
            case "Wallpaper for box":
                await PickWallpaperAsync(_boxIndex);
                return;
            case "Delete box":
                await DeleteBoxAsync(_boxIndex);
                return;
        }
    }

    /// <summary>Bulk move: the selection takes the target box's gaps, in order.</summary>
    private async Task MoveSelectionToBoxAsync(List<BankEntry> selection)
    {
        var boxes = Enumerable.Range(1, _bank.BoxCount).Select(n => $"Box {n:00}").ToArray();
        var target = await PadMenu.ShowAsync(_hostGrid, "Move to which box?",
            $"{selection.Count} {Picked} · the box's empty slots take them in order.", boxes);
        if (target is null) return;
        var box = Array.IndexOf(boxes, target);
        if (RefuseLocked(box)) return;
        var before = _bank.GetAll();
        var placements = BankPlacement.IntoBox(selection.Select(e => e.Id).ToArray(), box, before);
        if (placements.Count == 0)
        {
            _boxViewModel.Status = $"Nothing moved: box {box + 1:00} is full.";
            return;
        }
        var moved = 0;
        if (!TryBank(() => moved = _bank.Place(placements))) return;
        RemapMarks(before, placements);
        var waiting = selection.Count(e => e.Box != box) - moved;
        FinishOrganizer($"{moved} moved into box {box + 1:00}"
            + (waiting > 0 ? $" · {waiting} stayed (no room)." : "."));
    }

    /// <summary>Bulk move to an exact spot: the selection fills forward from a chosen slot
    /// and the box's other entries slide back.</summary>
    private async Task MoveSelectionToPositionAsync(List<BankEntry> selection)
    {
        var boxes = Enumerable.Range(1, _bank.BoxCount).Select(n => $"Box {n:00}").ToArray();
        var target = await PadMenu.ShowAsync(_hostGrid, "Move to which box?", $"{selection.Count} {Picked}.", boxes);
        if (target is null) return;
        var box = Array.IndexOf(boxes, target);
        if (RefuseLocked(box)) return;
        var slots = Enumerable.Range(1, IBankService.SlotsPerBox).Select(n => $"Slot {n:00}").ToArray();
        var startChoice = await PadMenu.ShowAsync(_hostGrid, $"Fill forward from slot? (box {box + 1:00})",
            "What is already there slides back.", slots);
        if (startChoice is null) return;
        var start = Array.IndexOf(slots, startChoice);

        var before = _bank.GetAll();
        var placements = BankPlacement.InsertRun(selection.Select(e => e.Id).ToArray(), box, start, before);
        if (placements.Count == 0)
        {
            _boxViewModel.Status = $"No room in box {box + 1:00} from slot {start + 1:00}.";
            return;
        }
        var ids = selection.Select(e => e.Id).ToHashSet();
        var landed = placements.Count(p => ids.Contains(p.Id));
        var moved = 0;
        if (!TryBank(() => moved = _bank.Place(placements))) return;
        RemapMarks(before, placements);
        FinishOrganizer($"{landed} placed from box {box + 1:00} slot {start + 1:00} · {moved} slots changed"
            + (landed < selection.Count ? $" · {selection.Count - landed} had no room." : "."));
    }

    /// <summary>Keepsakes: the selection is copied, each copy landing in the first gap.</summary>
    private async Task DuplicateSelectionAsync(List<BankEntry> selection)
    {
        using var scene = TransferScene.DuplicateInBank(
            [.. selection.Take(TransferScenePaint.MaxMembers(TransferSceneKind.Duplicate)).Select(e => Slot(e, e.Slot))], _sprites);
        // One index write: every copy lands, or none does.
        try { _bank.AddMany([.. selection.Select(e => new BankDeposit(_bank.GetData(e.Id), e.Info))]); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Tell($"Nothing was duplicated. {Domain.ErrorText.Plain(error)}");
            return;
        }
        var line = selection.Count == 1
            ? $"{selection[0].Info.Nickname} duplicated in the Bank."
            : $"{selection.Count} Pokémon duplicated in the Bank.";
        FinishOrganizer(line);
        await scene.PlayAsync(_hostGrid, line);
    }

    /// <summary>Sends Bank Pokémon to the Poképark, as many as there is room for; they stay in the Bank too.</summary>
    private async Task SendToParkAsync(IReadOnlyList<BankEntry> entries)
    {
        var sent = IPlatformApplication.Current!.Services.GetRequiredService<PokeparkService>().AddBankVisitors([.. entries.Select(e => e.Id)]);
        _boxViewModel.Status = sent.Message;
        // The scene says who moved in; the box says the rest, or all of it when no scene plays.
        var told = sent.Arrival is { } arrival && await ParkArrivalOverlay.PlayAsync(_hostGrid, sent.Joined, arrival, _sprites);
        if ((told ? sent.Left : sent.Message) is { } message)
            await PadMenu.ShowAsync(_hostGrid, "Poképark", message, new PadOption("OK"));
    }

    private async Task ReleaseSelectionAsync(List<BankEntry> selection)
    {
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Release from the Bank?",
            selection.Count == 1
                ? $"Release {selection[0].Info.Nickname}? A Bank release can't be undone."
                : $"Release {selection.Count} Pokémon? A Bank release can't be undone.",
            selection.Count == 1 ? "Release" : "Release all");
        if (!confirmed) return;
        var released = 0;
        if (!TryBank(() => released = _bank.RemoveMany(selection.Select(e => e.Id).ToArray()))) return;
        FinishOrganizer($"Released {released} Pokémon from the Bank.");
    }

    /// <summary>The entries as the portal shows them leaving: read before the transfer takes them out.</summary>
    private PortalSource[] PortalSources(IEnumerable<BankEntry> entries) =>
        [.. entries.Take(PortalPaint.MaxMembers).Select(e => new PortalSource(Slot(e, e.Slot), e.Box == _boxIndex ? e.Slot : null))];

    /// <summary>The transfer portal over the bank box, once a send has succeeded.</summary>
    private void PlayPortal(PortalSource[] leaving) =>
        PortalOverlay.Play(_hostGrid, _canvas, leaving, _sprites, grid: TouchMode.On ? _chip.TouchPortal() : _chip.Portal(_selectedSlot));

    /// <summary>
    /// The bank's toolkit for sorting: a real reorder of the vault's slots through the index,
    /// by any of the collector's keys either way round. Stored bytes never move and no save is
    /// involved; marks ride along with their mons.
    /// </summary>
    private async Task SortAsync(int? box)
    {
        if (box is { } only && RefuseLocked(only)) return;
        var picked = await BankSearchPage.PickSortAsync(_hostGrid,
            box is null ? "Sort the whole Bank" : $"Sort box {box.Value + 1:00}");
        if (picked is null) return;
        var (order, reverse, label) = picked.Value;

        var locked = _bank.LockedBoxes;
        var before = _bank.GetAll();
        // A whole-bank sort flows around locked boxes and leaves their Pokémon in place.
        var scope = box is { } target ? before.Where(e => e.Box == target).ToList()
            : before.Where(e => !locked.Contains(e.Box)).ToList();
        if (scope.Count < 2)
        {
            _boxViewModel.Status = "Nothing to sort there yet.";
            return;
        }
        var where = box is { } sorted ? $"box {sorted + 1:00}" : "the whole Bank";
        await ApplyLayoutAsync(before, BankPlacement.Reorder(box, BankSorting.Order(scope, order, _facts, reverse), box is null ? locked : new HashSet<int>()),
            label, where, scope.Count);
    }

    /// <summary>
    /// Sorts only the marked mons into a run of fresh boxes after the last box anything else
    /// uses, so a collection (all the shinies, one type, a generation) gets its own shelf
    /// without disturbing the rest. The new boxes come from the same single index write.
    /// </summary>
    private async Task SortSelectionAsync(List<BankEntry> selection)
    {
        var (free, held) = BankBoxLocks.Split(selection, _bank.LockedBoxes);
        if (free.Count == 0)
        {
            _boxViewModel.Status = BankBoxLocks.Refusal(selection[0].Box);
            return;
        }
        selection = free;
        var picked = await BankSearchPage.PickSortAsync(_hostGrid, $"Sort {selection.Count} {Picked}",
            "Into new boxes at the end.");
        if (picked is null) return;
        var (order, reverse, label) = picked.Value;

        var before = _bank.GetAll();
        var chosen = selection.Select(e => e.Id).ToHashSet();
        var locked = _bank.LockedBoxes;
        var shelf = before.Where(e => !chosen.Contains(e.Id)).Select(e => e.Box + 1)
            .Concat(locked.Select(b => b + 1)).DefaultIfEmpty(0).Max();
        var boxes = (selection.Count + IBankService.SlotsPerBox - 1) / IBankService.SlotsPerBox;
        var settled = await ApplyLayoutAsync(before, BankPlacement.Reorder(shelf, BankSorting.Order(selection, order, _facts, reverse)),
            label, boxes == 1 ? $"box {shelf + 1:00}" : $"boxes {shelf + 1:00}-{shelf + boxes:00}", selection.Count, toNewBoxes: true);
        if (settled && held > 0) _boxViewModel.Status += $" · {held} in a locked box stayed.";
    }

    // ── Box management ─────────────────────────────────────────────────────

    /// <summary>
    /// The one write path for whole-box changes: the bank rewrites every entry's box in one
    /// index write, then everything keyed by box index follows (names, wallpapers, the living
    /// dex region, marks, the cursor). False when the bank refused it; nothing changed then.
    /// </summary>
    public bool ApplyBoxRemap(BankBoxRemap remap)
    {
        // Hardcore mode allows this: whole boxes move, no Pokémon data is edited or copied.
        if (remap.IsIdentity) return true;
        try
        {
            _bank.RemapBoxes(remap);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Tell(Domain.ErrorText.Plain(error));
            return false;
        }
        BankBoxDecor.Names.Remap(remap);
        BankBoxDecor.Wallpapers.Remap(remap);
        if (LivingDexAutopilot.BankStartBox is { } start)
            LivingDexAutopilot.BankStartBox = remap.Map(start);
        var marks = _marked.Where(m => remap.Map(m.Box) is not null).Select(m => (remap.Map(m.Box)!.Value, m.Slot)).ToList();
        _marked.Clear();
        _marked.UnionWith(marks);
        if (_anchor is { } anchor) _anchor = remap.Map(anchor.Box) is { } box ? (box, anchor.Slot) : null;
        _boxIndex = Math.Clamp(remap.Map(_boxIndex) ?? _boxIndex, 0, _bank.BoxCount - 1);
        ChangeBox(0);
        return true;
    }

    /// <summary>
    /// Deletes a box. An empty one just goes; a full one first moves its Pokémon into free
    /// spaces in the other boxes (in order, new boxes at the end if needed), so nothing is lost.
    /// </summary>
    public async Task<bool> DeleteBoxAsync(int box)
    {
        if (RefuseLocked(box)) return false;
        var inside = _bank.GetAll().Where(e => e.Box == box).OrderBy(e => e.Slot).ToList();
        var later = _bank.BoxCount - box - 1;
        var shift = later > 0 ? $" The {later} box{(later == 1 ? "" : "es")} after it move{(later == 1 ? "s" : "")} down one." : "";
        var message = inside.Count == 0
            ? $"It is empty.{shift}"
            : $"Its {inside.Count} Pokémon move to free spaces in your other boxes.{shift}";
        if (!await PadMenu.ConfirmAsync(_hostGrid, $"Delete {BankBoxDecor.Label(box)}?", message, "Delete"))
            return false;

        if (inside.Count > 0)
        {
            var taken = _bank.GetAll().Where(e => e.Box != box).Select(e => (e.Box, e.Slot)).ToHashSet();
            var locked = _bank.LockedBoxes;
            var placements = new List<(Guid Id, int Box, int Slot)>(inside.Count);
            var cursor = 0;
            foreach (var entry in inside)
            {
                while (cursor / IBankService.SlotsPerBox == box || locked.Contains(cursor / IBankService.SlotsPerBox) || taken.Contains((cursor / IBankService.SlotsPerBox, cursor % IBankService.SlotsPerBox))) cursor++;
                placements.Add((entry.Id, cursor / IBankService.SlotsPerBox, cursor % IBankService.SlotsPerBox));
                cursor++;
            }
            try
            {
                var before = _bank.GetAll();
                _bank.Place(placements);
                RemapMarks(before, placements);
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
            {
                Tell(Domain.ErrorText.Plain(error));
                return false;
            }
        }
        if (!ApplyBoxRemap(BankBoxRemap.Remove(_bank.BoxCount, box))) return false;
        _boxViewModel.Status = inside.Count == 0 ? "Box deleted." : $"Box deleted; its {inside.Count} Pokémon moved to free spaces.";
        return true;
    }

    public async Task<bool> RenameBoxAsync(int box)
    {
        var name = await TextPopup.ShowLineAsync(_hostGrid, $"Rename box {box + 1:00}", "Empty for its number.",
            BankBoxDecor.Names.Get(box) ?? "", maxLength: 24);
        if (name is null) return false;
        name = name.Trim();
        if (name.Length > 24) name = name[..24];
        BankBoxDecor.Names.SetMany([(box, name)]);
        UpdatePageLabel();
        RepaintGrid(); // the side panel shows the box name on empty slots
        _boxViewModel.Status = name.Length == 0 ? $"Box {box + 1:00} shows its number again." : $"Box {box + 1:00} is now \"{name}\".";
        return true;
    }

    public async Task<bool> PickWallpaperAsync(int box)
    {
        var chosen = await BankWallpaperPicker.ShowAsync(_hostGrid, $"Wallpaper · {BankBoxDecor.Label(box)}", BankBoxArt.Of(box));
        if (chosen is null) return false;
        BankBoxDecor.Wallpapers.Set(box, chosen);
        RepaintGrid();
        return true;
    }

    private async Task OpenBoxOverviewAsync()
    {
        var opened = await BankBoxOverview.ShowAsync(this, _hostGrid, _bank, _sprites, _boxIndex, _groupScope);
        if (opened is { } result)
        {
            _boxIndex = Math.Clamp(result.Box, 0, _bank.BoxCount - 1);
            _selectedSlot = 0;
            // Opened from one group's view: L/R and the chevrons stay within that group.
            _groupScope = result.Group;
        }
        ChangeBox(0);
    }

    // ── Box groups ─────────────────────────────────────────────────────────

    /// <summary>The group L/R stay within (opened from that group's view), or null for every box.</summary>
    private string? _groupScope;

    /// <summary>The boxes L/R step through: the scoped group's, when it still has any.</summary>
    private IReadOnlyList<int>? ScopeMembers()
    {
        if (_groupScope is null) return null;
        var members = BankBoxGroups.Members(_bank.BoxGroups, _groupScope);
        if (members.Count == 0) _groupScope = null;
        return members.Count == 0 ? null : members;
    }

    /// <summary>What the status line says now (the overview shows a refusal there too).</summary>
    public string StatusText => _boxViewModel.Status ?? "";

    /// <summary>
    /// The one write path for groups: <paramref name="change"/> turns the bank's groups into the
    /// new ones, written in one index write. False (and the reason on the status line) when the
    /// change is refused, e.g. a name already taken; nothing changed then.
    /// </summary>
    public bool ChangeGroups(Func<IReadOnlyList<BankBoxGroup>, IReadOnlyList<BankBoxGroup>> change, string? done)
    {
        // Hardcore mode allows this: groups are labels over boxes, no Pokémon is touched.
        try
        {
            _bank.SetBoxGroups(change(_bank.BoxGroups));
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Tell(Domain.ErrorText.Plain(error));
            return false;
        }
        if (_groupScope is not null && !BankBoxGroups.Exists(_bank.BoxGroups, _groupScope)) _groupScope = null;
        if (done is not null) _boxViewModel.Status = done;
        UpdatePageLabel();
        return true;
    }

    /// <summary>Closes every gap in the vault while keeping the current order: packed box by
    /// box, slot by slot, from box 1 slot 1.</summary>
    private async Task CompactAsync()
    {
        var locked = _bank.LockedBoxes;
        var before = _bank.GetAll();
        var ordered = before.Where(e => !locked.Contains(e.Box)).OrderBy(e => e.Box).ThenBy(e => e.Slot).ToList();
        await ApplyLayoutAsync(before, BankPlacement.Reorder(null, ordered, locked), "Compact", "the whole Bank", ordered.Count);
    }

    /// <summary>
    /// The one write path for every rearrangement: say how many mons change slot, confirm, then
    /// apply the whole layout in a single index write. Marks follow their mons, the cursor
    /// follows the mon it was on, and nothing is written when the layout is already settled.
    /// </summary>
    /// <returns>False when it was not confirmed, or the Bank could not be written.</returns>
    private async Task<bool> ApplyLayoutAsync(IReadOnlyList<BankEntry> before,
        IReadOnlyList<(Guid Id, int Box, int Slot)> placements, string label, string where, int scopeCount, bool toNewBoxes = false)
    {
        var moving = BankPlacement.ChangedCount(placements, before);
        if (moving == 0)
        {
            _boxViewModel.Status = $"Nothing to do: {where} is already in that order.";
            return true;
        }
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Rearrange now?",
            $"{moving} of {scopeCount} Pokémon {(toNewBoxes ? moving == 1 ? "goes to" : "go to" : moving == 1 ? "changes place in" : "change place in")} {where}.",
            "Sort");
        if (!confirmed) return false;

        var cursorId = before.FirstOrDefault(e => e.Box == _boxIndex && e.Slot == _selectedSlot)?.Id;
        var moved = 0;
        if (!TryBank(() => moved = _bank.Place(placements))) return false;
        RemapMarks(before, placements);
        _anchor = null;
        foreach (var (id, box, slot) in placements)
        {
            if (id != cursorId) continue;
            _boxIndex = box;
            _selectedSlot = slot;
            break;
        }
        FinishOrganizer($"{label} · {where} · {moved} moved.");
        return true;
    }

    /// <summary>Marks are slot references: a rearrangement has to carry them to the mon's
    /// new slot, or they would end up pointing at whoever took the old one.</summary>
    private void RemapMarks(IReadOnlyList<BankEntry> before, IReadOnlyList<(Guid Id, int Box, int Slot)> placements)
    {
        if (_marked.Count == 0) return;
        var wasAt = before.ToDictionary(e => (e.Box, e.Slot), e => e.Id);
        var destination = placements.ToDictionary(p => p.Id, p => (p.Box, p.Slot));
        var rebuilt = new HashSet<(int Box, int Slot)>();
        foreach (var mark in _marked)
        {
            if (wasAt.TryGetValue(mark, out var id) && destination.TryGetValue(id, out var target)) rebuilt.Add(target);
            else rebuilt.Add(mark);
        }
        _marked.Clear();
        _marked.UnionWith(rebuilt);
    }

    /// <summary>Repaint after any organizer write and report it, keeping the marked count
    /// visible so the organizer never loses its place.</summary>
    private void FinishOrganizer(string status)
    {
        RefreshBoxEntries();
        UpdatePageLabel();
        UpdatePreview();
        _boxViewModel.Status = _marked.Count > 0 ? $"{status} · {_marked.Count} still marked" : status;
        RepaintGrid();
    }

    /// <summary>The connected save plus every other detected game, as the transfer picker
    /// offers them - shared by the single-mon and the bulk sends.</summary>
    private static (string? ConnectedLabel, DetectedSave[] Detected) TransferTargets()
    {
        var services = IPlatformApplication.Current?.Services;
        var connected = services?.GetService<ISaveSessionService>()?.Current;
        // Live saves first: a backup copy put back on Home comes after them, labelled as one.
        var detected = SaveTargets.LiveFirst(services?.GetService<SavePickerViewModel>()?.Saves ?? []).ToArray();
        if (connected is null) return (null, detected);
        // The connected save by the player's own name when the shelf knows it.
        var connectedSave = detected.FirstOrDefault(s => s.DocumentId == connected.Document.DocumentId);
        var connectedName = connectedSave is { IsCopy: true } copy ? $"{copy.GameLabel} (backup)"
            : connectedSave?.GameLabel ?? connected.Document.DisplayName;
        return ($"{connectedName} (open)",
            detected.Where(s => s.DocumentId != connected.Document.DocumentId).ToArray());
    }

    /// <summary>The detected games' labels, twin saves of one game told apart the way the save
    /// picker does it (trainer · file · date, then #n). Shared with the Item Bank's game picker.</summary>
    internal static string[] TransferLabels(IReadOnlyList<DetectedSave> detected) => SaveTargets.Labels(detected);

    /// <summary>Evolves a banked mon in its own format (trade evolutions included) and stores
    /// the result back in place. No save is involved, so there is no bag or dex to update.</summary>
    private async Task EvolveEntryAsync(BankEntry entry)
    {
        if (await DeniedAsync(SaveAction.EditMon)) return;
        if (PKForge.Engine.EntityBytes.RomHackGame(entry.Info.Format) is { } hack)
        {
            await PadMenu.ShowAsync(_hostGrid, "Evolution", $"Pokémon from {hack} can only be evolved in their own game.", "OK");
            return;
        }
        var services = IPlatformApplication.Current!.Services;
        var engine = services.GetRequiredService<ISaveEngine>();
        var service = services.GetRequiredService<IEvolutionService>();
        using var session = engine.OpenEntitySession(_bank.GetData(entry.Id), entry.Info.Nickname, entry.Info.Format);
        if (session is null)
        {
            await PadMenu.ShowAsync(_hostGrid, "Evolution", "This Pokémon's data couldn't be read.", "OK");
            return;
        }
        var choice = await EvolutionWheel.RunAsync(_hostGrid, _sprites, session, 0, 0);
        if (choice is null) return;
        var outcome = await Task.Run(() => service.Evolve(session, 0, 0, choice.Request));
        if (outcome.Success)
        {
            var export = session.ExportSlot(0, 0);
            var info = engine.TryDescribeEntity(export.Data, entry.Info.SourceName, export.Format) ?? entry.Info;
            if (!TryBank(() => _bank.Replace(entry.Id, export.Data, info))) return;
            RefreshBoxEntries();
            ForgetPanelSummary(); // same id, new Pokémon: the panel must read it again
            UpdatePreview();
            RepaintGrid();
        }
        _boxViewModel.Status = outcome.Message;
        // Stored: with Animations on Full the evolution scene says it; otherwise the box does.
        if (outcome.Success && MotionSetting.Decorative)
        {
            await EvolutionOverlay.PlayAsync(_hostGrid, choice, _sprites);
            return;
        }
        await PadMenu.ShowAsync(_hostGrid, outcome.Success ? "Congratulations!" : "Evolution failed", outcome.Message, "OK");
    }

    /// <summary>Full field editor for a stored mon, written back in place on save.</summary>
    private async Task EditEntryAsync(BankEntry entry)
    {
        var engine = IPlatformApplication.Current!.Services.GetRequiredService<ISaveEngine>();
        var saved = await BankEntryEditor.ShowAsync(_hostGrid, _bank, engine, entry);
        if (saved)
        {
            RefreshBoxEntries();
            ForgetPanelSummary(); // same id, edited bytes: the panel must read it again
            UpdatePreview();
            _boxViewModel.Status = $"{EntryAt(_selectedSlot)?.Info.Nickname ?? "Pokémon"} updated in the Bank.";
            RepaintGrid();
        }
    }

    /// <summary>A on an empty place: the ways to add one Pokémon.</summary>
    private Task OpenEmptySlotMenuAsync() => ImportAsync(oneOnly: true);

    private async Task AddAsync(string choice)
    {
        var session = IPlatformApplication.Current?.Services.GetService<ISaveSessionService>()?.CurrentSession;
        // Every way to add one fabricates a mon from outside the games; Hardcore
        // mode fills the vault only by moving mons in from a save.
        if (await DeniedAsync(SaveAction.CreateMon)) return;
        switch (choice)
        {
            case "Paste a Showdown set" when session is null:
            {
                // No game connected: pick the format, generate against a blank save with
                // a default identity (OT "PKForge", editable afterwards in the editor).
                var eras = new[] { "Generation I", "Generation II", "Generation III", "Generation IV", "Generation V",
                    "Generation VI", "Generation VII", "Generation VIII", "Generation IX" };
                var era = await PadMenu.ShowAsync(_hostGrid, "Create for which game era?",
                    "No save is open, so it gets a default trainer you can edit after.",
                    eras);
                if (era is null) return;
                var generation = Array.IndexOf(eras, era) + 1;
                var engine = IPlatformApplication.Current!.Services.GetRequiredService<ISaveEngine>();
                session = engine.OpenBlankSession(generation);
                goto case "Paste a Showdown set";
            }
            case "Create a Pokémon":
            {
                var services = IPlatformApplication.Current!.Services;
                var data = services.GetRequiredService<IGameDataService>();
                await GenerateWizard.RunForBankAsync(_hostGrid, data, session, (window, request, target) => BirthAsync("Creating for the Bank…",
                    BirthPlan.Named(data.SpeciesNames, request.Species), window,
                    () => BirthPlan.Of(data, target, request), legalizer => (legalizer.GenerateData(target, request, out var outcome), outcome), legalizer => legalizer.WhyNot(target, request)));
                return;
            }
            case "Paste a Showdown set":
            {
                var services = IPlatformApplication.Current!.Services;
                var data = services.GetRequiredService<IGameDataService>();
                await TextPopup.MakeAsync(_hostGrid, "Paste a Showdown set", "Use this set", TextPopup.ShowdownExample, (sheet, text) =>
                {
                    var asked = services.GetRequiredService<ILegalizerService>().ReadSet(session!, text);
                    return BirthAsync("Reading the set…", asked is null ? "This set" : BirthPlan.Named(data.SpeciesNames, asked.Species), sheet,
                        () => asked is null ? null : BirthPlan.Of(data, session!, asked),
                        legalizer => (legalizer.GenerateDataFromShowdown(session!, text, Services.HaXMode.IsOn, out var outcome), outcome),
                        legalizer => asked is null ? null : legalizer.WhyNot(session!, BirthPlan.Asked(asked, data)));
                });
                return;
            }
            case "Scan a .pk QR":
            {
                var engine = IPlatformApplication.Current!.Services.GetRequiredService<ISaveEngine>();
                var received = await Services.QrEntityService.ScanAsync(_hostGrid, engine);
                if (received is null) return;
                if (!TryBank(() => Deposit(new GeneratedEntity(received.Data, received.Info)))) return;
                _boxViewModel.Status = "Received a Pokémon over QR.";
                return;
            }
            case "Import .pk file":
            {
                var picker = IPlatformApplication.Current?.Services.GetService<IDocumentPicker>();
                var access = IPlatformApplication.Current?.Services.GetService<ISaveFileAccess>();
                if (picker is null || access is null) return;
                var documents = await picker.PickManyAsync();
                if (documents.Count == 0) return;
                var engine = IPlatformApplication.Current!.Services.GetRequiredService<ISaveEngine>();
                // All or none: every file is read first, then the bank takes them in one write.
                var deposits = new List<BankDeposit>(documents.Count);
                foreach (var document in documents)
                {
                    var bytes = (await access.ReadAsync(document.DocumentId)).ToArray();
                    if (engine.TryDescribeEntity(bytes, document.DisplayName, document.DisplayName) is not { } parsed) // the extension names the format
                    {
                        _boxViewModel.Status = $"Nothing was deposited: {document.DisplayName} isn't a recognizable Pokémon.";
                        return;
                    }
                    deposits.Add(new BankDeposit(bytes, parsed));
                }
                try
                {
                    _bank.AddMany(deposits);
                    _boxViewModel.Status = $"Deposited {deposits.Count} Pokémon into the Bank.";
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    Tell($"Nothing was deposited. {Domain.ErrorText.Plain(error)}");
                }
                RefreshBoxEntries();
                RepaintGrid();
                return;
            }
        }
    }

    private void Deposit(GeneratedEntity generated, bool quiet = false)
    {
        var entry = _bank.Add(generated.Data, generated.Info);
        // Its cry is the scene's to give.
        if (quiet) _criedFor = entry.Id;
        _boxIndex = entry.Box;
        _selectedSlot = entry.Slot;
        RefreshBoxEntries();
        UpdatePageLabel();
        UpdatePreview();
        _boxViewModel.Status = $"{generated.Info.Nickname} deposited in the Bank.";
        RepaintGrid();
    }

    private async Task ExportAsync(BankEntry entry)
    {
        try
        {
            var bytes = _bank.GetData(entry.Id);
            var name = $"{entry.Info.Species:000} - {entry.Info.Nickname}{BankEntryFiles.ExtensionFor(entry.Info)}";
            var path = System.IO.Path.Combine(FileSystem.CacheDirectory, name);
            await File.WriteAllBytesAsync(path, bytes);
            await Share.Default.RequestAsync(new ShareFileRequest { Title = name, File = new ShareFile(path) });
        }
        catch (Exception error)
        {
            Tell($"Export failed. {Domain.ErrorText.Plain(error)}");
        }
    }

    // ── Rendering: the shared storage world ─────────────────────────────────

    private IReadOnlyList<ChipBox> _boxes = [];
    private BankScene? _scene;
    private (Guid Id, int Pick, float Width, (List<string> Lines, string Version) Lines)? _dexLines;

    /// <summary>How full every box is, for their teeth; the same list while nothing changed.</summary>
    private void CountBoxes()
    {
        var counts = new int[_bank.BoxCount];
        foreach (var entry in _bank.GetAll())
            if ((uint)entry.Box < (uint)counts.Length) counts[entry.Box]++;
        // The open box shows its wallpaper as soon as it is read, whatever the teeth still wait for.
        if (!BankBoxArt.IsReady(_boxIndex)) BankBoxArt.Art(_boxIndex, () => { _frame.Request(); TonesReady(); });
        // A box's tooth takes its wallpaper's colour, known once the picture is read.
        for (var box = 0; box < counts.Length; box++)
            if (counts[box] > 0 && !BankBoxArt.IsReady(box)) BankBoxArt.Art(box, TonesReady);
        var boxes = counts.Select((n, box) => new ChipBox(n, BankBoxArt.Tone(box))).ToArray();
        if (!boxes.AsSpan().SequenceEqual(_boxes as ChipBox[] ?? [])) _boxes = boxes;
        _lower?.Refresh();
    }

    private bool _tonesDue;

    /// <summary>The wallpapers come in close together: the teeth take their colours in one go.</summary>
    private void TonesReady() => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_tonesDue) return;
        _tonesDue = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(60), () =>
        {
            _tonesDue = false;
            CountBoxes();
            RepaintGrid();
        });
    });

    /// <summary>The Item Bank's kinds, for the halls' plates on the Bank's other screens.</summary>
    internal int ItemKinds => _itemKinds;

    /// <summary>The page changed: it paints again.</summary>
    private void RepaintGrid()
    {
        (_scene, _markedWho) = (null, null);
        _beside.Clear();
        _canvas.InvalidateSurface();
        if (!HasSecondScreen) return;
        var featured = Featured;
        Lower.Show(featured is not null && _panelFor == featured.Id ? _panelSummary : null, featured is null, _boxIndex, _hand);
    }

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        PerfTrace.Since("nav", "bank.firstpaint");
        PerfTrace.Since("bankbox", "bank.box.firstpaint");
        if (TouchMode.On) { PaintTouch(args); return; }
        var scene = _scene ??= Scene(new ChipPage(args.Info));
        var beat = Breathes ? (int)(Environment.TickCount64 / BeatMs) : 0;
        _chip.Paint(args.Surface.Canvas, args.Info, scene, beat, Cry(), Slid());
    }

    /// <summary>Whom the file is about: what is under the cursor, or the first of what is in hand; by touch, who would trade places with it.</summary>
    private BankEntry? Featured => _hand.Count == 0 ? EntryAt(_selectedSlot) : !_manyHeld && _grasp is { Looked: true } && EntryAt(_selectedSlot) is { } met ? met : _hand[0];

    /// <param name="dex">How wide the Pokédex' words are; what the pad's page gives them when null.</param>
    private BankScene Scene(ChipPage page, float? dex = null)
    {
        var slots = new SlotSummary?[Columns * Rows];
        foreach (var (slot, entry) in _boxEntries) if ((uint)slot < (uint)slots.Length) slots[slot] = Slot(entry, slot);
        BankMonCard.Shown? shown = null;
        var cry = false;
        if (Featured is { } entry2)
        {
            var info = entry2.Info;
            var summary = _panelSummary is { } loaded && _panelFor == entry2.Id ? loaded : null;
            var species = summary?.SpeciesName
                ?? ((uint)info.Species < (uint)_data.SpeciesNames.Count ? _data.SpeciesNames[info.Species] : $"#{info.Species}");
            var width = dex ?? BankChip.DexWidth(page);
            if (_dexLines is not { } known || known.Id != entry2.Id || known.Pick != _factPick || known.Width != width)
            {
                if (_factFor != entry2.Id) (_factFor, _factPick) = (entry2.Id, Random.Shared.Next(1000));
                var lines = BankChip.DexLines(info.Species, _factPick, width);
                _dexLines = known = (entry2.Id, _factPick, width, lines);
            }
            shown = new BankMonCard.Shown(entry2, species, summary, _dexLines.Value.Lines, false);
            cry = _hand.Count == 0 && summary is not null && CryButton.Shows(info.Species, info.Form, info.Generation, info.Traits?.Gigantamax == true, summary.IsEgg);
        }
        var marked = _marked.Where(m => m.Box == _boxIndex).Select(m => m.Slot).Order().ToArray();
        var drop = Drop();
        var trades = drop.Trades.Select(t => EntryAt(t.From.Slot)).OfType<BankEntry>().ToList();
        return new BankScene
        {
            Scope = _boxUnder.Length > 0 ? _boxUnder : null,
            Trading = [.. drop.Trades.Where(t => EntryAt(t.From.Slot) is not null).Select(t => (Who: EntryAt(t.From.Slot)!, t.To)).Select(t => new BankTrade(Slot(t.Who, t.Who.Slot), NameOf(t.Who),
                t.To.Box == _boxIndex ? $"Row {t.To.Slot / Columns + 1}, slot {t.To.Slot % Columns + 1}" : $"To box {t.To.Box + 1:00}"))],
            Box = _boxIndex, Title = _boxTitle, Under = _boxUnder.Length > 0 ? _boxUnder : $"{_boxEntries.Count} / {IBankService.SlotsPerBox}", Locked = IsLocked(_boxIndex), Boxes = _boxes, Slots = slots,
            Cursor = _selectedSlot, Zone = _zone, ZoneAt = _zoneAt, Marked = marked,
            Hand = [.. _hand.Select(e => Slot(e, e.Slot))], Landing = drop.Landing, Trades = [.. trades.Select(e => Slot(e, e.Slot))],
            TradesTo = [.. drop.Trades.Select(t => t.To.Box == _boxIndex ? t.To.Slot : -1)],
            TradeName = trades.Count == 1 ? NameOf(trades[0]) : "",
            Lifted = [.. _hand.Where(e => e.Box == _boxIndex).Select(e => e.Slot)],
            Move = Move(drop), Total = _bank.Count, Items = _itemKinds, Shown = shown,
            Empty = _boxEntries.Count == 0 ? "This box is empty." : "An empty space.",
            Tab = _picking || _spritesNext ? BankMonCard.SpritesTab : _cardTab, Picker = _picking ? CurrentPicker() : null, HasCry = cry,
            Menu = _menu, Tool = _menuTool, Keys = Keys(),
            Left = _hand.Count > 0 ? $"{_hand.Count} in hand" : _marked.Count > 0 ? $"{_marked.Count} marked" : _selecting ? "Select" : CompareFlow.Waiting, Selecting = _selecting,
        };
    }

    private string NameOf(BankEntry entry) => entry.Info.Nickname is { Length: > 0 } called ? called
        : (uint)entry.Info.Species < (uint)_data.SpeciesNames.Count ? _data.SpeciesNames[entry.Info.Species] : $"#{entry.Info.Species}";

    private ChipMove? Move(GroupDrop drop)
    {
        if (_hand.Count == 0) return null;
        int Count(int box) => (uint)box < (uint)_boxes.Count ? _boxes[box].Count : 0;
        string Name(int box) => BankBoxDecor.Names.Get(box) ?? "Box";
        // Marks may come from several boxes: the first one's stands for them, with what it loses.
        var from = _hand[0].Box;
        var leaving = _hand.Count(e => e.Box == from);
        // Those who make room leave this box, for the first one's or another.
        var back = drop.Trades.Count(t => t.To.Box == from);
        var gone = drop.Trades.Count(t => t.To.Box != _boxIndex);
        var arriving = _hand.Count(e => e.Box != _boxIndex);
        return new ChipMove(from, Name(from), from == _boxIndex ? Count(from) : Count(from) - leaving + back,
            _boxIndex, Name(_boxIndex), Count(_boxIndex) + arriving - gone);
    }

    // ── What moves: the cursor's breath, the cry ───────────────────────────

    private const int BeatMs = 110;
    private bool _cried;
    private IDispatcherTimer? _motion;

    /// <summary>Whether the cursor breathes: a finger needs no cursor.</summary>
    private bool Breathes => MotionSetting.Decorative && !TouchMode.On;

    private void StartMotion()
    {
        if (_motion is null)
        {
            _motion = Dispatcher.CreateTimer();
            _motion.Tick += (_, _) =>
            {
                // Under a menu or a window nothing here moves: its own lists get the time.
                if (IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == false) return;
                var crying = Cry() is not null;
                if (!crying)
                {
                    if (_motion.Interval.TotalMilliseconds < BeatMs) _motion.Interval = TimeSpan.FromMilliseconds(BeatMs);
                    if (!MotionSetting.Decorative) { _motion.Stop(); }
                }
                if (crying || _cried || Breathes || !MotionSetting.Decorative) _canvas.InvalidateSurface();
                _cried = crying;
            };
        }
        _motion.Interval = TimeSpan.FromMilliseconds(BeatMs);
        if (MotionSetting.Decorative) _motion.Start();
    }

    /// <summary>How far the cry is, in seconds; null at rest.</summary>
    private float? Cry()
    {
        if (_cryFor == Guid.Empty || EntryAt(_selectedSlot)?.Id != _cryFor || _hand.Count > 0) return null;
        var at = (Environment.TickCount64 - _crySince) / 1000f;
        return at < Roar.Seconds ? at : null;
    }

    /// <summary>A Bank entry as a storage slot (what the box painter draws).</summary>
    private SlotSummary Slot(BankEntry entry, int slot) =>
        new(_boxIndex, slot, entry.Info.Species, entry.Info.Nickname, entry.Info.Shiny, true, entry.Info.Form,
            HeldItem: _facts.HeldItem(entry), Traits: entry.Info.Traits ?? default);

    // ── The side panel ─────────────────────────────────────────────────────

    private Guid? _factFor;
    private int _factPick;
    private IDispatcherTimer? _factTimer;

    // The panel's full summary of the selected entry, decoded in the background.
    private MonSummary? _panelSummary;
    private Guid? _panelFor;
    private CancellationTokenSource? _panelCancel;

    /// <summary>Drops the panel's summary so the next preview decodes the entry again (after an in-place edit).</summary>
    private void ForgetPanelSummary()
    {
        _panelCancel?.Cancel();
        _panelFor = null;
        _panelSummary = null;
    }

    /// <summary>Decodes the selected entry's summary for the side panel (debounced, latest wins).</summary>
    private void RequestPanelSummary()
    {
        var entry = Featured;
        if (entry?.Id == _panelFor) return;
        _panelCancel?.Cancel();
        _panelFor = entry?.Id;
        _panelSummary = null;
        if (entry is null) return;
        // The file of the one in hand was read as it was taken.
        if (_hand.Count > 0 && _heldFile is { } kept && kept.Id == entry.Id) { _panelSummary = kept.Summary; return; }
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<ISaveEngine>() is not { } engine || services.GetService<IMonSummaryService>() is not { } summaries) return;
        var cancel = _panelCancel = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(40, cancel.Token);
                var summary = await SummaryLoaders.FromBank(_bank, engine, summaries, entry, analyzeLegality: false);
                if (cancel.IsCancellationRequested) return;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (cancel.IsCancellationRequested || _panelFor != entry.Id) return;
                    _panelSummary = summary;
                    // The Sprites tab was open on the one before.
                    if (_spritesNext) { _spritesNext = false; if (_hand.Count == 0) ShowCardTab(BankMonCard.SpritesTab); }
                    RepaintGrid();
                });
                if (!TouchMode.On || summary is null or { IsEgg: true } or { Legal: not null }) return;
                // By touch the file says whether it is legal: the slow half, read after the rest.
                var judged = await SummaryLoaders.FromBank(_bank, engine, summaries, entry, analyzeLegality: true);
                if (cancel.IsCancellationRequested || judged is null) return;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (cancel.IsCancellationRequested || _panelFor != entry.Id) return;
                    _panelSummary = judged;
                    RepaintGrid();
                });
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException)
            {
                // Unreadable entry: the panel keeps the facts the index already has.
            }
        });
    }

    // ── The card's tabs and the sprite picker ────────────────────────────

    /// <summary>The next tab of the card; reaching Sprites starts picking, leaving it stops.</summary>
    private void TurnCardTab(int way = 1) =>
        ShowCardTab(((_picking ? BankMonCard.SpritesTab : _cardTab) + way + BankMonCard.TabNames.Length) % BankMonCard.TabNames.Length);

    private void ShowCardTab(int tab)
    {
        if (tab == BankMonCard.SpritesTab)
        {
            if (!StartPicking()) tab = 0;
            else
            {
                RepaintGrid();
                return;
            }
        }
        if (_picking) StopPicking();
        _cardTab = tab;
        RepaintGrid();
    }

    /// <summary>The Sprites tab takes the pad, its cursor on the sprite this Pokémon wears.</summary>
    private bool StartPicking()
    {
        if (EntryAt(_selectedSlot) is not { } entry || _panelSummary is not { IsEgg: false } summary || _panelFor != entry.Id) return false;
        var look = summary.Look;
        var choice = BankSpriteChoices.Of(entry.Id);
        _pickFor = entry.Id;
        _pickShiny = choice?.Shiny ?? look.Shiny;
        _pickFemale = VersionSprites.HasFemaleArt(look) && (choice?.Female ?? look.Traits.Female);
        var games = VersionSprites.For(look with { Shiny = _pickShiny });
        var wears = VersionSprites.ByKey(choice?.Game) ?? VersionSprites.Own(entry.Info.SourceName, entry.Info.Generation);
        _pickCursor = Math.Max(0, games.ToList().FindIndex(g => g.Key == wears?.Key));
        _picking = true;
        _cardTab = BankMonCard.SpritesTab;
        return true;
    }

    private void StopPicking()
    {
        if (!_picking) return;
        _picking = false;
        _cardTab = 0;
        RepaintGrid();
    }

    /// <summary>The picker as the card draws it.</summary>
    private BankMonCard.Picker? CurrentPicker()
    {
        if (EntryAt(_selectedSlot) is not { } entry || _panelSummary is not { } summary || _panelFor != entry.Id) return null;
        var look = summary.Look;
        var games = VersionSprites.For(look with { Shiny = _pickShiny });
        var choice = BankSpriteChoices.Of(entry.Id);
        var inUse = VersionSprites.ByKey(choice?.Game) ?? VersionSprites.Own(entry.Info.SourceName, entry.Info.Generation);
        var hasFemale = VersionSprites.HasFemaleArt(look);
        return new BankMonCard.Picker(games, Math.Clamp(_pickCursor, 0, Math.Max(0, games.Count - 1)), _pickShiny, _pickFemale, hasFemale,
            _picking, inUse, choice?.Shiny ?? look.Shiny, hasFemale && (choice?.Female ?? look.Traits.Female));
    }

    private bool OnPickerButton(PadButton button)
    {
        var count = CurrentPicker()?.Games.Count ?? 0;
        switch (button)
        {
            case PadButton.Left: if (_pickCursor > 0) { _pickCursor--; RepaintGrid(); } return true;
            case PadButton.Right: if (_pickCursor < count - 1) { _pickCursor++; RepaintGrid(); } return true;
            case PadButton.L: _pickCursor = Math.Max(0, _pickCursor - BankChip.TilesPerPage); RepaintGrid(); return true;
            case PadButton.R: _pickCursor = Math.Max(0, Math.Min(count - 1, _pickCursor + BankChip.TilesPerPage)); RepaintGrid(); return true;
            case PadButton.Up or PadButton.Down: return true;
            case PadButton.Y: SetPickShiny(!_pickShiny); return true;
            case PadButton.X: SetPickFemale(!_pickFemale); return true;
            case PadButton.A: SetPicked(); return true;
            case PadButton.B or PadButton.Select: StopPicking(); return true;
            default: return false;
        }
    }

    private void SetPickShiny(bool shiny)
    {
        if (shiny == _pickShiny || EntryAt(_selectedSlot) is null || _panelSummary is not { } summary) return;
        // The cursor stays on its game when that game has the other variant too.
        var key = CurrentPicker() is { } p && _pickCursor < p.Games.Count ? p.Games[_pickCursor].Key : null;
        _pickShiny = shiny;
        var games = VersionSprites.For(summary.Look with { Shiny = shiny });
        _pickCursor = Math.Max(0, games.ToList().FindIndex(g => g.Key == key));
        RepaintGrid();
    }

    private void SetPickFemale(bool female)
    {
        if (_panelSummary is not { } summary || !VersionSprites.HasFemaleArt(summary.Look) || female == _pickFemale) return;
        _pickFemale = female;
        RepaintGrid();
    }

    /// <summary>A: this Pokémon wears the cursor's sprite from now on, in the card and in the box.</summary>
    private void SetPicked()
    {
        if (EntryAt(_selectedSlot) is not { } entry || CurrentPicker() is not { Games.Count: > 0 } p || _panelSummary is not { } summary) return;
        var game = p.Games[p.Cursor];
        var look = summary.Look;
        var own = VersionSprites.Own(entry.Info.SourceName, entry.Info.Generation);
        // Its own game's art as it is needs no pick: that is what it wears without one.
        var plain = game.Key == own?.Key && _pickShiny == look.Shiny && _pickFemale == (VersionSprites.HasFemaleArt(look) && look.Traits.Female);
        BankSpriteChoices.Set(entry.Id, plain ? null : new BankSpriteChoices.Choice(game.Key, _pickShiny, _pickFemale));
        RepaintGrid();
    }

    /// <summary>
    /// The cry button (the panel's chip, R3 or its hint): the cursor's Pokémon cries now,
    /// restarting a cry already playing; the chip shows its waves for a moment.
    /// </summary>
    private void PlayPanelCry()
    {
        if (EntryAt(_selectedSlot) is not { } entry || _panelFor != entry.Id || _panelSummary is not { } summary) return;
        var info = entry.Info;
        var gigantamax = info.Traits?.Gigantamax == true;
        if (!CryButton.Shows(info.Species, info.Form, info.Generation, gigantamax, summary.IsEgg)) return;
        _criedFor = entry.Id; // the resting cursor's own cry is this one
        _ = PlayPanelCryAsync(entry.Id, info, gigantamax, summary.IsEgg);
    }

    private async Task PlayPanelCryAsync(Guid id, BankEntryInfo info, bool gigantamax, bool egg)
    {
        // A download that fails after the cursor moved on says nothing about the Pokémon now shown.
        var waves = await CryButton.PlayAsync(info.Species, info.Form, info.Generation, gigantamax, egg, notice =>
        {
            if (EntryAt(_selectedSlot)?.Id == id) _boxViewModel.Status = notice;
        });
        if (!waves || EntryAt(_selectedSlot)?.Id != id) return;
        (_cryFor, _crySince) = (id, Environment.TickCount64);
        // Twenty steps a second while it cries.
        _motion?.Stop();
        if (_motion is null || !MotionSetting.Any) return;
        _motion.Interval = TimeSpan.FromMilliseconds(1000 / Roar.PerSecond);
        _motion.Start();
    }

    /// <summary>A new Pokédex entry every little while, like flipping through the dex.</summary>
    private void StartFactRotation()
    {
        _factTimer ??= Dispatcher.CreateTimer();
        _factTimer.Interval = TimeSpan.FromSeconds(14);
        _factTimer.Tick -= RotateFact;
        _factTimer.Tick += RotateFact;
        _factTimer.Start();
    }

    private void RotateFact(object? sender, EventArgs e)
    {
        if (EntryAt(_selectedSlot) is null) return;
        _factPick++;
        RepaintGrid();
    }

    private void TapAt(SKPoint at)
    {
        if (_chip.HitAt(at) is { } hit && Tap(hit)) return;
        // A tap beside an open menu closes it.
        if (_menu is { } open) { open.Close(); return; }
        if (_chip.Page is not { } page || page.SlotAt(page.ToArt(at)) is not (>= 0 and var slot)) return;
        // A tap in the box brings the cursor back to it; it selects, never acts.
        var elsewhere = _zone != BankZone.Box;
        _zone = BankZone.Box;
        var wasSelected = _selectedSlot == slot && !elsewhere;
        _selectedSlot = slot;
        UpdatePreview();
        UpdateStatus();
        RepaintGrid();
        if (_selecting)
        {
            if (EntryAt(slot) is not null) ToggleCursorMark();
            return;
        }
        if (_hand.Count > 0 || wasSelected || EntryAt(slot) is null && _marked.Count == 0) ConfirmAsync().Observe("bank", ReportError); // the second tap grabs
    }

    /// <summary>A tap on one of the page's own places; false when it means nothing now.</summary>
    private bool Tap(ChipHit hit)
    {
        if (hit.Kind == "menu")
        {
            if (_menu is not { } menu) return false;
            menu.Point(hit.Index / 100, hit.Index % 100);
            menu.Close(menu.Current);
            return true;
        }
        if (hit.Kind.StartsWith("key:", StringComparison.Ordinal))
        {
            PadButton? button = hit.Kind[4..] switch
            {
                "LR" when hit.Index < 0 => PadButton.L, "◀▶" when hit.Index < 0 => PadButton.Left,
                "A" => PadButton.A, "B" => PadButton.B, "X" => PadButton.X, "Y" => PadButton.Y, "L" => PadButton.L, "R" or "LR" => PadButton.R,
                "+" => PadButton.Start, "-" or "−" => PadButton.Select, "R3" => PadButton.R3, "◀▶" => PadButton.Right, _ => null,
            };
            if (button is not { } pressed) return false;
            OnPadButton(pressed);
            // A held A sweeps while selecting: a finger's A is let go at once.
            OnPadReleased(pressed);
            return true;
        }
        if (_menu is not null) return false;
        switch (hit.Kind)
        {
            case "tooth": ChangeTo(hit.Index); return true;
            case "title": OpenBoxOverviewAsync().Observe("bank", ReportError); return true;
            case "cry": PlayPanelCry(); return true;
        }
        if (_hand.Count > 0) return false;
        switch (hit.Kind)
        {
            case "section": OpenSection(hit.Index); return true;
            case "tool": RunTool(hit.Index); return true;
            case "tab": ShowCardTab(hit.Index); return true;
            case "tabs": TurnCardTab(); return true;
            case "shiny": SetPickShiny(!_pickShiny); return true;
            case "female": SetPickFemale(!_pickFemale); return true;
            case "tile":
                // A tap picks the tile; a tap on the picked tile sets it.
                if (hit.Index == _pickCursor) SetPicked();
                else { _pickCursor = hit.Index; RepaintGrid(); }
                return true;
        }
        return false;
    }

    /// <summary>Straight to a box (a tap on its tooth), out of a group's boxes if it is not one of them.</summary>
    private void ChangeTo(int box)
    {
        if (ScopeMembers() is { } members && !members.Contains(box)) _groupScope = null;
        _boxIndex = Math.Clamp(box, 0, _bank.BoxCount - 1);
        ChangeBox(0);
    }
}
