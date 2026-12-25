using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using PKForge.Infrastructure;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Bank's Items page (<see cref="ItemChip"/>): one line per item, what the Bank holds of it at
/// one end and what any shelf game's bag holds at the other, and left or right to push it across.
/// The game is read fresh for every move and written through the transfers' safe path (validate,
/// restore point, atomic write); the bank goes back to what it held if that write fails. The rules
/// are the bag's own (<see cref="ItemBankService"/>, <see cref="ItemBankTransfer"/>).
/// </summary>
public sealed partial class ItemBankPage : ContentPage, IPadHandler
{
    private readonly ItemBankStore? _store;
    private readonly TransferService? _transfer;
    private readonly SavePickerViewModel? _picker;
    private readonly ISaveSessionService? _sessions;
    private readonly BoxBrowserViewModel? _boxes;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly FrameInvalidator _frame;
    private readonly ItemChip _chip;
    private readonly ItemLower _lower;
    private readonly StatusToast _toast = new();
    private readonly Action? _livingDex;
    private readonly Grid _hostGrid;

    private ItemBank _bank = ItemBank.Empty;
    private DetectedSave? _target;
    private string? _targetTitle;
    private ISaveEngineSession? _view;
    private IReadOnlyDictionary<string, ItemBankPlace> _places = new Dictionary<string, ItemBankPlace>();
    private string? _family;
    private IReadOnlyList<string> _names = [];
    private IReadOnlyList<BagPouch> _bag = [];

    private List<string?> _tabs = [null];
    private int _tab;
    private IReadOnlyList<ItemBankLine> _lines = [];
    private IReadOnlyList<ItemView> _views = [];
    private int _cursor;
    // How many cross: to the game above 0, to the Bank below it. 0 is nothing on its way.
    private int _push;
    private string _query = "";
    private ItemBankSort _sort = ItemBankSort.Name;
    private string? _busyWith;
    private bool _busy;

    private readonly FingerTracker _finger;
    private readonly TouchScroller _scroller;
    // How far the list stands from the cursor's line, in screen pixels, while a finger or its throw moves it.
    private float _slide;
    private VsyncLoop? _settle;
    // What this touch does: it stopped the list, or it goes sideways to the next pouch.
    private bool _stopped, _sideways;
    // What each item does, from PokeAPI, asked for only when an item is under the cursor.
    private readonly Dictionary<string, string?> _texts = new(StringComparer.Ordinal);
    private SecondScreenClaim? _secondClaim;
    private SecondScreenState? _second;

    // The generator (−, or the "Make items" plate): one game family's catalogue, searched by pouch.
    private bool _making;
    private ItemBankFamily? _makeFamily;
    private IReadOnlyList<ItemBankCatalogItem> _catalog = [];
    private List<string?> _makeTabs = [null];
    private int _makeTab;
    private string _makeQuery = "";
    private IReadOnlyList<ItemBankCatalogItem> _makeRows = [];
    private int _makeCursor;
    private int _make;
    private string? _lastMade;

    /// <param name="livingDex">Opens the Bank's third hall once this page is gone.</param>
    public ItemBankPage(Action? livingDex = null)
    {
        var services = IPlatformApplication.Current?.Services;
        _store = services?.GetService<ItemBankStore>();
        _transfer = services?.GetService<TransferService>();
        _picker = services?.GetService<SavePickerViewModel>();
        _sessions = services?.GetService<ISaveSessionService>();
        _boxes = services?.GetService<BoxBrowserViewModel>();
        _second = services?.GetService<SecondScreenState>();
        _livingDex = livingDex;
        NavigationPage.SetHasNavigationBar(this, false);
        if (ColorTheme.Current.Light) BackgroundColor = UiTokens.Housing;

        _frame = new FrameInvalidator(_canvas);
        _chip = new ItemChip(_frame.Request) { Pressed = PressedNow };
        _finger = new FingerTracker(_canvas.InvalidateSurface);
        _scroller = new TouchScroller(_canvas.Dispatcher, () => At * _chip.LinePitch + _slide, ScrollTo, () => Math.Max(0, Count - 1) * _chip.LinePitch,
            () => ItemChip.Shown * _chip.LinePitch, () => new SKRect(float.MaxValue, 0, float.MaxValue, 1), FingerTracker.Slop(), grabWidth: 0,
            at => !Moving && !_busy && _chip.OnLines(at));
        _lower = new ItemLower(GoTo);
        _canvas.PaintSurface += PaintGuard.Wrap("ItemBankPage.OnPaint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap("ItemBankPage.OnTouch", OnTouch);
        _hostGrid = new Grid { Children = { _canvas, _toast } };
        Content = _hostGrid;
    }

    private bool _started;

    protected override void OnAppearing()
    {
        base.OnAppearing();
        MusicMenu.Enter(MusicPlace.Bank);
        TouchMode.Changed += OnStyleChanged;
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Push(this);
        _secondClaim ??= _second?.Routes.CreateClaim(SecondScreenOwner.ItemBank);
        _secondClaim?.Activate();
        if (_second is not null) _second.ItemLower = _lower;
        ReadBank();
        if (!_started)
        {
            _started = true;
            // The game open in the app is the natural partner; any other is one X away.
            if (_sessions?.Current is { } open && Shelf().FirstOrDefault(s => s.DocumentId == open.Document.DocumentId) is { } connected)
                _ = ChooseAsync(connected);
        }
        Rebuild();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        Rest();
        TouchMode.Changed -= OnStyleChanged;
        DropTouch();
        MusicMenu.Leave(MusicPlace.Bank);
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Remove(this);
        _secondClaim?.Release();
        if (_second is not null) _second.ItemLower = null;
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        // A new page is pushed on each visit: once this one is popped (not merely covered),
        // its read-only game session and decoded art go with it.
        if (args.NavigationType is NavigationType.Pop or NavigationType.PopToRoot or NavigationType.Remove) Release();
    }

    private void Release()
    {
        _view?.Dispose();
        _view = null;
        FreeTouch();
    }

    protected override bool OnBackButtonPressed()
    {
        if (TouchMode.On) Leave(); else OnPadButton(PadButton.B);
        return true;
    }

    private IReadOnlyList<DetectedSave> Shelf() => _picker is null ? [] : SaveTargets.LiveFirst(_picker.Saves);

    // ── Reading ──────────────────────────────────────────────────────────────

    private ItemBank ReadStore() => _store?.Read() ?? ItemBank.Empty;

    private void ReadBank()
    {
        try { _bank = ReadStore(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            Report(Domain.ErrorText.After("The Item Bank couldn't be read.", error));
        }
    }

    /// <summary>Opens the chosen game fresh from its file and reads its bag for the right side.</summary>
    private async Task ChooseAsync(DetectedSave target)
    {
        if (_transfer is null) return;
        var keep = _tabs.ElementAtOrDefault(_tab);
        try
        {
            var session = await _transfer.OpenGameAsync(target);
            if (!ItemBankService.IsSupported(session))
            {
                session.Dispose();
                Report($"{target.GameLabel}: the Item Bank can't read this game's bag.");
                return;
            }
            _view?.Dispose();
            _view = session;
            _target = target;
            _targetTitle = target.GameLabel;
            _trainer = Trainer(session);
            LoadView();
            // The maker follows the game chosen here: items made for another family would not
            // go into it. Picked again from this game the next time the maker opens.
            if (_makeFamily is { } made && ItemBankCatalog.FamilyOf(session) is { } family && family.Id != made.Id) _makeFamily = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
                                          or NotSupportedException or InvalidDataException or ArgumentException)
        {
            Report(Domain.ErrorText.After($"{target.GameLabel} couldn't be opened.", error));
            return;
        }
        _tab = Math.Max(0, _tabs.IndexOf(keep));
        _cursor = 0;
        _push = 0;
        Rebuild();
    }

    private string _trainer = "";

    private static string Trainer(ISaveEngineSession session)
    {
        try { return session.GetTrainer().Name; }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException) { return ""; }
    }

    private void LoadView()
    {
        if (_view is not { } session) return;
        _bag = session.GetBag();
        _names = session.GetItemNames();
        _places = ItemBankService.Places(session);
        _family = ItemBankService.Family(session);
        _tabs = [null, .. _bag.Select(p => (string?)p.Name)];
    }

    /// <summary>Re-reads the game after a write, so the right side shows what the file holds.</summary>
    private async Task ReloadAsync()
    {
        ReadBank();
        if (_target is { } target && _transfer is not null)
        {
            try
            {
                var session = await _transfer.OpenGameAsync(target);
                _view?.Dispose();
                _view = session;
                LoadView();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
            {
                Report(Domain.ErrorText.After($"{target.GameLabel} couldn't be read again.", error));
            }
        }
        Rebuild();
    }

    private string ItemName(int id) => id < _names.Count && _names[id].Length > 0 ? _names[id] : $"#{id}";

    /// <summary>The list for the pouch, search and sort; the cursor stays in range.</summary>
    private void Rebuild()
    {
        if (_tab >= _tabs.Count) _tab = 0;
        var pouch = _tabs[_tab];
        var bank = ItemBankShelf.Rows(_bank, pouch, _query, _sort,
            _view is null ? null : key => _places.GetValueOrDefault(key), _family,
            (entry, place) => place is { } p ? ItemName(p.ItemId) : entry.Name);
        var bag = new List<ItemBagItem>();
        if (_view is { } session)
            foreach (var p in _bag.Where(p => pouch is null || p.Name == pouch))
                foreach (var item in p.Items.Where(i => i.Count > 0))
                    bag.Add(new ItemBagItem(p.Name, item.Id, item.Count, ItemName(item.Id), Kept(session, p.Name, item.Id)));
        _lines = ItemBankShelf.Lines(bank, bag, _query, _sort);
        _views = [.. _lines.Select(l => new ItemView(l.Name, l.Bank?.Entry.Name ?? l.Name, l.Banked, l.InBag, Note(l),
            l.Bank?.Reason is not null || l.Bank is null && l.Bag?.Kept is not null))];
        _cursor = Math.Clamp(_cursor, 0, Math.Max(0, _lines.Count - 1));
        _push = 0;
        Rest();
        Invalidate();
    }

    /// <summary>In two words why a line is stuck on its side; the whole reason comes when one tries.</summary>
    private string? Note(ItemBankLine line)
    {
        if (line.Bank is { Reason: not null } row)
            return ItemBankKeys.IsMachineKey(row.Entry.Key) ? $"Only in {Short(ItemBankShelf.LatestGame(row.Entry))}" : $"Not in {Short(_targetTitle ?? "this game")}";
        if (line.Bank is null && line.Bag is { Kept: not null } item)
            return item.Pouch == "KeyItems" ? "Key item" : "Stays here";
        return null;
    }

    private static string? Kept(ISaveEngineSession session, string pouch, int id)
    {
        try { return ItemBankService.WhyKept(session, pouch, id); }
        catch (InvalidOperationException error) { return error.Message; }
    }

    private ItemBankLine? Line => _cursor < _lines.Count ? _lines[_cursor] : null;

    // ── Painting ─────────────────────────────────────────────────────────────

    private void Invalidate() => _frame.Request();

    private void Report(string message)
    {
        _busyWith = null;
        MainThread.BeginInvokeOnMainThread(() => _toast.Show(message));
        Invalidate();
    }

    /// <summary>What is going on, at the foot of the page until it ends.</summary>
    private void Busy(string? message)
    {
        _busyWith = message;
        Invalidate();
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var c = args.Surface.Canvas;
        c.Clear(SKColors.Transparent);
        if (TouchMode.On)
        {
            PaintTouch(c, args.Info);
            ShowBelow();
            return;
        }
        var scene = _making ? MakerScene() : BankScene();
        _chip.Paint(c, args.Info, scene);
        ShowBelow();
    }

    private IReadOnlyList<ItemView?> Around(IReadOnlyList<ItemView> views, int cursor) =>
        [.. Enumerable.Range(cursor - ItemChip.Above, ItemChip.Shown).Select(i => i >= 0 && i < views.Count ? views[i] : null)];

    /// <summary>The line just out of sight above or below, for a list on the move.</summary>
    private static ItemView? Beside(IReadOnlyList<ItemView> views, int cursor, int way) =>
        views.ElementAtOrDefault(way < 0 ? cursor - ItemChip.Above - 1 : cursor - ItemChip.Above + ItemChip.Shown);

    private static int Pokemon => IPlatformApplication.Current?.Services.GetService<IBankService>()?.Count ?? 0;

    private ItemPouch PouchOf(string? pouch, int count) =>
        pouch is null ? new ItemPouch("all", "All", count) : new ItemPouch(BagPouchLooks.Of(pouch).Icon, BagPouchLooks.Of(pouch).Title, count);

    private int CountIn(string? pouch, int index)
    {
        if (index == _tab) return _lines.Count;
        if (pouch is null) return _bag.Sum(p => p.Items.Count(i => i.Count > 0)) + _bank.Entries.Count;
        return _bag.Where(p => pouch is null || p.Name == pouch).Sum(p => p.Items.Count(i => i.Count > 0)) + _places.Count(p => p.Value.Pouch == pouch && _bank.CountOf(p.Key) > 0);
    }

    private ItemScene BankScene()
    {
        var line = Line;
        var game = Short(_targetTitle ?? "");
        var (banked, held) = (line?.Banked ?? 0, line?.InBag ?? 0);
        ItemTicks? ticks = _push == 0 ? null : _push > 0 ? new ItemTicks(banked - _push, _push, held) : new ItemTicks(banked, -_push, held + _push);
        var refusal = _push == 0 ? null : Refusal();
        List<(string, string)> keys = [];
        if (_push != 0)
        {
            if (refusal is null) keys.Add(("A", $"{(_push > 0 ? "Send" : "Take")} {Math.Abs(_push)}"));
            keys.Add(("LR", "10 at a time"));
            keys.Add(("Y", "All"));
            if (_push > 0) keys.Add(("X", "Throw away"));
            keys.Add(("B", "Cancel"));
        }
        else
        {
            if (held > 0 && line!.Bag!.Kept is null) keys.Add(("◀", "To the Bank"));
            if (banked > 0) keys.Add(("▶", game.Length > 0 && line!.Bank!.Reason is null ? $"To {game}" : "Throw away"));
            keys.Add(("B", _query.Length > 0 ? "Clear search" : "Back"));
        }
        var shut = !HardcoreMode.Guard.CanEditInventory;
        return new ItemScene
        {
            Lines = Around(_views, _cursor), Slide = _slide, Before = Beside(_views, _cursor, -1), After = Beside(_views, _cursor, 1),
            Pouches = [.. _tabs.Select((p, i) => PouchOf(p, CountIn(p, i)))],
            Pouch = _tab,
            Game = _targetTitle is null ? "No game" : game,
            Under = _targetTitle is null ? "" : _trainer.Length > 0 ? $"{_trainer}'s bag" : "The bag",
            Change = _targetTitle is null ? "Choose" : "Change",
            GameIcon = _target is { } save ? AutopilotArt.Save(save, _frame.Request) : null,
            Hero = _target is { } shown ? AutopilotArt.HeroOf(shown, _frame.Request) : null,
            LeftLabel = "Bank",
            RightLabel = _targetTitle is null ? "" : "In the bag",
            LeftCount = banked - _push,
            RightCount = held + _push,
            Ticks = ticks,
            Say = _push != 0
                ? [refusal ?? (_push > 0 ? $"Send {_push} to {game}" : $"Take {-_push} from {game}")]
                : line is null ? EmptyHint() : About(line.Bank?.Entry.Name ?? line.Name),
            Empty = _query.Length > 0 ? $"No \"{_query}\"" : "Nothing here",
            Legs = [new("key:+", "Make items"), new("key:-", "Search"), new("key:Y", _sort switch { ItemBankSort.Count => "By count", ItemBankSort.Recent => "Latest", ItemBankSort.Game => "By game", _ => "By name" })],
            Leg = 0,
            Keys = keys,
            Left = _busyWith ?? (shut ? "Hardcore: bags can't change" : _query.Length > 0 ? $"\"{_query}\"" : null),
            Pokemon = Pokemon,
            Items = _bank.Entries.Count,
        };
    }

    private IReadOnlyList<string> EmptyHint() =>
        _query.Length > 0 ? ["Try part of its name."] : _targetTitle is null ? ["Choose a game to take items from,", "or make some."] : [];

    /// <summary>What an item does, on the open line's two.</summary>
    private IReadOnlyList<string> About(string english)
    {
        if (Text(english) is not { } text) return [];
        const float width = 208;
        var lines = SummaryInk.Wrap(text, 12, width);
        return lines.Count <= 2 ? lines : [lines[0], ChipArt.Fit(string.Join(' ', lines.Skip(1)), width)];
    }

    /// <summary>What the item does, fetched once; null until it arrives (or when there is none).</summary>
    private string? Text(string name)
    {
        if (_texts.TryGetValue(name, out var known)) return known;
        // Only where the list stops: a throw passes hundreds of them.
        if (Rolling) return null;
        _texts[name] = null;
        _ = LoadTextAsync(name);
        return null;
    }

    private async Task LoadTextAsync(string name)
    {
        var text = await ItemText.GetAsync(name);
        if (text is null) return;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _texts[name] = text;
            Invalidate();
        });
    }

    /// <summary>The lower screen: the whole pouch, and where the item under the cursor goes and came from.</summary>
    private void ShowBelow()
    {
        if (_making)
        {
            var item = MakeItem;
            _lower.Show(PouchOf(_makeTabs[_makeTab], 0).Title, "In the Bank", "", _makeViews, _makeCursor,
                item is null ? "" : $"{BagPouchLooks.Of(item.Pouch).Title} · up to {item.Recipe.StackCap}",
                item is null ? "" : ItemBankKeys.IsMachineKey(item.Recipe.Key) ? "Goes to these games only" : $"Gen {item.Recipe.Generation} games and later",
                item is null ? "" : Text(item.EnglishName) ?? "");
            return;
        }
        var line = Line;
        var pouch = line?.Bag?.Pouch ?? line?.Bank?.Place?.Pouch;
        _lower.Show(PouchOf(_tabs[_tab], 0).Title, _targetTitle is null ? "In the Bank" : "Bank above", _targetTitle is null ? "" : $"{Short(_targetTitle)} below", _views, _cursor,
            line is null ? "" : pouch is null ? line.Name : $"{line.Name} · {BagPouchLooks.Of(pouch).Title}",
            line?.Bank is { } row ? $"From {ItemBankShelf.Origins(row.Entry)}" : "",
            line is null ? "" : line.Bank?.Reason ?? line.Bag?.Kept ?? Text(line.Bank?.Entry.Name ?? line.Name) ?? "");
    }

    /// <summary>A tap below: the cursor goes there.</summary>
    private void GoTo(int index)
    {
        if (_busy) return;
        Rest();
        if (_making) { _make = 0; _makeCursor = Math.Clamp(index, 0, Math.Max(0, _makeRows.Count - 1)); }
        else { _push = 0; _cursor = Math.Clamp(index, 0, Math.Max(0, _lines.Count - 1)); }
        Invalidate();
    }

    /// <summary>A game's name without the series' word, for a label: "Pokémon HeartGold" → "HeartGold".</summary>
    private static string Short(string game) => game.StartsWith("Pokémon ", StringComparison.Ordinal) ? game["Pokémon ".Length..] : game;

    private IReadOnlyList<ItemView> _makeViews = [];

    private ItemScene MakerScene()
    {
        var item = MakeItem;
        var banked = item is null ? 0 : _bank.CountOf(item.Recipe.Key);
        var refusal = _make > 0 ? MakeRefusal() : null;
        var label = (_makeFamily?.Label ?? "").Split(" / ");
        List<(string, string)> keys = _make == 0 ? [("A", "Make"), ("B", _makeQuery.Length > 0 ? "Clear search" : "Back")]
            : refusal is null ? [("A", $"Make {_make}"), ("LR", "10 at a time"), ("Y", "All"), ("B", "Cancel")] : [("B", "Cancel")];
        return new ItemScene
        {
            Making = true,
            Lines = Around(_makeViews, _makeCursor), Slide = _slide, Before = Beside(_makeViews, _makeCursor, -1), After = Beside(_makeViews, _makeCursor, 1),
            Pouches = [.. _makeTabs.Select((p, t) => PouchOf(p, _makeTabCounts.ElementAtOrDefault(t)))],
            Pouch = _makeTab,
            Game = label[0],
            Under = label.Length > 1 ? label[1] : "",
            Change = "Change",
            GameIcon = AutopilotArt.Game(label[0], _frame.Request),
            LeftLabel = "Make",
            RightLabel = "Bank",
            LeftCount = _make,
            RightCount = banked + _make,
            Ticks = _make > 0 ? new ItemTicks(0, _make, banked) : null,
            Say = _make > 0 ? [refusal ?? $"Make {_make} for the Bank"] : item is null ? ["Try part of its name."] : About(item.EnglishName),
            Empty = _makeQuery.Length > 0 ? $"No \"{_makeQuery}\"" : "Nothing here",
            Legs = [new("key:+", "Done"), new("key:-", "Search")],
            Leg = 0,
            Keys = keys,
            Left = _busyWith ?? (_makeQuery.Length > 0 ? $"\"{_makeQuery}\"" : null),
            Pokemon = Pokemon,
            Items = _bank.Entries.Count,
        };
    }

    // Each pouch's size in the catalogue, counted when it is read.
    private int[] _makeTabCounts = [];

    /// <summary>What each line of the catalogue shows: its name and how many the Bank holds.</summary>
    private void ViewMaker()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in _bank.Entries) counts.TryAdd(entry.Key, entry.Count);
        _makeViews = [.. _makeRows.Select(i => new ItemView(i.Recipe.Name, i.EnglishName, 0, counts.GetValueOrDefault(i.Recipe.Key), null, false))];
    }

    /// <summary>Why what is on its way cannot arrive, or null when it can.</summary>
    private string? Refusal()
    {
        if (!HardcoreMode.Guard.CanEditInventory) return HardcoreMode.StatusFor(SaveAction.EditInventory);
        if (_push < 0) return Line?.Bag?.Kept;
        if (_view is null) return "Choose a game to send it to.";
        return Line?.Bank is { CanWithdraw: false } row ? row.Reason ?? "This game can't hold it." : null;
    }

    // ── Moving around ────────────────────────────────────────────────────────

    private void MoveCursor(int delta)
    {
        if (_lines.Count == 0) return;
        Rest();
        _cursor = Math.Clamp(_cursor + delta, 0, _lines.Count - 1);
        Invalidate();
    }

    private void SwitchTab(int index)
    {
        if (_tabs.Count < 2) return;
        _tab = ((index % _tabs.Count) + _tabs.Count) % _tabs.Count;
        _cursor = 0;
        Rebuild();
    }

    /// <summary>
    /// Pushes the item one way or the other. Back at nothing the line closes; an item that may not
    /// leave its side says why and does not move.
    /// </summary>
    private void Push(int by)
    {
        if (_busy || Line is not { } line) return;
        if (by < 0 && _push <= 0)
        {
            if (line.Bag is null) { if (_push == 0) Report(_targetTitle is null ? "Choose a game to take items from." : $"{Short(_targetTitle)} has none."); return; }
            if (line.Bag.Kept is { } kept) { Report(kept); return; }
        }
        if (by > 0 && _push >= 0 && line.Bank is null)
        {
            if (_push == 0) Report("The Bank has none.");
            return;
        }
        if (_push == 0 && !HardcoreMode.Guard.CanEditInventory && by < 0) { Report(HardcoreMode.StatusFor(SaveAction.EditInventory)); return; }
        var least = line.Bag is { Kept: null } bag ? -bag.Count : 0;
        var to = Math.Clamp(_push + by, least, line.Banked);
        // A jump of ten stops at nothing before it turns the other way.
        if (Math.Sign(to) == -Math.Sign(_push) && _push != 0) to = 0;
        Rest();
        _push = to;
        Invalidate();
    }

    private async Task SearchAsync()
    {
        var typed = await TextPopup.ShowLineAsync(_hostGrid, "Search items", "Part of the item's name", _query, confirm: "Search");
        if (typed is null) return;
        SetQuery(typed.Trim());
    }

    private void SetQuery(string query)
    {
        _query = query;
        // A search looks through every pouch: the player may not know where the game keeps it.
        if (_query.Length > 0) _tab = 0;
        _cursor = 0;
        Rebuild();
    }

    private void CycleSort()
    {
        _sort = ItemBankShelf.Next(_sort);
        _cursor = 0;
        Rebuild();
    }

    /// <summary>X: any game on the shelf, the open one first; the pick resolves by position.</summary>
    private async Task PickGameAsync()
    {
        var shelf = Shelf();
        if (shelf.Count == 0)
        {
            Report("No games on the shelf. Link an emulator on Home first.");
            return;
        }
        var open = _sessions?.Current?.Document.DocumentId;
        var labels = BankPage.TransferLabels(shelf);
        // Twin saves are long labels: the file and its folder underneath tell them apart at a glance.
        var games = await GameIcons.OfAllAsync(shelf);
        var options = shelf.Select((save, i) => new PadOption(save.DocumentId == open ? $"{labels[i]} (open)" : labels[i],
            IconPath: "game", Detail: SaveTargets.Detail(save), Game: games[i])).ToArray();
        var start = _target is { } now ? Math.Max(0, shelf.ToList().FindIndex(s => s.DocumentId == now.DocumentId)) : 0;
        var choice = await PadMenu.ShowAtAsync(_hostGrid, "Trade items with", null, start, options);
        var index = Array.FindIndex(options, o => o.Label == choice);
        if (index < 0) return;
        await ChooseAsync(shelf[index]);
    }

    // ── Acting ───────────────────────────────────────────────────────────────

    private async Task ActAsync()
    {
        if (_busy || _push == 0 || Line is not { } line) return;
        if (Refusal() is { } refusal) { Report(refusal); return; }
        var amount = Math.Abs(_push);
        if (_push > 0 && line.Bank is { } banked)
            await MoveAsync($"{banked.Name} ×{amount} from the Item Bank", (session, commit) =>
                ItemBankTransfer.WithdrawAsync(session, _store!, commit, banked.Entry.Key, amount, banked.Name));
        else if (_push < 0 && line.Bag is { } item)
            await MoveAsync($"{item.Name} ×{amount} sent to the Item Bank", (session, commit) =>
                ItemBankTransfer.DepositAsync(session, _store!, commit, item.Pouch, item.Id, amount));
    }

    /// <summary>
    /// One move: the game is read fresh from its file, the bag and bank change together, and the
    /// save is written through the transfers' safe path (the restore point comes first). The
    /// Hardcore guard refuses before anything is read.
    /// </summary>
    private async Task MoveAsync(string description, Func<ISaveEngineSession, Func<Task>, Task<ItemBankMoveResult>> move)
    {
        if (_store is null || _transfer is null || _target is not { } target) return;
        if (HardcoreMode.Blocks(SaveAction.EditInventory, out var hardcore)) { Report(hardcore); return; }
        _busy = true;
        var said = "";
        Busy("Saving…");
        try
        {
            // An edit made in the boxes may still be on its way to the file.
            if (_boxes is not null) await _boxes.SettledAsync();
            using var session = await _transfer.OpenGameAsync(target);
            var snapshot = session.Snapshot;
            // The game open in the boxes is written from its file, then the boxes reopen from what
            // was written: edits made there and not written yet would be dropped without a word.
            var isOpen = _sessions?.Current?.Document.DocumentId == target.DocumentId;
            if (isOpen && _sessions?.CurrentSession is { } live && !live.Serialize().Span.SequenceEqual(session.Serialize().Span))
            {
                if (_boxes is not null && _sessions.Current is { } open && !open.Snapshot.OriginalBytes.Span.SequenceEqual(snapshot.OriginalBytes.Span))
                {
                    // The game saved since it was opened: there is nothing to save or undo, it is read again.
                    await _boxes.LoadChangedAsync(live);
                    said = _boxes.Status;
                }
                else said = $"{target.FileName} has unsaved changes. Save or undo them first.";
            }
            else
            {
                var result = await move(session, () => _transfer.WriteGameAsync(target, snapshot, session, description));
                // The live session was reopened from the written file: the boxes read it again.
                if (isOpen) _boxes?.RefreshFromCurrentSession();
                said = result.Success ? $"{result.Message} Restart the game to see it." : result.Message;
            }
        }
        catch (Exception error)
        {
            said = $"Not saved. {Domain.ErrorText.Plain(error)}";
            AppLog.Error("item-bank", "An Item Bank move failed", error);
        }
        finally
        {
            _busy = false;
        }
        await ReloadAsync();
        Report(said);
    }

    private async Task DiscardAsync()
    {
        if (_store is null || _push <= 0 || Line?.Bank is not { } row) return;
        var amount = Math.Min(_push, row.Entry.Count);
        if (!await PadMenu.ConfirmAsync(_hostGrid, $"Throw away {row.Name} ×{amount}?",
            "Can't be undone.", "Throw away")) return;
        try
        {
            Report(ItemBankTransfer.Discard(_store, row.Entry.Key, amount, row.Name).Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
                                          or InvalidDataException or System.Text.Json.JsonException)
        {
            Report(Domain.ErrorText.After("The Item Bank couldn't be written.", error));
        }
        ReadBank();
        Rebuild();
    }

    // ── Making items ─────────────────────────────────────────────────────────

    private ItemBankCatalogItem? MakeItem => _makeCursor < _makeRows.Count ? _makeRows[_makeCursor] : null;

    private int MostMake => MakeItem is { } item ? Math.Max(1, ItemBankGenerator.Most(_bank, item.Recipe)) : 1;

    /// <summary>Why A makes nothing for the item under the cursor, or null when it can.</summary>
    private string? MakeRefusal()
    {
        if (!HardcoreMode.Guard.CanEditInventory) return HardcoreMode.StatusFor(SaveAction.EditInventory);
        return MakeItem is { } item ? ItemBankGenerator.Refusal(_bank, item.Recipe) : null;
    }

    /// <summary>
    /// −, or the "Make items" plate: the generator, like the Pokémon Bank's "Create a Pokémon".
    /// The family is the chosen game's, else the open game's; with neither, the player picks one,
    /// as the Pokémon generator asks for an era when no save is connected.
    /// </summary>
    private async Task OpenMakerAsync()
    {
        if (_busy) return;
        if (HardcoreMode.Blocks(SaveAction.EditInventory, out var hardcore)) { Report(hardcore); return; }
        var family = _makeFamily
            ?? (_view is { } game ? ItemBankCatalog.FamilyOf(game) : null)
            ?? (_sessions?.CurrentSession is { } open ? ItemBankCatalog.FamilyOf(open) : null)
            ?? await PickFamilyAsync("They go into the Item Bank.");
        if (family is null) return;
        _push = 0;
        // The maker opens only on a catalogue: a failed or empty one says why on the bank instead.
        if (await LoadFamilyAsync(family))
        {
            _making = true;
            MenuSounds.Play(MenuSound.Open);
        }
        Invalidate();
    }

    private async Task<ItemBankFamily?> PickFamilyAsync(string? subtitle)
    {
        var families = ItemBankCatalog.Families;
        // A group of games shows its own picture, else its first game's.
        var games = await Task.WhenAll(families.Select(async f => await GameIcons.OfAsync(f.Label) ?? await GameIcons.OfAsync(f.Games.Split(", ")[0])));
        var options = families.Select((f, i) => new PadOption(f.Label, IconPath: "game", Detail: $"Gen {f.Generation} · {f.Games}", Game: games[i])).ToArray();
        var start = _makeFamily is { } now ? Math.Max(0, families.ToList().FindIndex(f => f.Id == now.Id)) : families.Count - 1;
        var choice = await PadMenu.ShowAtAsync(_hostGrid, "Make items for which games?", subtitle, start, options);
        var index = Array.FindIndex(options, o => o.Label == choice);
        return index < 0 ? null : families[index];
    }

    /// <summary>Reads the family's catalogue off the UI thread (a blank save's bag rules), then lists it.
    /// False, with the reason on the status line, when there is nothing to list; the catalogue shown stays.</summary>
    private async Task<bool> LoadFamilyAsync(ItemBankFamily family)
    {
        _busy = true;
        Busy($"Reading {family.Label}'s items…");
        IReadOnlyList<ItemBankCatalogItem> catalog;
        try { catalog = await Task.Run(() => ItemBankCatalog.Items(family)); }
        catch (Exception error)
        {
            AppLog.Error("item-bank", $"Reading {family.Label}'s items failed", error);
            Report(Domain.ErrorText.After($"{family.Label}: its items couldn't be read.", error));
            return false;
        }
        finally { _busy = false; }
        if (catalog.Count == 0)
        {
            Report($"{family.Label}: PKForge can't read this family's items.");
            return false;
        }
        var keep = _makeTabs.ElementAtOrDefault(_makeTab);
        _makeFamily = family;
        _catalog = catalog;
        _makeTabs = [null, .. catalog.Select(i => i.Pouch).Distinct().Select(p => (string?)p)];
        _makeTabCounts = [.. _makeTabs.Select(p => p is null ? catalog.Count : catalog.Count(i => i.Pouch == p))];
        _makeTab = Math.Max(0, _makeTabs.IndexOf(keep));
        _makeCursor = 0;
        Busy(null);
        RebuildMaker();
        return true;
    }

    private void RebuildMaker()
    {
        if (_makeTab >= _makeTabs.Count) _makeTab = 0;
        _makeRows = ItemBankGenerator.Filter(_catalog, i => i.Recipe.Name, i => i.Pouch, _makeTabs[_makeTab], _makeQuery);
        _makeCursor = Math.Clamp(_makeCursor, 0, Math.Max(0, _makeRows.Count - 1));
        _make = 0;
        Rest();
        ViewMaker();
        Invalidate();
    }

    private void MoveMakeCursor(int delta)
    {
        if (_makeRows.Count == 0) return;
        Rest();
        _makeCursor = Math.Clamp(_makeCursor + delta, 0, _makeRows.Count - 1);
        Invalidate();
    }

    private void SwitchMakeTab(int index)
    {
        if (_makeTabs.Count == 0) return;
        _makeTab = ((index % _makeTabs.Count) + _makeTabs.Count) % _makeTabs.Count;
        _makeCursor = 0;
        RebuildMaker();
    }

    private void ChangeMake(int by)
    {
        if (_busy || MakeItem is null) return;
        Rest();
        _make = Math.Clamp(_make + by, 0, MostMake);
        Invalidate();
    }

    private async Task SearchMakerAsync()
    {
        var typed = await TextPopup.ShowLineAsync(_hostGrid, $"Search {_makeFamily?.Label}'s items", "Part of the item's name", _makeQuery, confirm: "Search");
        if (typed is null) return;
        SetMakeQuery(typed.Trim());
    }

    private void SetMakeQuery(string query)
    {
        _makeQuery = query;
        // A search looks through every pouch: the player may not know where the games keep it.
        if (_makeQuery.Length > 0) _makeTab = 0;
        _makeCursor = 0;
        RebuildMaker();
    }

    private async Task ChangeFamilyAsync()
    {
        var family = await PickFamilyAsync("A TM made for one family only goes to its games.");
        if (family is null || family.Id == _makeFamily?.Id) return;
        await LoadFamilyAsync(family);
    }

    /// <summary>Adds the amount to the Item Bank, and only the bank: no save is opened or written.
    /// The game gets them later through the bank's own transfer, its checks and its restore point.</summary>
    private void Make()
    {
        if (_store is null || _make == 0 || MakeItem is not { } item) return;
        if (MakeRefusal() is { } refusal) { Report(refusal); return; }
        if (HardcoreMode.Blocks(SaveAction.EditInventory, out var hardcore)) { Report(hardcore); return; }
        try
        {
            var made = ItemBankGenerator.Make(ReadStore(), item.Recipe, _make);
            _store.Save(made);
            _bank = made;
            _lastMade = item.Recipe.Key;
            Report($"{item.Recipe.Name} ×{_make} added to the Item Bank.");
            _make = 0;
            ViewMaker();
        }
        catch (InvalidOperationException refused) { Report(refused.Message); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            Report(Domain.ErrorText.After("The Item Bank couldn't be written.", error));
            AppLog.Error("item-bank", "Making items failed", error);
        }
        Invalidate();
    }

    /// <summary>Back to the bank, the cursor on the last item made.</summary>
    private void CloseMaker()
    {
        _making = false;
        MenuSounds.Closed(this);
        _make = 0;
        ReadBank();
        Rebuild();
        if (_lastMade is not { } key) return;
        int Find() => _lines.ToList().FindIndex(l => l.Bank?.Entry.Key == key);
        var at = Find();
        if (at < 0 && (_tab != 0 || _query.Length > 0)) { _tab = 0; _query = ""; Rebuild(); at = Find(); }
        if (at >= 0) _cursor = at;
        _lastMade = null;
        Invalidate();
    }

    private bool OnMakerButton(PadButton button)
    {
        if (_make > 0)
        {
            switch (button)
            {
                case PadButton.Left: ChangeMake(-1); return true;
                case PadButton.Right: ChangeMake(1); return true;
                case PadButton.L: ChangeMake(-10); return true;
                case PadButton.R: ChangeMake(10); return true;
                case PadButton.Y: ChangeMake(MostMake); return true;
                case PadButton.A: Make(); return true;
                case PadButton.B: _make = 0; Invalidate(); return true;
                default: return true;
            }
        }
        switch (button)
        {
            case PadButton.Up: MoveMakeCursor(-1); return true;
            case PadButton.Down: MoveMakeCursor(1); return true;
            case PadButton.L: SwitchMakeTab(_makeTab - 1); return true;
            case PadButton.R: SwitchMakeTab(_makeTab + 1); return true;
            case PadButton.A or PadButton.Right: ChangeMake(1); return true;
            case PadButton.Select: _ = SearchMakerAsync(); return true;
            case PadButton.X: _ = ChangeFamilyAsync(); return true;
            case PadButton.B when _makeQuery.Length > 0: SetMakeQuery(""); return true;
            case PadButton.B or PadButton.Start: CloseMaker(); return true;
            default: return true;
        }
    }

    // ── Input ────────────────────────────────────────────────────────────────

    public bool OnPadButton(PadButton button)
    {
        if (PadOverDigits(button)) return true;
        var before = (_cursor, _push, _makeCursor, _make);
        var taken = OnButton(button);
        // No line and no amount changed: no tick.
        if ((_cursor, _push, _makeCursor, _make) == before) IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Still();
        return taken;
    }

    private bool OnButton(PadButton button)
    {
        if (_busy) return true;
        if (_making) return OnMakerButton(button);
        if (_push != 0)
        {
            switch (button)
            {
                case PadButton.Left: Push(-1); return true;
                case PadButton.Right: Push(1); return true;
                case PadButton.L: Push(-10); return true;
                case PadButton.R: Push(10); return true;
                // Everything there is, the way it is already going.
                case PadButton.Y: Push(_push > 0 ? int.MaxValue / 2 : int.MinValue / 2); return true;
                case PadButton.X when _push > 0: _ = DiscardAsync(); return true;
                case PadButton.A: _ = ActAsync(); return true;
                case PadButton.B: _push = 0; Invalidate(); return true;
                default: return true;
            }
        }
        switch (button)
        {
            case PadButton.Up: MoveCursor(-1); return true;
            case PadButton.Down: MoveCursor(1); return true;
            case PadButton.Left: Push(-1); return true;
            case PadButton.Right: Push(1); return true;
            case PadButton.L: SwitchTab(_tab - 1); return true;
            case PadButton.R: SwitchTab(_tab + 1); return true;
            // A starts the one way there is to go: out of the Bank when it holds some, else into it.
            case PadButton.A: Push(Line is { Banked: > 0 } ? 1 : -1); return true;
            case PadButton.Select: _ = SearchAsync(); return true;
            case PadButton.X: _ = PickGameAsync(); return true;
            case PadButton.Y: CycleSort(); return true;
            case PadButton.Start: _ = OpenMakerAsync(); return true;
            case PadButton.B when _query.Length > 0: SetQuery(""); return true;
            case PadButton.B: _ = Navigation.PopAsync(false); return true;
            default: return false;
        }
    }

    private int Count => _making ? _makeRows.Count : _lines.Count;

    private int At => _making ? _makeCursor : _cursor;

    /// <summary>Units are on their way across: the list keeps still.</summary>
    private bool Moving => _push != 0 || _make != 0;

    /// <summary>The list is still going: under the finger, thrown, or on its way to a line.</summary>
    private bool Rolling => _finger.Moving || _scroller.Gliding || _slide != 0 || _shelf is { Rolling: true };

    /// <summary>The lines follow the finger and keep going when thrown; the cursor's is the one that comes under the open line.</summary>
    private void ScrollTo(float offset)
    {
        var pitch = _chip.LinePitch;
        if (Moving || _busy || Count == 0 || pitch <= 0 || Math.Abs(offset - At * pitch - _slide) < 0.01f) return;
        var line = Math.Clamp((int)MathF.Round(offset / pitch), 0, Count - 1);
        if (_making) _makeCursor = line;
        else _cursor = line;
        _slide = offset - line * pitch;
        Invalidate();
    }

    /// <summary>The list stands on its line at once.</summary>
    private void Rest()
    {
        _scroller.Stop();
        _settle?.Stop();
        if (_slide == 0) return;
        _slide = 0;
        Invalidate();
    }

    /// <summary>Let go between two lines, the list goes the rest of the way once its throw is over.</summary>
    private void Settle()
    {
        _settle ??= new VsyncLoop(elapsed =>
        {
            if (_scroller.Gliding) return true;
            _slide *= MathF.Pow(0.78f, elapsed / 16f);
            if (MathF.Abs(_slide) < 0.5f || !MotionSetting.Any) _slide = 0;
            Invalidate();
            return _slide != 0;
        });
        _settle.Start();
    }

    /// <summary>A tap lands on what was painted; a drag turns the list, a swipe across it the pouch.</summary>
    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (TouchMode.On) { TouchBoards(args); return; }
        // Something opened over the page while the finger was down: that touch is over.
        if (IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == false)
        {
            _finger.Drop();
            _scroller.Handle(SKTouchAction.Cancelled, args.Location);
            Rest();
            return;
        }
        if (args.ActionType == SKTouchAction.Pressed && args.Id == 0)
        {
            var caught = _chip.OnLines(args.Location);
            (_stopped, _sideways) = (caught && _slide != 0, false);
            if (caught) _settle?.Stop();
        }
        var result = _finger.Handle(_canvas, args);
        if (result == FingerResult.Drag && !_sideways && _scroller.Pressed is not null && !Moving && !_busy && _chip.OnLines(_finger.Start)
            && MathF.Abs(_finger.At.X - _finger.Start.X) > MathF.Abs(_finger.At.Y - _finger.Start.Y))
        {
            _sideways = true;
            _scroller.Handle(SKTouchAction.Cancelled, args.Location);
        }
        var tapped = _sideways ? null : _scroller.Handle(args);
        if (result is FingerResult.None or FingerResult.Drag) return;
        if (_slide != 0 || _scroller.Gliding) Settle();
        else Invalidate();
        switch (result)
        {
            // One that stopped the list was not meant for the line under it.
            case FingerResult.Tap when tapped is not null && !_stopped:
                if (_chip.HitAt(_finger.Start) is { } hit) OnTap(hit);
                break;
            case FingerResult.SwipeLeft or FingerResult.SwipeRight when _sideways && !Moving && !_busy:
                var way = result == FingerResult.SwipeLeft ? 1 : -1;
                if (_making) SwitchMakeTab(_makeTab + way);
                else SwitchTab(_tab + way);
                break;
        }
    }

    /// <summary>What the finger presses, when lifting there does something.</summary>
    private SKPoint? PressedNow()
    {
        if (_finger.Pressed is not { } at || _stopped || _busy || _scroller.Pressed is null || _chip.HitAt(at) is not { } hit) return null;
        return hit.Kind switch
        {
            "game" or "pouch" or "line" => !Moving,
            "section" => hit.Index != 1,
            _ => true,
        } ? at : null;
    }

    private void OnTap(ChipHit hit)
    {
        if (_busy) return;
        if (hit.Kind.StartsWith("key:", StringComparison.Ordinal))
        {
            // The legs answer their own key wherever the page is; the rest is what the bar says.
            OnPadButton(hit.Kind[4..] switch
            {
                "LR" when hit.Index < 0 => PadButton.L,
                "A" => PadButton.A, "B" => PadButton.B, "X" => PadButton.X, "Y" => PadButton.Y, "+" => PadButton.Start, "-" => PadButton.Select,
                "◀" => PadButton.Left, "▶" => PadButton.Right, "L" => PadButton.L, _ => PadButton.R,
            });
            return;
        }
        switch (hit.Kind)
        {
            case "section" when hit.Index == 0: _ = Navigation.PopAsync(false); break;
            case "section" when hit.Index == 2: _ = ToLivingDexAsync(); break;
            case "game" when !Moving: OnPadButton(PadButton.X); break;
            case "pouch" when !Moving:
                if (_making) SwitchMakeTab(hit.Index); else SwitchTab(hit.Index);
                break;
            case "left": OnPadButton(PadButton.Left); break;
            case "right": OnPadButton(PadButton.Right); break;
            case "beam": OnPadButton(PadButton.A); break;
            case "line" when !Moving:
                if (_making) MoveMakeCursor(hit.Index); else MoveCursor(hit.Index);
                break;
        }
    }

    private async Task ToLivingDexAsync()
    {
        await Navigation.PopAsync(false);
        _livingDex?.Invoke();
    }
}
