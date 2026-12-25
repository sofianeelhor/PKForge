using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// The living dex: every species of the national dex, counted from what your collection actually
/// holds (the Bank, the open save and every other save on the shelf), not from dex flags. One
/// region at a time on a grid of tens; beside it the normal one and the shiny one, and where each
/// lives. A says how to get the one under the cursor, X what the grid shows, − opens the National
/// Pokédex, + the plan that fills it. Read-only: only a catch writes, in the open save.
/// </summary>
public sealed partial class CollectionDexPage : DexScreen
{
    /// <summary>Where one Pokémon of yours lives.</summary>
    private sealed record Place(string Text, DetectedSave? Save);

    private readonly TaskCompletionSource<int?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly (int Pokemon, int Items)? _halls;
    // Cells are keys: species in the low 16 bits, form above (form 0 = the species itself).
    private readonly HashSet<int> _owned = [];
    private readonly HashSet<int> _shiny = [];
    private readonly HashSet<int> _ownedForms = [];
    private readonly HashSet<int> _shinyForms = [];
    // Where one lives, normal and shiny apart: by species, and by species and form.
    private readonly Dictionary<(int Key, bool Shiny), Place> _whereSpecies = [];
    private readonly Dictionary<(int Key, bool Shiny), Place> _whereForm = [];
    private readonly List<int> _allIds = [];
    private readonly List<int> _formIds = [];
    private Func<int, int, bool>? _storableHere;
    // Every place of the grid, in order; a species' place is its number, a form's its rank.
    private List<int> _cells = [];
    private List<int?> _scopes = [null];
    private Dictionary<int, (int Owned, int Shiny, int Total)> _tallies = [];
    private bool _shinyDex, _formsDex, _missingOnly, _thisGame;
    private string _query = "";
    private int _found;
    private (int Key, string Game, int Ways)? _atHome;
    private int _asked;

    // The dex opens where it was left.
    private static int? _lastScope = 1;
    private static int _lastSpecies = 1;
    private int? _scope = _lastScope;

    /// <param name="halls">The Bank's counts when it opens from there: its halls stay in reach.</param>
    /// <returns>The hall asked for (0 the Pokémon, 1 the items); null when it was simply closed.</returns>
    public static async Task<int?> ShowAsync(Grid host, BoxBrowserViewModel viewModel, IGameDataService data, ISpriteService sprites, (int Pokemon, int Items)? halls = null)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services is null) return null;
        var session = services.GetService<ISaveSessionService>()?.CurrentSession;
        try
        {
            return await new CollectionDexPage(host, viewModel, session, data, sprites, halls)._result.Task;
        }
        catch (Exception error)
        {
            viewModel.Status = $"Living dex closed. {ErrorText.Plain(error)}";
            return null;
        }
    }

    private CollectionDexPage(Grid host, BoxBrowserViewModel viewModel, ISaveEngineSession? session,
        IGameDataService data, ISpriteService sprites, (int Pokemon, int Items)? halls) : base(host, viewModel, session, data, sprites)
    {
        _halls = halls;
        var loader = LoadingOverlay.Show(Host, "Counting your collection…",
            "Reading the Bank and every game on your shelf.");
        _ = Task.Run(async () =>
        {
            var collection = await CollectAsync(Session);
            var catalog = LivingDexCatalogBuilder.Build();
            var storable = Session is null ? null : LivingDexCatalogBuilder.StorableIn(Session);

            MainThread.BeginInvokeOnMainThread(() =>
            {
                loader.Close();
                if (loader.Cancellation.IsCancellationRequested) { Close(null); return; }
                _allIds.AddRange(Enumerable.Range(1, Math.Min(CollectionDex.MaxSpecies, Data.SpeciesNames.Count - 1))
                    .Where(id => Data.SpeciesNames[id].Length > 0));
                _formIds.AddRange(_allIds.Where(id => catalog.Forms.ContainsKey(id))
                    .SelectMany(id => catalog.FormsOf(id).Select(form => Key(id, form))));
                _storableHere = storable;
                Apply(collection);
                Fill();
                GoToSpecies(_lastSpecies);
                Loaded = true;
                Announce();
                Router?.Push(this);
            });
        });
    }

    /// <summary>Gathers every mon the collection actually holds, with where it lives: bank entries,
    /// the open save (live, including unsaved generated/imported mons), and every other save on
    /// the shelf. Dex flags are ignored by design — a caught-then-released species is not
    /// something you can rebuild a living dex from.</summary>
    private static async Task<List<(int Species, int Form, bool Shiny, Place Where)>> CollectAsync(ISaveEngineSession? open)
    {
        var collection = new List<(int Species, int Form, bool Shiny, Place Where)>();
        var services = IPlatformApplication.Current?.Services;
        var bank = services?.GetService<IBankService>();
        if (bank is not null)
            foreach (var entry in bank.GetAll())
                if (entry.Info.Species > 0) collection.Add((entry.Info.Species, entry.Info.Form, entry.Info.Shiny, new Place(BankBox(entry.Box), null)));

        var picker = services?.GetService<ViewModels.SavePickerViewModel>();
        var openId = services?.GetService<ISaveSessionService>()?.Current?.Document.DocumentId;
        // One place object a box: a shelf of full games is a lot of Pokémon.
        static Func<SlotSummary, Place> In(DetectedSave? save)
        {
            var game = save is null ? "This game" : LivingDexAutopilot.CartridgeName(save.GameLabel);
            var boxes = new Dictionary<int, Place>();
            return slot => boxes.TryGetValue(slot.Box, out var place) ? place
                : boxes[slot.Box] = new Place($"{game} {(slot.Box < 0 ? "party" : $"box {slot.Box + 1}")}", save);
        }
        if (open is not null)
        {
            var where = In(picker?.Saves.FirstOrDefault(save => save.DocumentId == openId));
            foreach (var slot in open.Snapshot.Slots)
                if (slot.Species is > 0 && !slot.IsEgg) collection.Add((slot.Species.Value, slot.Form, slot.IsShiny, where(slot)));
        }

        // The other games on the shelf: mons still living in their cartridges count
        // toward the national tracker even though they were never deposited.
        var access = services?.GetService<ISaveFileAccess>();
        var engine = services?.GetService<ISaveEngine>();
        if (picker is not null && access is not null && engine is not null)
            foreach (var save in picker.Saves)
            {
                if (save.DocumentId == openId) continue;
                try
                {
                    var bytes = await access.ReadAsync(save.DocumentId);
                    using var session = engine.OpenSession(bytes, save.EngineHint, save.Format);
                    var where = In(save);
                    foreach (var slot in session.Snapshot.Slots)
                        if (slot.Species is > 0 && !slot.IsEgg) collection.Add((slot.Species.Value, slot.Form, slot.IsShiny, where(slot)));
                }
                catch (Exception)
                {
                    // A save that no longer parses (revoked grant, mid-write file)
                    // must not blank the whole tracker; skip it.
                }
            }
        return collection;
    }

    /// <summary>A Bank box by its own name.</summary>
    private static string BankBox(int box)
    {
        var label = BankBoxDecor.Label(box);
        return label;
    }

    private void Apply(List<(int Species, int Form, bool Shiny, Place Where)> collection)
    {
        _owned.Clear();
        _shiny.Clear();
        _ownedForms.Clear();
        _shinyForms.Clear();
        _whereSpecies.Clear();
        _whereForm.Clear();
        // The first place found wins: the Bank, then the open game, then the shelf.
        foreach (var (species, form, shiny, where) in collection)
        {
            if (species < 1 || species >= Data.SpeciesNames.Count || Data.SpeciesNames[species].Length == 0) continue;
            _owned.Add(species);
            _ownedForms.Add(Key(species, form));
            _whereSpecies.TryAdd((species, shiny), where);
            _whereForm.TryAdd((Key(species, form), shiny), where);
            if (shiny)
            {
                _shiny.Add(species);
                _shinyForms.Add(Key(species, form));
            }
        }
    }

    private static int Key(int species, int form) => species | (form << 16);
    private static int SpeciesOf(int key) => key & 0xFFFF;
    private static int FormOf(int key) => key >> 16;

    // ── What the grid shows ────────────────────────────────────────────────

    private bool Has(int key, bool shiny) => _formsDex
        ? (shiny ? _shinyForms : _ownedForms).Contains(key)
        : (shiny ? _shiny : _owned).Contains(SpeciesOf(key));

    private bool IsOwned(int key) => Has(key, _shinyDex);

    /// <summary>The Pokémon at a place of the grid; null where there is none.</summary>
    private int? KeyAt(int place) => (uint)place < (uint)_cells.Count && _cells[place] > 0 ? _cells[place] : null;

    private int? Current => KeyAt(Cursor);

    /// <summary>Lays the places out and counts every region: the view, the game or the collection changed.</summary>
    private void Fill()
    {
        var cap = _thisGame ? Session?.MaxSpeciesId ?? CollectionDex.MaxSpecies : CollectionDex.MaxSpecies;
        if (_formsDex)
        {
            // Every region starts a row of its own.
            _cells = [];
            foreach (var region in _formIds.Where(key => !_thisGame || SpeciesOf(key) <= cap && _storableHere?.Invoke(SpeciesOf(key), FormOf(key)) != false)
                .GroupBy(key => OriginDex.IntroGeneration(SpeciesOf(key))))
            {
                while (_cells.Count % 10 != 0) _cells.Add(0);
                _cells.AddRange(region);
            }
        }
        else
        {
            _cells = [.. Enumerable.Repeat(0, Math.Min(cap, Math.Max(1, _allIds.LastOrDefault())) + 1)];
            foreach (var id in _allIds.Where(id => id < _cells.Count)) _cells[id] = id;
        }
        _tallies = _cells.Where(key => key > 0).GroupBy(key => OriginDex.IntroGeneration(SpeciesOf(key)))
            .ToDictionary(g => g.Key, g => (g.Count(key => Has(key, false)), g.Count(key => Has(key, true)), g.Count()));
        _scopes = [null, .. _tallies.Keys.Order().Select(gen => (int?)gen)];
        if (!_scopes.Contains(_scope)) _scope = null;
        Count();
    }

    /// <summary>How many answer the search, or are missing.</summary>
    private void Count()
    {
        var (first, last) = Range;
        _found = Found is { } found ? Enumerable.Range(first, last - first + 1).Count(i => KeyAt(i) is not null && found(i)) : 0;
    }

    private (int Owned, int Shiny, int Total) Tally(int? scope) => scope is { } gen
        ? _tallies.GetValueOrDefault(gen)
        : (_tallies.Values.Sum(t => t.Owned), _tallies.Values.Sum(t => t.Shiny), _tallies.Values.Sum(t => t.Total));

    private protected override (int First, int Last) Range
    {
        get
        {
            var first = _formsDex ? 0 : 1;
            if (_scope is not { } gen) return (first, Math.Max(first, _cells.Count - 1));
            var range = CollectionDex.GenRanges.Single(r => r.Generation == gen);
            if (!_formsDex) return (range.First, Math.Max(range.First, Math.Min(range.Last, _cells.Count - 1)));
            var from = _cells.FindIndex(key => SpeciesOf(key) >= range.First);
            return (Math.Max(0, from), Math.Max(0, _cells.FindLastIndex(key => key > 0 && SpeciesOf(key) <= range.Last)));
        }
    }

    private protected override DexCell? At(int place) => KeyAt(place) is { } key
        ? new DexCell(new SpriteLook(SpeciesOf(key), FormOf(key), false), IsOwned(key) ? DexState.Owned : DexState.Missing, !_shinyDex && Has(key, true))
        : null;

    private protected override Func<int, bool>? Found => _query.Length == 0 && !_missingOnly ? null
        : place => KeyAt(place) is { } key && (!_missingOnly || !IsOwned(key)) && Matches(key);

    /// <summary>A name, or a form's name.</summary>
    private bool Matches(int key) => _query.Length == 0 || NameOf(SpeciesOf(key), _formsDex ? FormOf(key) : 0).Contains(_query, StringComparison.OrdinalIgnoreCase);

    private protected override (int Species, int Form)? Here => Current is { } key ? (SpeciesOf(key), FormOf(key)) : null;
    private protected override bool AnyForm => !_formsDex;
    private protected override bool Has(int species) => _owned.Contains(species);
    private protected override string BackWord => "Pokédex";

    private protected override DexPageScene Compose()
    {
        var key = Current;
        var (species, form) = key is { } at ? (SpeciesOf(at), FormOf(at)) : (0, 0);
        var called = form > 0 ? LivingDexCatalogBuilder.FormName(species, form) : "";
        var tally = Tally(_scope);
        var notes = new List<string> { $"Normal  {tally.Owned} of {tally.Total}", $"Shiny  {tally.Shiny} of {tally.Total}" };
        var (normal, shiny) = key is { } k ? (Has(k, false), Has(k, true)) : (false, false);
        if (!normal && !shiny && _atHome is { } home && home.Key == key) notes = [$"{home.Game} has it:", home.Ways == 1 ? "1 way." : $"{home.Ways} ways."];
        return new DexPageScene
        {
            At = At,
            Numbered = !_formsDex,
            RowHead = _formsDex ? row => row * 10 <= Range.Last && KeyAt(row * 10) is { } first ? $"{SpeciesOf(first)}" : "" : null,
            Tabs = [.. _scopes.Select(TabOf)],
            Tab = Math.Max(0, _scopes.IndexOf(_scope)),
            Legs = [new("key:-", "Search and show"), new("key:+", "Autopilot"), new("key:X", "National dex")],
            Leg = Choosing || _missingOnly || _shinyDex || _formsDex || _thisGame || _query.Length > 0 ? 0 : -1,
            Keys = [("A", "How to get"), ("B", _query.Length > 0 ? "Clear search" : "Back")],
            Left = _query.Length > 0 ? $"\"{_query}\"" : null,
            Number = species,
            Name = species > 0 ? SpeciesName(species) : "",
            Under = called,
            Types = species > 0 ? TypesOf(species, form) : [],
            Mons = species > 0 ? [(new SpriteLook(species, form, false), normal), (new SpriteLook(species, form, true), shiny)] : [],
            Homes = species > 0 ? [HomeOf("Normal", key!.Value, false), HomeOf("Shiny", key.Value, true)] : [],
            Notes = notes,
            Halls = _halls,
        };
    }

    private DexTab TabOf(int? scope)
    {
        var tally = Tally(scope);
        var have = _shinyDex ? tally.Shiny : tally.Owned;
        var word = scope != _scope ? "" : _query.Length > 0 ? $"{_found} found" : _missingOnly ? $"{_found} missing" : $"{have} / {tally.Total}";
        return new DexTab(Romans[scope ?? 0], Regions[scope ?? 0], word, tally.Total == 0 ? 0 : (float)have / tally.Total, tally.Total > 0 && have == tally.Total);
    }

    private DexHome HomeOf(string label, int key, bool shiny)
    {
        var place = (_formsDex ? _whereForm : _whereSpecies).GetValueOrDefault((_formsDex ? key : SpeciesOf(key), shiny));
        return new DexHome(label, place?.Text, place?.Save is { } save ? AutopilotArt.Save(save, PictureReady) : null, place is { Save: null, Text: ['T', 'h', 'i', 's', ..] } ? "game" : "box");
    }

    /// <summary>For one you lack, the first of your games that has it, once the cursor rests.</summary>
    private protected override void Moved()
    {
        var asked = ++_asked;
        if (Current is not { } key) return;
        (_lastScope, _lastSpecies) = (_scope, SpeciesOf(key));
        if (Has(key, false) || Has(key, true) || _atHome?.Key == key) return;
        _ = LookAsync();
        async Task LookAsync()
        {
            await Task.Delay(350);
            if (asked != _asked) return;
            var home = await AtHomeAsync(SpeciesOf(key), FormOf(key));
            if (asked != _asked || home is not { } found) return;
            _atHome = (key, found.Game, found.Ways);
            Repaint();
        }
    }

    // ── Going about ────────────────────────────────────────────────────────

    private void SetScope(int? scope, int? place = null)
    {
        _scope = scope;
        Count();
        var (first, last) = Range;
        Go(place is { } to ? Math.Clamp(to, first, last) : Found is { } found ? Enumerable.Range(first, last - first + 1).FirstOrDefault(found, first) : first);
    }

    private protected override void Turn(int delta)
    {
        var at = Math.Max(0, _scopes.IndexOf(_scope));
        SetScope(_scopes[(at + delta + _scopes.Count) % _scopes.Count]);
    }

    private protected override void Tab(int index) { if (index < _scopes.Count) SetScope(_scopes[index]); }

    /// <summary>Off a region's end is the next region, in the same column when it was left upright.</summary>
    private protected override bool Beyond(int direction, int column)
    {
        var at = _scopes.IndexOf(_scope) + direction;
        if (_scope is null || at < 1 || at >= _scopes.Count) return false;
        _scope = _scopes[at];
        var (first, last) = Range;
        var end = direction > 0 ? first : last;
        SetScope(_scope, column < 0 ? end : end / 10 * 10 + column);
        return true;
    }

    private protected override void GoToSpecies(int species)
    {
        var place = _cells.FindIndex(key => key > 0 && SpeciesOf(key) == species);
        if (place < 0) return;
        if (_scope is not null && OriginDex.IntroGeneration(species) != _scope) _scope = OriginDex.IntroGeneration(species);
        Count();
        Go(place);
    }

    private protected override void Press(PadButton button)
    {
        switch (button)
        {
            case PadButton.A: ShowHunt(); break;
            case PadButton.B when _query.Length > 0: _query = ""; Count(); Repaint(); break;
            case PadButton.B: Close(null); break;
            case PadButton.Select: ShowChoices(Choices()); break;
            case PadButton.Start: _ = OpenAutopilotAsync(); break;
            case PadButton.X: _ = OpenNationalAsync(); break;
        }
    }

    private protected override void Hall(int index) { if (index != 2) Close(index); }

    private IReadOnlyList<DexChoice> Choices()
    {
        static string Said(bool on) => on ? "On" : "Off";
        var list = new List<DexChoice> { new("search", "Name or number", _query.Length > 0 ? $"\"{_query}\"" : null), new("missing", "Missing only", Said(_missingOnly)), new("shiny", "Shiny dex", Said(_shinyDex)), new("forms", "Every form", Said(_formsDex)) };
        if (Session is not null) list.Add(new("game", "This game only", Said(_thisGame)));
        // On the page for the fingers these two have plates of their own.
        if (TouchMode.On) list.RemoveAll(c => c.Id is "search" or "shiny");
        return list;
    }

    private protected override void Chosen(DexChoice choice)
    {
        if (choice.Id == "search")
        {
            ShowChoices(null);
            _ = SearchAsync();
            return;
        }
        var species = Current is { } key ? SpeciesOf(key) : 1;
        switch (choice.Id)
        {
            case "missing": _missingOnly = !_missingOnly; break;
            case "shiny": _shinyDex = !_shinyDex; break;
            case "forms": _formsDex = !_formsDex; break;
            case "game": _thisGame = !_thisGame; break;
        }
        Fill();
        GoToSpecies(species);
        var choices = Choices();
        ShowChoices(choices, choices.ToList().FindIndex(c => c.Id == choice.Id));
    }

    /// <summary>A number goes there, and so does a name only one Pokémon has; else what answers stays lit.</summary>
    private async Task SearchAsync()
    {
        if (await TextPopup.ShowLineAsync(Host, "Search", "Name or number", _query, confirm: "Search") is not { } typed) return;
        typed = typed.Trim();
        _query = "";
        if (int.TryParse(typed.TrimStart('#').Replace("No.", "", StringComparison.OrdinalIgnoreCase), out var number))
        {
            if (_cells.Any(key => key > 0 && SpeciesOf(key) == number)) GoToSpecies(number);
            else ViewModel.Status = $"No Pokémon is number {number} here.";
            return;
        }
        if (typed.Length == 0) { Count(); Repaint(); return; }
        _query = typed;
        var found = Enumerable.Range(0, _cells.Count).Where(i => KeyAt(i) is { } key && Matches(key)).ToList();
        if (found.Count <= 1) _query = "";
        if (found.Count == 0) { ViewModel.Status = $"No Pokémon matches \"{typed}\"."; return; }
        // One region has them all, or the whole dex shows.
        var regions = found.Select(i => OriginDex.IntroGeneration(SpeciesOf(_cells[i]))).Distinct().ToList();
        _scope = regions.Count == 1 ? regions[0] : null;
        SetScope(_scope, found[0]);
    }

    private protected override async Task RecountAsync()
    {
        Apply(await Task.Run(() => CollectAsync(Session)));
        _atHome = null;
        Fill();
        Announce();
    }

    /// <summary>The National Pokédex, and from it the Origin dex, every form and the box planner; the count follows a Bank arrangement.</summary>
    private Task OpenNationalAsync() => OverAsync(async () => _leave = await DexModesPage.ShowAsync(Host, ViewModel, Data, Sprites, national: true, _halls));

    /// <summary>The hall asked for from a page over this one: this one closes too.</summary>
    private int? _leave;

    /// <summary>From the tracker straight into the plan that fills it; the count follows the moves.</summary>
    private Task OpenAutopilotAsync() => OverAsync(() => LivingDexAutopilotPage.ShowAsync(Host, ViewModel, Data, Sprites));

    private async Task OverAsync(Func<Task> show)
    {
        Busy = true;
        Router?.Remove(this, stays: true);
        try { await show(); }
        finally
        {
            Router?.Push(this);
            Busy = false;
        }
        if (_leave is { } hall) { Close(hall); return; }
        await RecountAsync();
    }

    private void Close(int? hall)
    {
        TearDown();
        _result.TrySetResult(hall);
    }
}
