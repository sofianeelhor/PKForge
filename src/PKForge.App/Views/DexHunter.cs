using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// "How to get" inside the Pokédex pages: every game that gives a species out, yours first, and
/// the chosen game's ways beside them. The open save's own game can catch the way under the cursor.
/// </summary>
internal sealed partial class DexHunter(Grid host, BoxBrowserViewModel viewModel, ISaveEngineSession? session, Func<int, int, string> name, Action redraw)
{
    private sealed record Entry(GameEncounterListing Listing, bool Own, bool Catchable, IReadOnlyList<EncounterGallery.Way> Ways);

    private readonly Dictionary<(int Species, int Form), IReadOnlyList<Entry>> _known = [];
    private HashSet<string>? _shelf;
    private IReadOnlyList<Entry> _games = [];
    private IReadOnlyList<FormChoice> _forms = [];
    private int _species, _form, _game, _way, _asked;
    private bool _atWays, _loading;

    private bool _open;
    public bool Open
    {
        get => _open;
        private set
        {
            if (_open == value) return;
            _open = value;
            if (value) MenuSounds.Play(MenuSound.Open);
            else MenuSounds.Closed(this);
        }
    }

    public void Close() { Open = false; redraw(); }

    /// <summary>Forgets every answer: the open save, or the shelf, may have changed.</summary>
    public void Forget() => _known.Clear();

    /// <param name="choose">The species stands for all its forms: the open save's own list of them is offered.</param>
    public async Task ShowAsync(int species, int form, bool choose)
    {
        var asked = ++_asked;
        (_species, _form, _game, _way, _atWays, Open) = (species, form, 0, 0, false, true);
        _forms = choose && session is not null ? PokemonForms.Offered(session, species) : [];
        _loading = !_known.ContainsKey((species, form));
        redraw();
        var games = await GamesOf(species, form);
        if (asked != _asked) return;
        (_games, _loading) = (games, false);
        _game = Math.Max(0, games.ToList().FindIndex(g => g.Ways.Count > 0));
        redraw();
    }

    /// <summary>The first of your games that gives it out, and how many ways it has; null when none does.</summary>
    public async Task<(string Game, int Ways)?> AtHomeAsync(int species, int form)
    {
        var games = await GamesOf(species, form);
        return games.FirstOrDefault(g => g.Own && g.Ways.Count > 0) is { } game ? (Short(game.Listing.GameName), game.Ways.Count) : null;
    }

    private async Task<IReadOnlyList<Entry>> GamesOf(int species, int form)
    {
        if (_known.TryGetValue((species, form), out var known)) return known;
        if (IPlatformApplication.Current?.Services.GetService<IEncounterLookup>() is not { } lookup) return [];
        _shelf ??= IPlatformApplication.Current.Services.GetService<SavePickerViewModel>()?.Saves
            .Select(save => LivingDexAutopilot.CartridgeName(save.GameLabel)).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var shelf = _shelf;
        var found = await Task.Run<IReadOnlyList<Entry>>(() =>
        {
            var (listings, catchable) = EncounterGallery.ListingsOf(lookup, session, species, form);
            var badges = catchable.Count > 0 ? session?.GetBadges() : null;
            return [.. listings.Select((listing, i) => new Entry(listing, catchable.Contains(i) || shelf.Contains(LivingDexAutopilot.CartridgeName(listing.GameName)),
                    catchable.Contains(i), EncounterGallery.WaysOf(listing, catchable.Contains(i) ? badges : null)))
                // The game you can catch in now, then the rest of your shelf, then every other, oldest first;
                // a game that never had it closes its group.
                .OrderByDescending(g => g.Own).ThenByDescending(g => g.Catchable).ThenBy(g => g.Ways.Count == 0)
                .ThenBy(g => g.Listing.Generation).ThenBy(g => g.Listing.GameName, StringComparer.Ordinal)];
        });
        return _known[(species, form)] = found;
    }

    private static string Short(string game) => LivingDexAutopilot.CartridgeName(game);

    private Entry? Game => _game < _games.Count ? _games[_game] : null;

    private EncounterGallery.Way? Way => _atWays && Game is { } game && _way < game.Ways.Count ? game.Ways[_way] : null;

    public DexHunt Scene(Action ready) => new(
        [.. _games.Select(g => new DexGame(Short(g.Listing.GameName), AutopilotArt.Game(g.Listing.GameName.Split(" / ")[0], ready), g.Ways.Count, g.Own))],
        _game, [.. (Game?.Ways ?? []).Select(w => new DexWay(w.Title, w.Under, w.Card.Kind, w.Card.ShinyGuaranteed))], _way, _atWays,
        _loading ? "Looking through every game…" : _games.Count == 0 ? $"No game data says how to get {name(_species, _form)}." : "Not in this game.");

    public IReadOnlyList<(string Key, string Text)> Keys(string back)
    {
        var keys = new List<(string, string)>();
        if (Way is not null) { if (Game!.Catchable) keys.Add(("A", "Catch")); }
        else if (Game?.Ways.Count > 0) keys.Add(("▶", "Ways"));
        if (_forms.Count > 1) keys.Add(("X", "Form"));
        keys.Add(("LR", "Next missing"));
        keys.Add(("B", Way is not null ? "Games" : back));
        return keys;
    }

    /// <summary>What the way under the cursor does not have room for: when it comes, and what is special about it.</summary>
    public string? Left => Way is not { } way ? _forms.Count > 1 ? _forms.FirstOrDefault(f => f.Form == _form)?.Name : null
        : way.Note is { } note ? $"Probably later: {note}" : (way.Card.Kind == "Wild" ? null : way.Detail) ?? (Game!.Catchable ? null : $"Open {Short(Game.Listing.GameName)} to catch it");

    /// <summary>True when something was caught: the collection is another.</summary>
    public async Task<bool> PressAsync(PadButton button)
    {
        var count = Game?.Ways.Count ?? 0;
        switch (button)
        {
            case PadButton.Up or PadButton.Down:
                var step = button == PadButton.Up ? -1 : 1;
                if (_atWays) _way = Math.Clamp(_way + step, 0, Math.Max(0, count - 1));
                else if (_games.Count > 0) (_game, _way) = (Math.Clamp(_game + step, 0, _games.Count - 1), 0);
                break;
            case PadButton.Right: _atWays = count > 0; break;
            case PadButton.Left: _atWays = false; break;
            case PadButton.B:
                if (_atWays) _atWays = false; else Open = false;
                break;
            case PadButton.X when _forms.Count > 1 && session is not null:
                var (form, cancelled) = await EncounterGallery.PickFormAsync(host, session, _species);
                if (!cancelled && form != _form)
                {
                    var forms = _forms;
                    await ShowAsync(_species, form, choose: true);
                    _forms = forms;
                }
                break;
            case PadButton.A when !_atWays: _atWays = count > 0; break;
            case PadButton.A when Way is { } way && Game!.Catchable:
                return await EncounterGallery.CatchAsync(host, viewModel, way, _species, _form);
        }
        redraw();
        return false;
    }

    /// <summary>A tap: a game shows its ways, a way takes the cursor, and again acts on it.</summary>
    public Task<bool> TapAsync(ChipHit hit)
    {
        if (hit.Kind == "hunt") { (_game, _way, _atWays) = (Math.Clamp(hit.Index, 0, Math.Max(0, _games.Count - 1)), 0, false); }
        else if (hit.Kind == "way")
        {
            if (_atWays && hit.Index == _way) return PressAsync(PadButton.A);
            (_way, _atWays) = (hit.Index, true);
        }
        redraw();
        return Task.FromResult(false);
    }
}
