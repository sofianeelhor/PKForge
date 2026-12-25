using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// Whole-bank search, in the Bank's own page: the title is the search field, the box fills with
/// what answers, a page of thirty at a time, and the boxes that hold some keep their colour. X
/// opens the filters in the Pokémon's file; + hands the results back as the bank's marks; A goes
/// to the Pokémon in its box. The predicates and comparators are
/// <see cref="BankFilter"/>/<see cref="BankSorting"/>, the same vault logic the organizer sorts with.
/// </summary>
public sealed partial class BankSearchPage : IPadPagingHandler, IPadRightStickHandler
{
    private const int Page = IBankService.SlotsPerBox, Columns = 6;
    private const int MaxLevel = 100;

    /// <summary>Display names indexed by canonical <see cref="ParkType"/> id (1-18), so the
    /// type filter speaks the same numbers the park catalog returns.</summary>
    private static readonly string[] TypeNames =
    [
        "", "Normal", "Fighting", "Flying", "Poison", "Ground", "Rock", "Bug", "Ghost", "Steel",
        "Fire", "Water", "Grass", "Electric", "Psychic", "Ice", "Dragon", "Dark", "Fairy",
    ];

    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly GamepadRouter? _router;
    private readonly IGameDataService _data;
    private readonly ISpriteService _sprites;
    private readonly BankFacts _facts;
    private readonly Action<BankEntry> _jump;
    private readonly Action<IReadOnlyList<BankEntry>>? _markAll;
    private readonly List<BankEntry> _all;
    private readonly List<BankEntry> _view = [];
    private readonly SKCanvasView _canvas;
    private readonly FrameInvalidator _frame;
    private readonly BankChip _chip;
    private readonly int _home, _items;
    private readonly Action<MonSummary?, BankEntry>? _below;
    private readonly IDispatcherTimer? _motion;
    private readonly FingerTracker _finger;
    private readonly BoxSlider _slide;
    // What this touch does: it caught a page still sliding, or it pulls one, along its foot or its side.
    private bool _caught, _pulling;
    private bool _cried;
    private IReadOnlyList<ChipBox> _boxes = [];
    private BankScene? _scene;
    private ChipMenu? _menu;
    private MonSummary? _summary;
    private int _tab;
    private Guid _cryFor;
    private long _crySince;
    private (Guid Id, float Width, (List<string> Lines, string Version) Lines)? _dex;
    private readonly IBankService _bank;
    private Guid? _summaryFor;
    private CancellationTokenSource? _summaryCancel;
    private BankFilter _filter = BankFilter.None;
    private BankSortOrder _sort = BankSortOrder.DexNumber;
    private bool _reverse;
    private int _index; // the cursor's result
    /// <param name="markAll">When given, START (and the MARK chip) hands every current result back
    /// to the bank as its organizer selection - "select all filtered".</param>
    /// <param name="hall">Opens another of the Bank's halls (1 items, 2 living dex) once the search is closed.</param>
    public static Task ShowAsync(Grid host, IBankService bank, IGameDataService data, ISpriteService sprites,
        Action<BankEntry> jump, Action<IReadOnlyList<BankEntry>>? markAll = null, int home = 0, int items = 0, Action<MonSummary?, BankEntry>? below = null, Action<int>? hall = null) =>
        new BankSearchPage(host, bank, data, sprites, jump, markAll, home, items, below) { _hall = hall }._result.Task;

    private BankSearchPage(Grid host, IBankService bank, IGameDataService data, ISpriteService sprites,
        Action<BankEntry> jump, Action<IReadOnlyList<BankEntry>>? markAll, int home, int items, Action<MonSummary?, BankEntry>? below)
    {
        _markAll = markAll;
        (_home, _items, _below) = (home, items, below);
        _host = host;
        _bank = bank;
        _data = data;
        _sprites = sprites;
        _facts = new BankFacts(bank, data);
        _jump = jump;
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _all = [.. bank.GetAll()]; // the vault is an in-memory index; the snapshot is the scan

        _canvas = new SKCanvasView { EnableTouchEvents = true };
        _frame = new FrameInvalidator(_canvas);
        _chip = new BankChip(sprites, _frame.Request) { Pressed = PressedNow };
        _finger = new FingerTracker(_canvas.InvalidateSurface);
        _slide = new BoxSlider(_canvas.InvalidateSurface);
        _canvas.PaintSurface += PaintGuard.Wrap("BankSearchPage.Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap("BankSearchPage.Touch", Touch);
        _overlay = new Grid { Children = { _canvas } };
        _host.Add(_overlay);
        Grid.SetRowSpan(_overlay, Math.Max(1, _host.RowDefinitions.Count));
        Grid.SetColumnSpan(_overlay, Math.Max(1, _host.ColumnDefinitions.Count));
        StatusToast.RaiseIn(_host);

        TouchMode.Changed += OnStyleChanged;
        RefreshView();
        _router?.Push(this);
        if (Application.Current?.Dispatcher is { } dispatcher)
        {
            _motion = dispatcher.CreateTimer();
            _motion.Interval = TimeSpan.FromMilliseconds(110);
            _motion.Tick += (_, _) =>
            {
                // Under a menu or a window nothing here moves: its own lists get the time.
                if (_router?.IsTop(this) == false) return;
                var crying = Cry() is not null;
                if (!crying && _motion.Interval.TotalMilliseconds < 110) _motion.Interval = TimeSpan.FromMilliseconds(110);
                if (!crying && !MotionSetting.Decorative) _motion.Stop();
                if (crying || _cried || Breathes || !MotionSetting.Decorative) _canvas.InvalidateSurface();
                _cried = crying;
            };
            if (MotionSetting.Decorative) _motion.Start();
        }
    }

    // ── Filtering and sorting ──────────────────────────────────────────────────

    private int Count => _view.Count;
    private BankEntry EntryAt(int absolute) => _view[absolute];

    private string SpeciesName(int species) => _facts.SpeciesName(species);

    private static string Roman(int gen) => gen switch
    {
        1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", _ => $"{gen}",
    };

    /// <summary>Every filter change re-runs the query from the top of the list.</summary>
    private void SetFilter(BankFilter filter)
    {
        _filter = filter;
        _index = 0;
        RefreshView();
    }

    /// <summary>The whole view: the vault through the filter, ordered (pure logic in
    /// <see cref="BankFilter"/> and <see cref="BankSorting"/>, so the grid and the tests
    /// see exactly the same rules).</summary>
    private void RefreshView()
    {
        _view.Clear();
        _view.AddRange(BankSorting.Order(_all.Where(e => _filter.Matches(e, _facts)), _sort, _facts, _reverse));
        _index = Math.Clamp(_index, 0, Math.Max(0, Count - 1));
        StandStill();
        RequestSummary();
        Repaint();
    }

    private bool IsSorted => _sort != BankSortOrder.DexNumber || _reverse;

    private void ResetFilters()
    {
        _sort = BankSortOrder.DexNumber;
        _reverse = false;
        SetFilter(BankFilter.None);
    }

    private void ToggleShinyOnly()
    {
        SetFilter(_filter with { ShinyOnly = !_filter.ShinyOnly });
    }

    // ── The collector's filters ────────────────────────────────────────────────

    /// <summary>
    /// X: every filter at once in the Pokémon's file, each with its setting. A changes one and the
    /// box fills again behind it; B goes back to the results.
    /// </summary>
    private async Task ShowFilterMenuAsync()
    {
        var (column, row) = (0, 0);
        MenuSounds.Play(MenuSound.Open);
        while (true)
        {
            static string Yes(bool value) => value ? "On" : "Off";
            var menu = _menu = new ChipMenu(
            [
                new("", [new("name", "Name", _filter.Query.Length > 0 ? _filter.Query : "Any"), new("shiny", "Shiny", Yes(_filter.ShinyOnly)),
                    new("gen", "Gen", _filter.Generation?.ToString() ?? "All", "Of its data, not where it was caught."), new("game", "Game", Short(_filter.SourceName) ?? "All", _filter.SourceName)]),
                new("", [new("type", "Type", _filter.TypeId is { } type ? TypeNames[type] : "All"), new("rarity", "Rarity", _filter.Rarity switch
                    {
                        BankRarity.Legendary => "Legend", BankRarity.Mythical => "Myth", BankRarity.LegendaryOrMythical => "Both", _ => "All",
                    }, "Legendary, mythical or both."),
                    new("eggs", "Eggs", Yes(_filter.EggOnly)), new("gender", "Gender", _filter.Gender switch { 0 => "Male", 1 => "Female", 2 => "None", _ => "All" })]),
                new("", [new("item", "Item", _filter.HoldsItemOnly && _filter.HeldItemId is null ? "Any" : HeldItemLabel()), new("named", "Unnamed", Yes(_filter.DefaultNamedOnly), "Hides nicknamed Pokémon."),
                    new("from", "From Lv.", _filter.LevelMin?.ToString() ?? "1"), new("to", "To Lv.", _filter.LevelMax?.ToString() ?? "100")]),
                new("", [new("sort", "Sort", SortLabel(_sort), _reverse ? "Reversed." : null), new("reset", "Reset all")]),
            ], column, row) { RowHeight = 28, Verbs = item => item.Id == "reset" ? "Reset" : "Change" };
            Repaint();
            var choice = await menu.Chosen;
            (column, row) = (menu.Column, menu.Row);
            if (choice is null) break;
            if (!await ChangeAsync(choice.Id)) continue;
            _index = 0;
            RefreshView();
        }
        _menu = null;
        MenuSounds.Closed(this);
        Repaint();
    }

    /// <summary>Changes one of the filters; false when it stays as it was.</summary>
    private async Task<bool> ChangeAsync(string id)
    {
        var changed = true;
        switch (id)
        {
            case "name": changed = await AskNameAsync(); break;
            case "shiny": _filter = _filter with { ShinyOnly = !_filter.ShinyOnly }; break;
            case "eggs": _filter = _filter with { EggOnly = !_filter.EggOnly }; break;
            case "named": _filter = _filter with { DefaultNamedOnly = !_filter.DefaultNamedOnly }; break;
            case "gen": changed = await PickGenerationAsync(); break;
            case "game": changed = await PickSourceAsync(); break;
            case "type": changed = await PickTypeAsync(); break;
            case "rarity": changed = await PickRarityAsync(); break;
            case "gender": changed = await PickGenderAsync(); break;
            case "item": changed = await PickHeldItemAsync(); break;
            case "from": changed = await PickLevelAsync(lowest: true); break;
            case "to": changed = await PickLevelAsync(lowest: false); break;
            case "sort": changed = await PickOrderAsync(); break;
            case "reset": ResetFilters(); break;
        }
        return changed;
    }

    /// <summary>A game's name without "Pokémon", which every one starts with.</summary>
    private static string? Short(string? game) => game?.Replace("Pokémon ", "", StringComparison.OrdinalIgnoreCase);

    /// <summary>What the title's field holds: a species or a nickname, or part of one.</summary>
    private async Task<bool> AskNameAsync()
    {
        var name = await TextPopup.ShowLineAsync(_host, "Search the Bank", "A species or a nickname.", _filter.Query, confirm: "Search");
        if (name is null) return false;
        _filter = _filter with { Query = name.Trim() };
        return true;
    }

    /// <summary>Returns false when the picker was dismissed (leave the filter alone).</summary>
    private async Task<bool> PickGenerationAsync()
    {
        var generations = _all.Select(e => e.Info.Generation).Distinct().Order().ToList();
        var options = new List<PadOption> { new("All generations") };
        options.AddRange(generations.Select(gen => new PadOption($"GEN {Roman(gen)}")));
        var choice = await PadMenu.ShowAsync(_host, "Generation", "Of its data, not where it was caught.", options.ToArray());
        if (choice is null) return false;
        _filter = _filter with { Generation = choice == "All generations" ? null : RomanToNumber(choice) };
        return true;
    }

    private static int? RomanToNumber(string label) => label switch
    {
        "GEN I" => 1, "GEN II" => 2, "GEN III" => 3, "GEN IV" => 4, "GEN V" => 5,
        "GEN VI" => 6, "GEN VII" => 7, "GEN VIII" => 8, "GEN IX" => 9, _ => null,
    };

    private async Task<bool> PickSourceAsync()
    {
        var sources = _all.Select(e => e.Info.SourceName)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var options = new List<PadOption> { new("All sources") };
        options.AddRange(sources.Select(source => new PadOption(source)));
        var choice = await PadMenu.ShowAsync(_host, "Source game", null, options.ToArray());
        if (choice is null) return false;
        _filter = _filter with
        {
            SourceName = choice == "All sources" ? null : sources.First(s => s == choice),
        };
        return true;
    }

    private async Task<bool> PickTypeAsync()
    {
        var options = new List<PadOption> { new("All types") };
        for (var type = ParkType.Normal; type <= ParkType.Max; type++)
            options.Add(new PadOption(TypeNames[type]));
        var choice = await PadMenu.ShowAsync(_host, "Type", null, options.ToArray());
        if (choice is null) return false;
        _filter = _filter with
        {
            TypeId = choice == "All types" ? null : Array.IndexOf(TypeNames, choice),
        };
        return true;
    }

    private async Task<bool> PickRarityAsync()
    {
        var choice = await PadMenu.ShowAsync(_host, "Rarity", null,
            new PadOption("All rarities"), new PadOption("Legendary"), new PadOption("Mythical"),
            new PadOption("Legendary or mythical"));
        if (choice is null) return false;
        _filter = _filter with
        {
            Rarity = choice switch
            {
                "Legendary" => BankRarity.Legendary,
                "Mythical" => BankRarity.Mythical,
                "Legendary or mythical" => BankRarity.LegendaryOrMythical,
                _ => BankRarity.Any,
            },
        };
        return true;
    }

    private string HeldItemLabel() =>
        _filter.HeldItemId is { } id ? HeldItemSearch.NameOf(_data.ItemNames, id)
        : _filter.HoldsItemOnly ? "Any item"
        : "All";

    /// <summary>
    /// The held-item finder: "Any item" (everything holding something) or one exact item,
    /// listing only items some banked Pokémon actually holds, with how many hold it - so the
    /// lost Exp. Share is one pick away. Reads old entries' bytes once (then backfills them).
    /// </summary>
    private async Task<bool> PickHeldItemAsync()
    {
        var tally = HeldItemSearch.Tally(_all.Select(_facts.HeldItem));
        var holders = tally.Sum(t => t.Count);
        var directory = Path.Combine(FileSystem.AppDataDirectory, "items");
        var items = new List<PickItem>
        {
            new(0, "All (no item filter)"),
            new(-1, "Any held item", IconPath: null, Detail: $"{holders} Pokémon"),
        };
        foreach (var (id, count) in tally)
        {
            var name = HeldItemSearch.NameOf(_data.ItemNames, id);
            var cached = Path.Combine(directory, ItemArt.Slug(name) + ".png");
            items.Add(new PickItem(id, name, File.Exists(cached) ? cached : null, $"{count} Pokémon"));
        }
        var current = _filter.HeldItemId ?? (_filter.HoldsItemOnly ? -1 : 0);
        var pick = await PickerMenu.ShowAsync(_host, "Held item", items, current);
        if (pick is null) return false;
        _filter = pick.Id switch
        {
            0 => _filter with { HoldsItemOnly = false, HeldItemId = null },
            -1 => _filter with { HoldsItemOnly = true, HeldItemId = null },
            _ => _filter with { HoldsItemOnly = true, HeldItemId = pick.Id },
        };
        return true;
    }

    private async Task<bool> PickGenderAsync()
    {
        var choice = await PadMenu.ShowAsync(_host, "Gender", null,
            new PadOption("Any gender"), new PadOption("Male"), new PadOption("Female"), new PadOption("Genderless"));
        if (choice is null) return false;
        _filter = _filter with
        {
            Gender = choice switch { "Male" => 0, "Female" => 1, "Genderless" => 2, _ => null },
        };
        return true;
    }

    private async Task<bool> PickLevelAsync(bool lowest)
    {
        var options = new List<PadOption> { new(lowest ? "Any lowest level" : "Any highest level") };
        options.AddRange(Enumerable.Range(1, MaxLevel).Select(level => new PadOption($"Lv.{level}")));
        var choice = await PadMenu.ShowAsync(_host, lowest ? "Lowest level" : "Highest level",
            null, options.ToArray());
        if (choice is null) return false;
        var level = choice.StartsWith("Lv.", StringComparison.Ordinal) ? int.Parse(choice[3..]) : (int?)null;
        if (lowest) _filter = _filter with { LevelMin = level };
        else _filter = _filter with { LevelMax = level };
        return true;
    }

    private async Task<bool> PickOrderAsync()
    {
        var picked = await PickSortAsync(_host, "Sort the results", null);
        if (picked is null) return false;
        (_sort, _reverse, _) = picked.Value;
        return true;
    }

    /// <summary>The vault's sort keys, in the order the pickers offer them, each with the words
    /// for its natural direction and for the reversed one.</summary>
    private static readonly (BankSortOrder Order, string Label, string Forward, string Reversed, string Icon)[] SortKeys =
    [
        (BankSortOrder.DexNumber, "Dex number", "lowest first", "highest first", "pokedex"),
        (BankSortOrder.SpeciesName, "Species name", "A-Z", "Z-A", "alpha"),
        (BankSortOrder.Nickname, "Nickname", "A-Z", "Z-A", "rename"),
        (BankSortOrder.LevelDesc, "Level", "strongest first", "weakest first", "level"),
        (BankSortOrder.ShinyFirst, "Shiny", "shinies first", "shinies last", "shiny"),
        (BankSortOrder.Type, "Type", "Normal → Fairy", "Fairy → Normal", "type"),
        (BankSortOrder.Rarity, "Legendary / mythical", "rare first", "rare last", "rarity"),
        (BankSortOrder.Generation, "Generation", "oldest era first", "newest era first", "generation"),
        (BankSortOrder.SourceGame, "Origin game", "A-Z", "Z-A", "game"),
        (BankSortOrder.NewestAdded, "Date deposited", "newest first", "oldest first", "calendar"),
        (BankSortOrder.Gender, "Gender", "♂ ♀ genderless", "genderless ♀ ♂", "gender"),
        (BankSortOrder.Ball, "Poké Ball", "by ball number", "reversed", "bank"),
    ];

    /// <summary>
    /// Two quick picks - the key, then its direction - shared by the search results and the
    /// bank's own box/vault sort, so every sort in the vault speaks the same keys. Returns the
    /// order, whether it is reversed, and the human label for the confirmation line.
    /// </summary>
    public static async Task<(BankSortOrder Order, bool Reverse, string Label)?> PickSortAsync(
        Grid host, string title, string? note = null)
    {
        var key = await PadMenu.ShowAsync(host, title, note,
            SortKeys.Select(k => new PadOption(k.Label, IconPath: k.Icon)).ToArray());
        if (key is null) return null;
        var picked = SortKeys.First(k => k.Label == key);
        var direction = await PadMenu.ShowAsync(host, picked.Label, null,
            new PadOption(picked.Forward, IconPath: "sort"), new PadOption(picked.Reversed, IconPath: "reverse"));
        if (direction is null) return null;
        var reverse = direction == picked.Reversed;
        return (picked.Order, reverse, $"{picked.Label} ({(reverse ? picked.Reversed : picked.Forward)})");
    }

    private static string SortLabel(BankSortOrder sort) => sort switch
    {
        BankSortOrder.SpeciesName => "A-Z",
        BankSortOrder.LevelDesc => "Level",
        BankSortOrder.ShinyFirst => "Shiny",
        BankSortOrder.NewestAdded => "Date",
        BankSortOrder.OldestAdded => "Oldest",
        BankSortOrder.Generation => "Gen",
        BankSortOrder.Nickname => "Nickname",
        BankSortOrder.Type => "Type",
        BankSortOrder.SourceGame => "Game",
        BankSortOrder.Rarity => "Rarity",
        BankSortOrder.Gender => "Gender",
        BankSortOrder.Ball => "Ball",
        _ => "No.",
    };

    // ── The page ─────────────────────────────────────────────────────────────

    private BankEntry? Current => Count == 0 ? null : EntryAt(Math.Min(Count - 1, _index));

    /// <summary>
    /// Decodes the cursor's Pokémon for the summary (debounced, latest wins), like the Bank's
    /// inspector: first without its legality, then with its verdict.
    /// </summary>
    private void RequestSummary()
    {
        var entry = Current;
        if (entry?.Id == _summaryFor && entry is not null) return;
        _summaryCancel?.Cancel();
        _summaryFor = entry?.Id;
        _summary = null;
        Repaint();
        if (entry is null) return;
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<ISaveEngine>() is not { } engine || services.GetService<IMonSummaryService>() is not { } summaries) return;
        var cancel = _summaryCancel = new CancellationTokenSource();
        void Show(MonSummary? summary) => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (cancel.IsCancellationRequested || _summaryFor != entry.Id) return;
            _summary = summary;
            _below?.Invoke(summary, entry);
            Repaint();
        });
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(40, cancel.Token);
                var quick = await SummaryLoaders.FromBank(_bank, engine, summaries, entry, analyzeLegality: false);
                if (cancel.IsCancellationRequested) return;
                var settled = quick?.Legal is not null;
                Show(quick);
                if (quick is null || settled) return;
                var full = await SummaryLoaders.FromBank(_bank, engine, summaries, entry, analyzeLegality: true);
                if (cancel.IsCancellationRequested) return;
                Show(full ?? quick);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                // Unreadable entry: the card keeps the facts the index already has.
            }
        });
    }

    private void Repaint()
    {
        _scene = null;
        _canvas.InvalidateSurface();
    }

    /// <summary>Whether the cursor breathes: a finger needs no cursor.</summary>
    private static bool Breathes => MotionSetting.Decorative && !TouchMode.On;

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        if (TouchMode.On) PaintTouch(args.Surface.Canvas, args.Info);
        else _chip.Paint(args.Surface.Canvas, args.Info, _scene ??= Scene(new ChipPage(args.Info)), Breathes ? (int)(Environment.TickCount64 / 110) : 0, Cry(), Slid());
    }

    private BankScene Scene(ChipPage page)
    {
        var first = _index / Page * Page;
        var held = _view.GroupBy(e => e.Box).ToDictionary(g => g.Key, g => g.Count());
        var filled = _all.GroupBy(e => e.Box).ToDictionary(g => g.Key, g => g.Count());
        BankMonCard.Shown? shown = null;
        var cry = false;
        string? left = null;
        if (Current is { } entry)
        {
            var width = BankChip.DexWidth(page);
            if (_dex is not { } known || known.Id != entry.Id || known.Width != width)
                _dex = (entry.Id, width, BankChip.DexLines(entry.Info.Species, Random.Shared.Next(1000), width));
            var summary = _summaryFor == entry.Id ? _summary : null;
            shown = new BankMonCard.Shown(entry, SpeciesName(entry.Info.Species), summary, _dex.Value.Lines, false);
            cry = summary is not null && CryButton.Shows(entry.Info.Species, entry.Info.Form, entry.Info.Generation, entry.Info.Traits?.Gigantamax == true, summary.IsEgg);
            left = $"In box {entry.Box + 1:00}, row {entry.Slot / Columns + 1}";
        }
        var pages = Pages;
        // The same list while nothing changed: the page under it is kept as it was painted.
        ChipBox[] boxes = [.. Enumerable.Range(0, _bank.BoxCount).Select(b => new ChipBox(filled.GetValueOrDefault(b), BankBoxArt.Tone(b), !held.ContainsKey(b)))];
        if (!boxes.SequenceEqual(_boxes)) _boxes = boxes;
        return new BankScene
        {
            Box = Math.Clamp(_home, 0, _bank.BoxCount - 1), Title = "", Under = "",
            Boxes = _boxes, Slots = SlotsOf(first / Page), Cursor = _index - first, Marked = [], Hand = [], Landing = [], Lifted = [],
            Total = _all.Count, Items = _items, Shown = shown, Empty = _all.Count == 0 ? "The Bank is empty." : "No Pokémon match.",
            Tab = _tab, HasCry = cry, Menu = _menu, Query = new ChipQuery(_filter.Query.Length > 0 ? _filter.Query : "Search", Count),
            Legs = _filter.ShinyOnly ? LegsAll : LegsShiny, Tool = _menu is not null ? 0 : _filter.ShinyOnly ? 2 : -1,
            Keys = _menu is { } menu ? [("A", menu.Verb), ("B", "Results")]
                : pages > 1 ? [("A", "To its box"), ("LR", "Page"), ("B", "Back")] : [("A", "To its box"), ("B", "Back")],
            Left = pages > 1 ? $"{first / Page + 1} / {pages}   {left}" : left,
        };
    }

    private static readonly ChipLeg[] LegsShiny = [new("key:-", "Filters"), new("key:Y", "Mark all"), new("key:X", "Shiny only")];
    private static readonly ChipLeg[] LegsAll = [.. LegsShiny[..2], new("key:X", "All")];

    private int Pages => (Count + Page - 1) / Page;

    /// <summary>The results of a page, as a box's Pokémon.</summary>
    private SlotSummary?[] SlotsOf(int page)
    {
        var slots = new SlotSummary?[Page];
        for (var i = 0; i < Page && page * Page + i < Count; i++)
        {
            var e = EntryAt(page * Page + i);
            slots[i] = new SlotSummary(e.Box, i, e.Info.Species, e.Info.Nickname, e.Info.Shiny, true, e.Info.Form, HeldItem: _facts.HeldItem(e), Traits: e.Info.Traits ?? default);
        }
        return slots;
    }

    // ── Interaction ───────────────────────────────────────────────────────────

    private void MoveCursor(int dx, int dy)
    {
        if (Count == 0) return;
        StandStill();
        var to = _index + dx + dy * Columns;
        // Off a page's side is the next page's: a search is one long box.
        if (dy != 0 && (to < 0 || to >= Count)) to = dy < 0 ? _index : Math.Min(Count - 1, _index / Columns == (Count - 1) / Columns ? _index : to);
        _index = Math.Clamp(to, 0, Count - 1);
        RequestSummary();
        Repaint();
    }

    private void TurnPage(int delta)
    {
        if (Count == 0) return;
        StandStill();
        _index = Math.Clamp(_index + delta * Page, 0, Count - 1);
        RequestSummary();
        Repaint();
    }

    private readonly StickFlick _flick = new();

    /// <summary>The right stick leafs through the file's tabs, as in the box.</summary>
    public void OnRightStick(float x, float y)
    {
        var way = _flick.Read(x, y);
        if (way != 0 && _menu is null) ShowTab(_tab + way);
    }

    /// <summary>The file's Info, Stats or Moves tab.</summary>
    private void ShowTab(int tab)
    {
        _tab = (tab + BankMonCard.SpritesTab) % BankMonCard.SpritesTab;
        Repaint();
    }

    private void PlayCry()
    {
        if (Current is not { } entry || _summary is not { } summary) return;
        var info = entry.Info;
        var gigantamax = info.Traits?.Gigantamax == true;
        if (!CryButton.Shows(info.Species, info.Form, info.Generation, gigantamax, summary.IsEgg)) return;
        _ = Go();
        async Task Go()
        {
            if (!await CryButton.PlayAsync(info.Species, info.Form, info.Generation, gigantamax, summary.IsEgg, _ => { }) || Current?.Id != entry.Id) return;
            (_cryFor, _crySince) = (entry.Id, Environment.TickCount64);
            if (_motion is null || !MotionSetting.Any) return;
            _motion.Stop();
            _motion.Interval = TimeSpan.FromMilliseconds(1000 / Roar.PerSecond);
            _motion.Start();
        }
    }

    private float? Cry()
    {
        if (_cryFor == Guid.Empty || Current?.Id != _cryFor) return null;
        var at = (Environment.TickCount64 - _crySince) / 1000f;
        return at < Roar.Seconds ? at : null;
    }

    private void Jump()
    {
        if (Count == 0) return;
        var entry = EntryAt(_index);
        Close();
        _jump(entry);
    }

    /// <summary>Hands every result to the bank as its marked selection and closes.</summary>
    private void MarkAllResults()
    {
        if (_markAll is null || Count == 0) return;
        var results = _view.ToList();
        Close();
        _markAll(results);
    }

    private void Touch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (TouchMode.On) { Board.Touch(args); return; }
        // Something opened over the page while the finger was down: that touch is over.
        if (_router?.IsTop(this) == false) { StandStill(); return; }
        var result = _finger.Handle(_canvas, args);
        if (args.ActionType == SKTouchAction.Pressed && args.Id == 0)
        {
            (_caught, _pulling) = (_slide.Easing && _chip.OnBox(args.Location), false);
            if (_caught) _slide.Catch();
            else if (_slide.Away) _slide.Rest();
        }
        switch (result)
        {
            case FingerResult.None: return;
            case FingerResult.Drag:
                if (_menu is not null || !_pulling && !_chip.OnBox(_finger.Start)) return;
                // The pages follow the finger along the box's foot or up its side, whichever way it set off.
                var upright = _pulling || _caught ? _slide.Upright : MathF.Abs(_finger.At.Y - _finger.Start.Y) > MathF.Abs(_finger.At.X - _finger.Start.X);
                _pulling = true;
                _slide.Follow(upright ? _finger.Delta.Y : _finger.Delta.X, upright, _chip.Span(upright), pull => HasPage(pull > 0 ? -1 : 1));
                return;
            case FingerResult.Tap when !_caught: TapAt(_finger.Start); break;
            case FingerResult.SwipeLeft or FingerResult.SwipeRight or FingerResult.SwipeUp or FingerResult.SwipeDown when _menu is null:
                var up = result is FingerResult.SwipeUp or FingerResult.SwipeDown;
                var way = result is FingerResult.SwipeLeft or FingerResult.SwipeUp ? 1 : -1;
                if (_chip.OnBox(_finger.Start))
                {
                    if ((!_pulling || up == _slide.Upright) && HasPage(way)) SlideTo(way, up);
                }
                else if (!up && _chip.OnFile(_finger.Start)) ShowTab(_tab + way);
                break;
        }
        // Whatever was not turned goes back to its place.
        if (!_slide.Easing) _slide.Settle();
        (_caught, _pulling) = (false, false);
    }

    private bool HasPage(int way) => _index / Page + way >= 0 && _index / Page + way < Pages;

    /// <summary>The next page takes this one's place, from where the finger left them.</summary>
    private void SlideTo(int way, bool upright)
    {
        var by = _slide.By;
        TurnPage(way);
        _slide.Bring(by + way * _chip.Span(upright), upright);
    }

    /// <summary>The page goes back to its place at once, and the finger on it does nothing more.</summary>
    private void StandStill()
    {
        _finger.Drop();
        _slide.Rest();
        (_caught, _pulling) = (false, false);
    }

    private ChipSlide? Slid()
    {
        if (!_slide.Away) return null;
        var way = _slide.By > 0 ? -1 : 1;
        var beside = new List<ChipBeside>(2);
        for (var (seen, page) = (MathF.Abs(_slide.By), _index / Page + way); seen > 0 && page >= 0 && page < Pages; seen -= _chip.Span(_slide.Upright), page += way)
            beside.Add(new ChipBeside(Math.Clamp(_home, 0, _bank.BoxCount - 1), SlotsOf(page), [], []));
        return new ChipSlide(_slide.By, _slide.Upright, beside);
    }

    /// <summary>What the finger presses, when lifting there does something.</summary>
    private SKPoint? PressedNow()
    {
        if (_finger.Pressed is not { } at || _caught) return null;
        if (_chip.HitAt(at) is { } hit)
            return hit.Kind == "menu" || hit.Kind.StartsWith("key:", StringComparison.Ordinal) || _menu is null && hit.Kind is "title" or "tab" or "tabs" or "cry" ? at : null;
        return _menu is null && _chip.Page is { } page && page.SlotAt(page.ToArt(at)) is >= 0 and var slot && _index / Page * Page + slot < Count ? at : null;
    }

    /// <summary>A tap picks a Pokémon, and a tap on the picked one opens it in its box.</summary>
    private void TapAt(SKPoint at)
    {
        if (_chip.HitAt(at) is { } hit)
        {
            if (hit.Kind == "menu" && _menu is { } menu)
            {
                menu.Point(hit.Index / 100, hit.Index % 100);
                menu.Close(menu.Current);
                return;
            }
            PadButton? button = hit.Kind switch
            {
                "key:A" => PadButton.A, "key:B" => PadButton.B, "key:X" => PadButton.X, "key:Y" => PadButton.Y,
                "key:LR" when hit.Index < 0 => PadButton.L, "key:L" => PadButton.L, "key:R" or "key:LR" => PadButton.R, "key:+" => PadButton.Start, "key:-" or "key:−" => PadButton.Select, _ => null,
            };
            if (button is { } pressed) { OnPadButton(pressed); return; }
            if (_menu is null)
                switch (hit.Kind)
                {
                    case "title": _ = TypeAsync(); return;
                    case "tab": ShowTab(hit.Index); return;
                    case "tabs": ShowTab(_tab + 1); return;
                    case "cry": PlayCry(); return;
                }
        }
        if (_menu is { } open) { open.Close(); return; }
        if (_chip.Page is not { } page || page.SlotAt(page.ToArt(at)) is not (>= 0 and var slot)) return;
        var index = _index / Page * Page + slot;
        if (index >= Count) return;
        if (index == _index) { Jump(); return; }
        _index = index;
        RequestSummary();
        Repaint();
    }

    private async Task TypeAsync()
    {
        if (!await AskNameAsync()) return;
        _index = 0;
        RefreshView();
    }

    public bool OnPadButton(PadButton button)
    {
        if (TouchMode.On && PadOverTouch(button)) return true;
        var before = (_index, _menu?.Column, _menu?.Row);
        var taken = OnButton(button);
        // Nothing moved: no tick.
        if ((_index, _menu?.Column, _menu?.Row) == before) _router?.Still();
        return taken;
    }

    private bool OnButton(PadButton button)
    {
        if (_menu is { } menu)
        {
            menu.OnPadButton(button);
            Repaint();
            return true;
        }
        switch (button)
        {
            case PadButton.Left: MoveCursor(-1, 0); return true;
            case PadButton.Right: MoveCursor(1, 0); return true;
            case PadButton.Up: MoveCursor(0, -1); return true;
            case PadButton.Down: MoveCursor(0, 1); return true;
            case PadButton.L: TurnPage(-1); return true;
            case PadButton.R: TurnPage(1); return true;
            case PadButton.A: Jump(); return true;
            case PadButton.B: Close(); return true;
            case PadButton.Select: _ = ShowFilterMenuAsync(); return true;
            case PadButton.Y: MarkAllResults(); return true;
            case PadButton.X: ToggleShinyOnly(); return true;
            case PadButton.R3: PlayCry(); return true;
            default: return true; // the search owns the pad while open
        }
    }

    private void Close()
    {
        TouchMode.Changed -= OnStyleChanged;
        _summaryCancel?.Cancel();
        _motion?.Stop();
        StandStill();
        FreeTouch();
        if (_router is not null) _router.Remove(this);
        _host.Remove(_overlay);
        _chip.Free();
        var facts = _facts;
        _ = Task.Run(facts.FlushHeldItemBackfill); // persist held items probed from old entries
        _result.TrySetResult(true);
    }
}
