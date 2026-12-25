using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// "How do I get this?": the kinds of ways on the disc, the ways of the open save's own game beside
/// it, or every game with how many it has. A catches one in the open game (a legal Pokémon in the
/// box's first empty slot); in the other games the ways are there to read.
/// </summary>
internal sealed partial class HowToGetWindow : DialWindow
{
    private readonly IEncounterLookup _lookup;
    private readonly BoxBrowserViewModel? _viewModel;
    private readonly ISaveEngineSession? _session;
    private readonly int _species, _form;
    private readonly bool _another;
    private readonly string _name;
    private readonly GameEncounterListing? _own;
    private readonly SaveBadges? _progress;
    private List<GameEncounterListing>? _games;
    private GameEncounterListing? _open;
    private IReadOnlyList<EncounterGallery.Way> _ways = [];
    private List<string> _kinds = [];
    private bool _every;
    private string _status = "";

    private bool _again;

    /// <summary>Shows the ways; true when the player wants another Pokémon.</summary>
    public static async Task<bool> ShowAsync(Grid host, ISpriteService sprites, IEncounterLookup lookup, BoxBrowserViewModel? viewModel, ISaveEngineSession? session,
        ISaveEngineSession? types, int species, int form, bool everyGame, bool another)
    {
        var window = new HowToGetWindow(host, sprites, lookup, viewModel, session, species, form, another);
        if (everyGame || window._own is null) await window.EveryGameAsync();
        else window.Read(window._own);
        window.Open();
        await window.Completion;
        return window._again;
    }

    private HowToGetWindow(Grid host, ISpriteService sprites, IEncounterLookup lookup, BoxBrowserViewModel? viewModel, ISaveEngineSession? session, int species, int form, bool another)
        : base(host, sprites)
    {
        (_lookup, _viewModel, _session, _species, _form, _another) = (lookup, viewModel, session, species, form, another);
        _name = PokemonForms.Called(EncounterGallery.SpeciesName(species), species, form);
        if (session is not { GameNames.Count: > 0 }) return;
        // The save's own list, so the encounter a way stands for is the one PlaceEncounter finds.
        var cards = session.GetEncounterCards(species, form);
        _own = new(string.Join(" / ", session.GameNames), session.Generation, cards.Count > 0, cards);
        _progress = session.GetBadges();
    }

    private void Read(GameEncounterListing game)
    {
        (_open, _page, _row, _cursor, _spot) = (game, 0, 0, "", "");
        _ways = EncounterGallery.WaysOf(game, Mine ? _progress : null);
        _kinds = [.. _ways.Select(w => w.Card.Kind).Distinct()];
    }

    private async Task EveryGameAsync()
    {
        _games ??= await Task.Run(() =>
        {
            var (all, _) = EncounterGallery.ListingsOf(_lookup, _session, _species, _form);
            // The open save's game first, then oldest to newest; those that have it before those that don't.
            return all.Select((g, i) => (Game: g, Own: _own is not null && i == 0 && g.GameName.Split(" / ").Any(_session!.GameNames.Contains)))
                .OrderByDescending(x => x.Own).ThenByDescending(x => x.Game.Obtainable).ThenBy(x => x.Game.Generation).ThenBy(x => x.Game.GameName, StringComparer.Ordinal)
                .Select(x => x.Game).ToList();
        });
        (_every, _open, _page, _row, _cursor, _spot) = (true, null, 0, 0, "", "");
    }

    /// <summary>The ways shown are the open save's.</summary>
    private bool Mine => _own is not null && _open is { } open && (ReferenceEquals(open, _own) || open.GameName.Split(" / ").Any(_session!.GameNames.Contains));

    private static (string Name, string Icon) Kind(string kind) => kind switch
    {
        "Wild" => ("Wild", "art_tree"),
        "Egg" => ("Eggs", "art_egg"),
        "Static" => ("Gifts", "art_gift"),
        "Trade" => ("Trades", "px_link"),
        "Event" => ("Events", "art_tickets"),
        _ => ("Special", "px_rarity"),
    };

    protected override IReadOnlyList<(string Name, string Icon)> Pages => _open is null ? [("Games", "px_game")] : [("All", ByTouch ? "" : "px_all"), .. _kinds.Select(Kind)];

    private List<EncounterGallery.Way> Shown => _page == 0 ? [.. _ways] : [.. _ways.Where(w => w.Card.Kind == _kinds[_page - 1])];

    private EncounterGallery.Way? Way => _open is not null && At("w") is { } i && Shown is var shown && i < shown.Count ? shown[i] : null;

    private GameEncounterListing? Game => _open is null && _games is { } games && At("g") is { } i && i < games.Count ? games[i] : null;

    protected override void Lay()
    {
        if (_own is not null && (_open is null || ReferenceEquals(_open, _own)))
            Tabs("How to get", ["This game", "Every game"], _every ? 1 : 0, i => { if (i == 0) { _every = false; Read(_own); _cursor = "tab0"; } else Run(async () => { await EveryGameAsync(); _cursor = "tab1"; }); });
        if (_open is null)
        {
            var games = _games ?? [];
            Many("g", games.Count, 1, 44, Foot, 42, i =>
            {
                var g = games[i];
                var count = EncounterGallery.WaysOf(g, null).Count;
                return (Cell("", EditKind.Game) with { Label = $"Generation {g.Generation}", Value = g.GameName, Picture = g.GameName.Split(" / ")[0], End = !g.Obtainable ? "" : count == 1 ? "1 way" : $"{count} ways", Dark = !g.Obtainable },
                    new Stop(g.Obtainable ? () => { Read(g); MenuSounds.Play(MenuSound.Open); return Task.CompletedTask; } : null, g.GameName, g.Obtainable ? string.Join(", ", g.Cards.Select(c => Kind(c.Kind).Name.ToLowerInvariant()).Distinct()) + "." : "never has it.", Verb: "Its ways"));
            });
            if (games.Count == 0) _empty = $"No game data says how to get {_name}.";
        }
        else
        {
            var shown = Shown;
            Many("w", shown.Count, 1, 44, Foot, 38, i =>
            {
                var w = shown[i];
                return (Cell("", EditKind.Line) with { Icon = Kind(w.Card.Kind).Icon, Value = w.Title, Note = w.Under.Replace(" · ", ", "), End = w.Card.ShinyGuaranteed ? "Shiny" : "" },
                    new Stop(Catches ? () => CatchAsync(w) : null, w.Title, Mine ? w.Note is { } note ? $"probably later: {note}." : "" : $"in {_open.GameName}.", Verb: "Catch it"));
            });
            if (shown.Count == 0) _empty = $"{_name} can't be had in {_open.GameName}." + (_own is not null ? " Every game shows where it can." : "");
            if (Catches) Do("Catch it here", "px_ball", () => Way is { } way ? CatchAsync(way) : Task.CompletedTask, "A", "Catch it", off: Way is null);
        }
        if (_another) Do("Another Pokémon", "art_dex", () => { _again = true; Close(Changed); }, "X", "Another");
    }

    private bool Catches => Mine && _viewModel is not null && !HardcoreMode.Blocks(SaveAction.CreateMon, out _);

    protected override EditScene Dress(EditScene scene)
    {
        var facts = new List<(string, string)>();
        if (_form > 0 && PokemonForms.Name(_species, _form) is { Length: > 0 } called) facts.Add(("Form", called));
        var note = "";
        if (Way is { } way)
        {
            var c = way.Card;
            facts.Add(("Level", c.LevelMin == c.LevelMax ? $"{c.LevelMin}" : $"{c.LevelMin} to {c.LevelMax}"));
            if (c.ShinyLocked) facts.Add(("Shiny", "Never"));
            note = way.Detail ?? "";
        }
        else if (Game is { Obtainable: true } game)
            foreach (var kind in game.Cards.GroupBy(c => c.Kind).Take(6)) facts.Add((Kind(kind.Key).Name, $"{kind.Count()}"));
        else if (Game is not null) note = "Never in this game.";
        scene = scene with
        {
            Title = _open is null || ReferenceEquals(_open, _own) ? "How to get" : _open.GameName,
            Look = new SpriteLook(_species, _form, false), Name = EncounterGallery.SpeciesName(_species), Types = _session?.GetSpeciesTypes(_species) ?? [], Facts = facts, Note = note,
        };
        return _status.Length == 0 ? scene : scene with { Told = _status, More = "" };
    }

    protected override IEnumerable<(string, string)> LastKeys => Pages.Count > 1 ? [("LR", "Kind"), ("B", Back)] : [("B", Back)];

    private string Back => _every && _open is not null ? "Games" : "Close";

    protected override void Aimed()
    {
        _status = "";
        if (ActOf(_cursor) is null) Build();
    }

    public override Task<bool> LeaveAsync()
    {
        if (!_every || _open is not { } game) return base.LeaveAsync();
        MenuSounds.Closed(this);
        var at = Math.Max(0, _games!.IndexOf(game));
        (_open, _page, _row, _cursor, _spot) = (null, 0, 0, $"g{at}", $"g{at}");
        Build();
        return Task.FromResult(false);
    }

    private async Task CatchAsync(EncounterGallery.Way way)
    {
        if (!await EncounterGallery.CatchAsync(_host, _viewModel!, way, _species, _form)) { _status = _viewModel!.Status; return; }
        Close(true);
    }
}
