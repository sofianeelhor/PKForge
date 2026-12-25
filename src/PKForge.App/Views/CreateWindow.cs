using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The Pokémon about to be created: its features and its moves on the disc, who it is at the right.
/// Everything left on Auto is picked legal. The lower screen follows the cursor.
/// </summary>
internal sealed partial class CreateWindow : DialWindow, IBirthSheet
{
    private readonly ISpriteService _sprites;
    private readonly IGameDataService _data;
    // Asked for each time: the open save is read again after a creation that could not be.
    private ISaveEngineSession _session => _places[_place].Open();
    private readonly SecondScreenState? _state;
    private readonly SecondScreenClaim? _claim;
    private readonly IReadOnlyList<GenerateWizard.Place> _places;
    private readonly int _place, _species, _form;
    private readonly CreatableForm _look;
    private readonly string _name, _formName;
    // Two when the form is only seen in battle: what it has in the box, and what it is there.
    private readonly SpeciesCard? _card, _shown;
    private readonly int?[] _moves = new int?[4];
    private int? _level, _nature, _ability, _ball, _ivMode, _ribbons;
    private bool _shiny;
    private Dictionary<int, MoveChoice>? _learn;
    // Why it could not be made, and with which choices: said until one of them changes.
    private (GenerationRefusal Why, string Asked)? _refused;

    /// <summary>What to create, once the window closed on "Make it".</summary>
    public GenerationRequest? Request { get; private set; }

    /// <summary>The window closed to pick another species.</summary>
    public bool Another { get; private set; }

    /// <summary>The window closed to make it in another of its games: that one's place.</summary>
    public int? Elsewhere { get; private set; }

    /// <param name="places">The games it can be made in; one alone is not asked about.</param>
    /// <param name="before">The window this one replaces for another game: what was set there and means the same here is kept.</param>
    public CreateWindow(Grid host, ISpriteService sprites, IGameDataService data, PickItem species, IReadOnlyList<GenerateWizard.Place> places, int place, CreateWindow? before = null) : base(host, sprites)
    {
        (_sprites, _data, _places, _place, _look, _species) = (sprites, data, places, place, places[place].Form, species.Id);
        _form = _look.Stored;
        _name = species.Name;
        _formName = _look.Name == "Standard" ? "" : _look.Name;
        _card = InfoPickers.Info?.GetSpeciesCard(_session, species.Id, _form);
        _shown = _look.Form == _form ? _card : InfoPickers.Info?.GetSpeciesCard(_session, species.Id, _look.Form);
        if (before is not null)
        {
            (_level, _shiny, _ivMode) = (before._level, before._shiny, before._ivMode);
            if (_session.Generation >= 3) (_nature, _ribbons) = (before._nature, before._ribbons);
        }
        _state = IPlatformApplication.Current?.Services.GetService<SecondScreenState>();
        _claim = _state?.Routes.OpenOverlay(SecondScreenOwner.Create);
        Open();
        Lower();
        _ = LoadLearnsetAsync();
    }

    /// <summary>The species' own moves, with how it learns each, for the lower screen's move card.</summary>
    private async Task LoadLearnsetAsync()
    {
        if (InfoPickers.Info is not { } info) return;
        try { _learn = (await Task.Run(() => info.GetMoveChoices(_session, IMonInfoService.NoSlot, 0, _species, _form))).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First()); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return; }
        if (!_closed) MainThread.BeginInvokeOnMainThread(() => { if (!_closed) { Build(); Lower(); } });
    }

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [("Features", "px_ability"), ("Moves", "art_moves")];

    private static string Named(IReadOnlyList<string> names, int id) => (uint)id < (uint)names.Count && names[id].Length > 0 ? names[id] : $"#{id}";

    private MoveChoice? FactsOf(int move) => _learn is { } learn && learn.TryGetValue(move, out var known) ? known : InfoPickers.Info?.GetMove(_session, move);

    // ── While it is made ───────────────────────────────────────────────────

    private string Asked => string.Join('|', _level, _nature, _ability, _ball, _ivMode, _ribbons, _shiny, string.Join(',', _moves));

    private GenerationRefusal? Refused => _refused is { } no && no.Asked == Asked ? no.Why : null;

    public BirthStart? Leave(SkiaSharp.SKImageInfo info) => Picture(_sprites, info, bare: Refused is null);

    public void Refuse(GenerationRefusal why, string name)
    {
        _refused = (why, Asked);
        Request = null;
        _page = why.Choice == BirthChoice.Moves ? 1 : 0;
        (_row, _cursor) = (0, "");
        if (why.Choice == BirthChoice.Moves) _cursor = $"m{Math.Max(0, Array.FindIndex(_moves, m => m is not null))}";
        else if (why.Choice is { } choice && Features().FindIndex(row => row.Cell.Key == $"{choice}") is >= 0 and var at) _cursor = $"f{at}";
        Build();
        _spot = _cursor;
    }

    // ── The pages ──────────────────────────────────────────────────────────

    protected override void Lay()
    {
        if (_page == 1)
        {
            Many("m", 4, 1, 44, Foot, 66, i =>
            {
                var facts = _moves[i] is { } id ? FactsOf(id) : null;
                return (Cell("", EditKind.Move) with { Value = _moves[i] is { } move ? Named(_data.MoveNames, move) : "", Note = "Auto", Type = facts?.Type ?? -1, Facts = facts, Numbers = [facts?.PP ?? 0, 0] },
                    new Stop(() => MoveAsync(i), _moves[i] is { } on ? Named(_data.MoveNames, on) : $"Move {i + 1}", _moves[i] is null ? "a legal one is picked." : facts?.Effect ?? ""));
            });
        }
        else
        {
            var rows = Features();
            Many("f", rows.Count, 1, 44, Foot, 37, i => rows[i]);
        }
        Do("Make it", "px_create", Make, "+");
        Do("Another species", "art_dex", () => { Another = true; Close(false); }, "X");
    }

    private List<(EditCell Cell, Stop? Stop)> Features()
    {
        var rows = new List<(EditCell, Stop?)>();
        var refused = Refused?.Choice;
        void Row(string name, string icon, string? value, string more, Func<Task> run, string? item = null, BirthChoice? choice = null) =>
            rows.Add((Cell($"{choice}", EditKind.Line) with { Icon = item is null ? icon : null, Item = item, Value = name, End = value ?? "Auto", Mood = refused is not null && refused == choice ? -1 : 0 },
                new Stop(run, name, value is null ? "picked to be legal." : more)));

        if (_places.Count > 1) Row("Game", "px_game", _places[_place].Game, "", GameAsync);
        Row("Level", "px_level", _level?.ToString(), "", LevelAsync, choice: BirthChoice.Level);
        // The first two generations have no natures, no abilities and no ribbons, and keep no ball.
        if (_session.Generation >= 3) Row("Nature", "px_nature", _nature is { } n ? Named(_data.NatureNames, n) : null, _nature is { } nature ? Leaning(nature) : "", NatureAsync, choice: BirthChoice.Nature);
        if (_session.Generation >= 3) Row("Ability", "px_ability", _ability is { } a ? Named(_data.AbilityNames, a) : null, "", AbilityAsync, choice: BirthChoice.Ability);
        var ball = _ball is { } b ? Named(_data.BallNames, b) : null;
        if (_session.Generation >= 3) Row("Ball", "px_ball", ball, "", BallAsync, ball, BirthChoice.Ball);
        Row("IVs", "art_stats", _ivMode is { } iv ? TrainerProfileStore.IvLabel((GeneratedIvMode)iv) : null, "", IvsAsync, choice: BirthChoice.Ivs);
        if (_session.Generation >= 3) Row("Ribbons", "art_achievements", _ribbons switch { 1 => "All it can earn", 0 => "None", _ => null }, "", RibbonsAsync, choice: BirthChoice.Ribbons);
        rows.Add((Cell("", EditKind.Line) with { Icon = "icon_shiny", Key = "Shiny", Value = "Shiny", Mood = 1, On = _shiny },
            new Stop(() => { _shiny = !_shiny; return Task.CompletedTask; }, "Shiny", _shiny ? "on." : "off.", Verb: _shiny ? "Turn off" : "Turn on")));
        return rows;
    }

    private static string Leaning(int nature) => NatureFacts.Raised(nature) is { } up && NatureFacts.Lowered(nature) is { } down
        ? $"more {NatureFacts.StatNames[up]}, less {NatureFacts.StatNames[down]}." : "changes no stat.";

    protected override EditScene Dress(EditScene scene)
    {
        var facts = new List<(string, string)>();
        if (_formName.Length > 0) facts.Add(("Form", _formName));
        if (_shown is { } card)
        {
            var s = card.BaseStats;
            facts.AddRange([("HP", $"{s.Hp}"), ("Attack", $"{s.Atk}"), ("Defense", $"{s.Def}"), ("Sp. Atk", $"{s.SpA}"), ("Sp. Def", $"{s.SpD}"), ("Speed", $"{s.Spe}"), ("Total", $"{card.Total}")]);
            if (card.Gender is { } gender)
                facts.Add(("Gender", gender.Genderless ? "None" : gender.MaleOnly ? "Always male" : gender.FemaleOnly ? "Always female" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{gender.FemalePercent:0.#}% female")));
        }
        if (Refused is { } no)
        {
            var (who, told, _) = no.Said(_name);
            scene = scene with { Told = who, More = told, Refused = true };
        }
        return scene with { Title = "New Pokémon", Look = FormWindow.LookOf(_session, _species, _look, _shiny), Name = _name, Types = _shown?.Types ?? _session.GetSpeciesTypes(_species), Facts = facts };
    }

    protected override IEnumerable<(string, string)> LastKeys => [("LR", "Page"), ("B", "Close")];

    // ── The lower screen ───────────────────────────────────────────────────

    protected override void Aimed() => Lower();

    protected override void Show()
    {
        base.Show();
        Lower();
    }

    /// <summary>The move under the cursor, the abilities on Ability, else the species' entry.</summary>
    private void Lower()
    {
        if (_state is null || _closed) return;
        Action<SkiaSharp.SKCanvas, SkiaSharp.SKRect>? paint = null;
        if (_page == 1 && At("m") is { } i && _moves[i] is { } move)
        {
            var (name, facts, learn) = (Named(_data.MoveNames, move), FactsOf(move), _learn is not null);
            paint = (c, r) => MoveCard.Paint(c, r, name, facts, learn);
        }
        else if (_page == 0 && _stops.GetValueOrDefault(_cursor)?.Told == "Ability" && _card is { Abilities.Count: > 0 } card)
        {
            var picked = _ability;
            paint = (c, r) => CreateCard.PaintAbilities(c, r, card, _data.AbilityNames, picked);
        }
        _state.CreateLower = new CreateLower(_species, paint);
    }

    protected override void Closing()
    {
        base.Closing();
        if (_state is not null) _state.CreateLower = null;
        _claim?.Release();
    }

    // ── Changing a row ─────────────────────────────────────────────────────

    private async Task GameAsync()
    {
        var games = new List<PickItem>();
        foreach (var place in _places)
            games.Add(new(games.Count, place.Game, place.Art is { } art ? await Services.GameArt.GetIconAsync(art) : null));
        if (await PickerMenu.ShowAsync(_host, "Game", games, _place) is not { } picked || picked.Id == _place) return;
        Elsewhere = picked.Id;
        Close(true);
    }

    private async Task LevelAsync()
    {
        if (await TextPopup.ShowLineAsync(_host, "Level", "", _level?.ToString() ?? "", confirm: "OK", numeric: true, min: 1, max: 100, emptyLabel: "Auto", unit: "Lv.") is { } typed)
            _level = int.TryParse(typed.Trim(), out var level) ? Math.Clamp(level, 1, 100) : null;
    }

    private async Task NatureAsync()
    {
        var preview = NaturePicker.Service?.PreviewSpecies(_session, _species, _form, _level ?? 50);
        if (preview?.Look is { } look) preview = preview with { Look = look with { Shiny = _shiny } };
        if (await NaturePicker.ShowAsync(_host, _data.NatureNames, _nature, preview) is { } nature) _nature = nature.Id;
    }

    private async Task AbilityAsync()
    {
        var abilities = InfoPickers.AbilityItems(_data, _session, _species, _form);
        if (abilities.Count > 0 && await PickerMenu.ShowAsync(_host, "Ability", abilities, _ability) is { } ability) _ability = ability.Id;
    }

    private async Task BallAsync()
    {
        var balls = Enumerable.Range(1, Math.Max(0, _data.BallNames.Count - 1)).Where(i => _data.BallNames[i].Length > 0).Select(i => new PickItem(i, _data.BallNames[i])).ToList();
        if (balls.Count > 0 && await PickerMenu.ShowAsync(_host, "Ball", balls, _ball) is { } ball) _ball = ball.Id;
    }

    private async Task IvsAsync()
    {
        List<PickItem> modes = [.. Enum.GetValues<GeneratedIvMode>().Select(mode => new PickItem((int)mode, TrainerProfileStore.IvLabel(mode), Detail: mode switch
        {
            GeneratedIvMode.Random => "Guaranteed perfect IVs stay.",
            GeneratedIvMode.LegalMinimum => "0, except guaranteed perfect IVs.",
            _ => "31 where legal.",
        }))];
        if (await PickerMenu.ShowAsync(_host, "IVs", modes, _ivMode) is { } mode) _ivMode = mode.Id;
    }

    private async Task RibbonsAsync()
    {
        List<PickItem> ribbons = [new(1, "All it can earn"), new(0, "None", Detail: "An event Pokémon keeps its own.")];
        if (await PickerMenu.ShowAsync(_host, "Ribbons", ribbons, _ribbons) is { } picked) _ribbons = picked.Id;
    }

    private async Task MoveAsync(int index)
    {
        if (await InfoPickers.ShowMovesAsync(_host, $"Move {index + 1}", _data, _session, IMonInfoService.NoSlot, 0, _moves[index], _species, _form) is { } picked)
            _moves[index] = picked.Id > 0 ? picked.Id : null;
    }

    private void Make()
    {
        var moves = _moves.OfType<int>().ToList();
        Request = new GenerationRequest(_species, _level, _shiny, _nature, _ability, _ball, moves.Count > 0 ? moves : null, _form, Services.HaXMode.IsOn,
            _ivMode is { } iv ? (GeneratedIvMode)iv : null, _ribbons is { } r ? r != 0 : null, _look);
        Hold(true);
    }
}
