using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// The National Pokédex, the Origin Dex, the Extended Living Dex and its box planner, on the living
/// dex's own page. National: every species seen or caught in any of your games, ever
/// (<see cref="NationalDexService"/>), so a Charmander that evolved still counts; every game you have
/// is a stamp, lit where it was caught. Origin: a species counts only through a Pokémon obtained in
/// its own generation. Extended: every collectible form, with a switch per category. Boxes: the
/// extended dex laid out in boxes, applied to the Bank as one placement batch after a confirmation,
/// nothing lost. Reads the Bank and every save; only a catch, and "Apply" (slot placements alone),
/// write; leaving a game out of the National Pokédex, after a confirmation, changes that record alone.
/// </summary>
public sealed partial class DexModesPage : DexScreen
{
    private enum Mode { National, Origin, Extended, Boxes }

    /// <summary>The National Pokédex's Y filter, in the order Y walks it.</summary>
    private enum Shown { All, Missing, SeenOnly, Caught }

    private static readonly (Mode Mode, string Name)[] Modes =
        [(Mode.National, "National dex"), (Mode.Origin, "Origin dex"), (Mode.Extended, "Every form"), (Mode.Boxes, "Box planner")];
    private static readonly (DexFormCategories Category, string Label)[] Toggles =
    [
        (DexFormCategories.Regional, "Regional forms"),
        (DexFormCategories.OtherForms, "Other forms"),
        (DexFormCategories.GenderDifferences, "Gender differences"),
        (DexFormCategories.Gigantamax, "Gigantamax"),
        (DexFormCategories.AlcremieSweets, "Alcremie sweets"),
    ];
    private static readonly (DexBoxBreaks Breaks, string Label)[] Breaks =
    [
        (DexBoxBreaks.Continuous, "No gaps"),
        (DexBoxBreaks.KeepSpeciesTogether, "By species"),
        (DexBoxBreaks.Generations, "By region"),
    ];

    private readonly TaskCompletionSource<int?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly IBankService? _bank;
    private readonly (int Pokemon, int Items)? _halls;
    private readonly Dictionary<string, DetectedSave> _saves;
    private List<DexMon> _collection = [];
    private IReadOnlyList<DexSpeciesForms> _catalog = [];
    private OriginDexReport? _origin;
    private ExtendedDexReport? _extended;
    private NationalDexBook _book = new();
    private NationalDexReport? _national;
    // National and Origin: the entry of each species, by its number.
    private Dictionary<int, NationalDexEntry> _nationalOf = [];
    private Dictionary<int, OriginDexEntry> _originOf = [];
    private Shown _shown = Shown.All;
    private bool _collectionLoaded;
    private IReadOnlyList<DexPlannedBox> _layout = [];
    private Mode _mode;
    private DexFormCategories _categories = DexFormCategories.Standard;
    private DexBoxBreaks _breaks = DexBoxBreaks.KeepSpeciesTogether;
    private bool _shiny;
    private bool _missingOnly;
    private int _generation = 1;             // 0 = all
    private int _box;
    private int _found;

    /// <param name="national">Opens on the National Pokédex (only its record is read: quick); else on the Origin dex.</param>
    /// <param name="halls">The Bank's counts when it is over the Bank.</param>
    /// <returns>The Bank's hall asked for; null when it was simply closed.</returns>
    public static async Task<int?> ShowAsync(Grid host, BoxBrowserViewModel viewModel, IGameDataService data, ISpriteService sprites, bool national = false,
        (int Pokemon, int Items)? halls = null)
    {
        var session = IPlatformApplication.Current?.Services.GetService<ISaveSessionService>()?.CurrentSession;
        try
        {
            return await new DexModesPage(host, viewModel, session, data, sprites, national, halls)._result.Task;
        }
        catch (Exception error)
        {
            viewModel.Status = $"Pokédex closed. {ErrorText.Plain(error)}";
            return null;
        }
    }

    private DexModesPage(Grid host, BoxBrowserViewModel viewModel, ISaveEngineSession? session, IGameDataService data, ISpriteService sprites, bool national, (int Pokemon, int Items)? halls)
        : base(host, viewModel, session, data, sprites)
    {
        _mode = national ? Mode.National : Mode.Origin;
        _halls = halls;
        var services = IPlatformApplication.Current?.Services;
        _bank = services?.GetService<IBankService>();
        _saves = services?.GetService<SavePickerViewModel>()?.Saves.GroupBy(save => save.DocumentId).ToDictionary(g => g.Key, g => g.First()) ?? [];

        var loader = national
            ? LoadingOverlay.Show(Host, "Opening the National Pokédex…", "Every species seen or caught in any of your games.")
            : LoadingOverlay.Show(Host, "Reading your collection…");
        _ = Task.Run(async () =>
        {
            try
            {
                var book = await ReadBookAsync();
                // The National Pokédex needs its record alone; the other modes read every save, later if asked.
                var collection = national ? null : await CollectAsync();
                var catalog = national ? [] : DexModeSources.Catalog();
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    loader.Close();
                    // B or Cancel on the loading screen: back to where the player was.
                    if (loader.Cancellation.IsCancellationRequested) { Close(); return; }
                    _book = book;
                    if (collection is not null) (_collection, _catalog, _collectionLoaded) = (collection, catalog, true);
                    Recompute();
                    Loaded = true;
                    Go(Range.First);
                    Router?.Push(this);
                    if (book.Games.Count == 0) ViewModel.Status = "No game read yet: link an emulator folder or open a save.";
                });
            }
            catch (Exception error)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    loader.Close();
                    ViewModel.Status = $"The Pokédex couldn't be opened. {ErrorText.Plain(error)}";
                    Close();
                });
            }
        });
    }

    /// <summary>The National Pokédex as recorded, once the merges already asked for (the Bank's now) are done.</summary>
    private static async Task<NationalDexBook> ReadBookAsync()
    {
        if (IPlatformApplication.Current?.Services.GetService<NationalDexService>() is not { } natdex) return new NationalDexBook();
        natdex.ObserveBank();
        await natdex.WhenIdle();
        return natdex.Store.Read();
    }

    /// <summary>The other modes read every save: done once, behind the loading screen, the first time one is chosen.</summary>
    private async Task EnsureCollectionAsync()
    {
        if (_collectionLoaded) return;
        Router?.Remove(this, stays: true);
        var loader = LoadingOverlay.Show(Host, "Reading your collection…");
        try
        {
            var collection = await Task.Run(CollectAsync);
            _catalog = await Task.Run(DexModeSources.Catalog);
            _collection = collection;
            _collectionLoaded = true;
        }
        catch (Exception error)
        {
            AppLog.Error("dex-modes", "Reading the collection failed", error);
            ViewModel.Status = ErrorText.After("Your collection couldn't be read.", error);
        }
        finally
        {
            loader.Close();
            Router?.Push(this);
        }
    }

    /// <summary>The Bank, the open save (live) and every other save on the shelf.</summary>
    private async Task<List<DexMon>> CollectAsync()
    {
        var services = IPlatformApplication.Current?.Services;
        var list = new List<DexMon>();
        if (_bank is not null) list.AddRange(DexModeSources.FromBank(_bank));
        var current = services?.GetService<ISaveSessionService>()?.Current?.Document;
        if (Session is not null)
            list.AddRange(DexModeSources.FromSession(Session, current?.DocumentId ?? "open", current?.DisplayName ?? "Open save"));

        var picker = services?.GetService<SavePickerViewModel>();
        var access = services?.GetService<ISaveFileAccess>();
        var engine = services?.GetService<ISaveEngine>();
        if (picker is null || access is null || engine is null) return list;
        foreach (var save in picker.Saves)
        {
            if (save.DocumentId == current?.DocumentId) continue;
            try
            {
                var bytes = await access.ReadAsync(save.DocumentId);
                using var other = engine.OpenSession(bytes, save.EngineHint, save.Format);
                list.AddRange(DexModeSources.FromSession(other, save.DocumentId, save.GameLabel));
            }
            catch (Exception)
            {
                // A save that no longer parses must not blank the whole dex; skip it.
            }
        }
        return list;
    }

    // ── What the grid shows ────────────────────────────────────────────────

    private void Recompute()
    {
        var species = Enumerable.Range(1, Math.Min(CollectionDex.MaxSpecies, Data.SpeciesNames.Count - 1))
            .Where(id => Data.SpeciesNames[id].Length > 0).ToList();
        _national = NationalDex.Compute(_book, species);
        _nationalOf = _national.Entries.ToDictionary(e => e.Species);
        if (_collectionLoaded)
        {
            _origin = OriginDex.Compute(_shiny ? _collection.Where(m => m.Shiny) : _collection, species);
            _originOf = _origin.Entries.ToDictionary(e => e.Species);
            _extended = ExtendedDex.Compute(_catalog, _collection, _categories, _shiny);
            _layout = DexBoxPlanner.Layout(_extended.Cells, _breaks);
            LayForms(_extended.Cells);
        }
        _plan = null;
        _box = Math.Clamp(_box, 0, Math.Max(0, _layout.Count - 1));
        Count();
        Repaint();
    }

    // Every form: the entry at each place of the grid (-1: none), and each region's first and last place.
    private readonly List<int> _places = [];
    private readonly Dictionary<int, (int First, int Last)> _regions = [];

    /// <summary>Every region starts a row of its own.</summary>
    private void LayForms(IReadOnlyList<ExtendedDexCell> cells)
    {
        _places.Clear();
        _regions.Clear();
        foreach (var region in Enumerable.Range(0, cells.Count).GroupBy(i => OriginDex.IntroGeneration(cells[i].Slot.Species)))
        {
            while (_places.Count % 10 != 0) _places.Add(-1);
            var first = _places.Count;
            _places.AddRange(region);
            _regions[region.Key] = (first, _places.Count - 1);
        }
    }

    private void Count()
    {
        var (first, last) = Range;
        _found = Found is { } found ? Enumerable.Range(first, Math.Max(0, last - first + 1)).Count(i => At(i) is not null && found(i)) : 0;
    }

    private protected override int Columns => _mode == Mode.Boxes ? 6 : 10;
    private protected override int Rows => _mode == Mode.Boxes ? 5 : 7;

    private protected override (int First, int Last) Range
    {
        get
        {
            if (_mode == Mode.Boxes) return (0, 29);
            var region = _generation == 0 ? (Generation: 0, First: 1, Last: CollectionDex.MaxSpecies) : CollectionDex.GenRanges.Single(r => r.Generation == _generation);
            if (_mode != Mode.Extended) return (region.First, Math.Min(region.Last, Data.SpeciesNames.Count - 1));
            return _generation == 0 ? (0, Math.Max(0, _places.Count - 1)) : _regions.GetValueOrDefault(_generation);
        }
    }

    private ExtendedDexCell? FormAt(int place)
    {
        if (_extended is null) return null;
        if (_mode == Mode.Extended) return (uint)place < (uint)_places.Count && _places[place] >= 0 ? _extended.Cells[_places[place]] : null;
        return _mode == Mode.Boxes && _box < _layout.Count && (uint)place < (uint)_layout[_box].Cells.Count && _layout[_box].Cells[place] is { } at ? _extended.Cells[at] : null;
    }

    private protected override DexCell? At(int place)
    {
        switch (_mode)
        {
            case Mode.National:
                return _nationalOf.GetValueOrDefault(place) is not { } n ? null
                    : new DexCell(new SpriteLook(place, 0, false), n.State switch { NationalDexState.Caught => DexState.Owned, NationalDexState.Seen => DexState.Seen, _ => DexState.Missing });
            case Mode.Origin:
                return _originOf.GetValueOrDefault(place) is not { } o ? null
                    : new DexCell(new SpriteLook(place, 0, false), o.Owned ? DexState.Owned : o.OnlyElsewhere ? DexState.Seen : DexState.Missing, !_shiny && o.ShinyOwned);
            default:
                return FormAt(place) is not { } cell ? null
                    : new DexCell(LookOf(cell, false), cell.Owned ? DexState.Owned : DexState.Missing, !_shiny && cell.Filled?.Shiny == true);
        }
    }

    private static SpriteLook LookOf(ExtendedDexCell cell, bool shiny) => new(cell.Slot.Species, cell.Slot.Form, shiny, new SpriteTraits(
        Female: cell.Slot.Variant == DexSlotVariant.Female, FormArgument: cell.Slot.Sweet, Gigantamax: cell.Slot.Variant == DexSlotVariant.Gigantamax));

    private protected override Func<int, bool>? Found => _mode switch
    {
        Mode.National when _shown != Shown.All => place => _nationalOf.GetValueOrDefault(place)?.State == _shown switch
        {
            Shown.Missing => NationalDexState.Missing, Shown.SeenOnly => NationalDexState.Seen, _ => NationalDexState.Caught,
        },
        Mode.Origin when _missingOnly => place => _originOf.GetValueOrDefault(place) is { Owned: false },
        Mode.Extended when _missingOnly => place => FormAt(place) is { Owned: false },
        _ => null,
    };

    private protected override (int Species, int Form)? Here => _mode is Mode.National or Mode.Origin
        ? At(Cursor) is null ? null : (Cursor, 0)
        : FormAt(Cursor) is { } cell ? (cell.Slot.Species, cell.Slot.Form) : null;

    private protected override bool AnyForm => _mode is Mode.National or Mode.Origin;
    private protected override string BackWord => "Pokédex";

    private protected override bool Has(int species) => _mode switch
    {
        Mode.National => _nationalOf.GetValueOrDefault(species) is { State: not NationalDexState.Missing },
        Mode.Origin => _originOf.GetValueOrDefault(species) is { } o && (o.Owned || o.OnlyElsewhere),
        _ => _extended?.Cells.Any(cell => cell.Slot.Species == species && cell.Owned) == true,
    };

    // ── What it says ───────────────────────────────────────────────────────

    private protected override DexPageScene Compose()
    {
        var here = Here;
        var scene = new DexPageScene
        {
            At = At,
            Numbered = _mode is Mode.National or Mode.Origin,
            RowHead = _mode == Mode.Extended ? row => row * 10 <= Range.Last && FormAt(row * 10) is { } first ? $"{first.Slot.Species}" : "" : null,
            Title = Modes.First(m => m.Mode == _mode).Name,
            Halls = _halls,
            Tabs = [],
            Legs = [],
            Keys = here is null ? [("B", "Living dex")] : [("A", "How to get"), ("B", "Living dex")],
            Number = here?.Species ?? 0,
            Name = here is { } h ? SpeciesName(h.Species) : "",
            Types = here is { } t ? TypesOf(t.Species, t.Form) : [],
        };
        // Behind the loading screen there is only the page.
        if (_national is null) return scene with { Tabs = TabsOf(_ => (0, 0), ""), Tab = _generation };
        return _mode switch { Mode.National => National(scene), Mode.Origin => Origin(scene), Mode.Extended => EveryForm(scene), _ => Boxes(scene) };
    }

    private IReadOnlyList<DexTab> TabsOf(Func<int, (int Owned, int Total)> tally, string left) => [.. Enumerable.Range(0, Romans.Length).Select(gen =>
    {
        var (owned, total) = tally(gen);
        var word = gen != _generation ? "" : Found is null ? $"{owned} / {total}" : $"{_found} {left}";
        return new DexTab(Romans[gen], Regions[gen], word, total == 0 ? 0 : (float)owned / total, total > 0 && owned == total);
    })];

    private DexPageScene National(DexPageScene scene)
    {
        var report = _national!;
        var tabs = TabsOf(gen => gen == 0 ? (report.Caught, report.Total) : report.Segments.FirstOrDefault(s => s.Generation == gen) is { } s ? (s.Caught, s.Total) : (0, 0),
            _shown switch { Shown.SeenOnly => "only seen", Shown.Caught => "caught", _ => "missing" });
        scene = scene with
        {
            Tabs = tabs, Tab = _generation,
            Legs = [new("key:-", $"Show {Label(_shown).ToLowerInvariant()}"), new("key:X", "National dex"), new("key:+", "Games")],
            Leg = Choosing ? 1 : _shown != Shown.All ? 0 : -1,
        };
        if (_nationalOf.GetValueOrDefault(Cursor) is not { } n) return scene;
        var (caught, seen) = (n.Sightings.Count(s => s.Caught && !s.Game.IsBank), n.Sightings.Count(s => !s.Caught && !s.Game.IsBank));
        static string Games(int count) => count == 1 ? "1 game" : $"{count} games";
        var notes = new List<string>();
        if (n.FirstSeen is { } first && n.FirstCaught?.Game != first.Game) notes.Add($"First seen in {Called(first.Game)}, {When(first.At)}");
        if (n.FirstCaught is { } had) notes.Add($"First caught in {Called(had.Game)}, {When(had.At)}");
        if (n.Forms.Count > 0) notes.Add(n.Forms.Count == 1 ? "And 1 other form of it" : $"And {n.Forms.Count} other forms of it");
        return scene with
        {
            Mons = [(new SpriteLook(n.Species, 0, false), n.State != NationalDexState.Missing)],
            StampHead = caught > 0 ? seen > 0 ? $"Caught in {Games(caught)}, seen in {seen}" : $"Caught in {Games(caught)}"
                : n.State == NationalDexState.Caught ? "Held in the Bank" : seen > 0 ? $"Seen in {Games(seen)}, never caught" : "Not seen in any game yet",
            // The games it was in come first, so a long shelf never hides them.
            Stamps = [.. _book.Games.Select(game => (Game: game, Sighting: n.Sightings.FirstOrDefault(s => s.Game == game)))
                .OrderBy(g => _book.Games.Count <= 20 ? 0 : g.Sighting is null ? 2 : g.Sighting.Caught ? 0 : 1).ThenBy(g => g.Game.IsBank).ThenBy(g => g.Game.Generation).ThenBy(g => g.Game.Label, StringComparer.OrdinalIgnoreCase)
                .Select(g => new DexStamp(g.Game.Id, g.Game.IsBank ? null : AutopilotArt.Game(Called(g.Game), PictureReady),
                    g.Sighting is null ? DexState.Missing : g.Sighting.Caught ? DexState.Owned : DexState.Seen, g.Game.IsBank ? "box" : "game"))],
            Notes = notes,
        };
    }

    private DexPageScene Origin(DexPageScene scene)
    {
        var report = _origin!;
        scene = scene with
        {
            Tabs = TabsOf(gen => gen == 0 ? (report.Native, report.Total) : report.Segments.FirstOrDefault(s => s.Generation == gen) is { } s ? (s.Native, s.Total) : (0, 0), "missing"),
            Tab = _generation,
            Legs = [new("key:-", "Show"), new("key:X", "Origin dex")],
            Leg = Choosing ? _picking ? 0 : 1 : _missingOnly || _shiny ? 0 : -1,
        };
        if (_originOf.GetValueOrDefault(Cursor) is not { } o) return scene;
        var own = o.Native.Count > 0 ? o.Native[0] : null;
        var other = o.Elsewhere.Count > 0 ? o.Elsewhere[0] : null;
        var more = o.Native.Count + o.Elsewhere.Count - (own is null ? 0 : 1) - (other is null ? 0 : 1);
        var from = (own ?? other)?.OriginGame is { Length: > 0 } game ? $"Caught in {LivingDexAutopilot.CartridgeName(game)}" : null;
        return scene with
        {
            Under = $"Only Gen {Romans[o.Generation]} games count",
            Mons = [(new SpriteLook(o.Species, 0, _shiny), own is not null || other is not null)],
            Homes = [HomeOf($"Gen {Romans[o.Generation]}", own), HomeOf("Later", other, "None")],
            Notes = [.. new[] { from, more == 1 ? "And 1 more" : more > 1 ? $"And {more} more" : null }.OfType<string>()],
        };
    }

    private DexPageScene EveryForm(DexPageScene scene)
    {
        var report = _extended!;
        var regions = report.ByGeneration();
        scene = scene with
        {
            Tabs = TabsOf(gen => gen == 0 ? (report.Owned, report.Total) : regions.FirstOrDefault(s => s.Generation == gen) is var s ? (s.Owned, s.Total) : (0, 0), "missing"),
            Tab = _generation,
            Legs = [new("key:-", "Show"), new("key:X", "Every form")],
            Leg = Choosing ? _picking ? 0 : 1 : _missingOnly || _shiny ? 0 : -1,
        };
        return FormAt(Cursor) is { } cell ? Form(scene, cell) with { Notes = [.. new[] { $"{report.Owned} of {report.Total} in all", _shiny ? "Shiny ones only" : cell.Category == DexFormCategories.None ? null : CategoryName(cell.Category) }.OfType<string>()] } : scene;
    }

    private DexPageScene Form(DexPageScene scene, ExtendedDexCell cell) => scene with
    {
        Under = cell.Label.Length > 0 ? cell.Label : cell.Slot.Form > 0 ? LivingDexCatalogBuilder.FormName(cell.Slot.Species, cell.Slot.Form) : "",
        Mons = [(LookOf(cell, _shiny), cell.Owned)],
        Homes = [HomeOf("", cell.Filled)],
    };

    private DexPageScene Boxes(DexPageScene scene)
    {
        var box = _box < _layout.Count ? _layout[_box] : null;
        var here = FormAt(Cursor);
        // Planned once per layout, not on every repaint: it copies and sorts the whole Bank.
        var plan = _bank is null || _extended is null || _layout.Count == 0 ? null : _plan ??= BankPlan();
        scene = scene with
        {
            Tabs = [new DexTab("", box?.Title ?? "Box planner", $"{_box + 1} / {_layout.Count}", 0, false)],
            Legs = [new("key:-", "Boxes"), new("key:X", "Box planner"), new("key:+", "Apply")],
            Leg = Choosing ? _picking ? 0 : 1 : -1,
            Notes = plan is null ? [] :
            [
                $"{plan.Placed} go into {(_layout.Count == 1 ? "1 box" : $"{_layout.Count} boxes")} from box {plan.StartBox + 1:00}",
                plan.Displaced == 0 ? "Nothing there has to move" : $"{plan.Displaced} there move to box {plan.StartBox + plan.Boxes + 1:00} on",
                "Locked boxes are never touched",
            ],
        };
        return here is { } cell ? Form(scene, cell) : scene with { Empty = "Stays empty" };
    }

    private DexHome HomeOf(string label, DexMon? mon, string none = "Missing")
    {
        if (mon is null) return none == "Missing" ? new DexHome(label, null) : new DexHome(label, null, Without: none);
        var where = mon.Where;
        if (where.IsBank) return new DexHome(label, BankBoxDecor.Label(where.Box));
        var save = _saves.GetValueOrDefault(where.SourceId);
        var game = save is null ? "This game" : LivingDexAutopilot.CartridgeName(save.GameLabel);
        return new DexHome(label, $"{game} {(where.Box < 0 ? "party" : $"box {where.Box + 1}")}", save is null ? null : AutopilotArt.Save(save, PictureReady), "game");
    }

    private static string Called(NationalDexGame game) => game.IsBank ? "the Bank" : game.Label.Length > 0 ? LivingDexAutopilot.CartridgeName(game.Label) : "a game";

    private static string Label(Shown shown) => shown switch
    {
        Shown.Missing => "Missing",
        Shown.SeenOnly => "Seen only",
        Shown.Caught => "Caught",
        _ => "All",
    };

    private static string CategoryName(DexFormCategories category) => category switch
    {
        DexFormCategories.Regional => "Regional form",
        DexFormCategories.OtherForms => "Form",
        DexFormCategories.GenderDifferences => "Female look",
        DexFormCategories.Gigantamax => "Gigantamax-capable",
        DexFormCategories.AlcremieSweets => "Alcremie sweet",
        _ => "Base entry",
    };

    private DexBankArrangement? _plan;

    private DexBankArrangement BankPlan()
    {
        var all = _bank!.GetAll();
        var locked = _bank.LockedBoxes;
        var start = DexBoxPlanner.FirstFreeStretch(all, _bank.BoxCount, locked, _layout.Count);
        return DexBoxPlanner.PlanBank(_extended!.Cells, _layout, all, start, locked);
    }

    // ── Going about ────────────────────────────────────────────────────────

    /// <summary>L and R: a region, or a box of the plan.</summary>
    private protected override void Turn(int delta)
    {
        if (_mode != Mode.Boxes) { Tab((_generation + delta + Romans.Length) % Romans.Length); return; }
        if (_layout.Count == 0) return;
        _box = (_box + delta + _layout.Count) % _layout.Count;
        Announce();
    }

    private protected override void Tab(int index)
    {
        if (_mode == Mode.Boxes) return;
        _generation = Math.Clamp(index, 0, Romans.Length - 1);
        ToFirst();
    }

    private void ToFirst()
    {
        Count();
        var (first, last) = Range;
        Go(Found is { } found ? Enumerable.Range(first, Math.Max(1, last - first + 1)).FirstOrDefault(found, first) : first);
    }

    /// <summary>Off a region's end is the next region; off a box's, the next box.</summary>
    private protected override bool Beyond(int direction, int column)
    {
        if (_mode == Mode.Boxes)
        {
            if (_box + direction < 0 || _box + direction >= _layout.Count) return false;
            _box += direction;
            Go(column < 0 ? direction > 0 ? 0 : 29 : direction > 0 ? column : 24 + column);
            return true;
        }
        if (_generation == 0 || _generation + direction is < 1 or > 9) return false;
        _generation += direction;
        Count();
        var (first, last) = Range;
        var end = direction > 0 ? first : last;
        Go(column < 0 ? end : Math.Clamp(end / 10 * 10 + column, first, last));
        return true;
    }

    private protected override void GoToSpecies(int species)
    {
        if (_mode == Mode.Boxes)
        {
            for (var box = 0; box < _layout.Count; box++)
                for (var i = 0; i < _layout[box].Cells.Count; i++)
                    if (_layout[box].Cells[i] is { } at && _extended!.Cells[at].Slot.Species == species) { _box = box; Go(i); return; }
            return;
        }
        if (_generation != 0) _generation = OriginDex.IntroGeneration(species);
        Count();
        if (_mode != Mode.Extended) { Go(species); return; }
        for (var i = 0; i < _places.Count; i++)
            if (_places[i] >= 0 && _extended!.Cells[_places[i]].Slot.Species == species) { Go(i); return; }
    }

    private protected override void Press(PadButton button)
    {
        switch (button)
        {
            case PadButton.A: ShowHunt(); break;
            case PadButton.B: Close(); break;
            case PadButton.X: _picking = false; ShowChoices(ModeChoices(), Array.FindIndex(Modes, m => m.Mode == _mode)); break;
            case PadButton.Select when TouchMode.On && _mode == Mode.National: _picking = true; ShowChoices(ShownChoices(), (int)_shown); break;
            case PadButton.Select when _mode == Mode.National: _shown = (Shown)(((int)_shown + 1) % 4); Refind(); break;
            case PadButton.Select: _picking = true; ShowChoices(ShowChoicesHere()); break;
            case PadButton.Start when _mode == Mode.National: _ = ShowGamesAsync(); break;
            case PadButton.Start when _mode == Mode.Boxes: _ = ApplyAsync(); break;
        }
    }

    /// <summary>What stays lit is another: the cursor goes to the nearest of it.</summary>
    private void Refind()
    {
        Count();
        var (first, last) = Range;
        if (Found is { } found && !found(Cursor) && _found > 0)
            Go(Enumerable.Range(first, last - first + 1).Where(found).OrderBy(i => Math.Abs(i - Cursor)).First());
        else Repaint();
    }

    /// <summary>The list of what to show is open, not the dexes'.</summary>
    private bool _picking;

    private IReadOnlyList<DexChoice> ModeChoices()
    {
        string? Counted(Mode mode) => mode switch
        {
            Mode.National when _national is { } n => $"{n.Caught}",
            Mode.Origin when _origin is { } o => $"{o.Native}",
            Mode.Extended when _extended is { } e => $"{e.Owned}",
            Mode.Boxes when _layout.Count > 0 => _layout.Count == 1 ? "1 box" : $"{_layout.Count} boxes",
            _ => null,
        };
        return [.. Modes.Select(m => new DexChoice($"mode:{(int)m.Mode}", m.Name, Counted(m.Mode)))];
    }

    /// <summary>What − offers in the dex on screen: what it lights, and what it counts.</summary>
    private IReadOnlyList<DexChoice> ShowChoicesHere()
    {
        var list = new List<DexChoice>();
        if (_mode == Mode.Boxes) list.Add(new("breaks", "New box", Breaks.First(b => b.Breaks == _breaks).Label));
        else list.Add(new("missing", "Missing only", _missingOnly ? "On" : "Off"));
        list.Add(new("shiny", "Shiny ones only", _shiny ? "On" : "Off"));
        if (_mode == Mode.Extended) list.AddRange(FormChoices());
        if (TouchMode.On) return TouchChoices(list);
        return list;
    }

    private IReadOnlyList<DexChoice> FormChoices() => [.. Toggles.Select(t =>
    {
        var (owned, total) = _extended!.Tally(t.Category);
        return new DexChoice(((int)t.Category).ToString(System.Globalization.CultureInfo.InvariantCulture), t.Label, _categories.HasFlag(t.Category) ? $"{owned} / {total}" : "Off");
    })];

    private protected override void Chosen(DexChoice choice)
    {
        if (choice.Id.StartsWith("mode:", StringComparison.Ordinal))
        {
            ShowChoices(null);
            _ = SetModeAsync((Mode)int.Parse(choice.Id[5..], System.Globalization.CultureInfo.InvariantCulture));
            return;
        }
        if (TakeShown(choice) || TakeBreaks(choice)) return;
        var species = Here?.Species;
        if (choice.Id == "missing") _missingOnly = !_missingOnly;
        else if (choice.Id == "breaks") _breaks = Breaks[(Array.FindIndex(Breaks, b => b.Breaks == _breaks) + 1) % Breaks.Length].Breaks;
        else if (choice.Id == "shiny") _shiny = !_shiny;
        else _categories ^= (DexFormCategories)int.Parse(choice.Id, System.Globalization.CultureInfo.InvariantCulture);
        Recompute();
        if (species is { } id) GoToSpecies(id);
        if (choice.Id == "missing") Refind();
        else if (choice.Id == "breaks") Announce();
        var choices = _picking ? ShowChoicesHere() : ModeChoices();
        ShowChoices(choices, choices.ToList().FindIndex(c => c.Id == choice.Id));
    }

    private async Task SetModeAsync(Mode mode)
    {
        if (mode == _mode) return;
        var species = Here?.Species;
        if (mode != Mode.National && !_collectionLoaded)
        {
            await EnsureCollectionAsync();
            if (!_collectionLoaded) return;
        }
        _mode = mode;
        Recompute();
        if (species is { } id) GoToSpecies(id);
        else ToFirst();
    }

    private protected override async Task RecountAsync()
    {
        // Every save on the shelf is read again: off the UI thread, behind the loading screen.
        var loader = LoadingOverlay.Show(Host, "Reading your collection…");
        try
        {
            if (_collectionLoaded) _collection = await Task.Run(CollectAsync);
            _book = await Task.Run(ReadBookAsync);
        }
        catch (Exception error)
        {
            AppLog.Error("dex-modes", "Reading the collection again failed", error);
            ViewModel.Status = $"The counts were not refreshed. {ErrorText.Plain(error)}";
        }
        finally { loader.Close(); }
        Recompute();
    }

    /// <summary>One placement batch, confirmed first. Every Pokémon keeps exactly one slot.</summary>
    private async Task ApplyAsync()
    {
        if (_bank is null || _extended is null || _layout.Count == 0) return;
        var plan = BankPlan();
        if (plan.Refusal is { } refusal) { ViewModel.Status = refusal; return; }
        if (plan.Placements.Count == 0) { ViewModel.Status = "No Bank Pokémon fills this plan: nothing to move."; return; }
        Router?.Remove(this, stays: true);
        string? choice;
        try
        {
            choice = await PadMenu.ShowAsync(Host, "Arrange the Bank?",
                $"{plan.Placed} Pokémon go into boxes {plan.StartBox + 1:00}-{plan.StartBox + plan.Boxes:00}"
                + (plan.Displaced > 0 ? $"; {plan.Displaced} already there move after them." : "."),
                "Arrange", "Cancel");
        }
        finally { Router?.Push(this); }
        if (choice != "Arrange") return;
        try
        {
            while (_bank.BoxCount <= plan.Placements.Max(p => p.Box)) _bank.AddBox();
            var moved = _bank.Place(plan.Placements);
            ViewModel.Status = $"{moved} Pokémon moved · the plan starts at Bank box {plan.StartBox + 1:00}.";
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException)
        {
            ViewModel.Status = $"Not arranged. {ErrorText.Plain(error)}";
        }
        await RecountAsync();
    }

    private static string When(DateTimeOffset at) => at.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The games this dex is made of, each with what it brought; one can be left out (after a
    /// confirmation: its sightings are forgotten and it is not read again) or counted again.
    /// </summary>
    private async Task ShowGamesAsync()
    {
        if (IPlatformApplication.Current?.Services.GetService<NationalDexService>() is not { } natdex) return;
        Router?.Remove(this, stays: true);
        try
        {
            var games = _book.Games.OrderBy(g => g.IsBank ? 1 : 0).ThenBy(g => g.Generation).ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase).ToList();
            var options = games.Select(g =>
            {
                var (seen, caught) = NationalDex.Tally(g);
                return new PadOption(NationalDex.Describe(g), Detail: g.IsBank
                    ? $"{caught} species ever held in the Bank"
                    : $"Gen {Romans[Math.Clamp(g.Generation, 0, 9)]} · {seen} seen · {caught} caught");
            }).ToList();
            var leftOut = _book.Excluded.Count;
            if (leftOut > 0) options.Add(new PadOption("Count left-out games again", Detail: $"{leftOut} left out."));
            options.Add(new PadOption("Start over…", Detail: "It fills again at the next scan."));
            var choice = await PadMenu.ShowAsync(Host, "Your games in this dex",
                games.Count == 0 ? "No game read yet: link an emulator folder or open a save." : "Choose one to leave it out.", [.. options]);
            if (choice is null) return;
            if (choice == "Count left-out games again")
            {
                natdex.Store.Update(book => book.Excluded.ToList().Aggregate(false, (changed, id) => NationalDex.Include(book, id) | changed));
                // Read again at once from what the last scan already knows of the shelf.
                if (IPlatformApplication.Current?.Services.GetService<SavePickerViewModel>() is { } picker) natdex.ObserveScan([.. picker.Saves]);
                await natdex.WhenIdle();
                ViewModel.Status = "Left-out games count again.";
            }
            else if (choice == "Start over…")
            {
                if (!await PadMenu.ConfirmAsync(Host, "Start the National Pokédex over?",
                    "What every game saw is forgotten, then read again at the next scan. Dates of first sightings are lost.", "Start over")) return;
                natdex.Store.Update(book => { var had = book.Games.Count > 0 || book.Excluded.Count > 0; book.Games.Clear(); book.Excluded.Clear(); return had; });
                ViewModel.Status = "It fills again at the next scan.";
            }
            else if (games.FirstOrDefault(g => NationalDex.Describe(g) == choice) is { } game)
            {
                if (!await PadMenu.ConfirmAsync(Host, $"Leave {NationalDex.Describe(game)} out?",
                    "What this game saw and caught no longer counts here.", "Leave out")) return;
                natdex.Store.Update(book => NationalDex.Exclude(book, game.Id));
                ViewModel.Status = $"{NationalDex.Describe(game)} is left out.";
            }
            _book = natdex.Store.Read();
            Recompute();
        }
        finally { Router?.Push(this); }
    }

    /// <summary>"Living dex" is where B goes; the others close it all.</summary>
    private protected override void Hall(int index) => Close(index == 2 ? null : index);

    private void Close(int? hall = null)
    {
        TearDown();
        _result.TrySetResult(hall);
    }
}
